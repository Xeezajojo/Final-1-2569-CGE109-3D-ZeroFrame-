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

    [Header("Attack")]
    public int attackDamage = 10;
    public float attackCooldown = 0.4f;
    public Vector3 attackSize = new Vector3(2f, 2f, 2.5f);
    public float attackReach = 1.5f;    // distance from the player to the box centre

    [Header("Heavy Attack")]
    public int heavyDamage = 30;
    public float heavyCooldown = 0.9f;
    public float heavyWindup = 0.25f;   // delay before the hit lands
    public Vector3 heavySize = new Vector3(2.5f, 2f, 3f);
    public float heavyReach = 2f;

    [Header("Attack Juice")]
    public float lunge = 0.35f;          // metres stepped forward on each swing
    public float knockLight = 5f;        // enemy knockback speed (m/s)
    public float knockHeavy = 11f;

    [Header("Debug")]
    public bool showDebug = true;       // F1 toggles
    public bool logStateChanges = true;

    public State CurrentState { get; private set; }

    CharacterController cc;
    Transform visual;
    Vector3 hVel;            // horizontal velocity
    float vVel;              // vertical velocity
    float coyote, dodgeTimer, dodgeCd, attackCd, heavyTimer;
    int airJumpsLeft;
    Vector3 dodgeDir;
    Vector2 rawInput, smoothInput;
    Vector3 heading;         // flat direction the body is moving/facing; turns smoothly
    [HideInInspector] public Vector3 focusFace;   // set by ArcaneFocus: lean toward the latest cut
    LockOn lockOn;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        lockOn = GetComponent<LockOn>();
        if (!lockOn) lockOn = gameObject.AddComponent<LockOn>(); // old Player objects get it too
        if (!GetComponent<ArcaneFocus>()) gameObject.AddComponent<ArcaneFocus>();
        if (!model && transform.childCount > 0) model = transform.GetChild(0);
        visual = model ? model : transform;
        heading = Vector3.ProjectOnPlane(visual.forward, Vector3.up).normalized;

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

        // --- dodge ---
        if (dodgePressed && dodgeCd <= 0f && dodgeTimer <= 0f)
        {
            dodgeDir = wish.sqrMagnitude > 0.01f ? wish.normalized : visual.forward;
            heading = Vector3.ProjectOnPlane(dodgeDir, Vector3.up).normalized;
            dodgeTimer = dodgeTime;
            dodgeCd = dodgeTime + dodgeCooldown;
        }

        if (dodgeTimer > 0f)
        {
            dodgeTimer -= Time.deltaTime;
            hVel = dodgeDir * dodgeSpeed;
            vVel = 0f; // dodge is a flat dash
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
                if (coyote > 0f) { vVel = Mathf.Sqrt(jumpHeight * -2f * gravity); coyote = 0f; }
                else if (airJumpsLeft > 0) { vVel = Mathf.Sqrt(jumpHeight * -2f * gravity); airJumpsLeft--; }
            }
            vVel += gravity * Time.deltaTime;
        }

        cc.Move((hVel + Vector3.up * vVel) * Time.deltaTime);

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
        // in Arcane Focus the mouse button is the cut, not an attack
        if (!ArcaneFocus.Active && attackCd <= 0f && (lightPressed || heavyPressed)) Attack(heavyPressed && !lightPressed);
        if (heavyTimer > 0f && (heavyTimer -= Time.deltaTime) <= 0f) Strike(heavyDamage, heavySize, heavyReach, "heavy");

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
    }

    /// Slash: a hitbox in front of the model hits every enemy inside it.
    public void Attack(bool heavy = false)
    {
        if (heavy)
        {
            attackCd = heavyCooldown;
            heavyTimer = Mathf.Max(heavyWindup, 0.01f); // hit lands after the windup, in Update
        }
        else
        {
            attackCd = attackCooldown;
            Strike(attackDamage, attackSize, attackReach, "light");
        }
    }

    void Strike(int damage, Vector3 size, float reach, string kind)
    {
        bool heavy = kind == "heavy";
        cc.Move(visual.forward * (heavy ? lunge * 1.6f : lunge));
        Vector3 center = transform.position + Vector3.up + visual.forward * reach;
        Juice.SlashArc(transform.position + Vector3.up * 1.1f + visual.forward * 0.4f, visual.rotation, reach + 0.6f,
                       heavy ? new Color(0.85f, 0.9f, 1f) : new Color(1f, 1f, 1f, 0.8f), heavy ? 0.35f : 0.18f);
        bool landed = false;
        int n = HitboxService.Check(center, size, visual.rotation, hit =>
        {
            var e = hit.GetComponentInParent<EnemyFollow>();
            if (!e) return;
            e.TakeHit(damage);
            e.Knock(visual.forward * (heavy ? knockHeavy : knockLight));
            Vector3 at = hit.ClosestPoint(transform.position + Vector3.up);
            Juice.Blood(at, visual.forward, heavy ? 1.6f : 0.7f);
            Juice.Sparks(at, visual.forward, Color.white, heavy ? 6 : 3);   // a little blade glint on top
            Juice.ComboHit();
            landed = true;
        }, ignore: transform);
        if (landed)
        {
            Juice.Impact(heavy ? 0.1f : 0.05f, heavy ? 0.5f : 0.2f);
            Juice.FovKick(heavy ? 6f : 1.5f);
            if (heavy) Juice.ScreenFlash(new Color(1f, 1f, 1f, 0.25f), 0.12f);
        }
        if (logStateChanges) Debug.Log($"[Player] {kind} attack, hit {n}", this);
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
