using UnityEngine;
using UnityEngine.InputSystem;

/// Arcane Focus (free cut), per GDD 3.2: hold Q / left trigger to slow time to 5% and zoom the camera.
/// Drag a line with the mouse (or right stick) and release to slice (left mouse / right trigger).
/// Each slice costs Mana. Enemies the line passes through are cut: weak or stunned ones are killed,
/// the rest take sliceDamage. Weak ones are cut apart for real by MeshSlicer.
public class ArcaneFocus : MonoBehaviour
{
    public static bool Active { get; private set; }

    [Header("Focus")]
    public float timeScale = 0.05f;
    public float maxMana = 60f;
    public float manaCost = 10f;
    [Tooltip("Mana per real second while Focus is held, so it runs out even without cutting.")] public float manaDrain = 15f;
    [Tooltip("Mana per second outside Focus. 0 = only hits fill it.")] public float manaRegen = 0f;
    [Tooltip("Mana per enemy hit by a normal attack (heavy and finisher give double). Focus opens only when the bar is full.")] public float manaPerHit = 4f;

    [Header("Cut")]
    [Tooltip("How close (screen pixels) the line must pass to an enemy's body to cut it.")] public float cutTolerance = 45f;
    public float minCutLength = 30f;
    [Tooltip("Blade reach (m, flat distance from the player). Enemies and pieces farther away are not cut.")] public float maxRange = 4f;
    [Range(0f, 1f)] public float weakHp = 0.3f;   // HP at or below this fraction counts as weak
    public int sliceDamage = 10;
    [Tooltip("Max degrees the body turns toward the direction of a cut.")] public float faceTurn = 35f;
    public float pieceForce = 3f;                 // how hard the cut pieces fly apart
    public float stickSpeed = 900f;               // virtual cursor speed on the right stick (px/s)

    [Header("Debug")]
    public bool showDebug = false;

    public float Mana { get; private set; }

    Vector2 cursor, start, lastA, lastB;
    bool dragging;
    float flashUntil;
    int cutStreak;   // cuts that hit something during this Focus: each one bleeds harder

    [Header("Gore")]
    [Tooltip("Extra blood per consecutive cut in one Focus (0.3 = +30% each).")] public float bloodPerCut = 0.3f;
    public float maxBlood = 5f;
    float BloodLevel => Mathf.Min(maxBlood, 1f + cutStreak * bloodPerCut);

    [Header("Swing")]
    [Tooltip("Seconds (real time) the sword arm takes to sweep along the drawn line.")] public float swingTime = 0.12f;
    [Tooltip("Seconds (real time) the arm stays pointed at the end of the cut before the clip takes over again.")] public float swingHold = 0.3f;

    Animator anim;
    Transform arm, hand;      // RightArm / RightHand bones: the arm is turned so the hand follows the cut
    Vector3 swingFrom, swingTo;
    float swingStart = -10f;
    int swings;
    AnimatorUpdateMode animMode;   // the Animator's own mode, restored after a swing

    void Awake()
    {
        Mana = 0f;   // earned by hitting
        anim = GetComponentInChildren<Animator>();
        if (anim) animMode = anim.updateMode;
        if (anim)
            foreach (var t in anim.GetComponentsInChildren<Transform>())
                if (t.name.EndsWith("RightArm")) arm = t; else if (t.name.EndsWith("RightHand")) hand = t;
        if (!arm || !hand) Debug.LogWarning("[Focus] no RightArm/RightHand bones: the arm will not follow cuts", this);
    }

    // After the Animator posed the body: sweep the sword arm from where the drag began to where it ended,
    // hold, then hand the arm back to the clip.
    void LateUpdate()
    {
        float t = Time.unscaledTime - swingStart, end = swingTime + swingHold;
        if (t > end + 0.15f)
        {
            if (anim && anim.updateMode != animMode) anim.updateMode = animMode;
            return;
        }
        if (!arm || !hand) return;
        float w = t < end ? 1f : 1f - (t - end) / 0.15f;   // full while swinging and holding, then fades out
        Vector3 target = Vector3.Lerp(swingFrom, swingTo, Mathf.SmoothStep(0f, 1f, t / swingTime));
        Quaternion turn = Quaternion.FromToRotation(hand.position - arm.position, target - arm.position);
        arm.rotation = Quaternion.Slerp(Quaternion.identity, turn, w) * arm.rotation;
    }

    void OnDisable() { Exit(); }

