using System;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

// =====================================================================
// LordCommanderAgent  =  the RL brain of the RL COPY of the Lord Commander
//                       (RLLordCommanderBoss - the Level 1 boss is untouched)
//
// The body is RLLordCommanderBoss, a copy of the Level 1 boss: same attacks, same 3 phases, same
// stagger / roars / shockwaves as the scripted fight. This brain only
// decides WHAT he does, every ~0.15 s while he is free to act:
//
//   Branch 0  MOVE    0 hold  1 advance  2 retreat  3 strafe left  4 strafe right
//   Branch 1  COMBAT  0 nothing
//                     1 Great Slash  2 Combo  3 Overhead Smash  4 Leaping Slam
//                     5 Wide Cleave (phase 2+)  6 Executioner (phase 3)
//                     7 Backstep
//
// ADAPTING TO THE PLAYER (PlayerCombatAnalyzer watches you):
//   defensive player (blocks, backs off, dodges)  -> PRESSURE: he closes in,
//        heavy guard-breaking smashes and long combos, leaps at you if you run
//   aggressive player (attacks, rushes in)       -> PATIENT: he keeps his
//        distance, circles, backsteps out of your swings, punishes the end of
//        your combos and attacks from range (Leaping Slam, shockwaves)
//
// WHO DECIDES
//   - a trained model in Behavior Parameters  -> the learned brain
//   - mlagents-learn running                  -> training (see Training/)
//   - neither                                 -> Heuristic() = the built-in
//                                                adaptive brain below
// Untick "Use Brain" and the copy fights with the original scripted brain.
// =====================================================================

public enum PlayerPlayStyle { Balanced, Defensive, Aggressive }
public enum BossMindset { Balanced, Pressure, Patient }

[RequireComponent(typeof(RLLordCommanderBoss))]
[RequireComponent(typeof(PlayerCombatAnalyzer))]
public class LordCommanderAgent : Agent
{
    public const string BehaviorNameId = "LordCommander";
    public const int ObservationCount = 56;
    public const int MoveChoices = 5;
    public const int CombatChoices = 8;
    public const int BackstepAction = 7;

    [Header("Brain")]
    [Tooltip("OFF = the old scripted Lord Commander fights instead.")]
    public bool useBrain = true;
    [Tooltip("Seconds between decisions while he is free to act.")]
    [Range(0.05f, 0.5f)] public float decisionInterval = 0.15f;

    [Header("Reading the player")]
    [Tooltip("Distances are divided by this (keeps the numbers 0..1).")]
    public float observationRange = 15f;
    [Tooltip("Player speed (m/s) that counts as 1.0.")]
    public float opponentSpeedScale = 5f;
    [Tooltip("How far the player must lean to one side (-1 defensive .. +1 aggressive) before he changes mindset.")]
    [Range(0.05f, 0.6f)] public float styleThreshold = 0.18f;
    [Tooltip("Seconds it takes him to notice that you changed your play style.")]
    [Range(0.2f, 5f)] public float leanSmoothing = 1.5f;

    [Header("Built-in adaptive brain (used until a model is trained)")]
    [Tooltip("Distance he keeps from an aggressive player (min, max).")]
    public Vector2 patientRing = new Vector2(4.2f, 7f);
    [Tooltip("Chance per decision to attack when an attack is possible (pressure / balanced / patient).")]
    public Vector3 attackEagerness = new Vector3(0.75f, 0.55f, 0.45f);

    [Header("Debug")]
    [Tooltip("Shows what he thinks of you and how he plays (top-left box).")]
    public bool showDebug;

    /// A new training episode started (the arena resets the fight).
    public event Action EpisodeBegan;

    public RLLordCommanderBoss Boss { get { return boss; } }
    /// -1 = very defensive player .. +1 = very aggressive player
    public float PlayerLean { get { return lean; } }
    public PlayerPlayStyle PlayerStyle { get { return lean > styleThreshold ? PlayerPlayStyle.Aggressive : lean < -styleThreshold ? PlayerPlayStyle.Defensive : PlayerPlayStyle.Balanced; } }
    public BossMindset Mindset { get { return mindset; } }
    public GameObject Opponent { get { return opponent; } }

