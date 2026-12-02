using System;
using UnityEngine;

namespace RisingKit
{
    [Flags]
    public enum MotorLock
    {
        None = 0,
        Attack = 1,
        Blade = 2,
        Stun = 4,
    }

    /// <summary>
    /// Third-person movement: jog / Ninja Run (with automatic vaulting), jump + double jump,
    /// dodge with i-frames. Combat and Blade Mode take control through <see cref="SetLock"/>.
    /// </summary>
    [DefaultExecutionOrder(0)]
    [RequireComponent(typeof(CharacterController), typeof(RisingInput), typeof(Health))]
    public class RaidenMotor : MonoBehaviour
    {
        [Header("Running")]
        public float jogSpeed = 6.5f;
        public float ninjaRunSpeed = 14f;
        [Tooltip("Seconds of holding Ninja Run to reach full speed.")]
        public float ninjaRampTime = 0.5f;
        public float acceleration = 45f;
        public float deceleration = 60f;
        public float turnSpeed = 900f;
        public float ninjaTurnSpeed = 320f;

        [Header("Jumping")]
        public float gravity = -32f;
        public float terminalVelocity = -45f;
        public float jumpHeight = 2.2f;
        public float doubleJumpHeight = 1.9f;
        public int maxAirJumps = 1;
        public float coyoteTime = 0.12f;
        public float jumpBuffer = 0.15f;
        [Range(0.1f, 1f)] public float jumpCut = 0.5f;
        [Range(0f, 1f)] public float airControl = 0.65f;

        [Header("Dodge")]
        public float dodgeDistance = 5.5f;
        public float dodgeDuration = 0.22f;
        public float dodgeCooldown = 0.25f;
        public float dodgeInvulnerability = 0.32f;
        public int airDodges = 1;

        [Header("Ninja Run vault")]
        public bool enableVault = true;
        public float vaultMinHeight = 0.45f;
        public float vaultMaxHeight = 1.9f;
        public float vaultProbeDistance = 1.4f;
        public float vaultClearance = 0.35f;
        public float vaultRiseTime = 0.16f;

        [Header("References")]
        public Transform cameraTransform;

        // ---- public state ----
        public bool IsGrounded { get; private set; }
        public bool IsDodging { get; private set; }
        public bool IsVaulting { get; private set; }
        public bool IsNinjaRunning => ninjaBlend > 0.5f && Planar.sqrMagnitude > 16f;
        public float NinjaBlend => ninjaBlend;
        public Vector3 Planar { get; private set; }
        public float VerticalVelocity => vy;
        public bool InputLocked => locks != MotorLock.None;
        public MotorLock Locks => locks;

        /// <summary>While input is locked by an attack, the character moves with this velocity.</summary>
        public Vector3 LungeVelocity { get; set; }
        /// <summary>1 = normal. Combat lowers it for air attacks.</summary>
        public float GravityScale { get; set; } = 1f;
        /// <summary>If set (lock-on), the character keeps facing it while jogging.</summary>
        public Transform FaceTarget { get; set; }

        public event Action Jumped, AirJumped, Landed, Dodged, Vaulted;

        CharacterController controller;
        RisingInput input;
        Health health;

        MotorLock locks;
        Vector3 impulse;
        float vy;
        float ninjaBlend;
        float coyote, jumpBufferTimer, dodgeCooldownTimer, vaultCooldown;
        int airJumpsUsed, airDodgesUsed;
        bool jumping;

        // dodge
        float dodgeTimer;
        Vector3 dodgeDir;

        // vault
        int vaultPhase;
        float vaultT, vaultRise, vaultFwd, vaultFwdDone, vaultStartY, vaultGroundY, vaultGlide, vaultSpeed;
        Vector3 vaultDir;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            input = GetComponent<RisingInput>();
            health = GetComponent<Health>();
        }

        void Start()
        {
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        }

        // ------------------------------------------------------------------ public API

        public void SetLock(MotorLock source, bool on)
        {
            if (on) locks |= source;
            else locks &= ~source;
            if (!InputLocked) LungeVelocity = Vector3.zero;
        }

        /// <summary>Camera-relative stick direction, magnitude 0..1.</summary>
        public Vector3 WishDirection
        {
            get
            {
                if (input == null) return Vector3.zero;
                Vector2 m = input.Move;
                if (m.sqrMagnitude < 0.0004f) return Vector3.zero;
                if (m.sqrMagnitude > 1f) m.Normalize();

                Transform cam = cameraTransform != null ? cameraTransform : (Camera.main != null ? Camera.main.transform : null);
                Vector3 f = cam != null ? Vector3.ProjectOnPlane(cam.forward, Vector3.up) : Vector3.forward;
                if (f.sqrMagnitude < 0.0001f) f = Vector3.forward;
                f.Normalize();
                Vector3 r = Vector3.Cross(Vector3.up, f);
                return f * m.y + r * m.x;
            }
        }