    /// Normal attacks fill the bar; nothing is gained while Focus is open.
    public void Gain(float amount) { if (!Active) Mana = Mathf.Min(maxMana, Mana + amount); }

    /// Full bar at once (the boss just died: time to cut its wreck apart).
    public void Refill() => Mana = maxMana;

    void Update()
    {
        var kb = Keyboard.current; var ms = Mouse.current; var gp = Gamepad.current;
        bool held = (kb != null && kb.qKey.isPressed) || (gp != null && gp.leftTrigger.isPressed);

        // a fresh press is needed to enter: holding Q after it ran dry must not flicker back in on every bit of regen
        bool pressed = (kb != null && kb.qKey.wasPressedThisFrame) || (gp != null && gp.leftTrigger.wasPressedThisFrame);
        if (pressed && !Active && Mana >= maxMana) Enter();
        if (Active) Mana = Mathf.Max(0f, Mana - manaDrain * Time.unscaledDeltaTime);   // real time: game time is at 5%
        if (Active && (!held || Mana <= 0f)) Exit();
        if (!Active) { Mana = Mathf.Min(maxMana, Mana + manaRegen * Time.deltaTime); return; }

        // virtual cursor (the real one is locked by the camera)
        Vector2 d = (ms != null ? ms.delta.ReadValue() : Vector2.zero)
                  + (gp != null ? gp.rightStick.ReadValue() * stickSpeed * Time.unscaledDeltaTime : Vector2.zero);
        cursor = new Vector2(Mathf.Clamp(cursor.x + d.x, 0, Screen.width), Mathf.Clamp(cursor.y + d.y, 0, Screen.height));

        bool down = (ms != null && ms.leftButton.wasPressedThisFrame) || (gp != null && gp.rightTrigger.wasPressedThisFrame);
        bool up = (ms != null && ms.leftButton.wasReleasedThisFrame) || (gp != null && gp.rightTrigger.wasReleasedThisFrame);
        if (down) { start = cursor; dragging = true; }
        if (up && dragging)
        {
            dragging = false;
            if (Vector2.Distance(start, cursor) >= minCutLength) Slice(start, cursor);
            else Debug.Log("[Focus] cut too short, ignored", this);
        }
    }

    void Enter()
    {
        Active = true; dragging = false; cutStreak = 0;
        var m = GetComponent<PlayerMovement>(); if (m) m.focusFace = Vector3.zero;   // no lean until the first cut
        cursor = new Vector2(Screen.width, Screen.height) * 0.5f;
        Time.timeScale = timeScale;
        Time.fixedDeltaTime = 0.02f * timeScale;
        Sfx.Play2D("focus_enter", 1f, 1f, 0f);
        Debug.Log($"[Focus] ENTER  mana={Mana:F0}", this);
    }

    void Exit()
    {
        if (!Active) return;
        Active = false; dragging = false;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = 0.02f;
        Sfx.Play2D("focus_exit", 1f, 1f, 0f);
        Debug.Log("[Focus] EXIT", this);
    }