    private RLLordCommanderBoss boss;
    private PlayerCombatAnalyzer analyzer;
    private BehaviorParameters behavior;
    private GameObject opponent;
    private ICombatant combatant;
    private FakePlayerBot bot;
    private PlayerHealth playerHealth;

    private float lean;
    private BossMindset mindset;
    private float nextDecision;
    private bool couldActLast;

    private Vector3 lastOpponentPos;
    private bool hasLastPos;
    private Vector3 opponentVelocity;

    private int lastPlayerAttack;
    private float playerAttackEndedAt = -99f;
    private float strafeDir = 1f;
    private float strafeSwitchAt;
    private int lastMove;
    private int lastCombat;

    // ===============================================================
    // SETUP
    // ===============================================================

    public override void Initialize()
    {
        boss = GetComponent<RLLordCommanderBoss>();
        analyzer = GetComponent<PlayerCombatAnalyzer>();
        behavior = GetComponent<BehaviorParameters>();
        boss.externalControl = useBrain;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (boss != null) boss.externalControl = false;
    }

    /// Who he fights: the real player or the training bot.
    public void SetOpponent(GameObject go)
    {
        opponent = go;
        hasLastPos = false;
        if (go == null) { combatant = null; bot = null; playerHealth = null; return; }

        combatant = go.GetComponent<ICombatant>();
        // the real player needs the small adapter so the analyzer can read him
        if (combatant == null && go.GetComponent<PlayerController>() != null)
            combatant = go.AddComponent<PlayerCombatantAdapter>();

        bot = go.GetComponent<FakePlayerBot>();
        playerHealth = go.GetComponent<PlayerHealth>();
        if (analyzer != null && combatant != null) analyzer.SetPlayer(go);
    }

    public override void OnEpisodeBegin()
    {
        hasLastPos = false;
        opponentVelocity = Vector3.zero;
        lean = 0f;
        if (analyzer != null) analyzer.ResetStats();
        if (EpisodeBegan != null) EpisodeBegan();
    }

    // ===============================================================
    // ASKING FOR DECISIONS
    // ===============================================================

    private void Update()
    {
        if (boss == null) return;
        boss.externalControl = useBrain;
        if (!useBrain) return;

        if (boss.Target != null && (opponent == null || boss.Target.gameObject != opponent))
            SetOpponent(boss.Target.gameObject);

        UpdateReading();

        if (!boss.InFight) { couldActLast = false; return; }

        // as soon as he is free, and then every 'decisionInterval' seconds
        bool can = boss.CanAct;
        if (can && (!couldActLast || Time.time >= nextDecision))
        {
            nextDecision = Time.time + decisionInterval;
            RequestDecision();
        }
        couldActLast = can;
    }

    // what the player is doing / how he plays
    private void UpdateReading()
    {
        if (combatant == null || combatant.CombatTransform == null) return;

        float dt = Time.deltaTime;
        if (dt > 0f)
        {
            Vector3 p = combatant.CombatTransform.position;
            if (hasLastPos)
            {
                Vector3 v = (p - lastOpponentPos) / dt;
                v.y = 0f;
                opponentVelocity = Vector3.Lerp(opponentVelocity, v, 1f - Mathf.Exp(-6f * dt));
            }
            lastOpponentPos = p;
            hasLastPos = true;
        }

        int atk = combatant.AttackType;
        if (lastPlayerAttack != 0 && atk == 0) playerAttackEndedAt = Time.time;
        lastPlayerAttack = atk;

        float raw = analyzer != null ? Mathf.Clamp((analyzer.Aggression - analyzer.Defensiveness) * 1.6f, -1f, 1f) : 0f;
        lean = Mathf.Lerp(lean, raw, 1f - Mathf.Exp(-dt / Mathf.Max(0.05f, leanSmoothing)));

        // phase 3: he is harder to bait into waiting
        float patientAt = styleThreshold + (boss.Phase >= 3 ? 0.12f : 0f);
        mindset = lean > patientAt ? BossMindset.Patient : lean < -styleThreshold ? BossMindset.Pressure : BossMindset.Balanced;
    }

