using System.Collections.Generic;
using UnityEngine;

/// Game feel for fast blade combat: hitstop, slow-mo, camera shake and FOV kick, screen flash,
/// slash arcs, sparks, floating text and a combo counter. Everything is a static call: Juice.Impact(...).
/// Owns Time.timeScale only for hitstop/slow-mo, and never while Arcane Focus is active (Focus owns it then).
/// Sound lives in Sfx. shortcut: built in code with Shader.Find; a build needs the shaders in Always Included Shaders.
public class Juice : MonoBehaviour
{
    static Juice instance;

    [Header("Shake / FOV")]
    public float maxShakeOffset = 0.35f;   // world units of camera jitter at full trauma
    public float traumaDecay = 1.5f;       // trauma lost per real second
    public float fovReturn = 40f;          // FOV kick degrees recovered per real second

    [Header("Combo")]
    public float comboWindow = 2f;         // real seconds without a hit before the combo drops

    float hitstopLeft, slowLeft, slowScale = 1f;   // real seconds
    bool ownsTime;
    float trauma, fovKick, baseFov = -1f;
    Color flashColor; float flashLeft, flashTime;
    int combo; float comboLeft, comboPop;

    // ---------------- public API ----------------

    /// Camera offset to add every frame. Zero when calm.
    public static Vector3 ShakeOffset => instance ? instance.CurrentOffset() : Vector3.zero;
    public static int Combo => instance ? instance.combo : 0;

    /// hitstop: real seconds to freeze the game. shake: trauma added (0..1).
    public static void Impact(float hitstop, float shake)
    {
        Ensure();
        instance.hitstopLeft = Mathf.Max(instance.hitstopLeft, hitstop);
        instance.trauma = Mathf.Min(1f, instance.trauma + shake);
        instance.ApplyTime();
    }

    /// Slows the game to scale for realSeconds (after any hitstop). The strongest slow wins.
    public static void SlowMo(float scale, float realSeconds)
    {
        Ensure();
        if (instance.slowLeft <= 0f || scale < instance.slowScale) instance.slowScale = scale;
        instance.slowLeft = Mathf.Max(instance.slowLeft, realSeconds);
        instance.ApplyTime();
    }

    /// Full-screen flash that fades out over realSeconds.
    public static void ScreenFlash(Color color, float realSeconds)
    {
        Ensure();
        instance.flashColor = color; instance.flashTime = instance.flashLeft = realSeconds;
    }

    /// Widens the camera FOV by degrees, then eases back.
    public static void FovKick(float degrees) { Ensure(); instance.fovKick = Mathf.Max(instance.fovKick, degrees); }

    /// Counts a landed hit for the combo counter.
    public static void ComboHit()
    {
        Ensure();
        instance.combo++; instance.comboLeft = instance.comboWindow; instance.comboPop = 1f;
    }