    void Slice(Vector2 a, Vector2 b)
    {
        Mana -= Mathf.Min(manaCost, Mana);
        lastA = a; lastB = b; flashUntil = Time.unscaledTime + 0.5f;

        var cam = Camera.main;
        if (!cam) return;
        // 3D cut plane: through the camera and the two ends of the line drawn on screen
        Vector3 o = cam.transform.position;
        // the body turns a little toward where the cut went: swipe left -> lean left (up to faceTurn degrees)
        var mover = GetComponent<PlayerMovement>();
        if (mover)
        {
            Vector3 camFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            float yaw = Mathf.Clamp((b.x - a.x) / Screen.width * 2f, -1f, 1f) * faceTurn;
            mover.focusFace = Quaternion.Euler(0f, yaw, 0f) * camFwd;
        }
        var plane = new Plane(o, o + cam.ScreenPointToRay(a).direction, o + cam.ScreenPointToRay(b).direction);
        // same slash arc as a normal attack, swept forward inside the cut plane: from the camera it lies
        // exactly on the drawn line, and it bulges away from the player like a real swing
        float depth = Vector3.Distance(o, transform.position) + 1f;
        Vector3 pa = cam.ScreenPointToRay(a).GetPoint(depth), pb = cam.ScreenPointToRay(b).GetPoint(depth);
        Vector3 up = plane.normal, fwd = Vector3.ProjectOnPlane(cam.transform.forward, up).normalized;
        if (Vector3.Dot(Vector3.Cross(up, fwd), pb - pa) < 0f) up = -up;   // arc runs from where the drag started
        float radius = Mathf.Max(1.5f, Vector3.Distance(pa, pb) * 0.5f);
        Juice.SlashArc((pa + pb) * 0.5f, Quaternion.LookRotation(fwd, up), radius, Color.white, 0.3f, 0f);
        // swing: an attack clip on the upper body, played in real time so it is not frozen by the slow-mo,
        // and the arm pulled along the drawn line (LateUpdate)
        swingFrom = pa; swingTo = pb; swingStart = Time.unscaledTime;
        if (anim)
        {
            anim.updateMode = AnimatorUpdateMode.UnscaledTime;
            anim.CrossFadeInFixedTime("Attack" + (swings++ % 4 + 1), 0.03f, 1, 0f);
        }
        Sfx.Play("slice", transform.position, 1f, 1f, 0.12f);
        int cut = 0;
        // pieces first: pieces that enemies break into during this slice must not be cut in the same slice
        foreach (var p in FindObjectsByType<SlicePiece>())
        {
            var r = p.GetComponent<MeshRenderer>(); var mf = p.GetComponent<MeshFilter>();
            if (!r || !mf.sharedMesh || !InReach(r.bounds.center) || !HitsPoint(cam, r.bounds.center, a, b) || !Crosses(plane, r.bounds)) continue;
            cut++;
            Bleed(r.bounds.center, plane, 0.6f);   // re-cutting a piece
            MeshSlicer.Spawn(mf.sharedMesh, mf.transform.localToWorldMatrix, r.sharedMaterial, plane, pieceForce);
            Destroy(p.gameObject);
        }
        foreach (var c in FindObjectsByType<SliceCorpse>())
        {
            var rs = c.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) continue;
            Bounds bb = rs[0].bounds; foreach (var r in rs) bb.Encapsulate(r.bounds);
            Vector3 half = Vector3.up * bb.extents.y * 0.5f;   // a lying body: center, upper and lower half
            bool onLine = HitsPoint(cam, bb.center, a, b) || HitsPoint(cam, bb.center + half, a, b) || HitsPoint(cam, bb.center - half, a, b);
            if (!InReach(bb.center) || !onLine || !CutApart(c.transform, plane)) continue;
            cut++;
            Sfx.Play("sever", bb.center);
            Bleed(bb.center, plane, 3f);
            Juice.Popup(bb.center + Vector3.up * 1.5f, "SEVERED", new Color(0.8f, 0.05f, 0.05f), 34);
            Juice.Impact(0f, 0.6f);
            Juice.ComboHit();
            Debug.Log("[Focus] cut the boss's corpse apart", this);
            Destroy(c.gameObject);
        }
        foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None))
        {
            if (!InReach(e.transform.position) || !HitsBody(cam, e.transform.position, a, b)) continue;
            cut++;
            bool weak = e.IsStunned || e.HpRatio <= weakHp;
            bool severed = weak && e.CanSever && Sever(e, plane);
            Sfx.Play(severed ? "sever" : "hit_heavy", e.transform.position);
            Debug.Log($"[Focus] cut '{e.name}' ({(severed ? "sliced apart" : "damaged")})", this);
            if (!severed)
            {
                Vector3 at = e.transform.position + Vector3.up * e.transform.localScale.y;
                Bleed(at, plane, 1f);
                e.TakeHit(sliceDamage);
            }
        }
        if (cut > 0) cutStreak++;
        Debug.Log($"[Focus] slice: {cut} enemies, mana={Mana:F0}", this);
    }

    // Blood sprays out of both faces of the cut, harder with every consecutive cut in this Focus.
    void Bleed(Vector3 at, Plane plane, float amount)
    {
        float k = amount * BloodLevel;
        Juice.Blood(at, plane.normal, k * 0.5f);
        Juice.Blood(at, -plane.normal, k * 0.5f);
    }

    /// Cuts every mesh of the enemy along the plane, spawns the pieces and removes the enemy.
    /// False if the plane misses the enemy's body (the screen-line test is only approximate).
    bool Sever(EnemyFollow e, Plane plane)
    {
        if (!CutApart(e.transform, plane)) return false;
        Vector3 c = e.transform.position + Vector3.up;
        Bleed(c, plane, 3f);   // the big spray: both sides of the cut
        Juice.Blood(c, Vector3.up, 2f);
        Juice.Popup(c + Vector3.up, "SEVERED", new Color(0.8f, 0.05f, 0.05f), 34);
        Juice.ScreenFlash(new Color(0.5f, 0f, 0f, 0.35f), 0.2f);
        Juice.Impact(0f, 0.6f);   // shake only: Focus owns time here
        Juice.ComboHit();
        e.noRagdoll = true;
        e.Kill();
        return true;
    }

    /// Cuts every mesh under root along the plane into pieces (the caller removes root).
    /// False if the plane misses every renderer (the screen-line test is only approximate).
    bool CutApart(Transform root, Plane plane)
    {
        bool crosses = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>()) if (Crosses(plane, r.bounds)) crosses = true;
        if (!crosses) return false;

        bool cutAny = false;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            if (mf.TryGetComponent(out Renderer r))
            {
                MeshSlicer.Spawn(mf.sharedMesh, mf.transform.localToWorldMatrix, r.sharedMaterial, plane, pieceForce);
                cutAny = true;
            }

        // skinned models: each side keeps its bones and falls as its own ragdoll
        // (false = mesh not Read/Write: then nothing was cut and the enemy must not just vanish)
        return SkinSlicer.Cut(root, plane, pieceForce) || cutAny;
    }

    // The line cuts an enemy if it passes near its feet, chest or head on screen.
    bool InReach(Vector3 p) => Vector3.ProjectOnPlane(p - transform.position, Vector3.up).sqrMagnitude <= maxRange * maxRange;

    bool HitsBody(Camera cam, Vector3 pos, Vector2 a, Vector2 b)
    {
        foreach (float h in new[] { 0.1f, 0.9f, 1.7f })
        {
            Vector3 s = cam.WorldToScreenPoint(pos + Vector3.up * h);
            if (s.z > 0 && DistToSegment(s, a, b) <= cutTolerance) return true;
        }
        return false;
    }

    bool HitsPoint(Camera cam, Vector3 world, Vector2 a, Vector2 b)
    {
        Vector3 s = cam.WorldToScreenPoint(world);
        return s.z > 0 && DistToSegment(s, a, b) <= cutTolerance;
    }

    static bool Crosses(Plane plane, Bounds bounds)
    {
        Vector3 an = new Vector3(Mathf.Abs(plane.normal.x), Mathf.Abs(plane.normal.y), Mathf.Abs(plane.normal.z));
        return Mathf.Abs(plane.GetDistanceToPoint(bounds.center)) <= Vector3.Dot(an, bounds.extents);
    }

    static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
        return Vector2.Distance(p, a + ab * t);
    }

    // ---- debug / overlay ----
    void OnGUI()
    {
        if (showDebug) GUI.Label(new Rect(10, Screen.height - 30, 300, 24), $"Mana {Mana:F0}/{maxMana:F0}   (Q = Arcane Focus)");
        if (!Active) return;

        var c = GUI.color;
        GUI.color = new Color(0.08f, 0f, 0f, 0.35f); // dark blood-red dim
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = c;

        if (dragging) Line(start, cursor, Color.white, 3f);
        if (Time.unscaledTime < flashUntil) Line(lastA, lastB, new Color(0.9f, 0.05f, 0.05f), 5f);
        Vector2 g = new Vector2(cursor.x, Screen.height - cursor.y);
        GUI.DrawTexture(new Rect(g.x - 4, g.y - 4, 8, 8), Texture2D.whiteTexture);
        Hud.Text(new Rect(0, 24, Screen.width, 50), "ARCANE FOCUS", 40, new Color(1f, 0.25f, 0.2f));
        Hud.Text(new Rect(0, 66, Screen.width, 30), "DRAG & RELEASE TO CUT", 22, new Color(1f, 1f, 1f, 0.8f));
    }

    static void Line(Vector2 a, Vector2 b, Color col, float w)
    {
        Vector2 pa = new Vector2(a.x, Screen.height - a.y), pb = new Vector2(b.x, Screen.height - b.y);
        var m = GUI.matrix; var c = GUI.color;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(pb.y - pa.y, pb.x - pa.x) * Mathf.Rad2Deg, pa);
        GUI.color = col;
        GUI.DrawTexture(new Rect(pa.x, pa.y - w / 2, (pb - pa).magnitude, w), Texture2D.whiteTexture);
        GUI.matrix = m; GUI.color = c;
    }
}
