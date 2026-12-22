using UnityEngine;

/// Enemy built like the Player: empty "Enemy" root holds the CharacterController (collider),
/// the model is a child. Tick followPlayer in the Inspector to make it chase the Player.
[RequireComponent(typeof(CharacterController))]
public class EnemyFollow : MonoBehaviour
{
    [Header("Behaviour")]
    public bool followPlayer = true;          // toggle live in the Inspector
    public Transform target;                  // empty = auto-find the Player
    public float speed = 4f;
    public float stopDistance = 1.5f;
    [Tooltip("During an air combo, enemies still on the ground back off to this distance and wait.")] public float waitRadius = 4f;
    public float turnSpeed = 540f;
    public float gravity = -30f;

    [Header("Attack (not the boss: BossBrain has its own)")]
    public bool canAttack = true;
    public float attackRange = 2f;
    [Tooltip("Startup before EVERY swing: the body glows white this long, then strikes. The cue to parry. The boss winds up longer.")] public float attackWindup = 0.4f;
    public float attackCooldownMin = 1.5f, attackCooldownMax = 3f;   // random, so a crowd doesn't swing in unison
    [Tooltip("Swings per attack: 1-2-3, then the 4th is the heavy finisher.")] public int comboHits = 4;
    [Tooltip("Pause after a swing (no glow) before the next swing's startup.")] public float comboGap = 0.2f;
    public Vector3 attackSize = new Vector3(1.8f, 2f, 2f);
    public float attackKnock = 2f;
    public int attackDamage = 8;
    public int finisherDamage = 15;
    [Tooltip("Seconds stunned after the player parries this enemy.")] public float parriedStun = 1.5f;
    [Tooltip("Swings alternate left/right (Attack1/Attack2). Off = every swing comes from the same side (kfcHammer: its head is the hammer).")]
    public bool alternateSwings = true;

    [Header("Health")]
    public int hp = 30;

    [Header("Stun")]
    [Tooltip("Fraction of max HP where the enemy stops and is stunned (once).")]
    [Range(0f, 1f)] public float stunHpPercent = 0.1f;
    [Tooltip("Seconds the enemy stays stunned.")] public float stunDuration = 4f;
    public bool IsStunned => stunTimer > 0f || (boss && boss.Cycle.IsDown);
    /// Arcane Focus may cut it apart: always for normal enemies, only on the last down for a boss.
    public bool CanSever => !boss || boss.Cycle.IsFinalDown;
    public float HpRatio => maxHp > 0 ? (float)hp / maxHp : 1f;
    /// Launched into the air (air combo) and not landed yet.
    public bool Airborne { get; private set; }
    /// The boss only goes up while it is down.
    public bool CanLaunch => !boss || boss.Cycle.IsDown;

    /// Throws the enemy straight up by height metres; it hangs at the top while AirCombo.Shared runs.
    public void Launch(float height)
    {
        Airborne = true;
        PassThroughPlayer(true);   // the player jumps up beside it: rising into its feet would stall the air combo
        knockVel = Vector3.zero;
        vVel = Mathf.Sqrt(2f * -gravity * Mathf.Max(0.5f, height));
    }

    void PassThroughPlayer(bool on)
    {
        if (cc && target && target.TryGetComponent(out CharacterController pc)) Physics.IgnoreCollision(cc, pc, on);
    }

    [Header("Refs")]
    [Tooltip("Child model. Empty = first child.")] public Transform model;

    [Header("Debug")]
    public bool showDebug = false;

    CharacterController cc;
    Transform visual;
    float vVel;
    float dist;
    int maxHp;
    float stunTimer;
    float attackCd = 1f, windupLeft;
    int comboLeft;      // swings still to come in the current combo
    bool telegraphed;   // this swing's white startup has been shown
    static readonly Color startupGlow = new Color(2.5f, 2.5f, 2.5f);
    bool stunUsed;      // stun triggers once; after that the enemy can be killed normally
    BossBrain boss;     // set = hits and kills go to the boss pattern instead

    [Header("Juice")]
    public Color hitFlash = Color.white;
    public float flashTime = 0.08f;
    public float squash = 0.25f;           // how much the model squashes on a hit
    public float squashTime = 0.15f;
    public float knockDecay = 30f;         // knockback speed lost per second

    Renderer[] rends;
    MaterialPropertyBlock mpb;
    float flashLeft, squashLeft;
    Vector3 baseScale, knockVel;
    Animator anim;      // optional: states Idle, Walk, Attack1, Attack2, Finisher (missing ones are skipped)
    string animCur;
    float animLock;     // an attack clip is playing: no Idle/Walk until it ends

