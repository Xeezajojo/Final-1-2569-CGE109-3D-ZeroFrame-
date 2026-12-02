using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Simple test enemy. Chases the player, telegraphs a strike (parry it or dodge it),
    /// gets launched / juggled by hits, and once its health drops to the stagger threshold it
    /// glows and can be finished with a Blade Mode cut (Zandatsu). Respawns afterwards.
    /// </summary>
    [RequireComponent(typeof(Health), typeof(Rigidbody))]
    public class TrainingDummy : MonoBehaviour, IThreat, IZandatsuTarget
    {
        [Header("Behaviour")]
        public bool aggressive = true;
        public float moveSpeed = 3f;
        public float attackRange = 2.4f;
        public float strikeRange = 2.9f;
        public float telegraphTime = 0.7f;
        public float recoverTime = 0.8f;
        public float attackCooldown = 1.6f;
        public float attackDamage = 12f;
        public float strikeKnockback = 6f;
        public float juggleLift = 4f;

        [Header("Zandatsu")]
        [Range(0f, 0.9f)] public float staggerThreshold = 0.35f;
        public float staggerDuration = 8f;
        public float respawnDelay = 5f;

        enum State { Chase, Telegraph, Recover, Stun, Dead }

        State state = State.Chase;
        float timer, cooldown, flash, staggerClock, groundCheckDistance;
        Health hp;
        Health player;
        Rigidbody rb;
        Renderer rend;
        Collider col;
        Sliceable sliceable;
        MaterialPropertyBlock mpb;
        Color baseColor = Color.white;
        Vector3 spawnPos;
        Quaternion spawnRot;

        public bool IsStaggered => !hp.Dead && hp.floorHealth > 0f && hp.current <= hp.floorHealth + 0.01f;

        // ---- IThreat ----
        public Transform ThreatTransform => transform;
        public bool IsThreatening(out float timeToImpact)
        {
            timeToImpact = timer;
            return state == State.Telegraph;
        }
        public void OnParried(GameObject by)
        {
            hp.TakeHit(new HitInfo { damage = 18f, point = hp.Center, direction = -transform.forward, knockback = 0f, attacker = by });
            state = State.Stun;
            timer = 1.6f;
            flash = 0.15f;
            rb.linearVelocity = -transform.forward * 3f;
        }

        // ---- IZandatsuTarget ----
        public bool ZandatsuReady => IsStaggered;
        public Vector3 WeakPoint => hp.Center + Vector3.up * 0.1f;
        public void OnZandatsu(Plane cutPlane, GameObject by)
        {
            if (sliceable != null) sliceable.Cut(cutPlane);
            hp.Kill();
        }

        void Awake()
        {
            hp = GetComponent<Health>();
            rb = GetComponent<Rigidbody>();
            rend = GetComponent<Renderer>();
            col = GetComponent<Collider>();
            sliceable = GetComponent<Sliceable>();
            mpb = new MaterialPropertyBlock();

            rb.constraints = RigidbodyConstraints.FreezeRotation;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            hp.isEnemy = true;
            hp.floorHealth = hp.maxHealth * staggerThreshold;

            if (rend != null && rend.sharedMaterial != null)
            {
                var m = rend.sharedMaterial;
                if (m.HasProperty("_BaseColor")) baseColor = m.GetColor("_BaseColor");
                else if (m.HasProperty("_Color")) baseColor = m.GetColor("_Color");
            }
            groundCheckDistance = (col != null ? col.bounds.extents.y : 1f) + 0.12f;
            spawnPos = transform.position;
            spawnRot = transform.rotation;
        }

        void OnEnable()
        {
            hp.Damaged += OnDamaged;
            hp.Died += OnDied;
        }

        void OnDisable()
        {
            hp.Damaged -= OnDamaged;
            hp.Died -= OnDied;
        }

        void Start()
        {
            var motor = FindFirstObjectByType<RaidenMotor>();
            if (motor != null) player = motor.GetComponent<Health>();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (state == State.Dead)
            {
                timer -= dt;
                if (timer <= 0f) Respawn();
                return;
            }

            bool grounded = Physics.Raycast(transform.position, Vector3.down, groundCheckDistance, ~0, QueryTriggerInteraction.Ignore);
            Vector3 v = rb.linearVelocity;
            cooldown -= dt;
            flash -= dt;

            // dazed: waits for the finisher, then recovers some health
            if (IsStaggered)
            {
                staggerClock += dt;
                v.x *= Mathf.Exp(-6f * dt);
                v.z *= Mathf.Exp(-6f * dt);
                rb.linearVelocity = v;
                if (staggerClock > staggerDuration)
                {
                    hp.current = hp.maxHealth * 0.6f;
                    state = State.Chase;
                }
                ApplyColor();
                return;
            }
            staggerClock = 0f;

            Vector3 to = player != null ? player.transform.position - transform.position : Vector3.zero;
            to.y = 0f;
            float dist = to.magnitude;
            Vector3 dir = dist > 0.01f ? to / dist : transform.forward;
            bool playerAlive = player != null && !player.Dead;

            switch (state)
            {
                case State.Chase:
                    if (!aggressive || !playerAlive) { Damp(ref v, dt); break; }
                    Face(dir, 540f * dt);
                    if (grounded)
                    {
                        Vector3 h = dist > attackRange ? dir * moveSpeed : Vector3.zero;
                        v.x = h.x; v.z = h.z;
                    }
                    if (dist <= attackRange && cooldown <= 0f && grounded)
                    {
                        state = State.Telegraph;
                        timer = telegraphTime;
                    }
                    break;

                case State.Telegraph:
                    timer -= dt;
                    if (timer > 0.2f) Face(dir, 360f * dt);
                    Damp(ref v, dt);
                    if (timer <= 0f) Strike(dir, dist);
                    break;

                case State.Recover:
                    timer -= dt;
                    Damp(ref v, dt);
                    if (timer <= 0f) state = State.Chase;
                    break;

                case State.Stun:
                    timer -= dt;
                    if (grounded) Damp(ref v, dt);
                    if (timer <= 0f && grounded) state = State.Chase;
                    break;
            }

            rb.linearVelocity = v;
            ApplyColor();
        }

        void Strike(Vector3 dir, float dist)
        {
            state = State.Recover;
            timer = recoverTime;
            cooldown = attackCooldown;
            flash = 0.1f;

            if (player == null || player.Dead) return;
            bool inFront = Vector3.Angle(transform.forward, dir) < 80f;
            if (dist <= strikeRange && inFront)
            {
                player.TakeHit(new HitInfo
                {
                    damage = attackDamage,
                    point = player.Center,
                    direction = dir,
                    knockback = strikeKnockback,
                    heavy = true,
                    attacker = gameObject,
                });
            }
        }

        void OnDamaged(HitInfo hit)
        {
            if (state == State.Dead) return;
            flash = 0.09f;
            staggerClock = 0f;

            bool interrupts = hit.heavy || hit.launch > 0f;
            Vector3 v = rb.linearVelocity;
            bool grounded = Physics.Raycast(transform.position, Vector3.down, groundCheckDistance, ~0, QueryTriggerInteraction.Ignore);

            if (state == State.Telegraph && !interrupts)
            {
                // super-armor on its wind-up: light hits don't stop it
                rb.linearVelocity = new Vector3(v.x, v.y, v.z) + hit.direction * (hit.knockback * 0.25f);
                return;
            }

            state = State.Stun;
            timer = hit.launch > 0f ? 0.9f : (hit.heavy ? 0.6f : 0.35f);
            cooldown = Mathf.Max(cooldown, 0.9f);

            float vy = v.y;
            if (hit.launch > 0f) vy = hit.launch;
            else if (!grounded) vy = Mathf.Max(vy, juggleLift);

            Vector3 kb = hit.direction * hit.knockback;
            rb.linearVelocity = new Vector3(kb.x, vy, kb.z);
        }

        void OnDied()
        {
            if (state == State.Dead) return;
            state = State.Dead;
            timer = respawnDelay;
            SetVisible(false);
            rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        void Respawn()
        {
            transform.SetPositionAndRotation(spawnPos, spawnRot);
            rb.isKinematic = false;
            rb.linearVelocity = Vector3.zero;
            hp.Revive();
            hp.floorHealth = hp.maxHealth * staggerThreshold;
            state = State.Chase;
            cooldown = 1f;
            staggerClock = 0f;
            SetVisible(true);
        }

        void SetVisible(bool visible)
        {
            if (rend != null) rend.enabled = visible;
            if (col != null) col.enabled = visible;
        }

        void Face(Vector3 dir, float maxDegrees)
        {
            if (dir.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), maxDegrees);
        }

        static void Damp(ref Vector3 v, float dt)
        {
            float k = Mathf.Exp(-10f * dt);
            v.x *= k;
            v.z *= k;
        }

        void ApplyColor()
        {
            if (rend == null) return;
            Color c = baseColor;
            if (flash > 0f) c = Color.white;
            else if (IsStaggered) c = Color.Lerp(new Color(1f, 0.75f, 0.1f), Color.white, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f));
            else if (state == State.Telegraph)
            {
                float k = 1f - Mathf.Clamp01(timer / Mathf.Max(0.01f, telegraphTime));
                c = Color.Lerp(baseColor, new Color(1f, 0.05f, 0.05f), 0.4f + 0.6f * k);
            }
            rend.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", c);
            mpb.SetColor("_Color", c);
            rend.SetPropertyBlock(mpb);
        }
    }
}

// RisingKit
