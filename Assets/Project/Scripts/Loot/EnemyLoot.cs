using UnityEngine;

// =====================================================================
// EnemyLoot  =  what an enemy drops when it dies
//
// Put on any enemy (it's already on the Castle Guard and Knight prefabs).
//   - Chronis: a random amount, thrown out as a few glowing coins
//   - FLAWLESS: if the player took no damage since the fight with this
//     enemy started, the Chronis are multiplied (x2 by default)
//   - Healing vial: a chance to drop one
//
// Works with every enemy: it notices death through LockOnTarget
// (all enemy health scripts call OnTargetDied), or an isDead flag.
// =====================================================================

public class EnemyLoot : MonoBehaviour
{
    [Header("Chronis")]
    [SerializeField] private int chronisMin = 15;
    [SerializeField] private int chronisMax = 30;
    [Tooltip("How many coins the amount is split into.")]
    [SerializeField] private int coinPieces = 3;

    [Header("Flawless kill")]
    [Tooltip("Chronis x this when you took no damage during the fight.")]
    [SerializeField] private float flawlessMultiplier = 2f;
    [Tooltip("The fight starts when you get this close (or the enemy spots you).")]
    [SerializeField] private float engageDistance = 15f;

    [Header("Healing vial")]
    [Range(0f, 1f)] [SerializeField] private float vialDropChance = 0.3f;

    [Header("Prefabs (empty = the defaults in Resources/Loot)")]
    [SerializeField] private GameObject coinPrefab;
    [SerializeField] private GameObject vialPrefab;

    private LockOnTarget lockOn;
    private EnemyDetectionIndicator indicator;
    private float engageTime = -1f;
    private bool dropped;

    private const System.Reflection.BindingFlags Flags =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    private void Awake()
    {
        lockOn = GetComponent<LockOnTarget>();
        indicator = GetComponent<EnemyDetectionIndicator>();
        if (coinPrefab == null) coinPrefab = Resources.Load<GameObject>("Loot/Chronis Pickup");
        if (vialPrefab == null) vialPrefab = Resources.Load<GameObject>("Loot/Healing Vial Pickup");
    }

    private void Update()
    {
        if (dropped) return;
        // PERFORMANCE: checking 5 times a second is plenty (was every frame, with reflection)
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.2f;

        if (IsDead())
        {
            dropped = true;
            Drop();
            return;
        }

        if (engageTime < 0f && IsEngaged()) engageTime = Time.time;
    }

    private bool IsEngaged()
    {
        if (indicator != null && indicator.IsAlerted) return true;
        if (cachedPlayer == null || !cachedPlayer.activeInHierarchy || Time.time >= playerLookupAt)
        {
            cachedPlayer = GameObject.FindGameObjectWithTag("Player");
            playerLookupAt = Time.time + 2f;
        }
        GameObject p = cachedPlayer;
        return p != null && Vector3.Distance(p.transform.position, transform.position) <= engageDistance;
    }

    private bool IsDead()
    {
        if (lockOn != null && lockOn.IsDead) return true;

        if (deadFields == null)
        {
            // find the 'isDead' flags once, then just read them
            var owners = new System.Collections.Generic.List<MonoBehaviour>();
            var fields = new System.Collections.Generic.List<System.Reflection.FieldInfo>();
            foreach (MonoBehaviour m in GetComponents<MonoBehaviour>())
            {
                if (m == null || m == this) continue;
                var f = m.GetType().GetField("isDead", Flags);
                if (f != null && f.FieldType == typeof(bool)) { owners.Add(m); fields.Add(f); }
            }
            deadOwners = owners.ToArray();
            deadFields = fields.ToArray();
        }
        for (int i = 0; i < deadFields.Length; i++)
            if (deadOwners[i] != null && (bool)deadFields[i].GetValue(deadOwners[i])) return true;
        return false;
    }

    private float nextCheck;
    private MonoBehaviour[] deadOwners;
    private System.Reflection.FieldInfo[] deadFields;
    private GameObject cachedPlayer;
    private float playerLookupAt;

    // =================================================================

    private void Drop()
    {
        Vector3 origin = transform.position; // drops appear right where the enemy died

        int total = Random.Range(chronisMin, chronisMax + 1);

        // flawless = the player wasn't hurt since this fight began
        float start = engageTime >= 0f ? engageTime : Time.time - 5f;
        if (PlayerDamageWatcher.LastDamageTime < start && flawlessMultiplier > 1f)
        {
            // no message - the bigger reward is the reward
            total = Mathf.RoundToInt(total * flawlessMultiplier);
        }

        if (coinPrefab != null && total > 0)
        {
            int pieces = Mathf.Clamp(coinPieces, 1, total);
            int left = total;
            for (int i = 0; i < pieces; i++)
            {
                int value = i == pieces - 1 ? left : Mathf.Max(1, total / pieces);
                left -= value;
                Spawn(coinPrefab, origin, value, i, pieces);
            }
        }

        if (vialPrefab != null && Random.value < vialDropChance)
            Spawn(vialPrefab, origin + Vector3.right * 0.3f, 1, 0, 1);
    }

    private static bool SameFloor(Vector3 origin, Vector3 pos)
    {
        Vector3 a = origin + Vector3.up * 0.5f, b = pos + Vector3.up * 0.5f;
        RaycastHit hit;
        if (Physics.Linecast(a, b, out hit, ~0, QueryTriggerInteraction.Ignore) && EnemyFall.IsGround(hit.collider, null)) return false;   // wall between
        if (!Physics.Raycast(b, Vector3.down, out hit, 1.2f, ~0, QueryTriggerInteraction.Ignore)) return false;                      // ledge / drop
        return hit.normal.y > 0.5f;
    }

    private static void Spawn(GameObject prefab, Vector3 origin, int amount, int index, int count)
    {
        // no throwing: placed on the ground at the death spot, spread in a small circle so they don't overlap
        Vector3 pos = origin;
        if (count > 1 || index > 0)
        {
            float angle = (360f / Mathf.Max(1, count)) * index + Random.Range(-20f, 20f);
            pos += Quaternion.Euler(0f, angle, 0f) * Vector3.forward * Random.Range(0.35f, 0.6f);
        }

        // the scattered spot must be on the same floor as the death spot (not past a wall,
        // not over a ledge); otherwise drop it right at the death spot
        if (pos != origin && !SameFloor(origin, pos)) pos = origin;

        GameObject go = Instantiate(prefab, pos, Quaternion.identity);
        var pickup = go.GetComponent<LootPickup>();
        if (pickup != null) pickup.amount = amount; // snaps itself to the ground on Start
    }
}