    void PlayAnim(string state, float fade, bool restart = false)
    {
        if (!anim || (!restart && animCur == state) || !anim.HasState(0, Animator.StringToHash(state))) return;
        anim.CrossFadeInFixedTime(state, fade, 0, 0f);
        animCur = state;
    }

    void Awake()
    {
        maxHp = hp;
        boss = GetComponent<BossBrain>();
        cc = GetComponent<CharacterController>();
        if (!model && transform.childCount > 0) model = transform.GetChild(0);
        visual = model ? model : transform;
        baseScale = visual.localScale;
        rends = GetComponentsInChildren<Renderer>();
        anim = GetComponentInChildren<Animator>();
        mpb = new MaterialPropertyBlock();
        if (!target) { var p = FindFirstObjectByType<PlayerMovement>(); if (p) target = p.transform; }
        if (!target) Debug.LogWarning("[Enemy] No Player found to follow.", this);

        foreach (var c in GetComponentsInChildren<Collider>())
            if (c.gameObject != gameObject)
                Debug.LogWarning($"[Enemy] Collider on '{c.name}' - belongs on '{name}'.", c);
    }

    /// Spawner hook (boss HP): sets HP and max HP after Awake already ran.
    public void SetMaxHp(int value) { hp = maxHp = value; }

    [Tooltip("Speed the ragdoll is thrown away from the player on death.")] public float ragdollPush = 6f;
    [Tooltip("Boss only: seconds (game time) its wreck stands to be cut apart in Focus before it blows apart.")] public float wreckTime = 3f;
    /// Set by blade-mode severing: the cut pieces replace the body, so no ragdoll.
    [HideInInspector] public bool noRagdoll;

    /// Finisher hook: the only way to kill a stunned enemy.
    public void Kill()
    {
        if (boss) { if (boss.Cycle.IsFinalDown) boss.TakeHit(0); return; } // the boss dies only from its last down-hit
        Debug.Log($"[Enemy] '{name}' killed", this); Die();
    }