    /// Burst of sparks at pos, thrown mostly along dir. Runs on scaled time, so it freezes during hitstop.
    public static void Sparks(Vector3 pos, Vector3 dir, Color color, int count = 8)
    {
        Ensure();
        var ps = instance.SparkSystem();
        for (int i = 0; i < count; i++)
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = dir * Random.Range(3f, 7f) + Random.insideUnitSphere * 4f,
                startColor = color,
                startSize = Random.Range(0.03f, 0.07f),   // thin: the streak length comes from speed
                startLifetime = Random.Range(0.2f, 0.45f),
            }, 1);
        if (count >= 4) Glow(pos, 0.12f * Mathf.Sqrt(count), color, 0.07f);   // a hot core where the sparks fly from
    }

    /// Puffs of dust or air that swell, drift and fade. dir zero = a ring kicked out sideways along the ground.
    public static void Dust(Vector3 pos, Vector3 dir, int count = 10, float size = 1f, Color? color = null)
    {
        Ensure();
        var ps = instance.DustSystem();
        Color c = color ?? new Color(0.5f, 0.46f, 0.42f, 0.75f);   // darker than the pale floor so it reads
        for (int i = 0; i < count; i++)
        {
            Vector3 v = dir.sqrMagnitude > 0.001f
                ? dir.normalized * Random.Range(2f, 6f) + Random.insideUnitSphere * 1.5f
                : Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(2f, 6f) + Vector3.up * Random.Range(0.2f, 1.2f);
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = pos + Vector3.up * 0.15f + Random.insideUnitSphere * 0.2f * size,
                velocity = v * size,
                startColor = c,
                startSize = Random.Range(0.4f, 0.9f) * size,
                startLifetime = Random.Range(0.45f, 0.9f),
                rotation = Random.Range(0f, 360f),
            }, 1);
        }
    }

    /// A flat ring on the ground that races out to radius and fades.
    public static void Shockwave(Vector3 pos, float radius, Color color, float life = 0.35f)
    {
        Ensure();
        instance.RingSystem().Emit(new ParticleSystem.EmitParams
        {
            position = pos + Vector3.up * 0.08f, startColor = color, startSize = radius * 2f, startLifetime = life,
        }, 1);
    }

    /// A bright flash of light (muzzle, clash, impact core) that blooms and vanishes.
    public static void Glow(Vector3 pos, float size, Color color, float life = 0.08f)
    {
        Ensure();
        instance.GlowSystem().Emit(new ParticleSystem.EmitParams
        {
            position = pos, startColor = color, startSize = size, startLifetime = life, rotation = Random.Range(0f, 360f),
        }, 1);
    }

    /// Blood: a spray of heavy droplets along dir plus splats on the ground below.
    /// intensity 1 = a normal cut; pass more for repeated cuts and kills.
    public static void Blood(Vector3 pos, Vector3 dir, float intensity = 1f)
    {
        Ensure();
        // one splat sound per burst of calls (a cut sprays both faces in the same frame)
        if (Time.unscaledTime - lastBloodSfx > 0.06f)
        {
            lastBloodSfx = Time.unscaledTime;
            Sfx.Play("blood_" + Random.Range(1, 4), pos, Mathf.Clamp(0.25f + intensity * 0.3f, 0.25f, 1f), 1f, 0.1f);
        }
        var ps = instance.BloodSystem();
        int drops = Mathf.RoundToInt(18 * intensity);
        for (int i = 0; i < drops; i++)
        {
            float dark = Random.Range(0.25f, 0.55f);
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = pos + Random.insideUnitSphere * 0.15f,
                velocity = dir * Random.Range(2f, 9f) * Mathf.Sqrt(intensity) + Random.insideUnitSphere * 2.5f + Vector3.up * 1.5f,
                startColor = new Color(dark, 0f, 0.02f),
                startSize = Random.Range(0.04f, 0.14f) * (Random.value < 0.15f ? 2.2f : 1f),  // a few fat drops
                startLifetime = Random.Range(0.5f, 1.1f),
            }, 1);
        }
        int splats = Mathf.Min(10, Mathf.FloorToInt(2f * intensity + Random.value)); // small drips leave a stain only sometimes
        for (int i = 0; i < splats; i++)
        {
            Vector3 throwTo = Vector3.ProjectOnPlane(dir, Vector3.up) * Random.Range(0f, 1.8f) * Mathf.Sqrt(intensity);
            Vector2 jitter = Random.insideUnitCircle * 0.8f;
            instance.Splat(pos + throwTo + new Vector3(jitter.x, 0f, jitter.y), Random.Range(0.35f, 1.1f) * Mathf.Min(1.6f, Mathf.Sqrt(intensity)));
        }
    }

    /// Floating text ("DOWN!", "SEVERED") that rises and fades.
    public static void Popup(Vector3 pos, string text, Color color, int size = 22)
    {
        Ensure();
        instance.popups.Add(new PopupText { pos = pos + Random.insideUnitSphere * 0.3f, text = text, color = color, size = size });
    }

    /// A blade arc in front of the attacker: a bright curved streak that thins and fades.
    /// Scaled time, so it hangs in the air during hitstop.
    public static void SlashArc(Vector3 center, Quaternion facing, float radius, Color color, float width = 0.25f, float roll = 35f)
    {
        Ensure();
        var go = new GameObject("SlashArc");
        go.transform.SetParent(instance.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = instance.LineMaterial();
        lr.textureMode = LineTextureMode.Stretch;   // the band texture's soft edges run across the width
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.useWorldSpace = true;
        lr.numCapVertices = 2;
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.6f, 1f), new Keyframe(1f, 0.1f));
        // random roll so consecutive slashes cut at different angles
        Quaternion rot = facing * Quaternion.Euler(0f, 0f, Random.Range(-roll, roll));
        const int n = 16;
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Lerp(-80f, 80f, i / (n - 1f)) * Mathf.Deg2Rad;
            lr.SetPosition(i, center + rot * new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a) - 0.5f) * radius);
        }
        instance.arcs.Add(new Arc { lr = lr, color = color, width = width });
    }

    // ---------------- internals ----------------

    static void Ensure() { if (!instance) new GameObject("Juice").AddComponent<Juice>(); }

    class PopupText { public Vector3 pos; public string text; public Color color; public int size; public float age; }
    class Arc { public LineRenderer lr; public Color color; public float width, age; }
    const float popupLife = 0.8f, arcLife = 0.18f;
    readonly List<PopupText> popups = new List<PopupText>();
    readonly List<Arc> arcs = new List<Arc>();
    ParticleSystem sparks, blood, dust, rings, glows;
    static float lastBloodSfx = -1f;
    Material lineMat, splatMat;
    readonly Queue<GameObject> splats = new Queue<GameObject>();
    const int maxSplats = 150;   // oldest stains are removed past this

    // A stain on whatever is below p (ground, wall top). Quad with a procedural blob texture.
    void Splat(Vector3 p, float size)
    {
        if (!Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore)) return;
        if (hit.collider.GetComponentInParent<EnemyFollow>() || hit.collider.GetComponentInParent<PlayerMovement>()) return;
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = "BloodSplat";
        Destroy(q.GetComponent<Collider>());
        q.GetComponent<Renderer>().sharedMaterial = SplatMaterial();
        q.transform.SetPositionAndRotation(hit.point + hit.normal * (0.005f + splats.Count * 0.00005f),   // tiny lift so stains do not z-fight
            Quaternion.LookRotation(-hit.normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
        q.transform.localScale = new Vector3(size * Random.Range(0.8f, 1.4f), size, 1f);  // slightly stretched
        splats.Enqueue(q);
        while (splats.Count > maxSplats) { var old = splats.Dequeue(); if (old) Destroy(old); }
    }

    Material SplatMaterial()
    {
        if (splatMat) return splatMat;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float seed = Random.value * 100f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                Vector2 d = new Vector2(x - n / 2f, y - n / 2f) / (n / 2f);
                float ang = Mathf.Atan2(d.y, d.x);
                float edge = 0.55f + 0.3f * Mathf.PerlinNoise(seed + Mathf.Cos(ang) * 2f, seed + Mathf.Sin(ang) * 2f); // ragged rim
                float a = Mathf.Clamp01((edge - d.magnitude) * 8f);
                float shade = 0.75f + 0.25f * Mathf.PerlinNoise(x * 0.15f + seed, y * 0.15f);                     // wet, uneven colour
                tex.SetPixel(x, y, new Color(shade, shade, shade, a));
            }
        tex.Apply();
        splatMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, color = new Color(0.32f, 0.01f, 0.02f, 0.92f) };
        return splatMat;
    }

    ParticleSystem BloodSystem()
    {
        if (blood) return blood;
        blood = MakeParticles("Blood", 2.2f, SoftTexture(t => t < 0.75f ? 1f : (1f - t) * 4f), false, Color.white, Shrink);
        return blood;
    }
    GUIStyle popupStyle, comboStyle;

    void Awake() { instance = this; }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (ownsTime && !ArcaneFocus.Active) { Time.timeScale = 1f; Time.fixedDeltaTime = 0.02f; }
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (hitstopLeft > 0f) hitstopLeft -= dt;
        else if (slowLeft > 0f) slowLeft -= dt;   // slow-mo waits for the freeze to finish
        ApplyTime();

        trauma = Mathf.Max(0f, trauma - traumaDecay * dt);
        flashLeft = Mathf.Max(0f, flashLeft - dt);
        comboPop = Mathf.Max(0f, comboPop - dt * 4f);
        if (combo > 0 && (comboLeft -= dt) <= 0f) combo = 0;

        foreach (var p in popups) p.age += dt;
        popups.RemoveAll(p => p.age >= popupLife);

        foreach (var a in arcs)
        {
            a.age += Time.deltaTime;
            float k = 1f - a.age / arcLife;
            a.lr.widthMultiplier = a.width * Mathf.Max(0f, k);
            a.lr.startColor = a.lr.endColor = new Color(a.color.r, a.color.g, a.color.b, Mathf.Max(0f, k));
        }
        arcs.RemoveAll(a => { if (a.age < arcLife) return false; if (a.lr) Destroy(a.lr.gameObject); return true; });
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (!cam) return;
        if (baseFov < 0f) baseFov = cam.fieldOfView;
        fovKick = Mathf.MoveTowards(fovKick, 0f, fovReturn * Time.unscaledDeltaTime);
        cam.fieldOfView = baseFov + fovKick;
    }

    // Hitstop beats slow-mo beats normal. Hands time back exactly once when both run out.
    void ApplyTime()
    {
        if (ArcaneFocus.Active) { ownsTime = false; return; }
        if (hitstopLeft > 0f) { Time.timeScale = 0f; ownsTime = true; }
        else if (slowLeft > 0f) { Time.timeScale = slowScale; Time.fixedDeltaTime = 0.02f * slowScale; ownsTime = true; }
        else if (ownsTime) { Time.timeScale = 1f; Time.fixedDeltaTime = 0.02f; ownsTime = false; slowScale = 1f; }
    }

    Vector3 CurrentOffset()
    {
        float s = trauma * trauma * maxShakeOffset; // squared: small shakes stay small
        return s > 0f ? Random.insideUnitSphere * s : Vector3.zero;
    }

    // alpha-blended (additive vanishes on the pale floor), HDR-bright so slashes bloom; the vertex colour tints it
    Material LineMaterial()
    {
        if (!lineMat) lineMat = ParticleMaterial(BandTexture(), false, new Color(1.8f, 1.8f, 1.8f));
        return lineMat;
    }

    static readonly AnimationCurve Shrink = AnimationCurve.Linear(0f, 1f, 1f, 0f);
    static readonly AnimationCurve Swell = new AnimationCurve(new Keyframe(0f, 0.4f, 3f, 3f), new Keyframe(1f, 1.3f, 0f, 0f));
    static readonly AnimationCurve Burst = new AnimationCurve(new Keyframe(0f, 0f, 6f, 6f), new Keyframe(1f, 1f, 0f, 0f));

    ParticleSystem SparkSystem()
    {
        if (sparks) return sparks;
        var dot = SoftTexture(t => Mathf.Pow(1f - t, 1.5f));
        sparks = MakeParticles("Sparks", 1.5f, dot, false, new Color(2.5f, 2.5f, 2.5f), Shrink, ParticleSystemRenderMode.Stretch, drag: 2f);
        return sparks;
    }
    ParticleSystem DustSystem() => dust ? dust : dust = MakeParticles("Dust", -0.05f, SoftTexture(t => Mathf.Pow(1f - t, 2f)), false, Color.white, Swell, fade: true, drag: 5f);
    ParticleSystem RingSystem() => rings ? rings : rings = MakeParticles("Shockwaves", 0f, SoftTexture(t => Mathf.Exp(-Mathf.Pow((t - 0.85f) / 0.07f, 2f))), false, Color.white, Burst, ParticleSystemRenderMode.HorizontalBillboard, fade: true);
    ParticleSystem GlowSystem() => glows ? glows : glows = MakeParticles("Glows", 0f, SoftTexture(t => Mathf.Pow(1f - t, 3f)), true, new Color(4f, 4f, 4f), Burst, fade: true);

    // radial alpha from profile(t), t = 0 centre .. 1 rim
    static Texture2D SoftTexture(System.Func<float, float> profile)
    {
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float t = new Vector2(x + 0.5f - n / 2f, y + 0.5f - n / 2f).magnitude / (n / 2f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, t >= 1f ? 0f : Mathf.Clamp01(profile(t))));
            }
        tex.Apply();
        return tex;
    }

    // across the width: transparent edges, hot core
    static Texture2D BandTexture()
    {
        const int n = 32;
        var tex = new Texture2D(4, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
        {
            float a = Mathf.Pow(1f - Mathf.Abs(y / (n - 1f) * 2f - 1f), 1.6f);
            for (int x = 0; x < 4; x++) tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        return tex;
    }

    // URP particle shader set up as transparent (alpha or additive). tint may be HDR so bloom picks it up.
    static Material ParticleMaterial(Texture2D tex, bool additive, Color tint)
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!sh) return new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, color = tint };
        var m = new Material(sh);
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", tint);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return m;
    }

    // Emit-only particle system: no emission of its own; size follows sizeCurve, fade drops alpha to 0 over life.
    ParticleSystem MakeParticles(string name, float gravity, Texture2D tex, bool additive, Color tint, AnimationCurve sizeCurve,
        ParticleSystemRenderMode mode = ParticleSystemRenderMode.Billboard, bool fade = false, float drag = 0f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.maxParticles = 3000;
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var sol = ps.sizeOverLifetime; sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);
        if (fade)
        {
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }
        if (drag > 0f) { var lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.drag = drag; }
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = mode;
        if (mode == ParticleSystemRenderMode.Stretch) { r.velocityScale = 0.06f; r.lengthScale = 1f; }
        r.maxParticleSize = 4f;   // rings and flashes may fill the screen up close
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sharedMaterial = ParticleMaterial(tex, additive, tint);
        ps.Play();
        return ps;
    }

    void OnGUI()
    {
        if (flashLeft > 0f)
        {
            GUI.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashColor.a * flashLeft / flashTime);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        if (combo >= 2)
        {
            comboStyle ??= new GUIStyle(GUI.skin.label) { font = Hud.Font, alignment = TextAnchor.MiddleRight };
            comboStyle.fontSize = Mathf.RoundToInt(42 * (1f + 0.35f * comboPop));
            var r = new Rect(Screen.width - 330, Screen.height * 0.3f, 300, 60);
            float alpha = Mathf.Clamp01(comboLeft / 0.5f);   // fades in the last half second
            comboStyle.normal.textColor = new Color(0f, 0f, 0f, alpha);
            GUI.Label(new Rect(r.x + 3, r.y + 3, r.width, r.height), $"{combo} HITS", comboStyle);
            float heat = Mathf.Clamp01(combo / 25f);
            comboStyle.normal.textColor = new Color(Mathf.Lerp(0.95f, 0.75f, heat), Mathf.Lerp(0.95f, 0.05f, heat), Mathf.Lerp(0.95f, 0.05f, heat), alpha); // white -> crimson as it grows
            GUI.Label(r, $"{combo} HITS", comboStyle);
        }

        var cam = Camera.main;
        if (!cam || popups.Count == 0) return;
        popupStyle ??= new GUIStyle(GUI.skin.label) { font = Hud.Font, alignment = TextAnchor.MiddleCenter };
        foreach (var p in popups)
        {
            float k = p.age / popupLife;
            Vector3 s = cam.WorldToScreenPoint(p.pos + Vector3.up * (1.5f * k));
            if (s.z < 0f) continue;
            popupStyle.fontSize = Mathf.RoundToInt(p.size * (1f + 0.4f * Mathf.Max(0f, 1f - k * 5f))); // pops big, then settles
            var r = new Rect(s.x - 100, Screen.height - s.y - 20, 200, 40);
            popupStyle.normal.textColor = new Color(0f, 0f, 0f, 1f - k);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), p.text, popupStyle);
            popupStyle.normal.textColor = new Color(p.color.r, p.color.g, p.color.b, 1f - k);
            GUI.Label(r, p.text, popupStyle);
        }
    }
}
