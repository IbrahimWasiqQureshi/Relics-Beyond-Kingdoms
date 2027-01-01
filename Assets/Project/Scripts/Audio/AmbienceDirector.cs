using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
// AmbienceDirector  =  the sound of the place itself
//
//  - a flat background bed (wind, distant birds) under everything
//  - a crackling fire loop on every wall torch / brazier / campfire
//    (only the closest few actually play, so 26 torches cost nothing)
//
// Created automatically in gameplay scenes (not the main menu).
// Clips and volumes: SoundBank ("torch_loop", ambienceBed).
// =====================================================================

public class AmbienceDirector : MonoBehaviour
{
    [Tooltip("Object names that count as a burning fire source.")]
    public string[] fireNames = { "firetorch", "torch", "brazier", "campfire", "bonfire" };
    [Tooltip("At most this many fire loops play at once (the closest ones).")]
    public int maxFires = 8;

    private AudioSource bed;
    private readonly List<AudioSource> fires = new List<AudioSource>();
    private float nextCull;
    private Transform listener;
    private SoundBank bank;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        SceneManager.sceneLoaded += OnLoaded;
        OnLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnLoaded(Scene s, LoadSceneMode m)
    {
        if (s.name.ToLowerInvariant().Contains("menu")) return;
        if (FindFirstObjectByType<AmbienceDirector>() != null) return;
        new GameObject("Ambience Director").AddComponent<AmbienceDirector>();
    }

    private void Start()
    {
        bank = Resources.Load<SoundBank>("Audio/SoundBank");
        if (bank != null && bank.ambienceBed != null)
        {
            bed = gameObject.AddComponent<AudioSource>();
            bed.clip = bank.ambienceBed;
            bed.loop = true;
            bed.spatialBlend = 0f;
            bed.priority = 64;
            bed.volume = bank.ambienceBedVolume * GameAudio.Volume(SoundCategory.Ambience);
            bed.time = Random.Range(0f, bed.clip.length * 0.8f);
            bed.Play();
        }

        // fire loops on burning props
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (!IsFire(t)) continue;
            AudioSource s = GameAudio.Loop("torch_loop", t);
            if (s != null) { s.Stop(); fires.Add(s); }
        }
    }

    private bool IsFire(Transform t)
    {
        if (t.GetComponent<Renderer>() == null && t.GetComponent<Light>() == null) return false;
        if (t.parent != null && IsFireName(t.parent.name)) return false;     // one loop per torch, not per part
        return IsFireName(t.name);
    }

    private bool IsFireName(string n)
    {
        n = n.ToLowerInvariant();
        foreach (string f in fireNames) if (n.Contains(f)) return true;
        return false;
    }

    private void Update()
    {
        if (bed != null)
        {
            if (bank != null) bed.volume = bank.ambienceBedVolume * GameAudio.Volume(SoundCategory.Ambience);
        }

        if (Time.unscaledTime < nextCull || fires.Count == 0) return;
        nextCull = Time.unscaledTime + 0.5f;
        if (listener == null)
        {
            AudioListener l = FindFirstObjectByType<AudioListener>();
            if (l == null) return;
            listener = l.transform;
        }

        // keep only the closest fires playing
        fires.RemoveAll(f => f == null);
        Vector3 p = listener.position;
        fires.Sort((x, y) => (x.transform.position - p).sqrMagnitude.CompareTo((y.transform.position - p).sqrMagnitude));
        for (int i = 0; i < fires.Count; i++)
        {
            bool on = i < maxFires && (fires[i].transform.position - p).sqrMagnitude < fires[i].maxDistance * fires[i].maxDistance;
            if (fires[i].isPlaying != on)
            {
                if (on) { fires[i].time = Random.Range(0f, fires[i].clip.length * 0.9f); fires[i].Play(); }
                else fires[i].Stop();
            }
        }
    }
}
