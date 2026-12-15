using UnityEngine;

/// Game feel: hitstop (a short freeze on impact) and camera shake. Call Juice.Impact(...) on a hit.
/// shortcut: shake is camera-only, no per-hit sound or particles yet.
public class Juice : MonoBehaviour
{
    static Juice instance;

    public float maxShakeOffset = 0.35f;   // world units of camera jitter at full trauma
    public float traumaDecay = 1.5f;       // trauma lost per real second

    float hitstopLeft;   // real seconds left frozen
    float trauma;        // 0..1 shake strength

    /// Camera offset to add every frame. Zero when calm.
    public static Vector3 ShakeOffset => instance ? instance.CurrentOffset() : Vector3.zero;

    /// hitstop: real seconds to freeze the game. shake: trauma added (0..1).
    public static void Impact(float hitstop, float shake)
    {
        if (!instance) new GameObject("Juice").AddComponent<Juice>();
        instance.hitstopLeft = Mathf.Max(instance.hitstopLeft, hitstop);
        instance.trauma = Mathf.Min(1f, instance.trauma + shake);
        // Arcane Focus owns Time.timeScale; do not fight it
        if (hitstop > 0f && !ArcaneFocus.Active) Time.timeScale = 0f;
    }

    void Awake() { instance = this; }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (hitstopLeft > 0f && !ArcaneFocus.Active) Time.timeScale = 1f;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (hitstopLeft > 0f && (hitstopLeft -= dt) <= 0f && !ArcaneFocus.Active) Time.timeScale = 1f;
        trauma = Mathf.Max(0f, trauma - traumaDecay * dt);
    }

    Vector3 CurrentOffset()
    {
        float s = trauma * trauma * maxShakeOffset; // squared: small shakes stay small
        return s > 0f ? Random.insideUnitSphere * s : Vector3.zero;
    }
}
