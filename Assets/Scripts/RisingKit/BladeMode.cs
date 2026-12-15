using System.Collections.Generic;
using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Hold Blade (Q / LT): time slows down, the character stands still and you aim a cut plane
    /// (mouse / right stick sets the angle). Light (LMB / Square) cuts along it.
    /// Cutting an enemy that is Zandatsu-ready through its weak point finishes it, slicing the mesh
    /// and refilling health + energy.
    /// </summary>
    [DefaultExecutionOrder(20)]
    [RequireComponent(typeof(RaidenMotor))]
    public class BladeMode : MonoBehaviour
    {
        [Header("Slow motion")]
        [Range(0.01f, 0.5f)] public float slowScale = 0.06f;
        public float timeBlendSpeed = 10f;

        [Header("Energy")]
        public float maxEnergy = 100f;
        public float energy = 100f;
        public float drainPerSecond = 8f;
        public float minEnergyToEnter = 15f;
        public float cutCost = 2f;
        public float passiveRegen = 1.5f;

        [Header("Cutting")]
        public float cutRange = 14f;
        public float cutCooldown = 0.10f;
        public float cutDamage = 7f;
        [Tooltip("How close (metres) the cut plane must pass to the weak point for a Zandatsu.")]
        public float zandatsuTolerance = 0.55f;
        public float zandatsuHeal = 35f;
        public float mouseAimSensitivity = 0.025f;

        [Header("Multi-cut")]
        [Tooltip("Seconds of slow-motion after a Zandatsu during which more cuts keep slicing the pieces.")]
        public float multiCutWindow = 3f;
        [Tooltip("Pieces smaller than this (bounds diagonal, metres) are not cut again.")]
        public float minPieceSize = 0.3f;

        public bool Active { get; private set; }
        public float SlashAngle { get; private set; }
        public Health CurrentTarget { get; private set; }
        public float LastZandatsuTime { get; private set; } = -99f;
        public int ZandatsuCount { get; private set; }
        public float EnergyNormalized => maxEnergy > 0f ? Mathf.Clamp01(energy / maxEnergy) : 0f;

        RaidenMotor motor;
        RisingInput input;
        RaidenCombat combat;
        TargetLock targetLock;
        Health health;
        LineRenderer guide;

        float scale = 1f;
        float cutTimer, multiCutTimer;
        bool targetReady;
        Health stunnedLock;   // a stunned enemy stays the target until Blade Mode ends or it dies
        Vector2 aim;
        Vector3 aimPoint;
        readonly List<Health> scratch = new List<Health>();

        void Awake()
        {
            motor = GetComponent<RaidenMotor>();
            input = GetComponent<RisingInput>();
            combat = GetComponent<RaidenCombat>();
            targetLock = GetComponent<TargetLock>();
            health = GetComponent<Health>();
        }

        void Start()
        {
            guide = RisingGfx.CreateLine(transform, new Color(0.3f, 0.9f, 1f), 0.05f);
            guide.enabled = false;
        }

        void OnDisable()
        {
            if (Active) Exit();
        }

        public void AddEnergy(float amount) => energy = Mathf.Clamp(energy + amount, 0f, maxEnergy);

        public void Cancel()
        {
            if (Active) Exit();
        }

        void Update()
        {
            float udt = Time.unscaledDeltaTime;

            if (!Active)
            {
                energy = Mathf.Min(maxEnergy, energy + passiveRegen * udt);
                bool canEnter = energy >= minEnergyToEnter && !motor.IsDodging && !motor.IsVaulting
                                && (combat == null || !combat.IsStunned);
                if (input.BladePressed && canEnter) Enter();
            }
            else
            {
                energy -= drainPerSecond * udt;
                if (!input.BladeHeld || energy <= 0f) Exit();
                else Tick(udt);
            }

            if (Active) multiCutTimer -= udt;
            bool slow = Active && (targetReady || multiCutTimer > 0f);
            scale = Mathf.MoveTowards(scale, slow ? slowScale : 1f, timeBlendSpeed * udt);
            if (!Mathf.Approximately(scale, 1f) || Active) RisingTime.BladeScale = scale;
            else if (RisingTime.BladeScale != 1f) RisingTime.BladeScale = 1f;

            cutTimer -= udt;
        }

        void Enter()
        {
            if (combat != null && combat.IsAttacking) combat.CancelAttack();
            Active = true;
            aim = Vector2.zero;
            motor.SetLock(MotorLock.Blade, true);
            motor.GravityScale = 0.1f;
            if (guide != null) guide.enabled = true;
        }

        void Exit()
        {
            Active = false;
            motor.SetLock(MotorLock.Blade, false);
            motor.GravityScale = 1f;
            if (guide != null) guide.enabled = false;
            CurrentTarget = null;
            stunnedLock = null;
            multiCutTimer = 0f;
            targetReady = false;
        }

        void Tick(float udt)
        {
            Transform cam = Camera.main != null ? Camera.main.transform : transform;

            // --- slash angle: right stick sets it directly, mouse acts like a virtual stick ---
            Vector2 stick = input.LookStick;
            if (stick.sqrMagnitude > 0.04f) aim = stick;
            else if (RisingInput.CursorLocked)
            {
                aim += input.LookMouse * mouseAimSensitivity;
                if (aim.sqrMagnitude > 1f) aim.Normalize();
            }
            if (aim.sqrMagnitude > 0.25f) SlashAngle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;

            // --- target & aim point ---
            Vector3 camFlat = cam.forward;
            camFlat.y = 0f;
            if (stunnedLock == null || stunnedLock.Dead)
            {
                Health locked = targetLock != null ? targetLock.Current : null;
                Health pick = IsReady(locked) ? locked : FindReady(camFlat);
                if (pick == null)
                    pick = locked != null ? locked : (targetLock != null ? targetLock.FindBest(camFlat, cutRange, 100f) : null);
                CurrentTarget = pick;
                stunnedLock = IsReady(pick) ? pick : null;
            }
            else CurrentTarget = stunnedLock;

            bool ready = false;
            if (CurrentTarget != null)
            {
                Vector3 to = CurrentTarget.transform.position - transform.position;
                motor.RotateToward(to, 720f * udt);
                if (CurrentTarget.TryGetComponent(out IZandatsuTarget z) && z.ZandatsuReady)
                {
                    aimPoint = z.WeakPoint;
                    ready = true;
                }
                else aimPoint = CurrentTarget.Center;
            }
            else aimPoint = transform.position + transform.forward * 4f + Vector3.up * 1.2f;
            targetReady = ready;

            // --- guide line ---
            Vector3 dir = SlashDirection(cam);
            if (guide != null)
            {
                Color c = ready ? new Color(1f, 0.25f, 0.2f) : new Color(0.3f, 0.9f, 1f);
                guide.startColor = guide.endColor = c;
                guide.SetPosition(0, aimPoint - dir * 3f);
                guide.SetPosition(1, aimPoint + dir * 3f);
            }

            if (input.LightPressed && cutTimer <= 0f) PerformCut(cam, dir);
        }

        static bool IsReady(Health h) => h != null && !h.Dead && h.TryGetComponent(out IZandatsuTarget z) && z.ZandatsuReady;

        Health FindReady(Vector3 camFlat)
        {
            Health best = null;
            float bestDist = cutRange;
            foreach (Health h in Health.Enemies)
            {
                if (!IsReady(h) || !h.isActiveAndEnabled) continue;
                Vector3 to = h.transform.position - transform.position;
                float d = to.magnitude;
                if (d > bestDist || Vector3.Dot(camFlat, to) < 0f) continue;
                bestDist = d;
                best = h;
            }
            return best;
        }

        Vector3 SlashDirection(Transform cam)
        {
            float a = SlashAngle * Mathf.Deg2Rad;
            return (cam.right * Mathf.Cos(a) + cam.up * Mathf.Sin(a)).normalized;
        }

        void PerformCut(Transform cam, Vector3 dir)
        {
            cutTimer = cutCooldown;
            energy = Mathf.Max(0f, energy - cutCost);

            // the cut plane contains the slash direction and the camera's view axis
            Vector3 normal = Vector3.Cross(dir, cam.forward).normalized;
            var plane = new Plane(normal, aimPoint);

            // cut the pieces of an earlier Zandatsu first, so the ones made by this cut are not re-cut
            bool sliced = multiCutTimer > 0f && Sliceable.CutPieces(plane, minPieceSize) > 0;
            if (sliced) multiCutTimer = multiCutWindow;

            bool finished = false;
            scratch.Clear();
            scratch.AddRange(Health.Enemies);
            foreach (Health h in scratch)
            {
                if (h == null || h.Dead || !h.isActiveAndEnabled) continue;
                Vector3 toE = h.Center - cam.position;
                if (toE.magnitude > cutRange + 6f || Vector3.Dot(cam.forward, toE) < 0f) continue;

                Bounds b = h.Bounds;
                float reach = Mathf.Abs(normal.x) * b.extents.x + Mathf.Abs(normal.y) * b.extents.y + Mathf.Abs(normal.z) * b.extents.z;
                if (Mathf.Abs(plane.GetDistanceToPoint(b.center)) > reach) continue;   // plane misses this enemy

                if (h.TryGetComponent(out IZandatsuTarget z) && z.ZandatsuReady
                    && Mathf.Abs(plane.GetDistanceToPoint(z.WeakPoint)) <= zandatsuTolerance)
                {
                    Zandatsu(z, plane);
                    finished = true;
                }
                else
                {
                    Vector3 push = (h.transform.position - transform.position);
                    push.y = 0f;
                    h.TakeHit(new HitInfo
                    {
                        damage = cutDamage,
                        point = h.Center,
                        direction = push.sqrMagnitude > 0.01f ? push.normalized : transform.forward,
                        knockback = 0.5f,
                        attacker = gameObject,
                    });
                }
            }

            bool big = finished || sliced;
            Color flash = big ? new Color(1f, 0.3f, 0.25f) : new Color(0.75f, 1f, 1f);
            RisingGfx.SlashFlash(aimPoint - dir * 8f, aimPoint + dir * 8f, flash, big ? 0.14f : 0.07f, 0.35f);
            RisingCamera.Instance?.Shake(big ? 0.2f : 0.05f, 0.25f);
            RisingTime.Hitstop(finished ? 0.30f : sliced ? 0.08f : 0.04f);
        }

        void Zandatsu(IZandatsuTarget target, Plane plane)
        {
            target.OnZandatsu(plane, gameObject);
            energy = maxEnergy;
            health.Heal(zandatsuHeal);
            LastZandatsuTime = Time.unscaledTime;
            multiCutTimer = multiCutWindow;
            ZandatsuCount++;
        }
    }
}
