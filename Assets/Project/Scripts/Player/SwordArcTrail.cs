using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// SwordArcTrail  =  a smooth arc behind the sword, at any frame rate
//
// The old particle trail added one straight piece per frame, so when the
// frame rate dropped (Level 1) a fast swing turned into straight, spiky
// streaks. This builds the ribbon itself: it remembers where the blade's
// two ends were over the last moment and fills the gaps between frames
// with a smooth curve (Catch-Rom spline), so the swing is always an arc.
//
// Put it on the "sword trail" object (PlayerController switches that
// object on/off with the attack). It reads the blade line from the
// particle system's edge shape on the same object, and hides that
// particle system's own drawing.
// =====================================================================

[DisallowMultipleComponent]
public class SwordArcTrail : MonoBehaviour
{
    [Tooltip("How long a piece of the arc stays visible (seconds).")]
    public float lifetime = 0.16f;
    [Tooltip("Extra smooth points between two frames (more = rounder arc).")]
    [Range(1, 16)] public int smoothing = 8;
    public Color color = new Color(0.35f, 0.75f, 1f, 1f);
    [Tooltip("Brightness at the tip end of the blade and at the hilt end.")]
    [Range(0f, 1f)] public float tipAlpha = 1f;
    [Range(0f, 1f)] public float hiltAlpha = 0.15f;
    public Material material;

    [Header("Blade line (filled in from the particle system)")]
    public Transform bladeSpace;
    public Vector3 hiltLocal;
    public Vector3 tipLocal = Vector3.up;

    private struct Sample { public float time; public Vector3 a, b; }
    private readonly List<Sample> samples = new List<Sample>();
    private Mesh mesh;
    private GameObject drawer;
    private readonly List<Vector3> verts = new List<Vector3>();
    private readonly List<Color> cols = new List<Color>();
    private readonly List<Vector2> uvs = new List<Vector2>();
    private readonly List<int> tris = new List<int>();

    private void Awake()
    {
        ParticleSystem ps = GetComponentInChildren<ParticleSystem>(true);
        if (ps != null)
        {
            if (bladeSpace == null) ReadBladeFrom(ps);
            ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
            if (r != null) r.enabled = false;                       // the old streaks
            var tr = ps.trails;
            Color c = tr.colorOverTrail.color;
            if (c.maxColorComponent > 0.01f && c != Color.white) color = new Color(c.r, c.g, c.b, 1f);
        }
        if (material == null)
        {
            Shader s = Shader.Find("Legacy Shaders/Particles/Additive");
            if (s == null) s = Shader.Find("Particles/Standard Unlit");
            material = new Material(s);
            material.mainTexture = Texture2D.whiteTexture;
            if (material.HasProperty("_TintColor")) material.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        }

        // the ribbon lives in world space, so it is drawn by its own object
        drawer = new GameObject("Sword Arc Trail (mesh)");
        drawer.hideFlags = HideFlags.DontSave;
        mesh = new Mesh { name = "SwordArc" };
        mesh.MarkDynamic();
        drawer.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = drawer.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    /// The particle system's edge shape is the blade line: use its two ends.
    public void ReadBladeFrom(ParticleSystem ps)
    {
        var sh = ps.shape;
        Quaternion rot = Quaternion.Euler(sh.rotation);
        float r = sh.radius;
        bladeSpace = ps.transform;
        hiltLocal = rot * Vector3.Scale(new Vector3(-r, 0f, 0f), sh.scale) + sh.position;
        tipLocal = rot * Vector3.Scale(new Vector3(r, 0f, 0f), sh.scale) + sh.position;
        // which end is the tip? the one farther from the hand (the sword's parent)
        Transform hand = transform.parent != null && transform.parent.parent != null ? transform.parent.parent : transform.parent;
        if (hand != null && (bladeSpace.TransformPoint(hiltLocal) - hand.position).sqrMagnitude >
                            (bladeSpace.TransformPoint(tipLocal) - hand.position).sqrMagnitude)
        {
            Vector3 t = hiltLocal; hiltLocal = tipLocal; tipLocal = t;
        }
    }

    private void OnEnable()
    {
        samples.Clear();
        if (drawer != null) drawer.SetActive(true);
    }

    private void OnDisable()
    {
        samples.Clear();
        if (mesh != null) mesh.Clear();
        if (drawer != null) drawer.SetActive(false);
    }

    private void OnDestroy()
    {
        if (drawer != null) Destroy(drawer);
        if (mesh != null) Destroy(mesh);
    }

    private void LateUpdate()
    {
        if (bladeSpace == null) return;
        float now = Time.time;
        samples.Add(new Sample { time = now, a = bladeSpace.TransformPoint(hiltLocal), b = bladeSpace.TransformPoint(tipLocal) });
        while (samples.Count > 0 && now - samples[0].time > lifetime) samples.RemoveAt(0);
        Build(now);
    }

    private void Build(float now)
    {
        verts.Clear(); cols.Clear(); uvs.Clear(); tris.Clear();
        int n = samples.Count;
        if (n < 2) { mesh.Clear(); return; }

        for (int i = 0; i < n - 1; i++)
        {
            Sample p0 = samples[Mathf.Max(0, i - 1)], p1 = samples[i], p2 = samples[i + 1], p3 = samples[Mathf.Min(n - 1, i + 2)];
            int steps = i == n - 2 ? smoothing + 1 : smoothing;   // include the newest point once
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / smoothing;
                Vector3 a = CatmullRom(p0.a, p1.a, p2.a, p3.a, t);
                Vector3 b = CatmullRom(p0.b, p1.b, p2.b, p3.b, t);
                float time = Mathf.Lerp(p1.time, p2.time, t);
                float fade = 1f - Mathf.Clamp01((now - time) / lifetime);   // 1 = newest
                fade *= fade;
                verts.Add(a); verts.Add(b);
                cols.Add(new Color(color.r, color.g, color.b, color.a * hiltAlpha * fade));
                cols.Add(new Color(color.r, color.g, color.b, color.a * tipAlpha * fade));
                uvs.Add(new Vector2(fade, 0f)); uvs.Add(new Vector2(fade, 1f));
            }
        }

        for (int v = 0; v + 3 < verts.Count; v += 2)
        {
            tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
            tris.Add(v + 2); tris.Add(v + 1); tris.Add(v + 3);
            // both sides
            tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
            tris.Add(v + 2); tris.Add(v + 3); tris.Add(v + 1);
        }

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
    }

    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}
