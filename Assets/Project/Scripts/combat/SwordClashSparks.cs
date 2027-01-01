using UnityEngine;

/// <summary>
/// Put this on the player's sword hitbox (same object as WeaponDamage).
/// When the player's swinging sword meets an enemy's swinging sword, a spark burst
/// is spawned at the point where the two blades touch - the same effect used for shield blocks.
/// </summary>
[RequireComponent(typeof(Collider))]
public class SwordClashSparks : MonoBehaviour
{
    [Header("Sparks")]
    [Tooltip("Particle system that gets cloned at the clash point. By default this is the same one the shield uses.")]
    [SerializeField] private ParticleSystem sparks;
    [Tooltip("Extra offset applied to the spark position (world space).")]
    [SerializeField] private Vector3 sparkOffset = Vector3.zero;
    [Tooltip("Minimum time between sparks, so one clash only sparks once.")]
    [SerializeField, Min(0f)] private float cooldown = 0.35f;

    [Header("Look of one clash")]
    [Tooltip("Size of the sparks. 1 = the effect's own size, 0.5 = half.")]
    [SerializeField, Min(0.05f)] private float sparkSize = 0.5f;
    [Tooltip("How long the sparks fly (seconds).")]
    [SerializeField, Min(0.05f)] private float sparkDuration = 0.35f;
    [Tooltip("How fast they fly. 1 = the effect's own speed (that also makes the streaks longer).")]
    [SerializeField, Min(0.05f)] private float sparkSpeed = 0.6f;
    [Tooltip("How many sparks. 1 = the effect's own amount.")]
    [SerializeField, Range(0.05f, 1f)] private float sparkAmount = 0.5f;
    [Tooltip("Fallback cleanup time for the spawned sparks.")]
    [SerializeField, Min(0.1f)] private float cleanupDelay = 3f;

    [Header("Targeting")]
    [SerializeField] private string enemyWeaponTag = "EnemyWeapon";

    private Collider hitbox;
    private float lastSparkTime = -10f;

    private void Awake()
    {
        hitbox = GetComponent<Collider>();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (sparks == null) return;
        if (!other.CompareTag(enemyWeaponTag)) return;

        // Several colliders can enter at once; only spark once per clash
        if (Time.unscaledTime - lastSparkTime < cooldown) return;
        lastSparkTime = Time.unscaledTime;

        Vector3 point = GetClashPoint(other) + sparkOffset;

        ParticleSystem fx = Instantiate(sparks, point, Quaternion.identity);
        fx.gameObject.SetActive(true);

        ParticleSystem.MainModule main = fx.main;
        main.stopAction = ParticleSystemStopAction.Destroy;

        fx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ShapeOneClash(fx);
        fx.Play(true);

        Destroy(fx.gameObject, Mathf.Min(cleanupDelay, sparkDuration + 0.5f));
    }

    // The spark effect loops by itself (a new burst every second), is large and lives 1s.
    // Make this copy a single, small, short burst. The effect asset itself is not changed.
    private void ShapeOneClash(ParticleSystem fx)
    {
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule m = ps.main;
            m.loop = false;
            m.duration = sparkDuration;
            m.startLifetime = new ParticleSystem.MinMaxCurve(sparkDuration * 0.5f, sparkDuration);
            m.startSizeMultiplier *= sparkSize;
            m.startSpeedMultiplier *= sparkSpeed;

            ParticleSystem.EmissionModule em = ps.emission;
            em.rateOverTimeMultiplier *= sparkAmount;
            int n = em.burstCount;
            if (n > 0)
            {
                ParticleSystem.Burst[] bursts = new ParticleSystem.Burst[n];
                em.GetBursts(bursts);
                for (int i = 0; i < n; i++)
                {
                    // (constant and constantMax are the same stored value: read both first, then scale once)
                    ParticleSystem.MinMaxCurve count = bursts[i].count;
                    float lo = count.mode == ParticleSystemCurveMode.TwoConstants ? count.constantMin : count.constant;
                    float hi = count.mode == ParticleSystemCurveMode.TwoConstants ? count.constantMax : count.constant;
                    bursts[i].count = count.mode == ParticleSystemCurveMode.TwoConstants
                        ? new ParticleSystem.MinMaxCurve(Mathf.Max(1f, Mathf.Round(lo * sparkAmount)), Mathf.Max(1f, Mathf.Round(hi * sparkAmount)))
                        : new ParticleSystem.MinMaxCurve(Mathf.Max(1f, Mathf.Round(hi * sparkAmount)));
                    bursts[i].cycleCount = 1;   // one burst, not repeated
                    bursts[i].time = 0f;
                }
                em.SetBursts(bursts);
            }
        }
    }

    // Midpoint between the two blades at the spot where they touch
    private Vector3 GetClashPoint(Collider other)
    {
        Vector3 onMine = Closest(hitbox, other.bounds.center);
        Vector3 onTheirs = Closest(other, onMine);
        return (onMine + onTheirs) * 0.5f;
    }

    private static Vector3 Closest(Collider c, Vector3 point)
    {
        // Collider.ClosestPoint is not supported on CharacterController / non-convex meshes
        MeshCollider mesh = c as MeshCollider;
        bool unsupported = c is CharacterController || (mesh != null && !mesh.convex);
        return unsupported ? c.bounds.ClosestPoint(point) : c.ClosestPoint(point);
    }
}
