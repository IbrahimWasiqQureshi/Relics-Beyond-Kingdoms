using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// BloodDecals  =  blood stains that lie ON real surfaces
//
// Sits on the blood hit effect prefab. When the effect spawns it shoots a
// few rays from the wound (mostly downward, a little along the spray) and
// puts a stain exactly where each ray meets level geometry, flat against
// that surface - floor stains on the floor, splashes on walls - slightly
// after the hit, as if the drops just landed. Characters, bodies, loot and
// invisible volumes never get stains, so nothing floats in the air.
// Stains fade out and the oldest ones are removed when there are too many.
// =====================================================================

public class BloodDecals : MonoBehaviour
{
    [Tooltip("Stain texture material (the old splat particle material).")]
    public Material material;
    public Color color = new Color(0.32f, 0f, 0f, 0.95f);

    [Header("Stains per hit")]
    public int rays = 5;
    [Tooltip("How far the drops can travel from the wound (m).")]
    public float reach = 2.4f;
    public Vector2 floorSize = new Vector2(0.22f, 0.55f);
    public Vector2 wallSize = new Vector2(0.12f, 0.28f);
    [Tooltip("Only these layers get stains (Default + land).")]
    public LayerMask surfaces = 1 | (1 << 10);

    [Header("Lifetime")]
    public float lifetime = 12f;
    public float fadeTime = 3f;
    public int maxStainsInWorld = 80;

    private static readonly Queue<GameObject> live = new Queue<GameObject>();
    private static Mesh quad;
    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private void Start()
    {
        if (material == null) return;
        if (quad == null) quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        Vector3 origin = transform.position;
        Vector3 spray = transform.forward;
        BloodDecalHost host = BloodDecalHost.Get();

        // always one stain straight below the wound, then a few in a cone around the spray
        for (int i = 0; i < rays; i++)
        {
            Vector3 dir;
            if (i == 0) dir = Vector3.down;
            else
            {
                dir = Vector3.Slerp(Vector3.down, spray, Random.Range(0.15f, 0.65f)) + Random.insideUnitSphere * 0.35f;
                if (dir.y > -0.2f) dir.y = -0.2f;
                dir.Normalize();
            }
            RaycastHit h;
            if (!Cast(origin, dir, i == 0 ? reach + 1.5f : reach, out h)) continue;
            float delay = Mathf.Clamp(h.distance / 6f, 0.05f, 0.45f);
            host.StartCoroutine(Place(h.point, h.normal, delay, i == 0));
        }
    }

    private bool Cast(Vector3 from, Vector3 dir, float dist, out RaycastHit best)
    {
        best = new RaycastHit();
        int n = Physics.RaycastNonAlloc(from, dir, hits, dist, surfaces, QueryTriggerInteraction.Ignore);
        float bestD = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            if (!EnemyFall.IsGround(hits[i].collider, null)) continue;      // no characters, bodies, loot, props in motion
            if (hits[i].distance < bestD) { bestD = hits[i].distance; best = hits[i]; found = true; }
        }
        return found;
    }

    private IEnumerator Place(Vector3 point, Vector3 normal, float delay, bool big)
    {
        yield return new WaitForSeconds(delay);
        bool floor = normal.y > 0.6f;
        Vector2 range = floor ? floorSize : wallSize;
        float size = Random.Range(range.x, range.y) * (big && floor ? 1.25f : 1f);

        GameObject go = new GameObject("BloodStain");
        go.transform.position = point + normal * 0.012f;
        go.transform.rotation = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        go.transform.localScale = new Vector3(size, size * Random.Range(0.75f, 1.1f), 1f);
        go.AddComponent<MeshFilter>().sharedMesh = quad;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        BloodDecal d = go.AddComponent<BloodDecal>();
        d.Init(color, lifetime, fadeTime);

        live.Enqueue(go);
        while (live.Count > maxStainsInWorld)
        {
            GameObject old = live.Dequeue();
            if (old != null) Destroy(old);
        }
    }
}

/// Keeps stain coroutines alive after the hit effect itself is destroyed.
public class BloodDecalHost : MonoBehaviour
{
    private static BloodDecalHost instance;

    public static BloodDecalHost Get()
    {
        if (instance == null) instance = new GameObject("Blood Stains").AddComponent<BloodDecalHost>();
        return instance;
    }
}
