using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// =====================================================================
// RL COPY of the Level 1 Lord Commander (RLLordCommanderBoss).
// Same attacks, phases, stagger and VFX as LordCommanderBoss, plus the
// hooks the RL brain (LordCommanderAgent) uses. The Level 1 boss itself
// is NOT touched - he still runs the original LordCommanderBoss script.
//
// LORD COMMANDER  =  the Chapter I boss (souls-like, 3 phases)
//
// Replaces the old BossController / BossHealth on "Boss 1".
//
// PHASE 1  (100% - 65%)  measured: slashes, combos, a leaping slam to
//                         close distance, strafes and watches you
// PHASE 2  (65% - 30%)   roars (shockwave pushes you back), blade catches
//                         fire, faster, adds spin / sweep attacks, overhead
//                         slams now send a shockwave along the ground
// PHASE 3  (30% - 0%)    crimson aura, fastest, delayed swings (he holds
//                         the blade up, then strikes), chains attacks
//                         together with no rest, bigger shockwaves
//
// HITS     he flinches when hit (full-body reaction when he isn't
//          swinging, a torso flinch when he is - he keeps attacking).
//          Land several hits back to back (heavy hits / kicks count
//          double) and he STAGGERS: guard down for ~2 s, +50% damage.
// HEAVY    his heavy attacks knock you back; blocking them costs a lot
//          of stamina and can break your guard.
//
// The fight is started / reset by BossArena. Animations are on the
// "Lord Commander" animator (Tools > Relics > Build Lord Commander Boss).
// =====================================================================

[RequireComponent(typeof(NavMeshAgent))]
public class RLLordCommanderBoss : MonoBehaviour, IDamageable
{
    public enum State { Dormant, Intro, Combat, Attack, Recover, Stagger, PhaseShift, Dead, Victory, HitReact }

    // the boss currently fighting (for the HUD)
    public static RLLordCommanderBoss Active { get; private set; }

    [Header("Identity")]
    public string displayName = "The Lord Commander";

    [Header("Health")]
    public int maxHealth = 900;
    [Range(0f, 1f)] public float phase2At = 0.65f;
    [Range(0f, 1f)] public float phase3At = 0.30f;

    [Header("Hits & stagger")]
    [Tooltip("Hits in a row (each within 'chainWindow' s of the last) that stagger him, per phase. Heavy attacks and kicks count double.")]
    public int[] hitsToStagger = { 4, 5, 6 };
    public float chainWindow = 1.4f;
    [Tooltip("After a stagger he can't be staggered again for this long.")]
    public float staggerCooldown = 7f;
    public float staggerTime = 2.3f;
    public float staggerDamageMultiplier = 1.5f;
    [Tooltip("Full-body hit reaction when hit while not attacking (seconds he is interrupted).")]
    public float hitReactTime = 0.55f;
    public float hitReactCooldown = 1.1f;

    [Header("Movement")]
    public float walkSpeed = 1.6f;
    public float runSpeed = 5.2f;
    public float strafeSpeed = 2.2f;
    public float turnSpeed = 200f;
    public float attackTurnSpeed = 420f;

    [Header("Per phase (1, 2, 3)")]
    public float[] animSpeed = { 1f, 1.12f, 1.25f };
    public float[] recoverTime = { 1.1f, 0.7f, 0.35f };
    public float[] strafeChance = { 0.45f, 0.3f, 0.12f };
    public float chainChancePhase3 = 0.45f;

    [Header("Player hits")]
    public float heavyKnockback = 3.2f;
    public float heavyGuardStaminaCost = 45f;
    public float bladeRadius = 0.32f;

    [Header("Weapon")]
    public Transform sword;
    public Vector3 bladeHilt;   // local to sword
    public Vector3 bladeTip;    // local to sword

    [Header("Attacks")]
    public List<BossAttack> attacks = new List<BossAttack>();

    [Header("Lines")]
    public string deathLine = "You are already too late...";

    [Header("AI brain (RL)")]
    [Tooltip("ON while the RL brain (LordCommanderAgent) decides what he does. Set by the agent - OFF = the scripted brain.")]
    public bool externalControl;
    [Tooltip("Training arena: no story lines, no chapter progress when he dies.")]
    public bool trainingMode;

    // events for the RL brain / training arena
    public event Action<int> DamageTaken;       // health he lost
    public event Action<int> StyleStarted;      // attack style 1-6 he started
    public event Action<int, bool> TargetHit;   // damage he dealt, was it a heavy hit

    // events (BossArena / HUD)
    public event Action OnDefeated;
    public event Action<int> OnPhaseChanged;

    // ---------------------------------------------------------------
    // state
    // ---------------------------------------------------------------

    public State CurrentState { get { return state; } }
    public int Phase { get { return phase; } }
    public int Health { get { return health; } }
    public int MaxHealth { get { return maxHealth; } }
    public float Health01 { get { return maxHealth > 0 ? (float)health / maxHealth : 0f; } }
    public bool IsDead { get { return isDead; } }
    public bool Engaged { get { return state != State.Dormant; } }

    private bool isDead;            // read by EnemyLoot / QuestEventOnDeath
    private int health;
    private int hitChain;
    private float staggerReadyAt;
    private float hitReactReadyAt;
    private float flinchWeight;
    private int phase = 1;
    private int pendingPhase;
    private State state = State.Dormant;
    private float stateTime;
    private bool invulnerable;

    private Animator animator;
    private NavMeshAgent agent;
    private Collider bodyCollider;
    private LockOnTarget lockOn;

    private Transform player;
    private PlayerHealth playerHealth;
    private PlayerController playerController;
    private PlayerStamina playerStamina;

