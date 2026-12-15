using System;
using System.Collections.Generic;
using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Lock-on. Tab / L1 toggles; with no enemy in view it recenters the camera behind the player.
    /// While locked: switch target with mouse wheel, Left/Right arrows, D-pad, right-stick flick or a quick mouse flick.
    /// Requires line of sight, re-targets automatically when the target dies, and drops it if lost for too long.
    /// Also provides attack auto-aim (<see cref="GetAttackTarget"/>).
    /// </summary>
    [DefaultExecutionOrder(5)]
    [RequireComponent(typeof(RaidenMotor))]
    public class TargetLock : MonoBehaviour
    {
        [Header("Lock-on")]
        public float lockRange = 22f;
        [Tooltip("When the locked enemy dies, lock the next best one automatically.")]
        public bool autoRetarget = true;
        public LayerMask sightMask = ~0;
        [Tooltip("Seconds without line of sight before the lock is dropped.")]
        public float sightLossTime = 1.5f;

        [Header("Switching")]
        public float switchCooldown = 0.3f;
        [Tooltip("Accumulated horizontal mouse movement (pixels) that counts as a flick.")]
        public float mouseFlickThreshold = 90f;
        [Range(0.3f, 0.95f)] public float stickFlickThreshold = 0.7f;

        [Header("Attack auto-aim")]
        public float autoAimRange = 6.5f;
        [Range(10f, 360f)] public float autoAimCone = 110f;

        public Health Current { get; private set; }
        public bool HasLock => Current != null;
        public event Action<Health> Changed;

        RisingInput input;
        RaidenMotor motor;
        BladeMode blade;
        float cooldown, sightLost, mouseFlick, lastStickX;
        readonly List<Health> candidates = new List<Health>();

        void Awake()
        {
            input = GetComponent<RisingInput>();
            motor = GetComponent<RaidenMotor>();
            blade = GetComponent<BladeMode>();
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            cooldown -= dt;

            if (Current != null) Validate(dt);

            if (input.LockOnPressed)
            {
                if (Current != null) Release();
                else if (!Acquire()) RisingCamera.Instance?.Recenter();
            }

            if (Current != null && (blade == null || !blade.Active)) HandleSwitch(dt);
            else mouseFlick = 0f;

            motor.FaceTarget = Current != null ? Current.transform : null;
        }

        // ------------------------------------------------------------------ public API

        public void Release() => SetTarget(null);

        /// <summary>Lock the enemy nearest the centre of the screen. Returns false if nothing is lockable.</summary>
        public bool Acquire()
        {
            Health best = PickNearestToScreenCentre(null);
            if (best == null) return false;
            SetTarget(best);
            return true;
        }

        /// <summary>Switch to the next target to the left (-1) or right (+1) of the current one on screen.</summary>
        public bool Switch(int direction)
        {
            if (Current == null || cooldown > 0f) return false;
            Camera cam = Camera.main;
            if (cam == null) return false;

            Vector3 cur = cam.WorldToViewportPoint(Current.Center);
            Gather(candidates);

            Health best = null;
            float bestScore = float.MaxValue;
            foreach (Health h in candidates)
            {
                if (h == Current) continue;
                Vector3 vp = cam.WorldToViewportPoint(h.Center);
                if (vp.z <= 0f) continue;
                float dx = (vp.x - cur.x) * direction;
                if (dx <= 0.01f) continue;
                float score = dx + Mathf.Abs(vp.y - cur.y) * 0.5f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            if (best == null) return false;

            SetTarget(best);
            cooldown = switchCooldown;
            return true;
        }

        public Health GetAttackTarget(Vector3 desiredDirection)
        {
            if (Current != null) return Current;
            return FindBest(desiredDirection, autoAimRange, autoAimCone);
        }

        /// <summary>Best enemy along a horizontal direction within a range and cone (used by auto-aim and Blade Mode).</summary>
        public Health FindBest(Vector3 direction, float range, float coneDegrees)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) direction = transform.forward;

            Health best = null;
            float bestScore = float.MaxValue;
            var list = Health.Enemies;
            for (int i = 0; i < list.Count; i++)
            {
                Health h = list[i];
                if (!Alive(h)) continue;
                Vector3 to = h.transform.position - transform.position;
                to.y = 0f;
                float dist = to.magnitude;
                if (dist > range) continue;
                float ang = dist < 0.01f ? 0f : Vector3.Angle(direction, to);
                if (ang > coneDegrees * 0.5f) continue;
                float score = ang / Mathf.Max(1f, coneDegrees * 0.5f) + dist / range;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ internals

        void SetTarget(Health h)
        {
            if (Current == h) return;
            Current = h;
            sightLost = 0f;
            Changed?.Invoke(h);
        }

        static bool Alive(Health h) => h != null && !h.Dead && h.isActiveAndEnabled;

        void Validate(float dt)
        {
            if (!Alive(Current))
            {
                Health next = autoRetarget ? PickNearestToScreenCentre(Current) : null;
                SetTarget(next);
                return;
            }

            if (Vector3.Distance(transform.position, Current.transform.position) > lockRange * 1.3f)
            {
                Release();
                return;
            }

            if (HasLineOfSight(Current)) sightLost = 0f;
            else
            {
                sightLost += dt;
                if (sightLost > sightLossTime) Release();
            }
        }

        void HandleSwitch(float dt)
        {
            int dir = 0;
            if (input.SwitchRightPressed) dir = 1;
            else if (input.SwitchLeftPressed) dir = -1;

            float wheel = input.Scroll;
            if (dir == 0 && Mathf.Abs(wheel) > 0.01f) dir = wheel > 0f ? -1 : 1;

            float sx = input.LookStick.x;
            if (dir == 0 && Mathf.Abs(sx) > stickFlickThreshold && Mathf.Abs(lastStickX) <= stickFlickThreshold)
                dir = sx > 0f ? 1 : -1;
            lastStickX = sx;

            if (RisingInput.CursorLocked)
            {
                mouseFlick = mouseFlick * Mathf.Exp(-9f * dt) + input.LookMouse.x;
                if (dir == 0 && Mathf.Abs(mouseFlick) > mouseFlickThreshold)
                {
                    dir = mouseFlick > 0f ? 1 : -1;
                    mouseFlick = 0f;
                }
            }

            if (dir != 0) Switch(dir);
        }

        /// <summary>All alive enemies within range that we can see.</summary>
        void Gather(List<Health> into)
        {
            into.Clear();
            var list = Health.Enemies;
            for (int i = 0; i < list.Count; i++)
            {
                Health h = list[i];
                if (!Alive(h)) continue;
                if (Vector3.Distance(transform.position, h.transform.position) > lockRange) continue;
                if (!HasLineOfSight(h)) continue;
                into.Add(h);
            }
        }

        Health PickNearestToScreenCentre(Health exclude)
        {
            Gather(candidates);
            Camera cam = Camera.main;
            Health best = null;
            float bestScore = float.MaxValue;
            foreach (Health h in candidates)
            {
                if (h == exclude) continue;
                float dist = Vector3.Distance(transform.position, h.transform.position);
                float score = dist / lockRange * 0.5f;
                if (cam != null)
                {
                    Vector3 vp = cam.WorldToViewportPoint(h.Center);
                    // enemies behind the camera still work, just rank last
                    score += vp.z > 0f ? new Vector2(vp.x - 0.5f, vp.y - 0.5f).magnitude * 2f : 3f;
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            return best;
        }

        bool HasLineOfSight(Health h)
        {
            Vector3 eye = transform.position + Vector3.up * 1.5f;
            Vector3 to = h.Center;
            if (!Physics.Linecast(eye, to, out RaycastHit hit, sightMask, QueryTriggerInteraction.Ignore)) return true;
            // the first thing hit is the target itself or ourselves -> still visible
            return hit.collider.transform.IsChildOf(transform) || hit.collider.GetComponentInParent<Health>() == h;
        }
    }
}