    // ===============================================================
    // EYES  (56 numbers)
    // ===============================================================

    public override void CollectObservations(VectorSensor sensor)
    {
        if (boss == null) { for (int i = 0; i < ObservationCount; i++) sensor.AddObservation(0f); return; }

        float dist = boss.DistanceToTarget;

        // ---- the boss (13) ----
        sensor.AddObservation(boss.Health01);
        for (int p = 1; p <= 3; p++) sensor.AddObservation(boss.Phase == p ? 1f : 0f);
        sensor.AddObservation(boss.CanAct ? 1f : 0f);
        sensor.AddObservation(boss.IsAttacking ? 1f : 0f);
        for (int s = 1; s <= RLLordCommanderBoss.StyleCount; s++) sensor.AddObservation(boss.StyleReady(s, dist) ? 1f : 0f);
        sensor.AddObservation(boss.BackstepReadyIn <= 0f ? 1f : 0f);

        // ---- the player, seen from the boss (13) ----
        bool has = combatant != null && combatant.CombatTransform != null;
        Vector3 dir = transform.forward;
        if (has)
        {
            Vector3 d = combatant.CombatTransform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.0001f) dir = d.normalized;
        }
        Vector3 local = transform.InverseTransformDirection(dir);
        sensor.AddObservation(Mathf.Clamp01(dist / observationRange));
        sensor.AddObservation(local.x);
        sensor.AddObservation(local.z);
        int atk = has ? Mathf.Clamp(combatant.AttackType, 0, 4) : 0;
        for (int i = 0; i < 5; i++) sensor.AddObservation(atk == i ? 1f : 0f);
        sensor.AddObservation(has && combatant.IsBlocking ? 1f : 0f);
        sensor.AddObservation(has && combatant.IsDodging ? 1f : 0f);
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        sensor.AddObservation(Mathf.Clamp(-Vector3.Dot(opponentVelocity, dir) / opponentSpeedScale, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(Vector3.Dot(opponentVelocity, side) / opponentSpeedScale, -1f, 1f));
        sensor.AddObservation(OpponentHealth01());

        // ---- the player's habits (9) ----
        if (analyzer != null)
        {
            sensor.AddObservation(analyzer.AttackFrequency);
            sensor.AddObservation(analyzer.DodgeFrequency);
            sensor.AddObservation(analyzer.BlockTendency);
            sensor.AddObservation(analyzer.ApproachTendency);
            sensor.AddObservation(analyzer.RetreatTendency);
            sensor.AddObservation(analyzer.Aggression);
            sensor.AddObservation(analyzer.Defensiveness);
            sensor.AddObservation(analyzer.Repetition);
            sensor.AddObservation(analyzer.BehaviorChange);
        }
        else for (int i = 0; i < 9; i++) sensor.AddObservation(0f);

        // ---- the player's last 3 actions (3 x 7 = 21) ----
        for (int ago = 0; ago < 3; ago++)
        {
            int a = analyzer != null ? (int)analyzer.GetRecentAction(ago) : 0;
            for (int i = 0; i < 7; i++) sensor.AddObservation(a == i ? 1f : 0f);
        }
    }

    private float OpponentHealth01()
    {
        if (bot != null) return bot.HealthPercent;
        if (playerHealth != null) return playerHealth.MaxHealth > 0 ? (float)playerHealth.CurrentHealth / playerHealth.MaxHealth : 0f;
        return 1f;
    }

    // ===============================================================
    // RULES  (impossible actions are hidden from the learning brain)
    // ===============================================================