    private BossAttack current;
    private float clock;
    private int hitIndex;
    private float nextHitAllowed;
    private bool slamDone;
    private float lungeDone;
    private float lastHitTaken = -99f;
    private float thinkAt;
    private float strafeUntil;
    private float strafeDir = 1f;
    private float backstepReadyAt;
    private bool phaseFxDone;
    private int moveIntent;               // RL brain: 0 hold, 1 advance, 2 retreat, 3 strafe left, 4 strafe right
    private int currentStyle;
    private IDamageable targetDamageable;  // the fighter he hits when it is not the real player (training bot)

    private Vector3 homePos;
    private Quaternion homeRot;
    private Vector3 lastPos;
    private Vector2 moveParam;

    private TrailRenderer trail;
    private ParticleSystem bladeFire;
    private ParticleSystem aura;
    private Light swordLight;

    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");

    // ===============================================================
    // SETUP
    // ===============================================================

    private void Awake()
    {
        animator = GetComponent<Animator>();
        agent = GetComponent<NavMeshAgent>();
        bodyCollider = GetComponent<Collider>();
        lockOn = GetComponent<LockOnTarget>();

        homePos = transform.position;
        homeRot = transform.rotation;

        if (attacks == null || attacks.Count == 0) attacks = DefaultAttacks();

        agent.updateRotation = false;
        agent.stoppingDistance = 2.2f;
        agent.acceleration = 30f;
        agent.angularSpeed = 0f;

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.isKinematic = true; rb.useGravity = false; }

        if (animator != null) animator.applyRootMotion = true;

