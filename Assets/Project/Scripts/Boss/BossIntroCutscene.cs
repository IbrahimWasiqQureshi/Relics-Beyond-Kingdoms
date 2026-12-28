using System.Collections;
using UnityEngine;

// =====================================================================
// BossIntroCutscene  =  short camera intro when the boss fight starts (no audio)
//
// BossArena calls Play() when you walk into the arena:
//   1) black bars slide in, you can't move, the camera leaves you
//   2) WIDE SHOT  over your shoulder, the Lord Commander waiting at the far end
//   3) CLOSE-UP   low angle, slow push in on him; he roars (his normal Wake roar:
//                 shockwave + shake), his name fades in
//   4) the camera glides back behind you, the bars slide out and you get control
//      back exactly when he starts fighting
// Press Interact (E / X / Square) to skip.
// By default it plays only the first time; retries after dying start the fight at once.
// It adds no sounds of its own.
// =====================================================================

public class BossIntroCutscene : MonoBehaviour
{
    public static bool IsPlaying { get; private set; }

    [Header("When")]
    [Tooltip("Only the first time you enter. Off = every time the fight starts (also after dying).")]
    public bool playOnlyOnce = true;

    [Header("Timing (seconds)")]
    public float wideShotSeconds = 2.4f;
    [Tooltip("Seconds into the close-up before he roars.")]
    public float roarAfter = 0.8f;
    [Tooltip("Glide back to the normal camera at the end.")]
    public float returnSeconds = 0.9f;
    [Tooltip("How long his roar (Intro) lasts before he attacks. Matches LordCommanderBoss.")]
    public float bossIntroLength = 2.6f;

    [Header("Look")]
    public float closeUpFov = 38f;
    [Tooltip("Small line under his name. Empty = only the name.")]
    public string subtitle = "";
    public bool allowSkip = true;

    private bool played;
    private bool skip;
    private bool woken;

    private LordCommanderBoss boss;
    private System.Action wake;

    private Camera cam;
    private Behaviour brain;
    private float startFov;

    private Behaviour[] disabled = new Behaviour[0];
    private Component inputs;

    private float bars;       // 0..1
    private float titleAlpha; // 0..1
    private float playStart;

    [System.NonSerialized] private GUIStyle titleStyle;
    [System.NonSerialized] private GUIStyle subStyle;
    [System.NonSerialized] private GUIStyle hintStyle;
    private Texture2D fadeTex;