        public void FaceInstant(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(dir.normalized);
        }

        public void RotateToward(Vector3 dir, float maxDegrees)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir.normalized), maxDegrees);
        }

        public void SetVerticalVelocity(float v)
        {
            vy = v;
            if (v > 0f) IsGrounded = false;
        }

        /// <summary>Shove the character (e.g. when hit). Horizontal part decays on its own.</summary>
        public void AddImpulse(Vector3 v)
        {
            impulse += new Vector3(v.x, 0f, v.z);
            if (v.y > 0f) SetVerticalVelocity(v.y);
        }

        public bool Jump(bool allowAir)
        {
            if (IsGrounded || coyote > 0f)
            {
                DoJump(jumpHeight);
                coyote = 0f;
                Jumped?.Invoke();
                return true;
            }
            if (allowAir && airJumpsUsed < maxAirJumps)
            {
                airJumpsUsed++;
                DoJump(doubleJumpHeight);
                AirJumped?.Invoke();
                return true;
            }
            return false;
        }

        public bool TryDodge()
        {
            if (IsDodging || IsVaulting || dodgeCooldownTimer > 0f) return false;
            if (!IsGrounded)
            {
                if (airDodgesUsed >= airDodges) return false;
                airDodgesUsed++;
            }

            Vector3 wish = WishDirection;
            bool hasInput = wish.sqrMagnitude > 0.01f;
            dodgeDir = hasInput ? wish.normalized : -transform.forward;   // no input = back-step
            if (hasInput) FaceInstant(dodgeDir);

            IsDodging = true;
            dodgeTimer = 0f;
            if (!IsGrounded) vy = 0f;
            health.GrantInvulnerability(dodgeInvulnerability);
            Dodged?.Invoke();
            return true;
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            bool wasGrounded = IsGrounded;
            IsGrounded = controller.isGrounded;

            if (IsGrounded)
            {
                if (!wasGrounded) { Landed?.Invoke(); jumping = false; }
                coyote = coyoteTime;
                airJumpsUsed = 0;
                airDodgesUsed = 0;
                if (vy < 0f) vy = -2f;
            }
            else coyote -= dt;

            jumpBufferTimer -= dt;
            dodgeCooldownTimer -= dt;
            vaultCooldown -= dt;
            impulse = Vector3.MoveTowards(impulse, Vector3.zero, 28f * dt);

            if (input.JumpPressed) jumpBufferTimer = jumpBuffer;
            if (!InputLocked && input.DodgePressed) TryDodge();

            if (IsVaulting)
            {
                UpdateVault(dt);
                return;
            }

            if (IsDodging) UpdateDodge(dt);
            else if (InputLocked) Planar = LungeVelocity;
            else UpdateLocomotion(dt);

            // jumping
            if (!InputLocked && !IsDodging && jumpBufferTimer > 0f && Jump(true)) jumpBufferTimer = 0f;
            if (input.JumpReleased && jumping && vy > 0f)
            {
                vy *= jumpCut;
                jumping = false;
            }

            // gravity
            float gs = IsDodging ? 0f : GravityScale;
            if (!IsGrounded || vy > 0f) vy = Mathf.Max(terminalVelocity, vy + gravity * gs * dt);

            controller.Move((Planar + impulse + Vector3.up * vy) * dt);
        }

        void UpdateLocomotion(float dt)
        {
            Vector3 wish = WishDirection;
            bool ninjaHeld = input.NinjaHeld && wish.sqrMagnitude > 0.01f;

            ninjaBlend = Mathf.MoveTowards(ninjaBlend, ninjaHeld ? 1f : 0f, dt / (ninjaHeld ? Mathf.Max(0.05f, ninjaRampTime) : 0.15f));
            float speed = Mathf.Lerp(jogSpeed, ninjaRunSpeed, ninjaBlend);

            Vector3 target = wish * speed;
            float accel = target.sqrMagnitude > Planar.sqrMagnitude ? acceleration : deceleration;
            if (!IsGrounded) accel *= airControl;
            Planar = Vector3.MoveTowards(Planar, target, accel * dt);

            if (ninjaHeld && enableVault && IsGrounded && ninjaBlend > 0.3f) TryVault();

            // facing
            if (FaceTarget != null && ninjaBlend < 0.3f)
            {
                RotateToward(FaceTarget.position - transform.position, turnSpeed * dt);
            }
            else if (Planar.sqrMagnitude > 0.5f)
            {
                RotateToward(Planar, Mathf.Lerp(turnSpeed, ninjaTurnSpeed, ninjaBlend) * dt);
            }
        }

        void UpdateDodge(float dt)
        {
            dodgeTimer += dt;
            float t = Mathf.Clamp01(dodgeTimer / Mathf.Max(0.01f, dodgeDuration));
            // fast start, soft end; average speed = dodgeDistance / dodgeDuration
            Planar = dodgeDir * (dodgeDistance / dodgeDuration) * Mathf.Lerp(1.7f, 0.3f, t);
            if (t >= 1f)
            {
                IsDodging = false;
                dodgeCooldownTimer = dodgeCooldown;
                Planar = dodgeDir * jogSpeed * 0.5f;
            }
        }

        void DoJump(float height)
        {
            vy = Mathf.Sqrt(2f * -gravity * height);
            jumping = true;
            jumpBufferTimer = 0f;
            IsGrounded = false;
        }

        // ------------------------------------------------------------------ vault

        bool TryVault()
        {
            if (vaultCooldown > 0f || Planar.sqrMagnitude < 25f) return false;

            Vector3 dir = Planar.normalized;
            float feetY = controller.bounds.min.y;
            float r = controller.radius;
            Vector3 origin = new Vector3(transform.position.x, feetY + 0.3f, transform.position.z);

            float probe = vaultProbeDistance + r;
            if (!Physics.Raycast(origin, dir, out RaycastHit wall, probe, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (Mathf.Abs(wall.normal.y) > 0.4f) return false;                                  // ramp / slope: just run up it
            if (wall.collider.GetComponentInParent<Health>() != null) return false;             // don't vault people

            Vector3 topOrigin = wall.point + dir * 0.1f;
            topOrigin.y = feetY + vaultMaxHeight + 0.5f;
            if (!Physics.Raycast(topOrigin, Vector3.down, out RaycastHit top, vaultMaxHeight + 0.5f, ~0, QueryTriggerInteraction.Ignore)) return false;

            float h = top.point.y - feetY;
            if (h < vaultMinHeight || h > vaultMaxHeight) return false;                         // too low to care / too tall to clear

            vaultDir = dir;
            vaultRise = h + vaultClearance;
            vaultFwd = Mathf.Max(0f, wall.distance - r - 0.08f);
            vaultFwdDone = 0f;
            vaultStartY = transform.position.y;
            vaultGroundY = feetY;
            vaultT = 0f;
            vaultGlide = 0f;
            vaultPhase = 0;
            vaultSpeed = Mathf.Max(Planar.magnitude, 9f);
            IsVaulting = true;
            vy = 0f;
            FaceInstant(dir);
            Vaulted?.Invoke();
            return true;
        }

        void UpdateVault(float dt)
        {
            Vector3 pos = transform.position;
            if (vaultPhase == 0)
            {
                // short, fast hop up while closing in on the obstacle
                vaultT += dt / Mathf.Max(0.02f, vaultRiseTime);
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(vaultT));
                float fwdTotal = vaultFwd * e;
                Vector3 delta = vaultDir * (fwdTotal - vaultFwdDone);
                vaultFwdDone = fwdTotal;
                delta.y = vaultStartY + vaultRise * e - pos.y;
                controller.Move(delta);
                if (vaultT >= 1f)
                {
                    vaultPhase = 1;
                    vaultGlide = 0f;
                }
            }
            else
            {
                // glide over the top at constant height until nothing solid is underneath
                vaultGlide += dt;
                Vector3 delta = vaultDir * (vaultSpeed * dt);
                delta.y = vaultStartY + vaultRise - pos.y;
                controller.Move(delta);
                if ((!ObstacleBelow() && vaultGlide > 0.08f) || vaultGlide > 0.8f) EndVault();
            }
        }

        bool ObstacleBelow()
        {
            Vector3 c = controller.bounds.center;
            float dist = vaultRise + controller.height * 0.5f + 0.2f;
            if (Physics.SphereCast(c, controller.radius * 0.8f, Vector3.down, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.y > vaultGroundY + 0.3f && hit.collider.GetComponentInParent<Health>() == null;
            return false;
        }

        void EndVault()
        {
            IsVaulting = false;
            vaultCooldown = 0.3f;
            vy = 0f;
            Planar = vaultDir * Mathf.Max(vaultSpeed, jogSpeed);
        }
    }
}