        BuildWeaponFx();
        ResetBoss();
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
    }

    /// Back to the start: full health, phase 1, waiting at his place.
    public void ResetBoss()
    {
        StopAllCoroutines();
        isDead = false;
        invulnerable = false;
        health = maxHealth;
        hitChain = 0;
        pushVelocity = Vector3.zero;
        staggerReadyAt = 0f;
        hitReactReadyAt = 0f;
        flinchWeight = 0f;
        phase = 1;
        pendingPhase = 0;
        current = null;
        phaseFxDone = false;

        if (agent != null)
        {
            agent.enabled = true;
            agent.Warp(homePos);
            if (agent.isOnNavMesh) agent.ResetPath();
        }
        transform.SetPositionAndRotation(homePos, homeRot);
        lastPos = homePos;
        if (bodyCollider != null) bodyCollider.enabled = true;
        gameObject.tag = "Enemy";
        if (lockOn != null) lockOn.Revive();
        foreach (BossAttack a in attacks) a.readyAt = 0f;

        SetTrail(false);
        SetPhaseFx(1);

        if (animator != null)
        {
            animator.speed = 1f;
            animator.Rebind();
            animator.Update(0f);
            animator.Play("Throne Idle", 0, 0f);
        }

        if (Active == this) Active = null;
        Enter(State.Dormant);
    }

    /// The fight begins (BossArena calls this when you enter).
    public void Wake()
    {
        if (isDead || state != State.Dormant) return;
        FindPlayer();
        Active = this;
        Enter(State.Intro);
        Trigger("Roar");
        invulnerable = true;
    }

    private void FindPlayer()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null) return;
        SetTarget(p.transform);
    }

    // ===============================================================
    // UPDATE
    // ===============================================================

    private void Update()
    {
        float dt = Time.deltaTime;
        stateTime += dt;

        if (state == State.Dormant || state == State.Dead)
        {
            UpdateMoveParams(dt, true);
            return;
        }

        if (player == null) FindPlayer();

        // a hit chain ends if you stop hitting him
        if (Time.time - lastHitTaken > chainWindow) hitChain = 0;

        // upper-body flinch layer fades out
        flinchWeight = Mathf.MoveTowards(flinchWeight, 0f, dt * 1.8f);
        if (animator != null && animator.layerCount > 1) animator.SetLayerWeight(1, flinchWeight);

        // the player died: he gloats and waits for the reset
        if (playerHealth != null && playerHealth.IsDead() && state != State.Victory)
        {
            EndAttack();
            Enter(State.Victory);
            Trigger("Taunt");
            StopMoving();
        }

        switch (state)
        {
            case State.Intro: UpdateIntro(); break;
            case State.Combat: UpdateCombat(dt); break;
            case State.Attack: UpdateAttack(dt); break;
            case State.Recover: UpdateRecover(dt); break;
            case State.Stagger: UpdateStagger(); break;
            case State.PhaseShift: UpdatePhaseShift(); break;
            case State.HitReact:
                if (stateTime >= hitReactTime) { Enter(State.Combat); thinkAt = 0f; }
                break;
        }

        UpdateMoveParams(dt, state != State.Combat);
        // knockback slide (decays fast)
        if (pushVelocity.sqrMagnitude > 0.0004f && agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.Move(pushVelocity * dt);
            pushVelocity = Vector3.Lerp(pushVelocity, Vector3.zero, 1f - Mathf.Exp(-8f * dt));
        }
        else pushVelocity = Vector3.zero;

        if (swordLight != null && swordLight.enabled)
            swordLight.intensity = (phase == 3 ? 2.2f : 1.6f) * (0.8f + 0.25f * Mathf.PerlinNoise(Time.time * 7f, 0.3f));
    }

    private void Enter(State s)
    {
        state = s;
        stateTime = 0f;
        if (s != State.Attack && animator != null) animator.speed = PhaseSpeed;
    }

    private float PhaseSpeed { get { return animSpeed[Mathf.Clamp(phase - 1, 0, animSpeed.Length - 1)]; } }

    // ---------------------------------------------------------------
    // INTRO: battle cry, then fight
    // ---------------------------------------------------------------

    private void UpdateIntro()
    {
        FacePlayer(turnSpeed * 0.5f);
        if (stateTime > 0.9f && stateTime - Time.deltaTime <= 0.9f)
        {
            BossVFX.Shockwave(transform.position, 6f, new Color(1f, 0.75f, 0.45f));
            Shake(0.9f, 0.4f);
        }
        if (stateTime > 2.6f)
        {
            invulnerable = false;
            Enter(State.Combat);
            thinkAt = Time.time + 0.3f;
        }
    }

    // ---------------------------------------------------------------
    // COMBAT: move, watch, choose attacks
    // ---------------------------------------------------------------

    private void UpdateCombat(float dt)
    {
        if (player == null) return;

        if (pendingPhase > phase) { BeginPhaseShift(); return; }

        // the RL brain moves him and picks the attacks
        if (externalControl) { UpdateExternal(dt); return; }

        float dist = FlatDistance();

        // strafing (watching you, circling)
        if (Time.time < strafeUntil)
        {
            StopPath();
            Vector3 toPlayer = Flat(player.position - transform.position).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, toPlayer) * strafeDir;
            // keep ~5 m away while circling
            float keep = Mathf.Clamp((dist - 5f) * 0.6f, -1f, 1f);
            Vector3 v = side * strafeSpeed + toPlayer * keep * walkSpeed;
            agent.Move(v * dt);
            FacePlayer(turnSpeed);
            if (dist < 2.6f) strafeUntil = 0f; // too close: act
            else return;
        }

        FacePlayer(turnSpeed);

        if (Time.time < thinkAt) { Approach(dist); return; }
        thinkAt = Time.time + 0.12f;

        // attack?
        BossAttack pick = PickAttack(dist);
        if (pick != null && stateTime > MinIdle())
        {
            StartAttack(pick);
            return;
        }

        // too close and nothing to do: step back
        if (dist < 1.6f && Time.time > backstepReadyAt)
        {
            backstepReadyAt = Time.time + 6f;
            StartAttack(BackstepAttack());
            return;
        }

        // circle the player sometimes
        if (dist > 3.2f && dist < 8f && UnityEngine.Random.value < strafeChance[phase - 1] * 0.25f)
        {
            strafeDir = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            strafeUntil = Time.time + UnityEngine.Random.Range(1.0f, 2.4f);
            return;
        }

        Approach(dist);
    }

    private float MinIdle()
    {
        return phase == 1 ? 0.35f : phase == 2 ? 0.2f : 0.05f;
    }

    private void Approach(float dist)
    {
        if (dist <= 2.2f) { StopPath(); return; }
        agent.isStopped = false;
        agent.speed = dist > 8f || phase == 3 ? runSpeed : walkSpeed * (phase == 2 ? 1.3f : 1f);
        agent.SetDestination(player.position);
    }

    private BossAttack PickAttack(float dist)
    {
        float total = 0f;
        List<BossAttack> ok = new List<BossAttack>();
        foreach (BossAttack a in attacks)
        {
            if (a.state == "Backstep") continue;
            if (phase < a.minPhase || Time.time < a.readyAt) continue;
            if (dist < a.minRange || dist > a.maxRange) continue;
            ok.Add(a);
            total += a.weight;
        }
        if (ok.Count == 0) return null;

        float r = UnityEngine.Random.value * total;
        foreach (BossAttack a in ok)
        {
            r -= a.weight;
            if (r <= 0f) return a;
        }
        return ok[ok.Count - 1];
    }

    // ---------------------------------------------------------------
    // ATTACKS
    // ---------------------------------------------------------------

    private void StartAttack(BossAttack a)
    {
        GameAudio.PlayWithAnimation("boss_whoosh", transform.position + Vector3.up * 1.6f, animator);
        current = a;
        clock = 0f;
        hitIndex = 0;
        slamDone = false;
        lungeDone = 0f;
        nextHitAllowed = 0f;
        a.readyAt = Time.time + a.cooldown;
        StopMoving();
        strafeUntil = 0f;
        Enter(State.Attack);
        DoAction(a.state);
    }

    private void UpdateAttack(float dt)
    {
        BossAttack a = current;
        if (a == null) { Enter(State.Combat); return; }

        // speed: phase speed, with the phase 3 delayed swing
        float spd = PhaseSpeed * a.speed;
        bool delayed = phase >= 3 && a.delay.y > a.delay.x && clock >= a.delay.x && clock < a.delay.y;
        if (delayed) spd *= 0.4f;
        animator.speed = spd;
        clock += dt * spd;

        // tracking: follow the player during the wind-up (and between combo hits)
        bool active = InHitWindow(a, clock);
        if (clock < a.trackUntil || (a.trackBetweenHits && !active && clock < LastHitEnd(a)))
            FacePlayer(attackTurnSpeed * (phase == 3 ? 1.3f : 1f));

        // lunge toward the player
        // negative = step backwards (backstep)
        if (a.lungeDistance < 0f && clock >= a.lunge.x && clock < a.lunge.y)
        {
            float back = -a.lungeDistance / Mathf.Max(0.05f, a.lunge.y - a.lunge.x) * dt * spd;
            agent.Move(-transform.forward * back);
        }

        if (a.lungeDistance > 0f && clock >= a.lunge.x && clock < a.lunge.y && player != null)
        {
            float dist = FlatDistance();
            float wanted = Mathf.Max(0f, dist - 1.8f);
            float step = a.lungeDistance / Mathf.Max(0.05f, a.lunge.y - a.lunge.x) * dt * spd;
            step = Mathf.Min(step, wanted, a.lungeDistance - lungeDone);
            if (step > 0f)
            {
                agent.Move(transform.forward * step);
                lungeDone += step;
            }
        }

        // blade
        SetTrail(active);
        if (active) TryBladeHit(a);

        // shockwave when the blade hits the ground
        if (!slamDone && a.slamAt >= 0f && clock >= a.slamAt)
        {
            slamDone = true;
            if (phase >= a.slamMinPhase) Slam(a);
            else Shake(0.6f, 0.2f);
        }

        // done
        if (clock >= a.length - 0.12f)
        {
            EndAttack();

            if (pendingPhase > phase) { BeginPhaseShift(); return; }

            // RL brain: in phase 3 attacks flow straight into its next decision (no rest)
            if (externalControl)
            {
                Enter(phase >= 3 && a.chainable ? State.Combat : State.Recover);
                return;
            }

            // phase 3: chain straight into another attack
            if (phase >= 3 && a.chainable && UnityEngine.Random.value < chainChancePhase3)
            {
                BossAttack next = PickAttack(FlatDistance());
                if (next != null && next != a) { StartAttack(next); return; }
            }

            Enter(State.Recover);
        }
    }

    private void EndAttack()
    {
        SetTrail(false);
        current = null;
        if (animator != null) animator.speed = PhaseSpeed;
    }

    private static bool InHitWindow(BossAttack a, float t)
    {
        if (a.hits == null) return false;
        foreach (Vector2 h in a.hits) if (t >= h.x && t <= h.y) return true;
        return false;
    }

    private static float LastHitEnd(BossAttack a)
    {
        float end = 0f;
        if (a.hits != null) foreach (Vector2 h in a.hits) end = Mathf.Max(end, h.y);
        return end;
    }

    private void TryBladeHit(BossAttack a)
    {
        if (sword == null || Time.time < nextHitAllowed || !HasTarget) return;

        Vector3 p0 = sword.TransformPoint(bladeHilt);
        Vector3 p1 = sword.TransformPoint(bladeTip);
        Collider[] cols = Physics.OverlapCapsule(p0, p1, bladeRadius, ~0, QueryTriggerInteraction.Ignore);
        foreach (Collider c in cols)
        {
            if (!IsTargetCollider(c)) continue;
            HitPlayer(a.damage, a.heavy, transform.position);
            nextHitAllowed = Time.time + 0.5f; // a combo's next swing can hit again
            return;
        }

        // TRAINING: the arenas run many times faster than real time, so a frame can jump
        // over the short moment the blade passes through the target. In the hit window,
        // a target in reach and in front of him counts as hit (like the training bot's own sword).
        if (trainingMode && player != null)
        {
            Vector3 to = Flat(player.position - transform.position);
            float reach = Mathf.Min(a.maxRange, 3.4f) + 0.4f;
            if (to.magnitude <= reach && Vector3.Angle(transform.forward, to) < 75f)
            {
                HitPlayer(a.damage, a.heavy, transform.position);
                nextHitAllowed = Time.time + 0.5f;
            }
        }
    }

    private void Slam(BossAttack a)
    {
        GameAudio.Play("boss_slam", transform.position);
        Vector3 at = sword != null ? sword.TransformPoint(bladeTip) : transform.position + transform.forward * 2f;
        RaycastHit ground;
        if (Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out ground, 6f, ~0, QueryTriggerInteraction.Ignore)) at = ground.point;
        else at.y = transform.position.y;

        float radius = a.slamRadius * (phase == 3 ? 1.35f : 1f);
        Color c = phase == 3 ? new Color(1f, 0.18f, 0.12f) : new Color(1f, 0.55f, 0.18f);
        BossVFX.Shockwave(at, radius, c);
        Shake(1.2f, 0.35f);

        if (player != null && HasTarget)
        {
            Vector3 d = player.position - at;
            if (Flat(d).magnitude <= radius && Mathf.Abs(d.y) < 1.6f)
                HitPlayer(a.slamDamage, true, at);
        }

        // phase 3: a second, wider wave a moment later
        if (phase >= 3) StartCoroutine(SecondWave(at, radius * 1.6f, a.slamDamage, c));
    }

    private System.Collections.IEnumerator SecondWave(Vector3 at, float radius, int damage, Color c)
    {
        yield return new WaitForSeconds(0.45f);
        if (isDead) yield break;
        BossVFX.Shockwave(at, radius, c);
        Shake(0.8f, 0.3f);
        if (player != null && HasTarget)
        {
            Vector3 d = player.position - at;
            float r = Flat(d).magnitude;
            // a ring: standing very close is safe, it travels outward
            if (r <= radius && r >= radius * 0.35f && Mathf.Abs(d.y) < 1.6f)
                HitPlayer(Mathf.RoundToInt(damage * 0.7f), false, at);
        }
    }

    /// Damage the player. Heavy hits drain the guard and knock back.
    private void HitPlayer(int damage, bool heavy, Vector3 from)
    {
        if (playerHealth == null)
        {
            // any other fighter (the training bot)
            if (targetDamageable != null)
            {
                targetDamageable.TakeDamage(damage);
                if (TargetHit != null) TargetHit(damage, heavy);
            }
            return;
        }
        if (playerHealth.IsDead()) return;

        bool blocking = playerController != null && playerController.isBlocking && ShieldBlock.IsBlocking;
        if (heavy && blocking && playerStamina != null)
            playerStamina.Spend(heavyGuardStaminaCost); // can break the guard

        int before = playerHealth.CurrentHealth;
        playerHealth.TakeDamage(damage);
        bool landed = playerHealth.CurrentHealth < before;
        if (landed && TargetHit != null) TargetHit(before - playerHealth.CurrentHealth, heavy);

        if (heavy && (landed || blocking) && !playerHealth.IsDead())
        {
            Vector3 dir = Flat(player.position - from);
            if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
            playerHealth.Knockback(dir.normalized, landed ? heavyKnockback : heavyKnockback * 0.4f, 0.3f);
        }
    }

    private BossAttack BackstepAttack()
    {
        foreach (BossAttack a in attacks) if (a.state == "Backstep") return a;
        return attacks[0];
    }

    // ---------------------------------------------------------------
    // RECOVER: the punish window after an attack
    // ---------------------------------------------------------------

    private void UpdateRecover(float dt)
    {
        StopPath();
        FacePlayer(turnSpeed * 0.5f);
        if (stateTime >= recoverTime[phase - 1])
        {
            Enter(State.Combat);
            thinkAt = 0f;
        }
    }

    // ---------------------------------------------------------------
    // STAGGER (too many hits in a row)
    // ---------------------------------------------------------------

    private void BeginStagger()
    {
        EndAttack();
        StopMoving();
        Enter(State.Stagger);
        animator.speed = 1f;
        Trigger("Stagger");
        BossVFX.Sparks(transform.position + Vector3.up * 1.4f, new Color(1f, 0.85f, 0.5f), 45, 6f);
        BossVFX.Flash(transform.position + Vector3.up * 1.4f, new Color(1f, 0.8f, 0.5f), 4f, 6f, 0.25f);
        Shake(0.7f, 0.25f);
    }

    private void UpdateStagger()
    {
        if (stateTime >= staggerTime)
        {
            hitChain = 0;
            Enter(pendingPhase > phase ? State.Combat : State.Recover);
        }
    }

    // ---------------------------------------------------------------
    // PHASE SHIFT: roar, shockwave, new powers
    // ---------------------------------------------------------------

    private void BeginPhaseShift()
    {
        GameAudio.Play("boss_phase", transform.position + Vector3.up * 1.6f);
        EndAttack();
        StopMoving();
        phase = pendingPhase;
        pendingPhase = 0;
        invulnerable = true;
        phaseFxDone = false;
        hitChain = 0;
        Enter(State.PhaseShift);
        animator.speed = 1f;
        Trigger("Roar");
        if (OnPhaseChanged != null) OnPhaseChanged(phase);
    }

    private void UpdatePhaseShift()
    {
        FacePlayer(turnSpeed * 0.4f);

        if (!phaseFxDone && stateTime >= 0.9f)
        {
            phaseFxDone = true;
            Color c = phase == 3 ? new Color(1f, 0.15f, 0.1f) : new Color(1f, 0.55f, 0.15f);
            BossVFX.Shockwave(transform.position, 9f, c);
            BossVFX.Embers(transform.position + Vector3.up * 1.2f, c, 80, 1.2f, 2.2f);
            BossVFX.Flash(transform.position + Vector3.up * 1.5f, c, 8f, 16f, 0.6f);
            Shake(1.6f, 0.6f);
            SetPhaseFx(phase);

            // the roar throws you back (no damage)
            if (player != null && playerHealth != null && FlatDistance() < 7f && !playerHealth.IsDead())
            {
                Vector3 dir = Flat(player.position - transform.position).normalized;
                playerHealth.Knockback(dir, 3.5f, 0.35f);
            }
        }

        if (stateTime >= 2.7f)
        {
            invulnerable = false;
            Enter(State.Combat);
            thinkAt = 0f;
        }
    }

    // ===============================================================
    // TAKING DAMAGE
    // ===============================================================

    public void TakeDamage(int damage)
    {
        if (isDead || damage <= 0) return;
        // every landed hit hurts (also during his roars)
        if (state == State.Dormant) Wake();

        bool heavy = playerController != null && playerController.IsHeavyAttacking;
        bool kick = playerController != null && playerController.isKicking;

        float mult = state == State.Stagger ? staggerDamageMultiplier : 1f;
        int hpBefore = health;
        health = Mathf.Max(0, health - Mathf.RoundToInt(damage * mult));
        if (DamageTaken != null && hpBefore > health) DamageTaken(hpBefore - health);
        lastHitTaken = Time.time;

        if (health <= 0) { Die(); return; }

        // phases
        float h = Health01;
        if (phase < 3 && h <= phase3At) pendingPhase = 3;
        else if (phase < 2 && h <= phase2At) pendingPhase = Mathf.Max(pendingPhase, 2);

        if (state == State.Stagger || state == State.PhaseShift || state == State.Intro)
        {
            // can't be interrupted now, but the hit still shows on his body
            Flinch(heavy);
            return;
        }

        // back-to-back hits: enough in a row and he staggers
        hitChain += heavy || kick ? 2 : 1;
        if (hitChain >= hitsToStagger[Mathf.Clamp(phase - 1, 0, hitsToStagger.Length - 1)] && Time.time >= staggerReadyAt)
        {
            hitChain = 0;
            staggerReadyAt = Time.time + staggerCooldown;
            BeginStagger();
            return;
        }

        // hit reaction: full body when he isn't swinging, a torso flinch when he is (he keeps attacking)
        if ((state == State.Combat || state == State.Recover) && Time.time >= hitReactReadyAt)
        {
            hitReactReadyAt = Time.time + hitReactCooldown;
            StopMoving();
            Enter(State.HitReact);
            Trigger("Hit");
        }
        else Flinch(heavy);
    }

    // torso flinch (layer 2): his sword arm keeps going
    private void Flinch(bool heavy)
    {
        if (heavy || UnityEngine.Random.value < 0.5f) GameAudio.Voice("enemy_hurt", this, 1.2f);
        flinchWeight = heavy ? 0.95f : 0.75f;
        if (animator != null) { animator.ResetTrigger("Flinch"); animator.SetTrigger("Flinch"); }
    }

    private Vector3 pushVelocity;

    /// A landed hit shoves him back a little (less while he swings or is staggered on the spot).
    public void Push(Vector3 dir, float distance)
    {
        if (isDead) return;
        float k = state == State.Attack ? 0.35f : state == State.PhaseShift || state == State.Intro ? 0.2f : 1f;
        dir.y = 0f;
        pushVelocity += dir.normalized * distance * k * 8f;
    }

    private void Die()
    {
        GameAudio.Voice("enemy_death", this, 1.3f);
        GameAudio.PlayDelayed("body_fall", transform, 1.4f, 1.3f);
        if (isDead) return;
        isDead = true;
        EndAttack();
        StopMoving();
        Enter(State.Dead);
        animator.speed = 1f;
        animator.SetLayerWeight(1, 0f);
        animator.SetBool("Dead", true);

        if (bodyCollider != null) bodyCollider.enabled = false;
        if (agent != null) agent.enabled = false;
        gameObject.tag = "Untagged";
        if (lockOn != null) lockOn.OnTargetDied();

        SetPhaseFx(0);
        BossVFX.Embers(transform.position + Vector3.up * 1f, new Color(1f, 0.6f, 0.3f), 120, 1.1f, 3f);
        BossVFX.Flash(transform.position + Vector3.up * 1.5f, new Color(1f, 0.7f, 0.4f), 6f, 14f, 1.2f);
        Shake(1f, 0.5f);

        if (!trainingMode)
        {
            if (!string.IsNullOrEmpty(deathLine)) AncientVoice.Say(deathLine, 4.5f);
            Chapters.Notify("kill_commander");
        }

        if (OnDefeated != null) OnDefeated();
    }

    // ===============================================================
    // MOVEMENT HELPERS
    // ===============================================================

    // attacks / stagger move him with the animation (lunges, steps)
    private void OnAnimatorMove()
    {
        if (animator == null) return;

        // dying: let the fall bring the body down to the floor
        if (state == State.Dead)
        {
            transform.position += animator.deltaPosition;
            return;
        }

        if (agent == null || !agent.enabled) return;
        if (state != State.Attack && state != State.Stagger) return;
        Vector3 d = animator.deltaPosition;
        d.y = 0f;
        if (d.sqrMagnitude > 0.0000001f) agent.Move(d);
    }

    private void FacePlayer(float speed)
    {
        if (player == null) return;
        Vector3 to = Flat(player.position - transform.position);
        if (to.sqrMagnitude < 0.01f) return;
        Quaternion want = Quaternion.LookRotation(to);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, want, speed * Time.deltaTime);
    }

    private void StopPath()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh && agent.hasPath) agent.ResetPath();
    }

    private void StopMoving()
    {
        StopPath();
        strafeUntil = 0f;
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.velocity = Vector3.zero;
    }

    private float FlatDistance()
    {
        return player != null ? Flat(player.position - transform.position).magnitude : 999f;
    }

    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // locomotion blend tree: MoveX = sideways, MoveY = forward (1 = walk, 2 = run, -1 = back)
    private void UpdateMoveParams(float dt, bool still)
    {
        Vector3 vel = dt > 0f ? (transform.position - lastPos) / dt : Vector3.zero;
        lastPos = transform.position;
        Vector2 want = Vector2.zero;

        if (!still)
        {
            Vector3 local = transform.InverseTransformDirection(Flat(vel));
            float y = local.z >= 0f
                ? (local.z <= walkSpeed ? local.z / walkSpeed : 1f + (local.z - walkSpeed) / Mathf.Max(0.1f, runSpeed - walkSpeed))
                : local.z / 1.4f;
            want = new Vector2(Mathf.Clamp(local.x / 2.6f, -1f, 1f), Mathf.Clamp(y, -1f, 2f));
        }

        moveParam = Vector2.Lerp(moveParam, want, 1f - Mathf.Exp(-10f * dt));
        if (animator != null)
        {
            animator.SetFloat(MoveXHash, moveParam.x);
            animator.SetFloat(MoveYHash, moveParam.y);
        }
    }

    private void Trigger(string name)
    {
        if (animator == null) return;
        foreach (string t in new[] { "Roar", "Taunt", "Stagger", "Hit", "DoAction" })
            if (t != name) animator.ResetTrigger(t);
        animator.SetTrigger(name);
    }

    // attacks: Action = id, then DoAction fires the Any State transition
    private void DoAction(string stateName)
    {
        if (animator == null) return;
        animator.SetInteger("Action", ActionId(stateName));
        Trigger("DoAction");
    }

    public static int ActionId(string stateName)
    {
        switch (stateName)
        {
            case "Slash": return 1;
            case "ComboA": return 2;
            case "ComboB": return 3;
            case "Overhead": return 4;
            case "LeapSlam": return 5;
            case "Spin": return 6;
            case "Sweep": return 7;
            case "ComboC": return 8;
            case "Backstep": return 9;
        }
        return 1;
    }

    private static void Shake(float power, float time)
    {
        if (CameraShake.Instance != null) CameraShake.Instance.Shake(power, time);
    }

    // ===============================================================
    // WEAPON FX (trail, fire, aura)
    // ===============================================================

    private void BuildWeaponFx()
    {
        if (sword == null) return;

        // trail at the tip
        GameObject t = new GameObject("Blade Trail");
        t.transform.SetParent(sword, false);
        t.transform.localPosition = bladeTip;
        trail = t.AddComponent<TrailRenderer>();
        trail.time = 0.2f;
        trail.minVertexDistance = 0.05f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 0f));
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        if (BossVFX.Assets != null) trail.sharedMaterial = BossVFX.Assets.glow;
        trail.emitting = false;

        bladeFire = BossVFX.BladeFire(sword, bladeHilt, bladeTip);
        aura = BossVFX.Aura(transform, new Vector3(0f, 1.1f, 0f), 0.7f);

        GameObject lg = new GameObject("Blade Light");
        lg.transform.SetParent(sword, false);
        lg.transform.localPosition = Vector3.Lerp(bladeHilt, bladeTip, 0.6f);
        swordLight = lg.AddComponent<Light>();
        swordLight.type = LightType.Point;
        swordLight.range = 4f;
        swordLight.shadows = LightShadows.None;
        swordLight.enabled = false;
    }

    private void SetTrail(bool on)
    {
        if (trail == null) return;
        if (on && !trail.emitting) trail.Clear();
        trail.emitting = on;
    }

    // 0 = off (dead), 1 = plain steel, 2 = fire, 3 = crimson fire + aura
    private void SetPhaseFx(int p)
    {
        Color trailColor = p >= 3 ? new Color(1f, 0.2f, 0.12f) : p == 2 ? new Color(1f, 0.6f, 0.2f) : new Color(0.85f, 0.85f, 0.9f);
        if (trail != null)
        {
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(trailColor, 0f), new GradientColorKey(trailColor, 1f) },
                new[] { new GradientAlphaKey(p >= 2 ? 0.9f : 0.45f, 0f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = g;
        }

        if (bladeFire != null)
        {
            if (p >= 2)
            {
                BossVFX.SetColor(bladeFire, p >= 3 ? new Color(1f, 0.22f, 0.12f, 0.9f) : new Color(1f, 0.55f, 0.15f, 0.9f));
                if (!bladeFire.isPlaying) bladeFire.Play();
            }
            else bladeFire.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        if (aura != null)
        {
            if (p >= 3)
            {
                BossVFX.SetColor(aura, new Color(0.32f, 0.03f, 0.03f, 0.5f));
                if (!aura.isPlaying) aura.Play();
            }
            else aura.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        if (swordLight != null)
        {
            swordLight.enabled = p >= 2;
            swordLight.color = p >= 3 ? new Color(1f, 0.25f, 0.15f) : new Color(1f, 0.6f, 0.25f);
        }
    }

    // ===============================================================
    // animation events on the clips (timing is done in code instead)
    // ===============================================================

    public void EnableWeapon() { }
    public void DisableWeapon() { }
    public void AttackFinished() { }
    public void HitFinished() { }

    // ===============================================================
    // RL BRAIN API  (LordCommanderAgent drives him through these)
    //
    // His 8 attacks are grouped into 6 ATTACK STYLES. Styles unlock with
    // the phases, exactly like the scripted fight:
    //   1 Great Slash      (phase 1+)  quick single cut, good punish
    //   2 Combo            (phase 1+)  Three-Hit Combo / Twin Cut, pressure
    //   3 Overhead Smash   (phase 1+)  heavy, breaks guards, shockwave from phase 2
    //   4 Leaping Slam     (phase 1+)  5-15 m gap closer, attacks from range
    //   5 Wide Cleave      (phase 2+)  Spinning Cleave / Low Sweep
    //   6 Executioner      (phase 3)   delayed two-hit combo
    // plus Backstep (evade) and moving: hold, advance, retreat, strafe.
    // ===============================================================

    public const int StyleCount = 6;
    public static readonly string[] StyleNames = { "Great Slash", "Combo", "Overhead Smash", "Leaping Slam", "Wide Cleave", "Executioner" };
    private static readonly string[][] StyleStates =
    {
        new[] { "Slash" }, new[] { "ComboA", "ComboB" }, new[] { "Overhead" },
        new[] { "LeapSlam" }, new[] { "Spin", "Sweep" }, new[] { "ComboC" }
    };

    public Transform Target { get { return player; } }
    public float MeleeRange { get { return 3.2f; } }
    public float DistanceToTarget { get { return FlatDistance(); } }
    public bool IsAttacking { get { return state == State.Attack; } }
    public bool IsBackstepping { get { return state == State.Attack && current != null && current.state == "Backstep"; } }
    /// attack style 1-6 he is doing now (0 = none)
    public int CurrentStyle { get { return state == State.Attack && !IsBackstepping ? currentStyle : 0; } }
    public bool InFight { get { return state != State.Dormant && state != State.Dead && state != State.Victory; } }
    /// free to start something (not swinging, recovering, staggered, roaring...)
    public bool CanAct { get { return !isDead && state == State.Combat && pendingPhase <= phase && player != null && stateTime >= MinIdle() * 0.5f; } }
    public float BackstepReadyIn { get { return Mathf.Max(0f, backstepReadyAt - Time.time); } }

    private bool HasTarget { get { return playerHealth != null || targetDamageable != null; } }

    private bool IsTargetCollider(Collider c)
    {
        if (playerHealth != null) return c.GetComponentInParent<PlayerHealth>() == playerHealth;
        IDamageable d = c.GetComponentInParent<IDamageable>();
        return d != null && d == targetDamageable;
    }

    /// Who he fights: the real player, or the training bot.
    public void SetTarget(Transform t)
    {
        player = t;
        playerHealth = t != null ? t.GetComponent<PlayerHealth>() : null;
        playerController = t != null ? t.GetComponent<PlayerController>() : null;
        playerStamina = t != null ? t.GetComponent<PlayerStamina>() : null;
        targetDamageable = t != null && playerHealth == null ? t.GetComponentInParent<IDamageable>() : null;
    }

    public void RL_Move(int move) { moveIntent = Mathf.Clamp(move, 0, 4); }

    /// this style has an attack in the current phase (ignores distance and cooldowns)
    public bool StyleUnlocked(int style)
    {
        if (style < 1 || style > StyleCount) return false;
        foreach (BossAttack a in attacks)
            if (Array.IndexOf(StyleStates[style - 1], a.state) >= 0 && phase >= a.minPhase) return true;
        return false;
    }

    /// this style can be started right now from this distance
    public bool StyleReady(int style, float dist) { return PickStyleAttack(style, dist) != null; }

    private BossAttack PickStyleAttack(int style, float dist)
    {
        if (style < 1 || style > StyleCount) return null;
        float total = 0f;
        List<BossAttack> ok = new List<BossAttack>();
        foreach (BossAttack a in attacks)
        {
            if (Array.IndexOf(StyleStates[style - 1], a.state) < 0) continue;
            if (phase < a.minPhase || Time.time < a.readyAt) continue;
            if (dist < a.minRange || dist > a.maxRange) continue;
            ok.Add(a);
            total += Mathf.Max(0.1f, a.weight);
        }
        if (ok.Count == 0) return null;
        float r = UnityEngine.Random.value * total;
        foreach (BossAttack a in ok)
        {
            r -= Mathf.Max(0.1f, a.weight);
            if (r <= 0f) return a;
        }
        return ok[ok.Count - 1];
    }

    public bool RL_TryStyle(int style)
    {
        if (!CanAct) return false;
        BossAttack a = PickStyleAttack(style, FlatDistance());
        if (a == null) return false;
        currentStyle = style;
        StartAttack(a);
        if (StyleStarted != null) StyleStarted(style);
        return true;
    }

    public bool RL_TryBackstep()
    {
        if (!CanAct || Time.time < backstepReadyAt) return false;
        backstepReadyAt = Time.time + 2.5f;
        currentStyle = 0;
        StartAttack(BackstepAttack());
        return true;
    }

    /// Training: start fighting at once (no throne / intro roar).
    public void RL_StartFight()
    {
        if (isDead) return;
        if (player == null) FindPlayer();
        invulnerable = false;
        moveIntent = 1;
        Enter(State.Combat);
        thinkAt = 0f;
    }

    /// Training: revive at this spot with this much health and fight.
    public void RL_Reset(Vector3 position, Quaternion rotation, int newMaxHealth)
    {
        homePos = position;
        homeRot = rotation;
        if (newMaxHealth > 0) maxHealth = newMaxHealth;
        ResetBoss();
        RL_StartFight();
    }

    private void UpdateExternal(float dt)
    {
        if (player == null) return;
        float dist = FlatDistance();
        FacePlayer(turnSpeed);
        Vector3 toPlayer = Flat(player.position - transform.position).normalized;

        switch (moveIntent)
        {
            case 1:
                Approach(dist);
                break;
            case 2:
                StopPath();
                agent.Move(-toPlayer * walkSpeed * 0.9f * dt);
                break;
            case 3:
            case 4:
                StopPath();
                Vector3 side = Vector3.Cross(Vector3.up, toPlayer) * (moveIntent == 3 ? -1f : 1f);
                agent.Move(side * strafeSpeed * dt);
                break;
            default:
                StopPath();
                break;
        }
    }

    // ===============================================================
    // DEFAULT MOVESET
    // ===============================================================

    public static List<BossAttack> DefaultAttacks()
    {
        var list = new List<BossAttack>();

        list.Add(new BossAttack { name = "Great Slash", state = "Slash", length = 1.27f, maxRange = 3.3f, weight = 3f,
            damage = 24, hits = new[] { new Vector2(0.55f, 0.93f) }, trackUntil = 0.42f, delay = new Vector2(0.2f, 0.5f) });

        list.Add(new BossAttack { name = "Three-Hit Combo", state = "ComboA", length = 4.2f, maxRange = 3.2f, weight = 2f, cooldown = 3f,
            damage = 18, hits = new[] { new Vector2(0.8f, 1.3f), new Vector2(1.55f, 2.0f), new Vector2(2.3f, 2.8f) },
            trackUntil = 0.7f, trackBetweenHits = true, chainable = false });

        list.Add(new BossAttack { name = "Twin Cut", state = "ComboB", length = 2.73f, maxRange = 3.2f, weight = 2f, cooldown = 2f,
            damage = 20, hits = new[] { new Vector2(0.81f, 1.78f) }, trackUntil = 0.7f, trackBetweenHits = true });

        list.Add(new BossAttack { name = "Overhead Smash", state = "Overhead", length = 2.27f, maxRange = 3.5f, weight = 2f, cooldown = 4f,
            damage = 36, heavy = true, hits = new[] { new Vector2(0.63f, 1.1f) }, trackUntil = 0.5f, delay = new Vector2(0.25f, 0.6f),
            slamAt = 0.95f, slamMinPhase = 2, slamRadius = 3.5f, slamDamage = 22 });

        list.Add(new BossAttack { name = "Leaping Slam", state = "LeapSlam", length = 3.67f, minRange = 5f, maxRange = 15f, weight = 4f, cooldown = 9f,
            damage = 40, heavy = true, hits = new[] { new Vector2(1.67f, 2.07f) }, trackUntil = 1.45f,
            lunge = new Vector2(0.6f, 1.75f), lungeDistance = 9f, slamAt = 1.9f, slamMinPhase = 1, slamRadius = 3f, slamDamage = 20, chainable = false });

        list.Add(new BossAttack { name = "Spinning Cleave", state = "Spin", length = 3.17f, minPhase = 2, maxRange = 3.8f, weight = 2f, cooldown = 6f,
            damage = 30, heavy = true, hits = new[] { new Vector2(1.0f, 1.9f) }, trackUntil = 0.8f, lunge = new Vector2(0.9f, 1.5f), lungeDistance = 1.5f });

        list.Add(new BossAttack { name = "Low Sweep", state = "Sweep", length = 2.48f, minPhase = 2, maxRange = 3.6f, weight = 2f, cooldown = 5f,
            damage = 26, hits = new[] { new Vector2(0.75f, 1.45f) }, trackUntil = 0.6f });

        list.Add(new BossAttack { name = "Executioner Combo", state = "ComboC", length = 4.67f, minPhase = 3, maxRange = 3.4f, weight = 3f, cooldown = 7f,
            damage = 22, hits = new[] { new Vector2(1.75f, 2.4f), new Vector2(2.6f, 3.4f) }, trackUntil = 1.5f, trackBetweenHits = true,
            delay = new Vector2(0.9f, 1.5f), chainable = false });

        list.Add(new BossAttack { name = "Backstep", state = "Backstep", length = 0.93f, maxRange = 2f, weight = 0f,
            damage = 0, hits = new Vector2[0], trackUntil = 0.9f, chainable = false, lunge = new Vector2(0.1f, 0.6f), lungeDistance = -2f });

        return list;
    }
}
