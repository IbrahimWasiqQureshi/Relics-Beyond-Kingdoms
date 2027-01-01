using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
// TimeGatePortal  (sits on the trigger inside the Time Gate arch, Time Sanctuary)
//
// LOCKED until both trials (Trial of Mind + Trial of Courage) are done
// (it asks the Hidden Area Controller, which counts the trials).
//
// Walk into the gate:
//   1) you can't move, the camera is pulled toward the gate, the view narrows into
//      a blue tunnel with light streaking past (the portal's own blue)
//   2) everything washes out to pale blue -> the scene loads (SceneTransition),
//      you appear on the arrival point as the SAME player (Player / Player 2)
//   3) the blue light streams away from you and fades, then the place name shows
//      ("KINGDOM OF LIFE  -  The First Kingdom")
// =====================================================================

[RequireComponent(typeof(BoxCollider))]
public class TimeGatePortal : MonoBehaviour
{
    [Header("Unlock")]
    [Tooltip("Counts the trials. The gate opens when it has revealed the hidden area (both trials done).")]
    public HiddenAreaReveal trials;

    [Header("Where it leads")]
    public string targetScene = "The_Viking_Village";
    public string spawnObjectName = "Arrival Point (from Time Gate)";

    [Header("Look (same blue as the portal)")]
    public Color tint = new Color(0.18f, 0.73f, 1f);
    [Tooltip("Where the camera is pulled (the middle of the gate). Empty = this trigger's centre.")]
    public Transform gateCenter;
    public float pullSeconds = 2.4f;

    [Header("Arrival card")]
    public string placeName = "KINGDOM OF LIFE";
    public string placeSubtitle = "The First Kingdom";

    [Header("Extras")]
    [Tooltip("Sound when you step in (same as the Level 1 portal). Empty = silent.")]
    public string enterSound = "portal_open";
    [Tooltip("Quest Journal event sent when you go through. Empty = none.")]
    public string questEvent = "";

    private bool used;

    public bool IsOpen { get { return trials == null || trials.IsRevealed; } }

    private void Awake()
    {
        GetComponent<BoxCollider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other) { TryEnter(other); }
    private void OnTriggerStay(Collider other) { TryEnter(other); }

    private void TryEnter(Collider other)
    {
        if (used || !IsOpen || SceneTransition.IsRunning)
            return;

        if (!other.CompareTag("Player") && !other.transform.root.CompareTag("Player"))
            return;

        used = true;

        if (!string.IsNullOrEmpty(enterSound))
            GameAudio.Play2D(enterSound);

        if (!string.IsNullOrEmpty(questEvent))
            Chapters.Notify(questEvent);

        Vector3 center = gateCenter != null ? gateCenter.position : GetComponent<BoxCollider>().bounds.center;

        TimeTravelEffect.Run(other.transform.root.gameObject, center, this);
    }
}


// ---------------------------------------------------------------------
// The effect itself. Lives on its own object that survives the scene change.
// ---------------------------------------------------------------------
public class TimeTravelEffect : MonoBehaviour
{
    private TimeGatePortalSettings s;

    private float tunnel;   // 0..1  how far the view has closed into the tunnel
    private float streaks;  // 0..1  strength of the light streaks
    private float wash;     // 0..1  pale blue over everything (before the load)
    private bool inward = true;
    private float cardAlpha;

    private Texture2D vignetteTex;
    private Texture2D streakTex;
    private Texture2D cardBackTex;

