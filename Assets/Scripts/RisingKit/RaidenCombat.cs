using System;
using System.Collections.Generic;
using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Combo state machine: Light/Heavy chains, launcher -> air combo, dash slash, plunge, parry counter.
    /// Moves are data (<see cref="steps"/>) linked by name, with input buffering and dodge/jump cancels.
    /// </summary>
    [DefaultExecutionOrder(10)]
    [RequireComponent(typeof(RaidenMotor))]
    public class RaidenCombat : MonoBehaviour
    {
        [Header("Entry moves (step names)")]
        public string groundLight = "L1";
        public string groundHeavy = "H1";
        public string airLight = "AL1";
        public string airHeavy = "Plunge";
        [Tooltip("Light attack while Ninja Running.")]
        public string dashLight = "DashSlash";
        public string parryCounter = "ParryCounter";

        [Header("Feel")]
        public float inputBuffer = 0.25f;
        public float plungeSpeed = 32f;
        public float energyPerDamage = 0.25f;
        public float hurtStun = 0.35f;
        public float hurtInvulnerability = 0.9f;

        [Header("Parry (push stick toward the enemy + Light just before it strikes)")]
        public float parryWindow = 0.3f;
        public float parryRange = 3.6f;
        public bool parryNeedsDirection = true;

        [Header("Placeholder sword (optional)")]
        public Transform swordPivot;
        public Vector3 swordRestEuler = new Vector3(50f, 0f, 0f);

        public LayerMask hitMask = ~0;
        public List<AttackStep> steps = new List<AttackStep>();

        // ---- state ----
        public AttackStep Current { get; private set; }
        public float StepTime => t;
        public bool IsAttacking => Current != null;
        public bool IsStunned => stunTimer > 0f;
        public int ComboCount { get; private set; }
        public float LastParryTime { get; private set; } = -99f;

        public event Action<AttackStep> StepStarted;
        public event Action<AttackStep, Health, HitInfo> HitLanded;
        public event Action Parried;

        RaidenMotor motor;
        RisingInput input;
        Health health;
        TargetLock targetLock;
        BladeMode blade;

        readonly Dictionary<string, AttackStep> lookup = new Dictionary<string, AttackStep>();
        readonly HashSet<Health> hitSet = new HashSet<Health>();
        readonly Collider[] overlap = new Collider[48];

        float t, stepStartTime, lightBuf = -99f, heavyBuf = -99f, stunTimer, comboTimer, plungeTime;
        int lastHitIndex;
        bool plungeLanded;
        Vector3 aimDir;

        void Reset() => steps = DefaultSteps();

        void Awake()
        {
            motor = GetComponent<RaidenMotor>();
            input = GetComponent<RisingInput>();
            health = GetComponent<Health>();
            targetLock = GetComponent<TargetLock>();
            blade = GetComponent<BladeMode>();
            if (steps == null || steps.Count == 0) steps = DefaultSteps();
            RebuildLookup();
        }

        void OnEnable()
        {
            if (health == null) health = GetComponent<Health>();
            health.Damaged += OnDamaged;
        }

        void OnDisable()
        {
            if (health != null) health.Damaged -= OnDamaged;
        }

        public void RebuildLookup()
        {
            lookup.Clear();
            foreach (var s in steps)
                if (s != null && !string.IsNullOrEmpty(s.name)) lookup[s.name] = s;
        }

        AttackStep Find(string stepName)
        {
            if (string.IsNullOrEmpty(stepName)) return null;
            return lookup.TryGetValue(stepName, out var s) ? s : null;
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            float dt = Time.deltaTime;

            if (input.LightPressed) lightBuf = Time.time;
            if (input.HeavyPressed) heavyBuf = Time.time;

            if (comboTimer > 0f)
            {
                comboTimer -= Time.unscaledDeltaTime;
                if (comboTimer <= 0f) ComboCount = 0;
            }

            if (blade != null && blade.Active)
            {
                if (IsAttacking) CancelAttack();
                lightBuf = heavyBuf = -99f;
                return;
            }

            if (stunTimer > 0f)
            {
                stunTimer -= dt;
                if (stunTimer <= 0f) motor.SetLock(MotorLock.Stun, false);
                return;
            }

            if (dt <= 0f) return;

            if (Current == null) TryStartFromIdle();
            else TickStep(dt);
        }

        void LateUpdate() => UpdateSwordVisual();

        // ------------------------------------------------------------------ starting moves

        bool Fresh(float stamp) => Time.time - stamp <= inputBuffer;

        void TryStartFromIdle()
        {
            if (motor.IsDodging || motor.IsVaulting) return;
            bool light = Fresh(lightBuf), heavy = Fresh(heavyBuf);
            if (!light && !heavy) return;

            bool useHeavy = heavy && (!light || heavyBuf >= lightBuf);

            if (!useHeavy && TryParry())
            {
                lightBuf = heavyBuf = -99f;
                return;
            }

            string entry;
            if (motor.IsGrounded)
                entry = useHeavy ? groundHeavy : (motor.IsNinjaRunning ? dashLight : groundLight);
            else
                entry = useHeavy ? airHeavy : airLight;

            AttackStep step = Find(entry);
            if (step == null) return;
            lightBuf = heavyBuf = -99f;
            Begin(step, null);
        }

        void Begin(AttackStep step, Vector3? aimOverride)
        {
            Current = step;
            t = 0f;
            plungeTime = 0f;
            plungeLanded = false;
            lastHitIndex = -1;
            hitSet.Clear();
            stepStartTime = Time.time;

            aimDir = aimOverride ?? ComputeAim();
            motor.FaceInstant(aimDir);
            motor.SetLock(MotorLock.Attack, true);
            motor.GravityScale = step.gravityScale;
            motor.LungeVelocity = Vector3.zero;
            if (step.airLift != 0f) motor.SetVerticalVelocity(step.airLift);
            if (step.invulnerable) health.GrantInvulnerability(step.duration);

            StepStarted?.Invoke(step);
        }

        Vector3 ComputeAim()
        {
            Vector3 wish = motor.WishDirection;
            Vector3 desired = wish.sqrMagnitude > 0.01f ? wish.normalized : transform.forward;
            Health target = targetLock != null ? targetLock.GetAttackTarget(desired) : null;
            if (target != null)
            {
                Vector3 to = target.transform.position - transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f) return to.normalized;
            }
            return desired;
        }

        // ------------------------------------------------------------------ ticking a move

        void TickStep(float dt)
        {
            AttackStep s = Current;
            bool diving = s.plunge && !plungeLanded;

            if (s.plunge)
            {
                if (!plungeLanded)
                {
                    if (t < s.hitStart) t += dt;                       // short wind-up hover
                    else
                    {
                        motor.GravityScale = 0f;
                        motor.SetVerticalVelocity(-plungeSpeed);
                        plungeTime += dt;
                        if (motor.IsGrounded || plungeTime > 2f)
                        {
                            plungeLanded = true;
                            motor.SetVerticalVelocity(0f);
                            DoAreaHit(s);
                        }
                    }
                }
                else t += dt;
            }
            else t += dt;

            // lunge: constant-integral ease-out toward the aim direction
            float lt = s.lungeTime > 0f ? s.lungeTime : Mathf.Max(0.05f, s.hitStart);
            motor.LungeVelocity = (t < lt && s.lungeDistance > 0f)
                ? aimDir * (s.lungeDistance / lt) * 2f * (1f - t / lt)
                : Vector3.zero;

            if (!s.plunge) UpdateHits(s);

            if (!diving)
            {
                // cancels
                float dodgeFrom = s.dodgeCancelFrom >= 0f ? s.dodgeCancelFrom : s.hitEnd + 0.04f;
                if (input.DodgePressed && t >= dodgeFrom)
                {
                    CancelAttack();
                    motor.TryDodge();
                    return;
                }
                if (s.jumpCancelFrom >= 0f && t >= s.jumpCancelFrom && input.JumpPressed)
                {
                    CancelAttack();
                    motor.Jump(true);
                    return;
                }

                // chain
                if (t >= s.chainFrom)
                {
                    bool l = lightBuf >= stepStartTime - 0.05f;
                    bool h = heavyBuf >= stepStartTime - 0.05f;
                    if (l || h)
                    {
                        bool wantHeavy = h && (!l || heavyBuf >= lightBuf);
                        AttackStep next = Find(wantHeavy ? s.nextHeavy : s.nextLight);
                        if (next != null)
                        {
                            lightBuf = heavyBuf = -99f;
                            Begin(next, null);
                            return;
                        }
                    }
                }

                if (t >= s.duration) EndAttack();
            }
        }

        void UpdateHits(AttackStep s)
        {
            if (t < s.hitStart || t > s.hitEnd) return;
            int hits = Mathf.Max(1, s.hits);
            float window = Mathf.Max(0.001f, (s.hitEnd - s.hitStart) / hits);
            int idx = Mathf.Clamp((int)((t - s.hitStart) / window), 0, hits - 1);
            if (idx != lastHitIndex)
            {
                lastHitIndex = idx;
                hitSet.Clear();
            }
            Sweep(s);
        }

        Vector3 BodyCenter => transform.TransformPoint(0f, 1.0f, 0f);

        void Sweep(AttackStep s)
        {
            Vector3 origin = BodyCenter;
            Vector3 fwd = transform.forward;
            Vector3 center = origin + fwd * (s.reach * 0.5f);
            int n = Physics.OverlapSphereNonAlloc(center, s.reach * 0.8f, overlap, hitMask, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < n; i++)
            {
                Collider col = overlap[i];
                Health h = col.GetComponentInParent<Health>();
                if (h == null || !h.isEnemy || h.Dead || hitSet.Contains(h)) continue;

                Vector3 closest = col.ClosestPoint(origin);
                Vector3 to = closest - origin;
                if (to.magnitude > s.reach + 0.2f) continue;
                Vector3 flat = to;
                flat.y = 0f;
                if (flat.sqrMagnitude > 0.01f && Vector3.Angle(fwd, flat) > s.arc * 0.5f) continue;

                Vector3 dir = flat.sqrMagnitude > 0.001f ? (flat.normalized + fwd).normalized : fwd;
                ApplyHit(s, h, closest, dir);
            }
        }

        void DoAreaHit(AttackStep s)
        {
            float radius = Mathf.Max(s.aoeRadius, s.reach);
            Vector3 origin = transform.position + Vector3.up * 0.5f;
            int n = Physics.OverlapSphereNonAlloc(origin, radius, overlap, hitMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Health h = overlap[i].GetComponentInParent<Health>();
                if (h == null || !h.isEnemy || h.Dead || hitSet.Contains(h)) continue;
                Vector3 to = h.transform.position - transform.position;
                to.y = 0f;
                Vector3 dir = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
                ApplyHit(s, h, overlap[i].ClosestPoint(origin), dir);
            }
            RisingCamera.Instance?.Shake(s.shake * 1.5f, 0.3f);
        }

        void ApplyHit(AttackStep s, Health victim, Vector3 point, Vector3 dir)
        {
            hitSet.Add(victim);
            var info = new HitInfo
            {
                damage = s.damage,
                point = point,
                direction = dir,
                knockback = s.knockback,
                launch = s.launch,
                heavy = s.heavy,
                attacker = gameObject,
            };
            if (!victim.TakeHit(info)) return;

            ComboCount++;
            comboTimer = 2.5f;
            RisingTime.Hitstop(s.hitstop);
            RisingCamera.Instance?.Shake(s.shake, 0.18f);
            if (blade != null) blade.AddEnergy(s.damage * energyPerDamage);
            HitLanded?.Invoke(s, victim, info);
        }

        // ------------------------------------------------------------------ parry

        bool TryParry()
        {
            Vector3 wish = motor.WishDirection;
            var list = Health.Enemies;
            for (int i = 0; i < list.Count; i++)
            {
                Health h = list[i];
                if (h == null || h.Dead || !h.TryGetComponent(out IThreat threat)) continue;
                if (!threat.IsThreatening(out float tti) || tti > parryWindow) continue;

                Vector3 to = threat.ThreatTransform.position - transform.position;
                to.y = 0f;
                if (to.magnitude > parryRange) continue;
                if (parryNeedsDirection && (wish.sqrMagnitude < 0.04f || Vector3.Dot(wish.normalized, to.normalized) < 0.5f)) continue;

                threat.OnParried(gameObject);
                health.GrantInvulnerability(0.7f);
                RisingTime.Hitstop(0.18f);
                RisingCamera.Instance?.Shake(0.12f, 0.25f);
                if (blade != null) blade.AddEnergy(15f);
                LastParryTime = Time.unscaledTime;
                Parried?.Invoke();

                AttackStep counter = Find(parryCounter);
                if (counter != null) Begin(counter, to.sqrMagnitude > 0.01f ? to.normalized : (Vector3?)null);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ ending / interrupts

        public void CancelAttack()
        {
            if (Current == null) return;
            Current = null;
            motor.SetLock(MotorLock.Attack, false);
            motor.GravityScale = 1f;
            motor.LungeVelocity = Vector3.zero;
        }

        void EndAttack() => CancelAttack();

        void OnDamaged(HitInfo hit)
        {
            CancelAttack();
            stunTimer = hurtStun;
            motor.SetLock(MotorLock.Stun, true);
            health.GrantInvulnerability(hurtInvulnerability);
            Vector3 push = hit.direction * hit.knockback;
            motor.AddImpulse(new Vector3(push.x, 3f, push.z));
            RisingCamera.Instance?.Shake(0.15f, 0.25f);
            ComboCount = 0;
            if (blade != null && blade.Active) blade.Cancel();
        }

        // ------------------------------------------------------------------ placeholder sword pose

        void UpdateSwordVisual()
        {
            if (swordPivot == null) return;
            Quaternion rest = Quaternion.Euler(swordRestEuler);
            Quaternion pose = rest;

            if (Current != null)
            {
                AttackStep s = Current;
                float swingLen = Mathf.Max(0.02f, s.hitEnd - s.hitStart + 0.07f);
                float k = Mathf.Clamp01((t - (s.hitStart - 0.07f)) / swingLen);
                float eased = 1f - (1f - k) * (1f - k);
                Quaternion swing = Quaternion.Euler(Vector3.Lerp(s.swingFrom, s.swingTo, eased));
                float windup = Mathf.Clamp01(t / 0.04f);
                float recover = Mathf.Clamp01((t - s.hitEnd) / Mathf.Max(0.05f, s.duration - s.hitEnd));
                pose = Quaternion.Slerp(rest, swing, windup);
                pose = Quaternion.Slerp(pose, rest, recover * recover);
            }
            swordPivot.localRotation = pose;
        }

        // ------------------------------------------------------------------ default combo set

        public static List<AttackStep> DefaultSteps()
        {
            return new List<AttackStep>
            {
                // ---------------- ground light string ----------------
                new AttackStep { name = "L1", duration = 0.40f, hitStart = 0.07f, hitEnd = 0.17f, chainFrom = 0.20f,
                    damage = 8, knockback = 2.5f, lungeDistance = 1.3f, arc = 150, reach = 2.6f,
                    nextLight = "L2", nextHeavy = "H_Rise",
                    swingFrom = new Vector3(0, 60, 0), swingTo = new Vector3(0, -60, 0) },
                new AttackStep { name = "L2", duration = 0.40f, hitStart = 0.07f, hitEnd = 0.17f, chainFrom = 0.20f,
                    damage = 8, knockback = 2.5f, lungeDistance = 1.2f,
                    nextLight = "L3", nextHeavy = "H_Cross",
                    swingFrom = new Vector3(0, -60, 0), swingTo = new Vector3(0, 60, 0) },
                new AttackStep { name = "L3", duration = 0.45f, hitStart = 0.09f, hitEnd = 0.19f, chainFrom = 0.24f,
                    damage = 10, knockback = 3f, lungeDistance = 1.4f,
                    nextLight = "L4", nextHeavy = "H_Smash",
                    swingFrom = new Vector3(-80, 0, 0), swingTo = new Vector3(50, 0, 0) },
                new AttackStep { name = "L4", duration = 0.70f, hitStart = 0.10f, hitEnd = 0.30f, hits = 2, chainFrom = 0.50f,
                    damage = 9, knockback = 5f, lungeDistance = 1.5f, arc = 360, reach = 2.9f, hitstop = 0.07f, shake = 0.08f,
                    swingFrom = new Vector3(0, 200, 0), swingTo = new Vector3(0, -160, 0) },

                // ---------------- ground heavy branches ----------------
                new AttackStep { name = "H1", duration = 0.80f, hitStart = 0.30f, hitEnd = 0.40f, chainFrom = 0.50f,
                    damage = 22, knockback = 6f, lungeDistance = 2.4f, lungeTime = 0.30f, heavy = true, hitstop = 0.10f, shake = 0.10f,
                    nextLight = "L2", nextHeavy = "H2",
                    swingFrom = new Vector3(-95, 0, 0), swingTo = new Vector3(60, 0, 0) },
                new AttackStep { name = "H2", duration = 0.75f, hitStart = 0.22f, hitEnd = 0.32f, chainFrom = 0.45f,
                    damage = 24, knockback = 7f, lungeDistance = 2.0f, heavy = true, hitstop = 0.10f, shake = 0.10f,
                    nextLight = "L3",
                    swingFrom = new Vector3(0, 90, 0), swingTo = new Vector3(0, -90, 0) },
                // launcher: jump-cancel out of it to chase the enemy into the air
                new AttackStep { name = "H_Rise", duration = 0.65f, hitStart = 0.12f, hitEnd = 0.26f, chainFrom = 0.55f, jumpCancelFrom = 0.20f,
                    damage = 14, knockback = 0.5f, launch = 7.5f, lungeDistance = 0.6f, heavy = true, hitstop = 0.08f,
                    swingFrom = new Vector3(70, 0, 0), swingTo = new Vector3(-100, 0, 0) },
                new AttackStep { name = "H_Cross", duration = 0.70f, hitStart = 0.14f, hitEnd = 0.30f, hits = 2, chainFrom = 0.50f,
                    damage = 11, knockback = 5f, arc = 220, reach = 3.0f, heavy = true,
                    swingFrom = new Vector3(0, 70, -45), swingTo = new Vector3(0, -70, 45) },
                new AttackStep { name = "H_Smash", duration = 0.90f, hitStart = 0.32f, hitEnd = 0.42f, chainFrom = 0.70f,
                    damage = 28, knockback = 11f, lungeDistance = 2.2f, lungeTime = 0.30f, arc = 160, reach = 3.0f, heavy = true, hitstop = 0.14f, shake = 0.16f,
                    swingFrom = new Vector3(-110, 0, 0), swingTo = new Vector3(70, 0, 0) },

                // ---------------- Ninja Run attack ----------------
                new AttackStep { name = "DashSlash", duration = 0.60f, hitStart = 0.14f, hitEnd = 0.26f, chainFrom = 0.38f,
                    damage = 14, knockback = 5f, lungeDistance = 7f, lungeTime = 0.16f, arc = 120, reach = 3.0f, hitstop = 0.07f,
                    nextLight = "L2", nextHeavy = "H_Rise",
                    swingFrom = new Vector3(0, 80, 0), swingTo = new Vector3(0, -80, 0) },

                // ---------------- air combo ----------------
                new AttackStep { name = "AL1", airborne = true, duration = 0.38f, hitStart = 0.07f, hitEnd = 0.17f, chainFrom = 0.20f,
                    gravityScale = 0.1f, airLift = 2.5f, damage = 8, knockback = 1.5f, lungeDistance = 1.0f,
                    nextLight = "AL2", nextHeavy = "Plunge",
                    swingFrom = new Vector3(0, 60, 20), swingTo = new Vector3(0, -60, -20) },
                new AttackStep { name = "AL2", airborne = true, duration = 0.38f, hitStart = 0.07f, hitEnd = 0.17f, chainFrom = 0.20f,
                    gravityScale = 0.1f, airLift = 0.8f, damage = 8, knockback = 1.5f, lungeDistance = 1.0f,
                    nextLight = "AL3", nextHeavy = "Plunge",
                    swingFrom = new Vector3(0, -60, -20), swingTo = new Vector3(0, 60, 20) },
                new AttackStep { name = "AL3", airborne = true, duration = 0.50f, hitStart = 0.10f, hitEnd = 0.22f, chainFrom = 0.30f,
                    gravityScale = 0.1f, airLift = 0.8f, damage = 12, knockback = 4f, lungeDistance = 1.2f, hitstop = 0.08f,
                    nextHeavy = "Plunge",
                    swingFrom = new Vector3(-80, 0, 0), swingTo = new Vector3(40, 0, 0) },
                new AttackStep { name = "Plunge", airborne = true, plunge = true, heavy = true, duration = 0.80f, hitStart = 0.15f, hitEnd = 0.15f,
                    gravityScale = 0f, damage = 26, knockback = 8f, launch = 5f, aoeRadius = 3.2f, hitstop = 0.12f, shake = 0.2f, lungeDistance = 0f,
                    swingFrom = new Vector3(-120, 0, 0), swingTo = new Vector3(70, 0, 0) },

                // ---------------- parry counter ----------------
                new AttackStep { name = "ParryCounter", duration = 0.60f, hitStart = 0.10f, hitEnd = 0.20f, chainFrom = 0.40f, invulnerable = true,
                    damage = 20, knockback = 8f, lungeDistance = 2.0f, lungeTime = 0.10f, arc = 200, reach = 3.0f, heavy = true, hitstop = 0.15f, shake = 0.15f,
                    nextLight = "L2",
                    swingFrom = new Vector3(0, -80, 30), swingTo = new Vector3(0, 100, -30) },
            };
        }
    }
}