    // dark on the left, fading out to the right and at the top/bottom edges
    private static Texture2D FadeTexture()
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
                t.SetPixel(x, y, new Color(0f, 0f, 0f, fx * fx * fy));
            }
        t.Apply();
        return t;
    }

    public bool ShouldPlay { get { return !(playOnlyOnce && played) && !IsPlaying; } }


    public void Play(LordCommanderBoss boss, Transform player, System.Action wake)
    {
        if (!ShouldPlay || boss == null || player == null)
        {
            if (wake != null) wake();
            return;
        }

        this.boss = boss;
        this.wake = wake;

        played = true;
        StartCoroutine(Run(player));
    }


    // ---------------------------------------------------------------

    private IEnumerator Run(Transform player)
    {
        IsPlaying = true;
        skip = false;
        woken = false;
        playStart = Time.time;

        cam = Camera.main;

        if (cam == null)
        {
            Wake();
            IsPlaying = false;
            yield break;
        }

        Freeze(player.gameObject);

        brain = FindBehaviour(cam.gameObject, "CinemachineBrain");

        if (brain != null)
            brain.enabled = false;

        startFov = cam.fieldOfView;

        Vector3 gameplayPos = cam.transform.position;
        Quaternion gameplayRot = cam.transform.rotation;

        // ---- points of the shots ----
        Vector3 bossPos = boss.transform.position;
        Vector3 playerPos = player.position;

        Vector3 toBoss = bossPos - playerPos;
        toBoss.y = 0f;
        if (toBoss.sqrMagnitude < 0.01f) toBoss = boss.transform.forward * -1f;
        toBoss.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, toBoss);

        Vector3 headPos = BossHead();
        float headHeight = Mathf.Max(1.2f, headPos.y - bossPos.y);

        // wide: over the player's right shoulder, both of you in frame
        Vector3 wideFrom = playerPos - toBoss * 3.2f + side * 1.0f + Vector3.up * 2.0f;
        Vector3 wideTo = playerPos - toBoss * 2.4f + side * 0.9f + Vector3.up * 1.85f;
        Vector3 wideLook = bossPos + Vector3.up * headHeight * 0.8f;

        // close-up: in front of him, a little to the side, below his eyes (hero angle)
        Vector3 bossFwd = boss.transform.forward;
        bossFwd.y = 0f;
        if (bossFwd.sqrMagnitude < 0.01f) bossFwd = -toBoss;
        bossFwd.Normalize();
        Vector3 bossSide = Vector3.Cross(Vector3.up, bossFwd);

        Vector3 closeFrom = bossPos + bossFwd * 5.2f + bossSide * 1.4f + Vector3.up * headHeight * 0.55f;
        Vector3 closeTo = bossPos + bossFwd * 3.4f + bossSide * 0.9f + Vector3.up * headHeight * 0.6f;

        // ---- 1) bars in, glide from the gameplay camera into the wide shot ----
        float t = 0f;
        Quaternion wideRot = Quaternion.LookRotation(wideLook - wideFrom);

        while (t < wideShotSeconds && !skip)
        {
            t += Time.deltaTime;
            bars = Mathf.Clamp01(t / 0.6f);

            float glide = Smooth(t / Mathf.Max(0.1f, wideShotSeconds * 0.55f));
            float drift = Smooth(t / wideShotSeconds);

            Vector3 shotPos = Vector3.Lerp(wideFrom, wideTo, drift);
            Quaternion shotRot = Quaternion.LookRotation(wideLook - shotPos);

            cam.transform.SetPositionAndRotation(
                Vector3.Lerp(gameplayPos, shotPos, glide),
                Quaternion.Slerp(gameplayRot, shotRot, glide));

            yield return null;
        }

        // ---- 2) hard cut to the close-up, push in, he roars ----
        float closeUpSeconds = Mathf.Max(roarAfter + 0.5f, roarAfter + bossIntroLength - returnSeconds);
        t = 0f;

        while (t < closeUpSeconds && !skip)
        {
            t += Time.deltaTime;
            bars = 1f;

            if (!woken && t >= roarAfter)
                Wake();

            float k = Smooth(t / closeUpSeconds);
            Vector3 pos = Vector3.Lerp(closeFrom, closeTo, k);
            // aim a little to his left so he stands on the right third and his name has room on the left
            Vector3 camRight = Vector3.Cross(Vector3.up, (BossHead() - pos).normalized);
            Vector3 look = BossHead() + Vector3.up * 0.1f - camRight * 0.75f;

            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos));
            cam.fieldOfView = Mathf.Lerp(startFov, closeUpFov, Smooth(t / 0.4f));

            // his name fades in after the roar starts, out near the end of the shot
            float since = t - roarAfter - 0.3f;
            titleAlpha = Mathf.Clamp01(since / 0.6f) * Mathf.Clamp01((closeUpSeconds - t) / 0.4f);

            yield return null;
        }

        if (!woken)
            Wake();

        titleAlpha = 0f;

        // ---- 3) back behind the player ----
        Vector3 fromPos = cam.transform.position;
        Quaternion fromRot = cam.transform.rotation;
        float fromFov = cam.fieldOfView;
        float back = skip ? 0.45f : returnSeconds;
        t = 0f;

        while (t < back)
        {
            t += Time.deltaTime;
            float k = Smooth(t / back);

            cam.transform.SetPositionAndRotation(
                Vector3.Lerp(fromPos, gameplayPos, k),
                Quaternion.Slerp(fromRot, gameplayRot, k));
            cam.fieldOfView = Mathf.Lerp(fromFov, startFov, k);
            bars = 1f - k;

            yield return null;
        }

        Finish();
    }


    private void Update()
    {
        if (!IsPlaying)
            return;

        // keep the player still while the camera is away
        ClearInputs();

        if (allowSkip && !skip && Time.time - playStart > 0.5f && GameInput.Down(KeyCode.E, Act.Interact))
            skip = true;
    }


    private void Wake()
    {
        if (woken) return;
        woken = true;
        if (wake != null) wake();
    }


    private void Finish()
    {
        if (cam != null)
            cam.fieldOfView = startFov;

        if (brain != null)
            brain.enabled = true;

        Unfreeze();

        bars = 0f;
        titleAlpha = 0f;
        IsPlaying = false;
    }


    private void OnDisable()
    {
        if (!IsPlaying) return;
        StopAllCoroutines();
        Wake();
        Finish();
    }


    // ---------------------------------------------------------------
    // PLAYER CONTROL OFF / ON
    // ---------------------------------------------------------------

    private void Freeze(GameObject player)
    {
        var list = new System.Collections.Generic.List<Behaviour>();

        foreach (string name in new[] { "PlayerInput", "PlayerController", "HealingFlaskSystem", "ShieldBlock" })
        {
            foreach (Behaviour b in player.GetComponentsInChildren<Behaviour>())
            {
                if (b != null && b.enabled && b.GetType().Name == name)
                {
                    b.enabled = false;
                    list.Add(b);
                }
            }
        }

        LockOnManager lockOn = FindFirstObjectByType<LockOnManager>();
        if (lockOn != null && lockOn.enabled)
        {
            lockOn.enabled = false;
            list.Add(lockOn);
        }

        disabled = list.ToArray();

        foreach (Component c in player.GetComponents<Component>())
            if (c != null && c.GetType().Name == "StarterAssetsInputs")
                inputs = c;

        ClearInputs();
    }

    private void Unfreeze()
    {
        ClearInputs();

        foreach (Behaviour b in disabled)
            if (b != null) b.enabled = true;

        disabled = new Behaviour[0];
        inputs = null;
    }

    private void ClearInputs()
    {
        if (inputs == null) return;

        System.Type t = inputs.GetType();
        SetField(t, "move", Vector2.zero);
        SetField(t, "look", Vector2.zero);
        SetField(t, "jump", false);
        SetField(t, "sprint", false);
    }

    private void SetField(System.Type t, string name, object value)
    {
        System.Reflection.FieldInfo f = t.GetField(name);
        if (f != null && f.FieldType == value.GetType())
            f.SetValue(inputs, value);
    }


    // ---------------------------------------------------------------

    private Vector3 BossHead()
    {
        Animator a = boss.GetComponent<Animator>();
        if (a != null && a.isHuman)
        {
            Transform head = a.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) return head.position;
        }
        return boss.transform.position + Vector3.up * 1.7f;
    }

    private static Behaviour FindBehaviour(GameObject go, string typeName)
    {
        foreach (Behaviour b in go.GetComponents<Behaviour>())
            if (b != null && b.GetType().Name == typeName)
                return b;
        return null;
    }

    private static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }


    // ---------------------------------------------------------------
    // BLACK BARS + NAME
    // ---------------------------------------------------------------

    private void OnGUI()
    {
        if (bars <= 0.001f && titleAlpha <= 0.001f)
            return;

        GUI.depth = -500;

        float s = Screen.height / 1080f;
        float barH = Screen.height * 0.12f * Smooth(bars);
        Texture2D white = Texture2D.whiteTexture;

        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, barH), white);
        GUI.DrawTexture(new Rect(0f, Screen.height - barH, Screen.width, barH), white);

        GameUIStyle ui = GameUIStyle.Get();

        if (titleAlpha > 0.001f && boss != null)
        {
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft };
                if (ui.titleFont != null) titleStyle.font = ui.titleFont;
                subStyle = new GUIStyle(titleStyle);
            }

            // lower left, in the empty side of the frame (souls style)
            float x = Screen.width * 0.07f + 30f * s * (1f - Smooth(titleAlpha)); // slides in a little
            float y = Screen.height * 0.62f;
            titleStyle.fontSize = Mathf.RoundToInt(72f * s);

            // soft dark backing so it reads on bright walls
            GUI.color = new Color(0f, 0f, 0f, 0.35f * titleAlpha);
            if (fadeTex == null) fadeTex = FadeTexture();
            GUI.DrawTexture(new Rect(0f, y - 10f * s, Screen.width * 0.6f, 160f * s), fadeTex);

            GUI.color = Color.white;
            titleStyle.normal.textColor = new Color(0f, 0f, 0f, 0.7f * titleAlpha);
            GUI.Label(new Rect(x + 3f * s, y + 3f * s, Screen.width, 100f * s), boss.displayName, titleStyle);
            titleStyle.normal.textColor = new Color(0.86f, 0.72f, 0.42f, titleAlpha);
            GUI.Label(new Rect(x, y, Screen.width, 100f * s), boss.displayName, titleStyle);

            // thin line under the name
            float lineW = 420f * s * Smooth(titleAlpha);
            GUI.color = new Color(0.86f, 0.72f, 0.42f, 0.7f * titleAlpha);
            GUI.DrawTexture(new Rect(x, y + 96f * s, lineW, Mathf.Max(1f, 2f * s)), white);

            if (!string.IsNullOrEmpty(subtitle))
            {
                subStyle.fontSize = Mathf.RoundToInt(30f * s);
                subStyle.normal.textColor = new Color(ui.text.r, ui.text.g, ui.text.b, 0.85f * titleAlpha);
                GUI.color = Color.white;
                GUI.Label(new Rect(x, y + 104f * s, Screen.width, 50f * s), subtitle, subStyle);
            }
        }

        if (allowSkip && IsPlaying && bars > 0.9f && !skip)
        {
            if (hintStyle == null)
                hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };

            hintStyle.fontSize = Mathf.RoundToInt(22f * s);
            hintStyle.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            GUI.color = Color.white;
            GUI.Label(new Rect(0f, Screen.height - barH * 0.5f - 20f * s, Screen.width - 40f * s, 40f * s),
                GameInput.Key(Act.Interact) + "  Skip", hintStyle);
        }

        GUI.color = Color.white;
    }
}
