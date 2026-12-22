using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

/// One-shot sound effects. Clips are Assets/Resources/Sfx/NAME.wav
/// (made by Tools/sfx.js; drop a real recording with the same name over it to replace one).
///   Sfx.Play("hit", pos)   3D: panned and fading with distance from the AudioListener (the camera)
///   Sfx.Play2D("focus_enter")   flat, for sounds that belong to no place (blade-mode on/off)
///   Sfx.PlayUI("ui_click")   flat, on the UI mixer group (menus, HUD)
/// Levels: Assets/Resources/Audio/MainMixer.mixer with groups "SFX" and "UI" under Master.
/// Without that mixer everything plays straight to the listener, as before.
public class Sfx : MonoBehaviour
{
    // full volume inside minDistance (covers the camera-to-player gap), fades out toward maxDistance
    const float MinDistance = 6f, MaxDistance = 60f;
    const int Voices = 16;
    const float VolumeJitter = 0.1f;   // +-10%: with the pitch jitter, repeats never sound identical

    const float MasterVolume = 0.3f;   // the whole game's loudness: 1 = clips at full level (painful)
    // recorded far hotter than the rest and often stacked in one hit: played at half
    static readonly HashSet<string> loud = new() { "hurt", "slam", "hit_heavy", "hit", "stagger", "death", "parry", "dash_air", "metal_hit", "land" };

    static Sfx instance;
    static readonly Dictionary<string, AudioClip> clips = new();
    static AudioMixerGroup sfxGroup, uiGroup;
    AudioSource[] voices;

    /// pitchJitter: random +-fraction so repeats do not sound like a machine gun.
    public static void Play(string name, Vector3 at, float volume = 1f, float pitch = 1f, float pitchJitter = 0.06f)
        => Fire(name, at, 1f, volume, pitch, pitchJitter, false);

    public static void Play2D(string name, float volume = 1f, float pitch = 1f, float pitchJitter = 0.06f)
        => Fire(name, Vector3.zero, 0f, volume, pitch, pitchJitter, false);

    /// Menu and HUD sounds: flat, small pitch jitter, routed to the UI group. Plays while the game is paused.
    public static void PlayUI(string name, float volume = 1f)
        => Fire(name, Vector3.zero, 0f, volume, 1f, 0.03f, true);

    static void Fire(string name, Vector3 at, float blend, float volume, float pitch, float pitchJitter, bool ui)
    {
        if (!clips.TryGetValue(name, out var clip))
        {
            clip = clips[name] = Resources.Load<AudioClip>("Sfx/" + name);
            if (!clip) Debug.LogWarning($"[Sfx] missing Resources/Sfx/{name}");
        }
        if (!clip) return;
        if (!instance) instance = new GameObject("Sfx").AddComponent<Sfx>();
        // each voice has its own object, so moving it only moves the sound it is about to play
        var v = instance.FreeVoice();
        v.transform.position = at;
        v.spatialBlend = blend;
        v.outputAudioMixerGroup = ui ? uiGroup : sfxGroup;
        v.ignoreListenerPause = ui;
        v.clip = clip;
        v.volume = volume * MasterVolume * (loud.Contains(name) ? 0.5f : 1f) * (1f + Random.Range(-VolumeJitter, VolumeJitter));
        v.pitch = pitch * (1f + Random.Range(-pitchJitter, pitchJitter));
        v.Play();
    }

    // A silent voice, or (all busy) the one closest to its end: rapid fire must not cut longer sounds short.
    AudioSource FreeVoice()
    {
        AudioSource best = null; float bestLeft = float.MaxValue;
        foreach (var v in voices)
        {
            if (!v.isPlaying) return v;
            float left = (v.clip.length - v.time) / Mathf.Max(0.01f, v.pitch);
            if (left < bestLeft) { best = v; bestLeft = left; }
        }
        return best;
    }

    void Awake()
    {
        DontDestroyOnLoad(gameObject);   // sounds ring out across scene changes (menu confirm, restart)
        var mixer = Resources.Load<AudioMixer>("Audio/MainMixer");
        if (mixer)
        {
            sfxGroup = Group(mixer, "SFX");
            uiGroup = Group(mixer, "UI");
        }
        voices = new AudioSource[Voices];
        for (int i = 0; i < Voices; i++)
        {
            var v = voices[i] = new GameObject("Voice" + i).AddComponent<AudioSource>();
            v.transform.SetParent(transform);
            v.playOnAwake = false;
            v.rolloffMode = AudioRolloffMode.Logarithmic;
            v.minDistance = MinDistance;
            v.maxDistance = MaxDistance;
            v.dopplerLevel = 0f;   // slow-mo and dashes would bend the pitch
        }
    }

    static AudioMixerGroup Group(AudioMixer mixer, string name)
    {
        var g = mixer.FindMatchingGroups(name);
        if (g.Length == 0) Debug.LogWarning($"[Sfx] MainMixer has no group '{name}': those sounds go to Master");
        return g.Length > 0 ? g[0] : null;
    }
}