    /// Death burst, then removal. The boss calls it too.
    public void Die()
    {
        Vector3 c = transform.position + Vector3.up * cc.height * 0.5f * transform.localScale.y;
        if (boss) Juice.Sparks(c, Vector3.up, new Color(1f, 0.65f, 0.25f), 40);   // the mech sparks, it does not bleed
        else Juice.Blood(c, Vector3.up, 2.5f);
        Juice.Dust(transform.position, Vector3.zero, boss ? 24 : 10, boss ? 1.6f : 1f);   // the body hits the floor
        Sfx.Play("death", c, boss ? 1f : 0.7f, boss ? 0.7f : 1f);
        Juice.Impact(boss ? 0.25f : 0.08f, boss ? 1f : 0.35f);
        Juice.SlowMo(boss ? 0.15f : 0.35f, boss ? 1.5f : 0.2f);   // a beat of slow motion on every kill
        Juice.FovKick(boss ? 10f : 3f);
        Juice.ScreenFlash(boss ? new Color(0.6f, 0f, 0f, 0.6f) : new Color(0.4f, 0f, 0f, 0.15f), boss ? 0.5f : 0.15f);
        if (!noRagdoll && visual != transform)
        {
            Vector3 away = target ? Vector3.ProjectOnPlane(transform.position - target.position, Vector3.up).normalized : -visual.forward;
            visual.localScale = baseScale;   // not mid-squash
            if (boss)
            {
                // a robot: no jointed ragdoll (it stretched the rigid parts). It freezes standing as a wreck that
                // Focus can cut apart; left alone it blows apart into rigid pieces (MechWreck -> Ragdoll.Shatter).
                visual.SetParent(null, true);
                foreach (var a in visual.GetComponentsInChildren<Animator>()) a.enabled = false;
                foreach (var r in visual.GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(null);   // drop the hit-flash tint
                visual.gameObject.AddComponent<SliceCorpse>();
                var wreck = visual.gameObject.AddComponent<MechWreck>();
                wreck.life = wreckTime;
                wreck.push = away * ragdollPush * 0.3f;
            }
            else Ragdoll.Spawn(visual, away * ragdollPush + Vector3.up * ragdollPush * 0.4f, 6f);
        }
        Destroy(gameObject);
    }

    /// Tints every renderer for a moment (hit flash, boss wind-up warning).
    public void Flash(Color color, float time)
    {
        mpb.SetColor("_BaseColor", color); mpb.SetColor("_Color", color);  // URP Lit / Built-in
        foreach (var r in rends) if (r) r.SetPropertyBlock(mpb);
        flashLeft = time;
    }

    /// Pushes the enemy along v (m/s), fading out. The boss stands its ground.
    public void Knock(Vector3 v) { if (!boss) knockVel = Vector3.ProjectOnPlane(v, Vector3.up); }

    public void TakeHit(int damage)
    {
        if (damage > 0)
        {
            Flash(hitFlash, flashTime);
            squashLeft = squashTime;
        }
        if (boss) { boss.TakeHit(damage); return; }
        // after the stun, HP stays stuck at the threshold: normal hits no longer lower it (use Kill())
        if (stunUsed) { Debug.Log($"[Enemy] '{name}' hit ignored, hp stays {hp}", this); return; }

        int floor = Mathf.CeilToInt(maxHp * stunHpPercent);
        // a hit that would take HP down to the threshold (or past it) leaves it there and stuns instead
        if (!stunUsed && hp > floor && hp - damage <= floor)
        {
            hp = floor; stunUsed = true; stunTimer = stunDuration;
            Debug.Log($"[Enemy] '{name}' STUNNED at hp={hp} for {stunDuration}s", this);
            Juice.Popup(transform.position + Vector3.up * 2.6f, "STAGGERED", new Color(0.9f, 0.9f, 0.9f), 26);
            Sfx.Play("stagger", transform.position);
            Juice.Impact(0.1f, 0.4f);
            return;
        }
        hp -= damage;
        Debug.Log($"[Enemy] '{name}' took {damage}, hp={hp}", this);
        if (hp <= 0) Die(); // LockOn releases itself when its target is gone
    }

    void Update()
    {
        if (flashLeft > 0f && (flashLeft -= Time.deltaTime) <= 0f)
        {
            mpb.Clear();
            foreach (var r in rends) if (r) r.SetPropertyBlock(mpb);
        }
        float sq = squashLeft > 0f ? (squashLeft -= Time.deltaTime) / squashTime * squash : 0f;
        visual.localScale = Vector3.Scale(baseScale, new Vector3(1f + sq, 1f - sq, 1f + sq));

        Vector3 move = knockVel;
        knockVel = Vector3.MoveTowards(knockVel, Vector3.zero, knockDecay * Time.deltaTime);
        dist = target ? Vector3.Distance(transform.position, target.position) : 0f;

        if (stunTimer > 0f) stunTimer -= Time.deltaTime;

        if (!boss && canAttack && target) TickAttack();

        bool walking = false;
        if (followPlayer && target && stunTimer <= 0f && !Airborne && comboLeft == 0)
        {
            Vector3 flat = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
            Vector3 dir = flat.normalized;
            // during an air combo, wait in a ring around it instead of crowding under the player's feet
            if (AirCombo.Shared.Active) { if (flat.magnitude < waitRadius) { move -= dir * speed; walking = true; } }
            else if (flat.magnitude > stopDistance) { move += dir * speed; walking = true; }
            if (dir != Vector3.zero)
                visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
        }

        if (Airborne && cc.isGrounded && vVel < 0f) { Airborne = false; PassThroughPlayer(false); }   // landed
        if (cc.isGrounded && vVel < 0f) vVel = -2f;
        else if (Airborne && vVel <= 0f && AirCombo.Shared.Active) vVel = 0f;   // hang at the top while the combo runs
        else vVel += gravity * Time.deltaTime;
        cc.Move((move + Vector3.up * vVel) * Time.deltaTime);

        if (animLock > 0f) animLock -= Time.deltaTime;
        else if (!boss) PlayAnim(walking ? "Walk" : "Idle", 0.15f);   // BossBrain drives the boss's clips
    }

    // close enough -> combo of comboHits swings. Every swing: comboGap pause, then attackWindup of white glow (startup), then the strike.
    // Stunned (a parry stuns) or launched mid-combo = the rest of the combo is dropped.
    void TickAttack()
    {
        if (comboLeft > 0)
        {
            if (IsStunned || Airborne) { comboLeft = 0; windupLeft = 0f; telegraphed = false; StopFlash(); return; }
            Vector3 to = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
            if (to != Vector3.zero)   // keep tracking the player between swings
                visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(to), turnSpeed * Time.deltaTime);
            windupLeft -= Time.deltaTime;
            if (!telegraphed && windupLeft <= attackWindup) Telegraph(windupLeft, comboHits - comboLeft + 1);
            if (windupLeft > 0f) return;
            StopFlash();
            telegraphed = false;
            StrikePlayer(comboHits - --comboLeft);
            windupLeft = comboGap + attackWindup;
            if (comboLeft == 0) { windupLeft = 0f; attackCd = Random.Range(attackCooldownMin, attackCooldownMax); }
            return;
        }
        attackCd -= Time.deltaTime;
        float flat = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up).magnitude;
        if (attackCd > 0f || IsStunned || Airborne || AirCombo.Shared.Active || flat > attackRange) return;
        comboLeft = Mathf.Max(1, comboHits);
        windupLeft = attackWindup;   // first swing: startup right away
    }

    /// Startup cue: glows white (HDR, so it reads even on a pale body) until the strike, plus a glint and a small pull-back.
    void Telegraph(float time, int n)
    {
        telegraphed = true;
        // the clip starts now, so its strike frame (authored at attackWindup) lands with the hit check
        string clip = n >= comboHits ? "Finisher" : alternateSwings && n % 2 == 0 ? "Attack2" : "Attack1";
        if (anim && !anim.HasState(0, Animator.StringToHash(clip))) clip = "Attack1";
        PlayAnim(clip, 0.05f, restart: true);
        animLock = time + 0.35f;   // strike + a short recovery before Idle/Walk take over
        Flash(startupGlow, Mathf.Max(time, 0.01f));
        Juice.Sparks(transform.position + Vector3.up * 1.6f + visual.forward * 0.4f, Vector3.up, Color.white, 4);
        Knock(-visual.forward * 3f);
    }

    void StopFlash() { flashLeft = Mathf.Min(flashLeft, 0.0001f); }

    /// Swing number n of the combo (1..comboHits). The last one is the finisher: bigger lunge and knockback.
    void StrikePlayer(int n)
    {
        bool finisher = n >= comboHits;
        Knock(visual.forward * (finisher ? 7f : 3f));   // step into each swing (a parry below overrides it with a reel-back)
        Vector3 center = transform.position + visual.forward * (attackSize.z * 0.5f + 0.3f) + Vector3.up;
        // swings alternate sides; the finisher comes straight down
        Quaternion arc = visual.rotation * Quaternion.Euler(0f, 0f, finisher ? 90f : (!alternateSwings || n % 2 == 0 ? 35f : -35f));
        Juice.SlashArc(transform.position + Vector3.up * 1.1f, arc, attackSize.z * (finisher ? 1.3f : 1f),
                       new Color(1f, 0.25f, 0.15f), finisher ? 0.45f : 0.25f, 0f);
        float knock = finisher ? attackKnock * 2.5f : attackKnock * 0.5f;
        Sfx.Play(finisher ? "swing_heavy" : "swing", transform.position, 0.8f, 0.85f);   // lower than the player's blade
        PlayerMovement parriedBy = null;
        HitboxService.Check(center, attackSize, visual.rotation, hit =>
        {
            var p = hit.GetComponentInParent<PlayerMovement>();
            if (!p || parriedBy || p.CurrentState == PlayerMovement.State.Dodge) return;   // dodge i-frames, same rule as BossBullet
            if (p.TryParry()) { parriedBy = p; return; }
            p.Knock(visual.forward, knock);
            p.Hurt(finisher ? finisherDamage : attackDamage);
            Sfx.Play("hurt", p.transform.position, finisher ? 1f : 0.75f);
            Sfx.Play("metal_hit", p.transform.position, 0.6f, 0.8f, 0.1f);   // the player is armour too
            Juice.Impact(finisher ? 0.1f : 0.04f, finisher ? 0.6f : 0.25f);
            Juice.ScreenFlash(new Color(1f, 0.1f, 0.05f, 0.25f), 0.15f);   // the player got hit
            Juice.Blood(hit.ClosestPoint(center), visual.forward, 0.8f);
        }, ignore: transform);
        if (!parriedBy) return;

        // parried: sparks, reel back, stunned (and so cuttable in Arcane Focus)
        Vector3 clash = Vector3.Lerp(parriedBy.transform.position, transform.position, 0.4f) + Vector3.up * 1.2f;
        Juice.Sparks(clash, -visual.forward, new Color(1f, 0.85f, 0.4f), 12);
        Juice.Popup(clash + Vector3.up * 0.6f, "PARRY", Color.white, 28);
        Sfx.Play("parry", clash);
        Juice.Impact(0.1f, 0.35f);
        Juice.SlowMo(0.4f, 0.25f);
        Juice.ComboHit();
        stunTimer = parriedStun;
        Knock(-visual.forward * 6f);
        Debug.Log($"[Enemy] '{name}' was parried", this);
    }

    void OnDrawGizmos()
    {
        if (!showDebug) return;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, stopDistance);
        if (Application.isPlaying && followPlayer && target)
            Gizmos.DrawLine(transform.position + Vector3.up, target.position + Vector3.up);
    }

    void OnGUI()
    {
        if (!showDebug || !Camera.main || !Application.isPlaying) return;
        Vector3 p = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 2.2f);
        if (p.z < 0) return;
        GUI.Label(new Rect(p.x - 60, Screen.height - p.y, 120, 40),
            $"Enemy HP {hp}/{maxHp}\n{(IsStunned ? $"STUN {stunTimer:F1}s" : followPlayer ? "FOLLOW" : "IDLE")}  {dist:F1}m");
    }
}