    public override void WriteDiscreteActionMask(IDiscreteActionMask mask)
    {
        if (boss == null) return;

        if (!boss.CanAct)
        {
            for (int i = 1; i < MoveChoices; i++) mask.SetActionEnabled(0, i, false);
            for (int i = 1; i < CombatChoices; i++) mask.SetActionEnabled(1, i, false);
            return;
        }

        float dist = boss.DistanceToTarget;

        // attack styles: only the ones this phase has, off cooldown and in reach
        for (int s = 1; s <= RLLordCommanderBoss.StyleCount; s++)
            mask.SetActionEnabled(1, s, boss.StyleReady(s, dist));

        // backstep: only from close by
        mask.SetActionEnabled(1, BackstepAction, boss.BackstepReadyIn <= 0f && dist < 3.5f);

        // he may hold back, but never run away or stall far off
        if (dist > 7.5f) mask.SetActionEnabled(0, 2, false);
        if (dist > 9.5f)
        {
            mask.SetActionEnabled(0, 0, false);
            mask.SetActionEnabled(0, 3, false);
            mask.SetActionEnabled(0, 4, false);
        }
    }

    // ===============================================================
    // HANDS
    // ===============================================================

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (boss == null || boss.IsDead || !useBrain) return;

        int move = actions.DiscreteActions[0];
        int combat = actions.DiscreteActions[1];
        lastMove = move;
        lastCombat = combat;

        boss.RL_Move(move);

