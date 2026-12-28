using UnityEngine;

// =====================================================================
// BossTrainingArena  =  the referee  (TRAINING ONLY, not used in the game)
//
// One arena = one Lord Commander (with LordCommanderAgent) + one
// FakePlayerBot + this script. It:
//   1) puts both fighters at the start of every episode (one fight)
//   2) gives the boss its rewards (numbers from BossRewardSettings)
//   3) ends the episode: bot dead (win), boss dead (lose) or time out
// Copy the arena many times in a scene to train faster (same brain).
// Build a ready scene with  Tools > Relics > RL Boss > Build Training Scene.
// =====================================================================

public class BossTrainingArena : MonoBehaviour
{
    [Header("Who fights")]
    public LordCommanderAgent agent;
    public FakePlayerBot bot;
    public BossRewardSettings rewards;

    [Header("Where")]
    public Transform bossSpawn;
    public Transform botSpawn;
    [Tooltip("Random offset (m) so no two fights start the same way.")]
    public float spawnJitter = 1.5f;
    [Tooltip("The bot stays inside this circle around the arena (this object).")]
    public float arenaRadius = 12f;

    [Header("Debug")]
    public bool logEpisodes;

    private RLLordCommanderBoss boss;
    private float episodeTime;
    private float counterUntil;
    private bool episodeOver = true;
    private bool lastDamageBlocked;
    private bool wasBackstepping;

    private static int wins, losses, timeouts;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { wins = losses = timeouts = 0; }

    private void Start()
    {
        if (agent == null || bot == null || rewards == null || bossSpawn == null || botSpawn == null)
        {
            Debug.LogError("BossTrainingArena: assign agent, bot, rewards, bossSpawn and botSpawn.", this);
            enabled = false;
            return;
        }

        boss = agent.Boss != null ? agent.Boss : agent.GetComponent<RLLordCommanderBoss>();
        boss.trainingMode = true;
        boss.SetTarget(bot.transform);
        agent.SetOpponent(bot.gameObject);

        bot.SetTarget(boss.transform);
        bot.SetArena(transform.position, arenaRadius);
        // the bot reacts (block / dodge) while a real swing is coming
        bot.SetThreatSource(() => boss.IsAttacking && !boss.IsBackstepping);

        agent.EpisodeBegan += ResetFight;
        boss.DamageTaken += OnBossDamaged;
        boss.OnDefeated += () => EndEpisode(rewards.loseReward, "LOSE");
        boss.StyleStarted += s => agent.AddReward(rewards.attackUseCost);
        boss.TargetHit += OnBossHitBot;
        bot.Damaged += OnBotDamaged;
        bot.Died += () => EndEpisode(rewards.winReward, "WIN");
        bot.AttackSwung += OnBotSwung;

        ResetFight();
    }

    private void ResetFight()
    {
        episodeTime = 0f;
        counterUntil = 0f;
        Vector2 j1 = Random.insideUnitCircle * spawnJitter;
        Vector2 j2 = Random.insideUnitCircle * spawnJitter;
        Vector3 b = bossSpawn.position + new Vector3(j1.x, 0f, j1.y);
        Vector3 p = botSpawn.position + new Vector3(j2.x, 0f, j2.y);
        boss.RL_Reset(b, Quaternion.LookRotation(Flat(p - b)), rewards.bossTrainingHealth);
        bot.ResetBot(p, Quaternion.LookRotation(Flat(b - p)));
        boss.SetTarget(bot.transform);
        episodeOver = false;
    }

    private void Update()
    {
        if (episodeOver || boss == null) return;
        float dt = Time.deltaTime;
        episodeTime += dt;

        float dist = boss.DistanceToTarget;
        float aggressive = Mathf.Clamp01(agent.PlayerLean);
        float defensive = Mathf.Clamp01(-agent.PlayerLean);

        agent.AddReward(rewards.timePenaltyPerSecond * dt);
        if (dist > rewards.tooFarDistance) agent.AddReward(rewards.tooFarPerSecond * dt);

        // adapt: pressure a defensive player, keep spacing from an aggressive one
        if (dist <= rewards.pressureDistance) agent.AddReward(rewards.pressurePerSecond * defensive * dt);
        if (dist >= rewards.spacingRing.x && dist <= rewards.spacingRing.y) agent.AddReward(rewards.spacingPerSecond * aggressive * dt);

        bool back = boss.IsBackstepping;
        if (back && !wasBackstepping) agent.AddReward(rewards.backstepUseCost);
        wasBackstepping = back;

        if (episodeTime >= rewards.maxEpisodeSeconds) EndEpisode(rewards.timeoutReward, "TIMEOUT");
    }

    private void OnBossDamaged(int amount)
    {
        if (episodeOver) return;
        agent.AddReward(rewards.damageTaken * amount / Mathf.Max(1f, boss.MaxHealth));
    }

    private void OnBotDamaged(int amount, bool blocked)
    {
        if (episodeOver) return;
        lastDamageBlocked = blocked;
        float r = rewards.damageDealt * amount / Mathf.Max(1f, bot.MaxHealth);
        if (Time.time < counterUntil && amount > 0) r += rewards.counterAttackBonus;
        agent.AddReward(r);
    }

    private void OnBossHitBot(int damage, bool heavy)
    {
        if (episodeOver) return;
        float aggressive = Mathf.Clamp01(agent.PlayerLean);
        float defensive = Mathf.Clamp01(-agent.PlayerLean);
        if (heavy && lastDamageBlocked) agent.AddReward(rewards.guardBreakBonus * defensive);
        if (boss.CurrentStyle == 4 || boss.DistanceToTarget > 3.6f) agent.AddReward(rewards.rangedHitBonus * aggressive);
    }

    private void OnBotSwung(int attackType, bool inRange)
    {
        if (episodeOver || inRange) return;
        // the bot swung from close by and missed: he got out of the way
        if (boss.DistanceToTarget < 4.5f)
        {
            agent.AddReward(rewards.evadedAttack * Mathf.Max(0.3f, Mathf.Clamp01(agent.PlayerLean)));
            counterUntil = Time.time + rewards.counterWindowSeconds;
        }
    }

    private void EndEpisode(float reward, string result)
    {
        if (episodeOver) return;
        episodeOver = true;
        agent.AddReward(reward);
        if (result == "WIN") wins++; else if (result == "LOSE") losses++; else timeouts++;
        if (logEpisodes)
            Debug.Log(name + ": " + result + " after " + episodeTime.ToString("0.0") + "s, reward " + agent.GetCumulativeReward().ToString("0.00") +
                      "  (bot style " + bot.CurrentStyle + ")   total W/L/T " + wins + "/" + losses + "/" + timeouts);
        agent.EndEpisode();   // -> OnEpisodeBegin -> ResetFight
    }

    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude < 0.0001f ? Vector3.forward : v; }
}
