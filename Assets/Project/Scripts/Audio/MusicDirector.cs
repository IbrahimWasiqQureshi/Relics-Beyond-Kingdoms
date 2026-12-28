using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
// MusicDirector  =  picks and crossfades the music by what's happening
//
//   main menu                         menu theme
//   exploring                         exploration track (keeps its place)
//   an enemy has spotted you          combat track (stays ~6 s after the
//                                     last enemy loses you); the first time
//                                     in a level, a distant alarm bell rings
//   boss fight (BossArena fighting)   boss track
//   boss defeated                     victory fanfare, then back to exploring
//   you die                           music fades, "death" sting
//
// Created automatically in every scene; tracks come from the SoundBank.
// =====================================================================

public class MusicDirector : MonoBehaviour
{
    private enum Mood { None, Menu, Explore, Combat, Boss, Silent }

    private static MusicDirector instance;

    private AudioSource a, b;           // crossfade pair
    private AudioSource current;
    private Mood mood = Mood.None;
    private float exploreTime;          // where the exploration track was
    private float lastAlert = -99f;
    private float nextScan;
    private bool alarmRung;
    private bool wasDead;
    private BossArena.FightState lastBossState = BossArena.FightState.Waiting;
    private float silentUntil;

    private SoundBank bank;
    private readonly List<EnemyDetectionIndicator> enemies = new List<EnemyDetectionIndicator>();
    private readonly List<BossArena> arenas = new List<BossArena>();
    private PlayerHealth player;

    private const float FadeTime = 2.0f;
    private const float CombatLinger = 6f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Music Director");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MusicDirector>();
    }

    public static void RefreshVolume()
    {
        if (instance == null || instance.current == null) return;
        instance.current.volume = instance.TargetVolume(instance.mood);
    }

    private void Awake()
    {
        bank = Resources.Load<SoundBank>("Audio/SoundBank");
        a = MakeSource("Music A");
        b = MakeSource("Music B");
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    private AudioSource MakeSource(string n)
    {
        GameObject go = new GameObject(n);
        go.transform.SetParent(transform, false);
        AudioSource s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = true;
        s.spatialBlend = 0f;
        s.priority = 0;
        s.volume = 0f;
        return s;
    }

    private void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        alarmRung = false;
        lastAlert = -99f;
        wasDead = false;
        lastBossState = BossArena.FightState.Waiting;
        exploreTime = 0f;
        nextScan = 0f;
        mood = Mood.None;
        SetMood(s.name.ToLowerInvariant().Contains("menu") ? Mood.Menu : Mood.Explore);
    }

    private void Update()
    {
        // fades
        Fade(a, a == current ? TargetVolume(mood) : 0f);
        Fade(b, b == current ? TargetVolume(mood) : 0f);
        if (mood == Mood.Menu || bank == null) return;

        if (Time.unscaledTime >= nextScan) Scan();

        // player death
        bool dead = player != null && player.IsDead();
        if (dead && !wasDead)
        {
            GameAudio.Play2D("sting_death");
            SetMood(Mood.Silent);
            silentUntil = Time.unscaledTime + 4f;
        }
        wasDead = dead;
        if (dead || Time.unscaledTime < silentUntil) return;

        // boss
        BossArena.FightState bs = BossArena.FightState.Waiting;
        foreach (BossArena ar in arenas) if (ar != null && ar.State != BossArena.FightState.Waiting) bs = ar.State;
        if (bs == BossArena.FightState.Won && lastBossState == BossArena.FightState.Fighting)
        {
            GameAudio.Play2D("sting_victory");
            SetMood(Mood.Silent);
            silentUntil = Time.unscaledTime + 5f;
            lastBossState = bs;
            return;
        }
        lastBossState = bs;
        if (bs == BossArena.FightState.Fighting) { SetMood(Mood.Boss); return; }

        // combat / explore
        bool alerted = false;
        Vector3 pp = player != null ? player.transform.position : Vector3.zero;
        foreach (EnemyDetectionIndicator e in enemies)
        {
            if (e == null || !e.isActiveAndEnabled || e.IsDeadOrDisabled) continue;
            if (player != null && (e.transform.position - pp).sqrMagnitude > 40f * 40f) continue;
            // archers: in combat while one has a clear shot at you (their arc only shows when on screen)
            ArcherEnemy archer = e.GetComponent<ArcherEnemy>();
            if (archer != null ? !archer.CanSeePlayerNow : !e.IsAlerted) continue;
            alerted = true;
            break;
        }
        if (alerted)
        {
            lastAlert = Time.unscaledTime;
            if (!alarmRung) { alarmRung = true; GameAudio.Play2D("bell_toll", 0.8f); }
        }
        SetMood(Time.unscaledTime - lastAlert < CombatLinger ? Mood.Combat : Mood.Explore);
    }

    private void Scan()
    {
        nextScan = Time.unscaledTime + 0.75f;
        enemies.Clear();
        enemies.AddRange(FindObjectsByType<EnemyDetectionIndicator>(FindObjectsSortMode.None));
        arenas.Clear();
        arenas.AddRange(FindObjectsByType<BossArena>(FindObjectsSortMode.None));
        if (player == null || !player.gameObject.activeInHierarchy)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            player = p != null ? p.GetComponent<PlayerHealth>() : null;
        }
    }

    private float TargetVolume(Mood m)
    {
        if (bank == null) return 0f;
        float v = GameAudio.Volume(SoundCategory.Music);
        switch (m)
        {
            case Mood.Combat: return bank.combatMusicVolume * v;
            case Mood.Boss: return bank.bossMusicVolume * v;
            case Mood.Silent: case Mood.None: return 0f;
            default: return bank.musicVolume * v;
        }
    }

    private AudioClip ClipFor(Mood m)
    {
        if (bank == null) return null;
        switch (m)
        {
            case Mood.Menu: return bank.menuMusic;
            case Mood.Combat: return bank.combatMusic;
            case Mood.Boss: return bank.bossMusic;
            case Mood.Explore: return bank.exploreMusic;
            default: return null;
        }
    }

    private void SetMood(Mood m)
    {
        if (m == mood) return;
        if (mood == Mood.Explore && current != null && current.clip == ClipFor(Mood.Explore)) exploreTime = current.time;
        mood = m;
        AudioClip clip = ClipFor(m);
        if (clip == null) { current = null; return; }     // silent: everything fades out

        AudioSource next = current == a ? b : a;
        if (current != null && current.clip == clip) return;
        next.clip = clip;
        next.time = m == Mood.Explore ? Mathf.Repeat(exploreTime, clip.length - 0.1f) : 0f;
        next.volume = 0f;
        next.Play();
        current = next;
    }

    private void Fade(AudioSource s, float target)
    {
        if (s == null) return;
        s.volume = Mathf.MoveTowards(s.volume, target, Time.unscaledDeltaTime / FadeTime);
        if (s.volume <= 0.0001f && s != current && s.isPlaying) s.Stop();
    }
}
