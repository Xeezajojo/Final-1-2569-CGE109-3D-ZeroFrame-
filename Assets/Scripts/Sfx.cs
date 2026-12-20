using System.Collections.Generic;
using UnityEngine;

/// One-shot sound effects. Clips are Assets/Resources/Sfx/NAME.wav
/// (made by Tools/sfx.js; drop a real recording with the same name over it to replace one).
///   Sfx.Play("hit", pos)   3D: panned and fading with distance from the AudioListener (the camera)
///   Sfx.Play2D("focus_enter")   flat, for sounds that belong to no place (blade-mode on/off)
public class Sfx : MonoBehaviour
{
    // full volume inside minDistance (covers the camera-to-player gap), fades out toward maxDistance
    const float MinDistance = 6f, MaxDistance = 60f;
    const int Voices = 16;

    static Sfx instance;
    static readonly Dictionary<string, AudioClip> clips = new();
    AudioSource[] voices;
    int next;

    /// pitchJitter: random +-fraction so repeats do not sound like a machine gun.
    public static void Play(string name, Vector3 at, float volume = 1f, float pitch = 1f, float pitchJitter = 0.06f)
        => Fire(name, at, 1f, volume, pitch, pitchJitter);

    public static void Play2D(string name, float volume = 1f, float pitch = 1f, float pitchJitter = 0.06f)
        => Fire(name, Vector3.zero, 0f, volume, pitch, pitchJitter);

    static void Fire(string name, Vector3 at, float blend, float volume, float pitch, float pitchJitter)
    {
        if (!clips.TryGetValue(name, out var clip))
        {
            clip = clips[name] = Resources.Load<AudioClip>("Sfx/" + name);
            if (!clip) Debug.LogWarning($"[Sfx] missing Resources/Sfx/{name}");
        }
        if (!clip) return;
        if (!instance) instance = new GameObject("Sfx").AddComponent<Sfx>();
        // round-robin: each voice has its own object, so moving it only moves the sound it is about to play
        var v = instance.voices[instance.next = (instance.next + 1) % Voices];
        v.transform.position = at;
        v.spatialBlend = blend;
        v.clip = clip;
        v.volume = volume;
        v.pitch = pitch * (1f + Random.Range(-pitchJitter, pitchJitter));
        v.Play();
    }

    void Awake()
    {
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
}