        if (combat >= 1 && combat <= RLLordCommanderBoss.StyleCount) boss.RL_TryStyle(combat);
        else if (combat == BackstepAction) boss.RL_TryBackstep();
    }

    // ===============================================================
    // BUILT-IN ADAPTIVE BRAIN  (Heuristic: used when there is no model)
    // ===============================================================

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        ActionSegment<int> d = actionsOut.DiscreteActions;
        d[0] = 0;
        d[1] = 0;
        if (boss == null || !boss.CanAct || combatant == null) return;

        float dist = boss.DistanceToTarget;
        float melee = boss.MeleeRange;
        bool playerSwinging = combatant.AttackType != 0;
        bool playerBlocking = combatant.IsBlocking;
        bool playerRecovering = !playerSwinging && Time.time - playerAttackEndedAt < 0.9f;
        Vector3 toPlayer = combatant.CombatTransform.position - transform.position;
        toPlayer.y = 0f;
        float closing = toPlayer.sqrMagnitude > 0.01f ? -Vector3.Dot(opponentVelocity, toPlayer.normalized) : 0f;

        if (Time.time >= strafeSwitchAt)
        {
            strafeDir = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            strafeSwitchAt = Time.time + UnityEngine.Random.Range(1.4f, 2.8f);
        }
        int strafe = strafeDir < 0f ? 3 : 4;

        switch (mindset)
        {
            // ---------------------------------------------------------
            // PRESSURE: the player turtles -> get in his face, break the guard
            // ---------------------------------------------------------
            case BossMindset.Pressure:
            {
                if (dist > 5f && Ready(4, dist) && Chance(0.7f)) { d[1] = 4; d[0] = 1; return; }

                if (dist <= melee + 0.2f && Chance(attackEagerness.x))
                {
                    int s = PickWeighted(dist,
                        1f,                              // great slash
                        2.5f,                            // combo
                        playerBlocking ? 4f : 2f,        // overhead (guard breaker)
                        0f,
                        2.2f,                            // wide cleave
                        3f);                             // executioner
                    if (s > 0) { d[1] = s; d[0] = 1; return; }
                }

                // circle a blocking player a little to get around the shield
                if (playerBlocking && dist < 4f && Chance(0.25f)) { d[0] = strafe; return; }
                d[0] = dist > 2.4f ? 1 : 0;
                return;
            }

            // ---------------------------------------------------------
            // PATIENT: the player rushes in -> stay back, evade, punish, attack from range
            // ---------------------------------------------------------
            case BossMindset.Patient:
            {
                // his swing is coming and he is close: get out
                if (playerSwinging && dist < 3.2f && boss.BackstepReadyIn <= 0f && Chance(0.75f)) { d[1] = BackstepAction; return; }

                // the player just finished a combo in reach: punish it
                if (playerRecovering && dist <= melee + 0.3f && Chance(0.85f))
                {
                    int s = PickWeighted(dist, 3f, 0.8f, 1.2f, 0f, 2.5f, 1f);
                    if (s > 0) { d[1] = s; return; }
                }

                // he runs straight at me: meet him with a quick cut
                if (closing > 2f && dist <= melee && Ready(1, dist) && Chance(0.6f)) { d[1] = 1; return; }

                // attack from the back line
                if (dist >= 5f && Ready(4, dist) && Chance(attackEagerness.z)) { d[1] = 4; d[0] = 1; return; }

                // keep the ring
                if (dist < patientRing.x) d[0] = 2;
                else if (dist > patientRing.y) d[0] = 1;
                else d[0] = strafe;
                return;
            }

            // ---------------------------------------------------------
            // BALANCED: read and mix, like the scripted fight
            // ---------------------------------------------------------
            default:
            {
                if (dist > 6f && Ready(4, dist) && Chance(0.4f)) { d[1] = 4; d[0] = 1; return; }

                if (playerSwinging && dist < 2.6f && boss.BackstepReadyIn <= 0f && Chance(0.3f)) { d[1] = BackstepAction; return; }

                if (dist <= melee && Chance(attackEagerness.y))
                {
                    int s = PickWeighted(dist, 2.5f, 2f, 2f, 0f, 2f, 2.5f);
                    if (s > 0) { d[1] = s; d[0] = 1; return; }
                }

                if (dist > 3.3f && dist < 7f && Chance(0.3f)) { d[0] = strafe; return; }
                d[0] = dist > 2.4f ? 1 : 0;
                return;
            }
        }
    }

    private bool Ready(int style, float dist) { return boss.StyleReady(style, dist); }

    private static bool Chance(float p) { return UnityEngine.Random.value < p; }

    // weighted pick among the styles that are ready right now (0 = none)
    private int PickWeighted(float dist, params float[] weights)
    {
        float total = 0f;
        for (int i = 0; i < weights.Length; i++) if (weights[i] > 0f && Ready(i + 1, dist)) total += weights[i];
        if (total <= 0f) return 0;
        float r = UnityEngine.Random.value * total;
        for (int i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0f || !Ready(i + 1, dist)) continue;
            r -= weights[i];
            if (r <= 0f) return i + 1;
        }
        return 0;
    }

    // ===============================================================
    // DEBUG
    // ===============================================================

    public string BrainSource
    {
        get
        {
            if (!useBrain) return "Scripted (brain off)";
            if (Academy.IsInitialized && Academy.Instance.IsCommunicatorOn) return "Training (mlagents-learn)";
            if (behavior != null && behavior.Model != null && behavior.BehaviorType != BehaviorType.HeuristicOnly) return "Trained model: " + behavior.Model.name;
            return "Built-in adaptive brain";
        }
    }

    private static readonly string[] MoveNames = { "hold", "advance", "retreat", "strafe L", "strafe R" };

    private void OnGUI()
    {
        if (!showDebug || boss == null || !boss.InFight) return;
        string combatName = lastCombat >= 1 && lastCombat <= RLLordCommanderBoss.StyleCount ? RLLordCommanderBoss.StyleNames[lastCombat - 1]
                          : lastCombat == BackstepAction ? "Backstep" : "-";
        GUI.Box(new Rect(10, 10, 300, 118),
            "LORD COMMANDER AI\n" +
            "Brain: " + BrainSource + "\n" +
            "Phase " + boss.Phase + "   HP " + Mathf.RoundToInt(boss.Health01 * 100f) + "%\n" +
            "Player: " + PlayerStyle + "  (lean " + lean.ToString("+0.00;-0.00") + ")\n" +
            "Mindset: " + mindset + "\n" +
            "Last: " + MoveNames[Mathf.Clamp(lastMove, 0, 4)] + " / " + combatName);
    }
}
