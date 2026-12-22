using UnityEngine;
using UnityEngine.InputSystem;

/// Metal Gear Rising-style movement: fast acceleration, "Ninja Run" (hold Shift / LB),
/// double jump, quick dodge dash. Lives on the empty "Player" object together with the
/// CharacterController (collider). The model is a child and is only rotated visually.
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    public enum State { Idle, Walk, NinjaRun, Air, Dodge }

    [Header("Refs")]
    [Tooltip("Child model. Empty = first child.")] public Transform model;

    [Header("Ground")]
    public float walkSpeed = 4f;
    public float ninjaRunSpeed = 10f;
    public float acceleration = 45f;
    public float deceleration = 55f;
    public float turnSpeed = 900f; // deg/s

    [Header("Air")]
    public float jumpHeight = 1.7f;
    public int maxAirJumps = 1;
    public float gravity = -30f;
    [Range(0, 1)] public float airControl = 0.6f;
    public float coyoteTime = 0.12f;

    [Header("Dodge")]
    public float dodgeSpeed = 18f;
    public float dodgeTime = 0.22f;
    public float dodgeCooldown = 0.35f;
    [Tooltip("On the ground the dodge is a slide: it starts at dodgeSpeed and eases down to slideEndSpeed over this long.")] public float slideTime = 0.55f;
    public float slideEndSpeed = 6f;
    [Tooltip("Fallback when the Animator has no Slide_* states: the posed body is leaned back this many degrees from the hips...")] public float slideLean = 60f;
    [Tooltip("...and dropped this far (m) so it lies on the floor.")] public float slideDrop = 0.45f;

    [Header("Attack")]
    public int attackDamage = 10;
    public float attackCooldown = 0.4f;
    public Vector3 attackSize = new Vector3(2f, 2f, 2.5f);
    public float attackReach = 1.5f;    // distance from the player to the box centre

    [Header("Light Combo (left click: 1-2-3-4, 4 = finisher)")]
    [Tooltip("Damage of each swing in the chain; the last one is the finisher.")] public int[] comboDamage = { 10, 10, 14, 24 };
    [Tooltip("Seconds each swing lasts; a click during it is remembered and fires right after.")] public float[] comboRecovery = { 0.3f, 0.3f, 0.36f, 0.6f };
    [Tooltip("Seconds after a swing in which the next click continues the chain.")] public float comboWindow = 0.45f;

    [Header("Heavy Attack")]
    public int heavyDamage = 40;
    public float heavyCooldown = 0.9f;
    public Vector3 heavySize = new Vector3(2.5f, 2f, 3f);
    public float heavyReach = 2f;

    [Header("Attack Juice")]
    public float lunge = 0.35f;          // metres stepped forward on each swing
    public float knockLight = 5f;        // enemy knockback speed (m/s)
    public float knockHeavy = 11f;

    [Header("Air Combo")]
    public float diveSpeed = 28f;        // jump + heavy: plunge straight down
    public float slamRadius = 3.5f;      // enemies this close to the landing go up
    public int slamDamage = 10;
    public float launchHeight = 4f;
    [Tooltip("Seconds after a slam in which Jump follows the enemies up.")] public float followWindow = 1.5f;
    [Tooltip("Game start: the player drops from this high and slams into the ground. 0 = start on the ground.")] public float introDropHeight = 60f;
    /// True while the start-of-game drop is still falling (waves wait for it).
    public bool Dropping { get; private set; }
    /// The way the model faces (flat).
    public Vector3 Facing => visual ? Vector3.ProjectOnPlane(visual.forward, Vector3.up).normalized : transform.forward;
    [Tooltip("Heavy in the air launches the nearest grounded enemy within this range.")] public float airLaunchRange = 8f;

    [Header("Parry (F / gamepad RB)")]
    [Tooltip("Seconds after the press in which an incoming strike is parried.")] public float parryWindow = 0.2f;
    [Tooltip("Seconds before another parry can be tried after a miss.")] public float parryCooldown = 0.6f;

    [Header("Health")]
    public int maxHp = 100;

    [Header("Debug")]
    public bool showDebug = false;      // F1 toggles
    public bool logStateChanges = true;

    public State CurrentState { get; private set; }
    public int Hp { get; private set; }
    public bool Dead { get; private set; }

    CharacterController cc;
    Transform visual;
    Vector3 hVel;            // horizontal velocity
    float vVel;              // vertical velocity
    float coyote, dodgeTimer, dodgeCd, attackCd, strikeTimer;
    // the one swing waiting for its contact frame
    int strikeDamage; Vector3 strikeSize; float strikeReach; string strikeKind, strikeClip;
    static readonly Color ThrustColor = new Color(1f, 0.55f, 0.15f);
    float airTime;   // sound: landing thump after this long in the air
    Transform[] feet;   // LeftFoot, RightFoot bones: a footstep sounds when one comes down
    readonly FootContact[] footContact = { new FootContact(), new FootContact() };
    bool diving, inCombo;    // plunging toward a slam / up in an air combo
    float parryLeft, parryCd;
    float dodgeCdMax = 1f;   // length of the last dodge cooldown, for the HUD gauge

    // HUD cooldown gauges: 0 = just used, 1 = ready
    public float DodgeReady => dodgeCd <= 0f ? 1f : 1f - dodgeCd / dodgeCdMax;
    public float HeavyReady => Mathf.Clamp01(1f - attackCd / Mathf.Max(0.01f, heavyCooldown));
    public float ParryReady => Mathf.Clamp01(1f - parryCd / Mathf.Max(0.01f, parryCooldown));
    Vector3 knockVel;        // being shoved by a hit; fades out instead of teleporting
    const float knockDecay = 25f;   // m/s lost per second
    float followUntil;       // super jump allowed until this time (after a slam)
    int airJumpsLeft;
    Vector3 dodgeDir;
    bool sliding, slideClip;   // this dodge is a ground slide / the Animator has Slide_F/B/L/R states
    float slideW;            // 0..1 blend of the procedural slide lean
    Transform hips;
    Vector2 rawInput, smoothInput;
    Vector3 heading;         // flat direction the body is moving/facing; turns smoothly
    [HideInInspector] public Vector3 focusFace;   // set by ArcaneFocus: lean toward the latest cut
    LockOn lockOn;
    ArcaneFocus arcane;      // hits fill its bar
    Animator anim;           // on the model; layer 1 = upper body only (air swings over the Fall legs)
    AttackCombo combo;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        Hp = maxHp;
        if (!FindAnyObjectByType<Hud>()) new GameObject("HUD").AddComponent<Hud>();
        anim = GetComponentInChildren<Animator>();
        HitFrameRelay.Attach(anim, transform);   // events land on the model: relay them up to HitFrame
        combo = new AttackCombo(comboRecovery, comboWindow);
        if (anim) anim.SetLayerWeight(1, 1f);   // its idle state is empty, so the base layer shows through
        lockOn = GetComponent<LockOn>();
        if (!lockOn) lockOn = gameObject.AddComponent<LockOn>(); // old Player objects get it too
        arcane = GetComponent<ArcaneFocus>();
        if (!arcane) arcane = gameObject.AddComponent<ArcaneFocus>();
        if (!model && transform.childCount > 0) model = transform.GetChild(0);
        visual = model ? model : transform;
        heading = Vector3.ProjectOnPlane(visual.forward, Vector3.up).normalized;
        feet = new Transform[2];
        foreach (var t in visual.GetComponentsInChildren<Transform>())
            if (t.name.EndsWith("LeftFoot")) feet[0] = t; else if (t.name.EndsWith("RightFoot")) feet[1] = t;
            else if (t.name.EndsWith("Hips")) hips = t;
        slideClip = anim && anim.HasState(0, Animator.StringToHash("Slide_F"));   // Slide_F/B/L/R, made in Blender
        if (!feet[0] || !feet[1]) Debug.LogWarning("[Player] no LeftFoot/RightFoot bones in the model: no footstep sounds", this);

        // game start: dropped in from the sky, plunging down into a heavy slam (the dive does the falling)
        if (introDropHeight > 0f)
        {
            transform.position += Vector3.up * introDropHeight;
            Physics.SyncTransforms();
            diving = Dropping = true;
            if (anim) anim.Play("SkyDrop", 0, 0f);   // arms crossed, feet together, looking ahead
            // wind rushing past, sped up/slowed so the 2.2 s clip ends right at the impact
            Sfx.Play2D("fall_wind", 0.9f, 2.2f / (introDropHeight / diveSpeed), 0f);
        }

        // Collider must live on this object, not on the model.
        foreach (var c in GetComponentsInChildren<Collider>())
            if (c.gameObject != gameObject)
                Debug.LogWarning($"[Player] Collider on '{c.name}' - remove it, the collider belongs on '{name}'.", c);
        if (!model) Debug.LogWarning("[Player] No model child found. Drop your model under Player.", this);
    }

    void Update()
    {
        var kb = Keyboard.current;
        var gp = Gamepad.current;
        if (kb != null && kb.f1Key.wasPressedThisFrame) showDebug = !showDebug;
        if (Dead)
        {
            // down: no control, just fall; R reloads the scene (the Hud menu handles gamepad and mouse)
            vVel = cc.isGrounded ? -2f : vVel + gravity * Time.unscaledDeltaTime;
            cc.Move(Vector3.up * vVel * Time.unscaledDeltaTime);
            if (kb != null && kb.rKey.wasPressedThisFrame)   // gamepad A belongs to the Hud defeat menu (RETRY / QUIT)
            {
                Time.timeScale = 1f; Time.fixedDeltaTime = 0.02f;
                Hud.Load(gameObject.scene.path);   // also works for a scene opened in the Editor that is not in the build list
            }
            return;
        }

        // --- input ---
        rawInput = Vector2.zero;
        if (kb != null)
        {
            rawInput.x = (kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0);
            rawInput.y = (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0);
        }
        if (gp != null && gp.leftStick.ReadValue().sqrMagnitude > rawInput.sqrMagnitude)
            rawInput = gp.leftStick.ReadValue();
        rawInput = Vector2.ClampMagnitude(rawInput, 1f);
        // keyboard keys are on/off; easing them stops the path from jerking on each key change
        smoothInput = Vector2.MoveTowards(smoothInput, rawInput, 10f * Time.deltaTime);

        bool runHeld = (kb != null && kb.leftShiftKey.isPressed) || (gp != null && gp.leftShoulder.isPressed);
        bool jumpPressed = (kb != null && kb.spaceKey.wasPressedThisFrame) || (gp != null && gp.buttonSouth.wasPressedThisFrame);
        bool dodgePressed = (kb != null && kb.leftCtrlKey.wasPressedThisFrame) || (gp != null && gp.buttonEast.wasPressedThisFrame);

        // camera-relative direction
        Transform cam = Camera.main ? Camera.main.transform : null;
        Vector3 fwd = cam ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : Vector3.forward;
        Vector3 right = cam ? Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized : Vector3.right;
        Vector3 wish = fwd * smoothInput.y + right * smoothInput.x;

        bool grounded = cc.isGrounded;
        if (grounded) { coyote = coyoteTime; airJumpsLeft = maxAirJumps; if (vVel < 0) vVel = -2f; }
        else coyote -= Time.deltaTime;
        dodgeCd -= Time.deltaTime;
        // landing thump after a real fall (the slam has its own sound); the threshold skips isGrounded flicker on slopes
        if (grounded) { if (airTime > 0.2f && !diving) { Sfx.Play("land", transform.position, Mathf.Clamp(airTime, 0.4f, 1f)); Juice.Dust(transform.position, Vector3.zero, Mathf.RoundToInt(Mathf.Lerp(5f, 14f, airTime)), 0.7f); } airTime = 0f; }
        else airTime += Time.deltaTime;
        if (grounded && diving) { diving = false; Slam(); }
        if (grounded && inCombo) { inCombo = false; AirCombo.Shared.Reset(); }   // landed: the air combo ends
        AirCombo.Shared.Tick(Time.deltaTime);

        // --- dodge ---
        if (dodgePressed && dodgeCd <= 0f && dodgeTimer <= 0f && !Dropping)
        {
            dodgeDir = wish.sqrMagnitude > 0.01f ? wish.normalized : visual.forward;
            heading = Vector3.ProjectOnPlane(dodgeDir, Vector3.up).normalized;
            sliding = grounded;
            dodgeTimer = sliding ? slideTime : dodgeTime;
            dodgeCd = dodgeCdMax = dodgeTimer + dodgeCooldown;
            combo.Reset();   // dodging cancels the chain and any buffered click
            strikeTimer = 0f;   // ...and a swing that has not connected yet
            Thrust(transform.position + Vector3.up * 1.1f - dodgeDir * 0.4f, -dodgeDir, 12);
            Sfx.Play("dodge", transform.position);
            if (grounded) Juice.Dust(transform.position, -dodgeDir, 8, 0.8f);
            Juice.Sparks(transform.position + Vector3.up, -dodgeDir, new Color(0.85f, 0.92f, 1f, 0.35f), 6);   // a rush of air off the body
            if (anim)
            {
                // unlocked, the body turns into the dash, so it is always a forward dodge; locked on, it keeps facing the target
                Vector3 l = visual.InverseTransformDirection(dodgeDir);
                string clip = !(lockOn.Target && !runHeld) ? "Dodge_F"
                    : Mathf.Abs(l.x) > Mathf.Abs(l.z) ? (l.x > 0f ? "Dodge_R" : "Dodge_L") : (l.z >= 0f ? "Dodge_F" : "Dodge_B");
                if (sliding && slideClip) clip = clip.Replace("Dodge_", "Slide_");   // same direction pick, slide version
                if (anim.HasState(0, Animator.StringToHash(clip))) anim.CrossFadeInFixedTime(clip, 0.04f, 0);
            }
        }

        if (diving)
        {
            hVel = Vector3.zero;
            vVel = -diveSpeed;
        }
        else if (dodgeTimer > 0f)
        {
            dodgeTimer -= Time.deltaTime;
            if (sliding)
            {
                // a burst that eases down to a run; gravity stays on so it follows slopes and drops off ledges
                hVel = dodgeDir * Mathf.Lerp(slideEndSpeed, dodgeSpeed, dodgeTimer / slideTime);
                vVel += gravity * Time.deltaTime;
            }
            else
            {
                hVel = dodgeDir * dodgeSpeed;
                vVel = 0f; // air dodge is a flat dash
            }
        }
        else
        {
            // --- horizontal ---
            float top = runHeld ? ninjaRunSpeed : walkSpeed;
            float rate = (wish.sqrMagnitude > 0.01f ? acceleration : deceleration) * (grounded ? 1f : airControl);
            if (lockOn.Target || wish.sqrMagnitude < 0.01f)
            {
                hVel = Vector3.MoveTowards(hVel, wish * top, rate * Time.deltaTime);
                if (lockOn.Target && hVel.sqrMagnitude > 0.01f) heading = hVel.normalized;
            }
            else
            {
                // curved turning: the heading bends toward the input at turnSpeed deg/s, so the path arcs before a corner
                heading = Vector3.RotateTowards(heading, wish.normalized, turnSpeed * Mathf.Deg2Rad * Time.deltaTime, 0f);
                hVel = heading * Mathf.MoveTowards(hVel.magnitude, top, rate * Time.deltaTime);
            }

            // --- jump / gravity ---
            if (jumpPressed)
            {
                // right after a slam: jump up to the launched enemies and start the air combo
                if (grounded && Time.time < followUntil) { vVel = Mathf.Sqrt(launchHeight * -2f * gravity); coyote = 0f; followUntil = 0f; inCombo = true; Juice.Dust(transform.position, Vector3.zero, 10, 0.8f); if (anim) anim.CrossFadeInFixedTime("Jump", 0.08f, 0); Sfx.Play("jump", transform.position, 1f, 0.8f); Sfx.Play("jump_air", transform.position); }
                else if (coyote > 0f) { vVel = Mathf.Sqrt(jumpHeight * -2f * gravity); coyote = 0f; Sfx.Play("jump", transform.position); Juice.Dust(transform.position, Vector3.zero, 5, 0.5f); }
                else if (airJumpsLeft > 0) { vVel = Mathf.Sqrt(jumpHeight * -2f * gravity); airJumpsLeft--; Sfx.Play("jump_air", transform.position); Thrust(transform.position, Vector3.down, 14); }
            }
            if (inCombo && vVel <= 0f && AirCombo.Shared.Active) vVel = 0f;   // hang with the enemies while hitting
            else vVel += gravity * Time.deltaTime;
        }

        cc.Move((hVel + knockVel + Vector3.up * vVel) * Time.deltaTime);
        knockVel = Vector3.MoveTowards(knockVel, Vector3.zero, knockDecay * Time.deltaTime);

        // face movement direction; face the locked target only when not Ninja Running
        Vector3 face = heading;
        if (lockOn.Target && !runHeld) { face = lockOn.AimPoint - transform.position; face.y = 0; face.Normalize(); }
        // in Focus, turn toward the latest cut in real time (scaled time is nearly frozen there)
        bool focusTurn = ArcaneFocus.Active && focusFace != Vector3.zero;
        if (focusTurn) face = heading = focusFace;
        visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(face),
            turnSpeed * (focusTurn ? Time.unscaledDeltaTime * 2f : Time.deltaTime));

        // --- attack: light = left mouse / gamepad X, heavy = right mouse / gamepad Y ---
        attackCd -= Time.deltaTime;
        var ms = Mouse.current;
        bool lightPressed = (ms != null && ms.leftButton.wasPressedThisFrame) || (gp != null && gp.buttonWest.wasPressedThisFrame);
        bool heavyPressed = (ms != null && ms.rightButton.wasPressedThisFrame) || (gp != null && gp.buttonNorth.wasPressedThisFrame);
        // a click buffered during the last swing fires as soon as that swing ends
        int queued = combo.Tick(Time.deltaTime);
        if (queued > 0 && !ArcaneFocus.Active && !diving) Swing(queued);
        // in Arcane Focus the mouse button is the cut, not an attack
        if (!ArcaneFocus.Active && !diving && (lightPressed || heavyPressed))
        {
            bool heavy = heavyPressed && !lightPressed;
            if (!heavy) Attack();   // the combo remembers a click made mid-swing
            else if (attackCd > 0f) { }
            // heavy in the air: launch the next enemy mid-combo, otherwise plunge down into a slam
            else if (!grounded && inCombo) AirLaunch();
            else if (!grounded) { diving = true; attackCd = heavyCooldown; combo.Reset(); Thrust(transform.position + Vector3.up * 1.4f, Vector3.up, 16); if (anim) anim.CrossFadeInFixedTime("Slam", 0.08f, 0); }
            else Attack(true);
        }
        if (strikeTimer > 0f && (strikeTimer -= Time.deltaTime) <= 0f) Strike(strikeDamage, strikeSize, strikeReach, strikeKind);

        // --- parry: F / gamepad RB, a short window that turns the next incoming strike ---
        parryLeft -= Time.deltaTime; parryCd -= Time.deltaTime;
        bool parryPressed = (kb != null && kb.fKey.wasPressedThisFrame) || (gp != null && gp.rightShoulder.wasPressedThisFrame);
        if (parryPressed && parryCd <= 0f && !ArcaneFocus.Active)
        {
            parryLeft = parryWindow;
            parryCd = parryCooldown;
            if (anim) anim.CrossFadeInFixedTime("Parry", 0.03f, 1, 0f);   // upper body only, so it works mid-run and mid-air
            Juice.SlashArc(transform.position + Vector3.up * 1.1f + visual.forward * 0.3f, visual.rotation * Quaternion.Euler(0f, 0f, 90f),
                           1.1f, new Color(1f, 0.9f, 0.6f, 0.7f), 0.15f, 0f);   // guard flash: shows the window opened
        }

        // --- state ---
        State s = dodgeTimer > 0f ? State.Dodge
                : !cc.isGrounded ? State.Air
                : hVel.sqrMagnitude < 0.1f ? State.Idle
                : (runHeld ? State.NinjaRun : State.Walk);
        if (s != CurrentState)
        {
            if (logStateChanges) Debug.Log($"[Player] {CurrentState} -> {s}  speed={hVel.magnitude:F1}", this);
            CurrentState = s;
        }

        // --- footsteps: one each time a foot bone comes down in the walk/run clip, so it lands on the beat ---
        bool walking = s == State.Walk || s == State.NinjaRun;
        for (int i = 0; i < 2; i++)
            if (feet[i] && footContact[i].Step(feet[i].position.y - transform.position.y, Time.deltaTime) && walking)
                Sfx.Play("step_" + Random.Range(1, 5), feet[i].position, s == State.NinjaRun ? 1f : 0.7f, s == State.NinjaRun ? 1.1f : 1f, 0.08f);

        if (anim)
        {
            Vector3 lv = visual.InverseTransformDirection(hVel);   // m/s in the body's frame: drives the 8-way walk/run blend
            anim.SetFloat("MoveX", lv.x, 0.1f, Time.deltaTime);
            anim.SetFloat("MoveY", lv.z, 0.1f, Time.deltaTime);
            anim.SetFloat("VSpeed", vVel);
            anim.SetBool("Grounded", coyote > 0f && !diving);
        }
    }

    /// Swing clip: full body when standing still; while moving or in the air only the upper-body layer, so the legs keep running/falling.
    void PlayAttack(int clip)
    {
        Sfx.Play("servo", transform.position, 0.5f, 0.9f + clip * 0.05f, 0.05f);   // joints whine, a little higher each step
        if (!anim) return;
        bool fullBody = cc.isGrounded && hVel.sqrMagnitude < 0.1f;
        anim.CrossFadeInFixedTime("Attack" + Mathf.Clamp(clip, 1, 4), 0.05f, fullBody ? 0 : 1, 0f);
    }

    /// Slash: a hitbox in front of the model hits every enemy inside it.
    public void Attack(bool heavy = false)
    {
        if (heavy)
        {
            combo.Reset();
            PlayAttack(4);
            attackCd = heavyCooldown;
            QueueStrike(4, heavyCooldown, heavyDamage, heavySize, heavyReach, "heavy");
            return;
        }
        if (attackCd > 0f && !combo.Busy) return;   // still recovering from a heavy/launch: no light cancel
        int step = combo.Press();
        if (step > 0) Swing(step);
    }

    /// One swing of the light chain; the last step is the finisher (wider, harder, heavy juice).
    void Swing(int step)
    {
        bool finisher = step == combo.Length;
        attackCd = comboRecovery[step - 1];
        PlayAttack(step);
        QueueStrike(step, comboRecovery[step - 1], comboDamage[Mathf.Min(step, comboDamage.Length) - 1],
                    finisher ? heavySize : attackSize, finisher ? heavyReach : attackReach, finisher ? "finisher" : "light");
    }

    /// The hitbox waits for the swing clip's OnHitFrame event (its contact frame). If the event never comes
    /// (clip interrupted, events not placed yet) it fires anyway at 90% of the swing, before the next one replaces it.
    void QueueStrike(int clip, float swingTime, int damage, Vector3 size, float reach, string kind)
    {
        strikeClip = "Attack" + Mathf.Clamp(clip, 1, 4);
        strikeTimer = Mathf.Max(swingTime * 0.9f, 0.01f);
        strikeDamage = damage; strikeSize = size; strikeReach = reach; strikeKind = kind;
    }

    /// Animation Event (via HitFrameRelay) on the Attack clips, placed by Editor/AttackHitEvents.
    /// Only the clip of the waiting swing counts: Focus swings and a clip fading out cannot land it.
    void HitFrame(AnimationEvent e)
    {
        if (strikeTimer <= 0f || e.animatorClipInfo.clip == null || e.animatorClipInfo.clip.name != strikeClip) return;
        strikeTimer = 0f;
        Strike(strikeDamage, strikeSize, strikeReach, strikeKind);
    }

    /// Jet burst out of the back/feet: hot sparks along dir plus a flash at the nozzle.
    void Thrust(Vector3 at, Vector3 dir, int count = 10)
    {
        Juice.Sparks(at, dir, ThrustColor, count);
        Juice.Glow(at, 1.1f, ThrustColor, 0.07f);
        Sfx.Play("thruster", at, 0.7f, 1f, 0.1f);
    }

    void Strike(int damage, Vector3 size, float reach, string kind)
    {
        bool heavy = kind != "light";   // heavy and the combo finisher hit hard
        cc.Move(visual.forward * (heavy ? lunge * 1.6f : lunge));
        Vector3 center = transform.position + Vector3.up + visual.forward * reach;
        Juice.SlashArc(transform.position + Vector3.up * 1.1f + visual.forward * 0.4f, visual.rotation, reach + 0.6f,
                       heavy ? new Color(0.85f, 0.9f, 1f) : new Color(1f, 1f, 1f, 0.8f), heavy ? 0.35f : 0.18f);
        Sfx.Play(heavy ? "swing_heavy" : "swing", transform.position);
        bool landed = false;
        int n = HitboxService.Check(center, size, visual.rotation, hit =>
        {
            var e = hit.GetComponentInParent<EnemyFollow>();
            if (!e) return;
            e.TakeHit(damage);
            e.Knock(visual.forward * (e.Airborne ? 1f : heavy ? knockHeavy : knockLight));   // juggled enemies stay in reach
            Vector3 at = hit.ClosestPoint(transform.position + Vector3.up);
            Juice.Blood(at, visual.forward, heavy ? 1.6f : 0.7f);
            Juice.Sparks(at, visual.forward, Color.white, heavy ? 6 : 3);   // a little blade glint on top
            Juice.Sparks(at, -visual.forward + Vector3.up * 0.5f, new Color(1f, 0.65f, 0.25f), heavy ? 14 : 6);   // hot metal sprays back off the armour
            Juice.Glow(at, heavy ? 1.6f : 0.9f, new Color(1f, 0.8f, 0.5f), 0.06f);
            Juice.ComboHit();
            arcane.Gain(heavy ? arcane.manaPerHit * 2f : arcane.manaPerHit);
            landed = true;
        }, ignore: transform);
        if (landed)
        {
            if (inCombo) AirCombo.Shared.Hit();   // every air hit keeps everyone hanging
            Sfx.Play(heavy ? "hit_heavy" : "hit", center);   // once per swing, however many it hits
            Sfx.Play("metal_hit", center, heavy ? 1f : 0.65f, heavy ? 0.85f : 1f, 0.1f);   // steel on steel
            // hit stop / shake by weight: light < finisher < heavy, so steel feels heavy
            Juice.Impact(kind == "heavy" ? 0.14f : heavy ? 0.11f : 0.06f, kind == "heavy" ? 0.7f : heavy ? 0.55f : 0.25f);
            Juice.FovKick(heavy ? 6f : 1.5f);
            if (heavy) Juice.ScreenFlash(new Color(1f, 1f, 1f, 0.25f), 0.12f);
        }
        if (logStateChanges) Debug.Log($"[Player] {kind} attack, hit {n}", this);
    }

    /// Landing of a dive: enemies around go up; Jump within followWindow follows them.
    void Slam()
    {
        if (anim) anim.CrossFadeInFixedTime("SlamLand", 0.03f, 0);
        AirCombo.Shared.Reset();
        int up = 0;
        if (AirCombo.Shared.TryLaunch(0))   // the slam counts as one launch, however many it throws
            foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None))
            {
                if (up >= AirCombo.Shared.maxAirborne) break;
                if (e.Airborne || !e.CanLaunch || Vector3.Distance(e.transform.position, transform.position) > slamRadius) continue;
                e.Launch(launchHeight);
                e.TakeHit(slamDamage);
                Juice.Blood(e.transform.position + Vector3.up, Vector3.up, 1f);
                up++;
            }
        if (up > 0)
        {
            followUntil = Time.time + followWindow;
            AirCombo.Shared.Hold(followWindow + 0.6f);   // still hanging when a late jump arrives
            Juice.ComboHit();
        }
        Juice.Sparks(transform.position, Vector3.up, Color.white, 10);
        Juice.Shockwave(transform.position, 3.5f, new Color(0.45f, 0.4f, 0.35f, 0.8f));
        Juice.Dust(transform.position, Vector3.zero, 16, 1.1f);
        Sfx.Play("slam", transform.position);
        Juice.Impact(0.08f, 0.8f);
        Juice.FovKick(8f);
        if (Dropping)   // the drop from the sky lands much harder than a normal slam
        {
            Dropping = false;
            for (int i = 0; i < 8; i++) Juice.Sparks(transform.position + Vector3.up * 0.2f, Quaternion.Euler(0f, i * 45f, 0f) * new Vector3(0f, 0.3f, 1f), Color.white, 6);
            Juice.Shockwave(transform.position, 8f, new Color(0.4f, 0.36f, 0.32f, 0.85f), 0.5f);
            Juice.Shockwave(transform.position, 4.5f, new Color(1f, 0.6f, 0.25f, 0.9f), 0.3f);
            Juice.Dust(transform.position, Vector3.zero, 36, 1.8f);
            Juice.Glow(transform.position + Vector3.up * 0.5f, 4f, Color.white, 0.12f);
            Sfx.Play("slam", transform.position, 1f, 0.7f);
            Sfx.Play("land", transform.position, 1f, 0.5f);
            Juice.Impact(0.15f, 1.6f);
            Juice.FovKick(14f);
            Juice.ScreenFlash(new Color(1f, 1f, 1f, 0.35f), 0.15f);
        }
        if (logStateChanges) Debug.Log($"[Player] slam, launched {up}", this);
    }

    /// Heavy mid-combo: the nearest grounded enemy goes up to the player's height and the player dashes over.
    void AirLaunch()
    {
        PlayAttack(4);
        combo.Reset();
        attackCd = attackCooldown;
        EnemyFollow best = null;
        float bestD = airLaunchRange;
        int airborne = 0;
        foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None))
        {
            if (e.Airborne) { airborne++; continue; }
            if (!e.CanLaunch) continue;
            float d = Vector3.ProjectOnPlane(e.transform.position - transform.position, Vector3.up).magnitude;
            if (d < bestD) { bestD = d; best = e; }
        }
        // nobody to launch (or out of launches): still swing a heavy slash at whatever hangs in front
        if (!best || !AirCombo.Shared.TryLaunch(airborne)) { attackCd = heavyCooldown * 0.6f; Strike(heavyDamage, heavySize, heavyReach, "heavy"); return; }
        best.Launch(transform.position.y - best.transform.position.y);
        best.TakeHit(attackDamage);
        Sfx.Play("swing_heavy", transform.position, 1f, 1.15f);
        Sfx.Play("hit", best.transform.position);
        Juice.Blood(best.transform.position + Vector3.up, Vector3.up, 1f);
        // reuse the flat dodge dash to close the gap (dash also holds vVel at 0)
        Vector3 to = Vector3.ProjectOnPlane(best.transform.position - transform.position, Vector3.up);
        float gap = to.magnitude - 1.5f;
        if (gap > 0.1f) { dodgeDir = to.normalized; heading = dodgeDir; dodgeTimer = gap / dodgeSpeed; sliding = false; }
        Juice.SlashArc(transform.position + Vector3.up, Quaternion.LookRotation(to.sqrMagnitude > 0.01f ? to : visual.forward) * Quaternion.Euler(0f, 0f, 90f),
                       2.2f, new Color(0.85f, 0.9f, 1f), 0.35f, 0f);
        Juice.ComboHit();
        Juice.Impact(0.05f, 0.3f);
        if (logStateChanges) Debug.Log($"[Player] air launch '{best.name}'", this);
    }

    /// Wave-clear repair; capped at maxHp, does nothing once dead.
    public void Heal(int amount) { if (!Dead && amount > 0) Hp = Mathf.Min(maxHp, Hp + amount); }

    /// Takes damage from an enemy hit; at 0 the player goes down (Hud shows GAME OVER, R restarts).
    public void Hurt(int damage)
    {
        if (Dead || damage <= 0) return;
        Hp = Mathf.Max(0, Hp - damage);
        if (Hp > 0) return;
        Dead = true;
        Vector3 away = knockVel.sqrMagnitude > 0.01f ? knockVel.normalized : -visual.forward;   // callers Knock right before Hurt
        hVel = knockVel = Vector3.zero;
        if (visual != transform) Ragdoll.Spawn(visual, away * 4f + Vector3.up * 2f, 600f);   // thrown limp off the hit; the R reload clears it
        Sfx.Play("death", transform.position, 1f, 0.8f);
        Juice.Impact(0.2f, 1.2f);
        Juice.SlowMo(0.25f, 1.5f);
        Juice.ScreenFlash(new Color(0.6f, 0f, 0f, 0.6f), 0.6f);
        if (logStateChanges) Debug.Log("[Player] DOWN", this);
    }

    /// Shoves the player along dir so it slides about distance metres and eases to a stop.
    /// flinch = false: no hit-reaction clip (rapid fire would restart it every round and freeze the run).
    public void Knock(Vector3 dir, float distance, bool flinch = true)
    {
        if (Dead) return;   // the body is a ragdoll now
        dir = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        knockVel = dir * Mathf.Sqrt(2f * knockDecay * Mathf.Max(0f, distance));   // v^2 = 2*a*d
        combo?.Reset();   // getting hit breaks the chain
        if (flinch) strikeTimer = 0f;   // ...and a flinch stops a swing before it connects
        // shoved backward = hit from the front: recoil; shoved forward = hit from behind: lurch
        if (flinch && anim && dir != Vector3.zero) anim.CrossFadeInFixedTime(Vector3.Dot(dir, visual.forward) < 0f ? "Hit_F" : "Hit_B", 0.03f, 0, 0f);
    }

    /// Called by an attacker when its strike reaches the player. True = parried (the attacker reacts);
    /// a parry is free to repeat right away.
    public bool TryParry()
    {
        if (parryLeft <= 0f) return false;
        parryLeft = 0f;
        parryCd = 0f;
        return true;
    }

    // landed on top of an enemy: slide off sideways instead of standing on its head
    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (hit.normal.y < 0.3f || !hit.collider.GetComponentInParent<EnemyFollow>()) return;
        Vector3 away = Vector3.ProjectOnPlane(transform.position - hit.collider.bounds.center, Vector3.up);
        if (away.sqrMagnitude < 0.01f) away = -visual.forward;
        hVel = away.normalized * 6f;
        if (vVel < 0f) vVel = -4f;   // keep falling: don't let the head count as solid ground
    }

    // Fallback for a controller without the Slide_* clips: after the Animator posed the body, lean it back from the hips
    // and drop it to the floor (a rigid lean; the legs keep the dodge clip's pose).
    void LateUpdate()
    {
        if (Dead) return;   // the bones belong to the ragdoll
        float target = sliding && dodgeTimer > 0f && !slideClip ? 1f : 0f;
        slideW = Mathf.MoveTowards(slideW, target, Time.deltaTime / 0.08f);
        if (slideW <= 0f || !hips) return;
        hips.rotation = Quaternion.AngleAxis(-slideLean * slideW, visual.right) * hips.rotation;   // negative pitch = lean back
        hips.position += Vector3.down * slideDrop * slideW;
    }

    void OnGUI()
    {
        if (!showDebug) return;
        GUI.Box(new Rect(10, 10, 250, 135), "Player Debug (F1)");
        GUI.Label(new Rect(20, 35, 230, 105),
            $"State: {CurrentState}\nSpeed: {hVel.magnitude:F1} m/s\nVert: {vVel:F1}\n" +
            $"Grounded: {(cc ? cc.isGrounded : false)}  AirJumps: {airJumpsLeft}\nInput: {rawInput}\n" +
            $"Lock: {(lockOn && lockOn.Target ? lockOn.Target.name : "none")}");
    }

    void OnDrawGizmos()
    {
        if (!showDebug || !Application.isPlaying) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(transform.position + Vector3.up, hVel * 0.3f);
        Gizmos.color = cc && cc.isGrounded ? Color.green : Color.red;
        Gizmos.DrawWireSphere(transform.position, 0.15f);
    }
}