    // dark on the left, fading out to the right and at the top/bottom edges
    private static Texture2D MakeCardBack()
    {
        const int w = 64, h = 16;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                float fx = 1f - x / (w - 1f);
                float v = y / (h - 1f);
                float fy = Mathf.Clamp01(Mathf.Min(v, 1f - v) / 0.35f);
                t.SetPixel(x, y, new Color(1f, 1f, 1f, fx * fx * fy));
            }
        t.Apply();
        return t;
    }
    private float[] seedAngle, seedOffset, seedSpeed;

    [System.NonSerialized] private GUIStyle titleStyle;
    [System.NonSerialized] private GUIStyle subStyle;

    private struct TimeGatePortalSettings
    {
        public Color tint;
        public string scene, spawn, place, subtitle;
        public float pull;
    }

    public static void Run(GameObject player, Vector3 gateCenter, TimeGatePortal portal)
    {
        GameObject host = new GameObject("Time Travel");
        DontDestroyOnLoad(host);
        TimeTravelEffect e = host.AddComponent<TimeTravelEffect>();
        e.s = new TimeGatePortalSettings
        {
            tint = portal.tint, scene = portal.targetScene, spawn = portal.spawnObjectName,
            place = portal.placeName, subtitle = portal.placeSubtitle, pull = Mathf.Max(0.5f, portal.pullSeconds)
        };
        e.StartCoroutine(e.Sequence(player, gateCenter));
    }

    private void Awake()
    {
        const int n = 56;
        seedAngle = new float[n]; seedOffset = new float[n]; seedSpeed = new float[n];
        for (int i = 0; i < n; i++)
        {
            seedAngle[i] = Random.Range(0f, 360f);
            seedOffset[i] = Random.value;
            seedSpeed[i] = Random.Range(0.6f, 1.2f);
        }
        vignetteTex = MakeVignette();
        streakTex = MakeStreak();
    }

    private IEnumerator Sequence(GameObject player, Vector3 gateCenter)
    {
        string startScene = SceneManager.GetActiveScene().name;

        // ---------------- 1) pulled into the gate ----------------
        Freeze(player);

        Camera cam = Camera.main;
        Behaviour brain = null;
        if (cam != null)
        {
            foreach (Behaviour b in cam.GetComponents<Behaviour>())
                if (b != null && b.GetType().Name == "CinemachineBrain") brain = b;
            if (brain != null) brain.enabled = false;
        }

        Vector3 camStart = cam != null ? cam.transform.position : Vector3.zero;
        Quaternion rotStart = cam != null ? cam.transform.rotation : Quaternion.identity;
        float fovStart = cam != null ? cam.fieldOfView : 60f;
        Vector3 toGate = cam != null ? (gateCenter - camStart) : Vector3.forward;
        float drift = Mathf.Min(1.2f, toGate.magnitude * 0.25f);

        float t = 0f;
        while (t < s.pull)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / s.pull);
            float ease = k * k;                    // slow start, then it pulls hard

            tunnel = Smooth(k);
            streaks = Smooth(Mathf.Clamp01(k * 1.4f));
            wash = Mathf.Clamp01((k - 0.7f) / 0.3f);

            if (cam != null)
            {
                Vector3 shake = Random.insideUnitSphere * 0.025f * k;
                cam.transform.position = camStart + toGate.normalized * drift * ease + shake;
                cam.transform.rotation = Quaternion.Slerp(rotStart, Quaternion.LookRotation(gateCenter - cam.transform.position), Smooth(k) * 0.6f);
                cam.fieldOfView = Mathf.Lerp(fovStart, fovStart + 30f, ease);
            }
            yield return null;
        }
        wash = 1f;

        // ---------------- 2) load (same player carries over) ----------------
        SceneTransition.FadeColor = Pale();
        SceneTransition.GoTo(s.scene, s.spawn, 0.2f, 1.8f);

        // wait for the new scene
        while (SceneManager.GetActiveScene().name == startScene)
            yield return null;

        // SceneTransition's pale screen now covers everything; ours can let go
        wash = 0f;
        inward = false;
        tunnel = 1f;
        streaks = 1f;

        // ---------------- 3) arrival: the light streams away ----------------
        t = 0f;
        const float settle = 3.2f;
        while (t < settle)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / settle);
            tunnel = 1f - Smooth(k);
            streaks = 1f - Smooth(Mathf.Clamp01(k * 1.3f));
            yield return null;
        }
        tunnel = streaks = 0f;

        // ---------------- 4) place name ----------------
        if (!string.IsNullOrEmpty(s.place))
        {
            t = 0f;
            const float show = 4.5f;
            while (t < show)
            {
                t += Time.deltaTime;
                cardAlpha = Mathf.Clamp01(t / 0.8f) * Mathf.Clamp01((show - t) / 1.0f);
                yield return null;
            }
        }

        Destroy(gameObject);
    }

    private Color Pale() { return Color.Lerp(s.tint, Color.white, 0.75f); }


    // ---------------- player still during the pull ----------------
    private static void Freeze(GameObject player)
    {
        foreach (Behaviour b in player.GetComponentsInChildren<Behaviour>())
        {
            if (b == null) continue;
            string n = b.GetType().Name;
            if (n == "PlayerInput" || n == "PlayerController" || n == "HealingFlaskSystem" || n == "ShieldBlock")
                b.enabled = false;
        }
        foreach (Component c in player.GetComponents<Component>())
        {
            if (c == null || c.GetType().Name != "StarterAssetsInputs") continue;
            System.Type t = c.GetType();
            var f = t.GetField("move"); if (f != null) f.SetValue(c, Vector2.zero);
            f = t.GetField("look"); if (f != null) f.SetValue(c, Vector2.zero);
            f = t.GetField("jump"); if (f != null) f.SetValue(c, false);
            f = t.GetField("sprint"); if (f != null) f.SetValue(c, false);
        }
        // the old scene (and this player) is unloaded by the scene change, nothing to switch back on
    }


    // ---------------- drawing ----------------
    private void OnGUI()
    {
        GUI.depth = -9000; // under SceneTransition's fade (-10000)

        float w = Screen.width, h = Screen.height;
        Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
        float diag = Mathf.Sqrt(w * w + h * h) * 0.5f;

        // streaks of light rushing past (inward on the way in, outward on arrival)
        if (streaks > 0.001f)
        {
            float time = Time.time;
            for (int i = 0; i < seedAngle.Length; i++)
            {
                float phase = Mathf.Repeat(seedOffset[i] + time * seedSpeed[i] * (0.6f + 1.4f * streaks), 1f);
                float r01 = inward ? 1f - phase : phase;
                float r = Mathf.Lerp(diag * 0.12f, diag * 1.05f, r01);
                float len = diag * (0.08f + 0.28f * streaks) * (0.4f + r01);
                float thick = Mathf.Max(1f, h * 0.0035f * (0.5f + r01));
                float a = streaks * Mathf.Clamp01(r01 * 2.5f) * 0.55f;

                Matrix4x4 old = GUI.matrix;
                GUIUtility.RotateAroundPivot(seedAngle[i], c);
                GUI.color = new Color(Mathf.Lerp(s.tint.r, 1f, 0.5f), Mathf.Lerp(s.tint.g, 1f, 0.5f), Mathf.Lerp(s.tint.b, 1f, 0.5f), a);
                GUI.DrawTexture(new Rect(c.x + r, c.y - thick * 0.5f, len, thick), streakTex);
                GUI.matrix = old;
            }
        }

        // the view closes into a blue tunnel
        if (tunnel > 0.001f)
        {
            float scale = Mathf.Lerp(2.6f, 1.05f, tunnel);
            float vw = w * scale, vh = Mathf.Max(h, w * 0.6f) * scale;
            Color edge = Color.Lerp(Color.black, s.tint, 0.45f);
            GUI.color = new Color(edge.r, edge.g, edge.b, Mathf.Clamp01(tunnel * 1.3f));
            GUI.DrawTexture(new Rect(c.x - vw * 0.5f, c.y - vh * 0.5f, vw, vh), vignetteTex);
            // outside the scaled vignette is fully covered too
            if (scale < 1.3f)
            {
                GUI.DrawTexture(new Rect(0, 0, w, Mathf.Max(0f, c.y - vh * 0.5f)), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, c.y + vh * 0.5f, w, Mathf.Max(0f, h - (c.y + vh * 0.5f))), Texture2D.whiteTexture);
            }
        }

        // washed out to pale blue just before the load
        if (wash > 0.001f)
        {
            Color p = Pale();
            GUI.color = new Color(p.r, p.g, p.b, wash);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
        }

        // place name, lower left
        if (cardAlpha > 0.001f)
        {
            float sc = h / 1080f;
            GameUIStyle ui = GameUIStyle.Get();
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft };
                if (ui.titleFont != null) titleStyle.font = ui.titleFont;
                subStyle = new GUIStyle(titleStyle);
            }
            float x = w * 0.07f, y = h * 0.66f;
            titleStyle.fontSize = Mathf.RoundToInt(64f * sc);
            subStyle.fontSize = Mathf.RoundToInt(28f * sc);

            // soft dark backing so the name reads on bright grass and sky
            if (cardBackTex == null) cardBackTex = MakeCardBack();
            GUI.color = new Color(0f, 0f, 0f, 0.55f * cardAlpha);
            GUI.DrawTexture(new Rect(0f, y - 14f * sc, w * 0.6f, 160f * sc), cardBackTex);

            GUI.color = Color.white;
            titleStyle.normal.textColor = new Color(0f, 0f, 0f, 0.6f * cardAlpha);
            GUI.Label(new Rect(x + 3f * sc, y + 3f * sc, w, 90f * sc), s.place, titleStyle);
            titleStyle.normal.textColor = new Color(1f, 1f, 1f, cardAlpha);
            GUI.Label(new Rect(x, y, w, 90f * sc), s.place, titleStyle);

            float lineW = 380f * sc * Smooth(cardAlpha);
            GUI.color = new Color(s.tint.r, s.tint.g, s.tint.b, 0.85f * cardAlpha);
            GUI.DrawTexture(new Rect(x, y + 86f * sc, lineW, Mathf.Max(1f, 2f * sc)), Texture2D.whiteTexture);

            if (!string.IsNullOrEmpty(s.subtitle))
            {
                GUI.color = Color.white;
                subStyle.normal.textColor = new Color(0f, 0f, 0f, 0.6f * cardAlpha);
                GUI.Label(new Rect(x + 2f * sc, y + 96f * sc, w, 44f * sc), s.subtitle, subStyle);
                subStyle.normal.textColor = new Color(Pale().r, Pale().g, Pale().b, 0.9f * cardAlpha);
                GUI.Label(new Rect(x, y + 94f * sc, w, 44f * sc), s.subtitle, subStyle);
            }
        }

        GUI.color = Color.white;
    }

    private static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    // clear middle, solid edges
    private static Texture2D MakeVignette()
    {
        const int n = 128;
        Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x / (n - 1f)) * 2f - 1f, dy = (y / (n - 1f)) * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.0f;
                float a = Smooth(Mathf.InverseLerp(0.25f, 0.95f, d));
                t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        t.Apply();
        return t;
    }

    // soft line: fades at both ends and at the edges
    private static Texture2D MakeStreak()
    {
        const int w = 64, h = 4;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                float u = x / (w - 1f);
                float along = Mathf.Sin(u * Mathf.PI);
                float across = (y == 0 || y == h - 1) ? 0.35f : 1f;
                t.SetPixel(x, y, new Color(1f, 1f, 1f, along * across));
            }
        t.Apply();
        return t;
    }
}
