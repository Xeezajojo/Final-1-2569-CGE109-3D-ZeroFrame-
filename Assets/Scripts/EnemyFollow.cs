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
        knockVel = Vector3.zero;
        vVel = Mathf.Sqrt(2f * -gravity * Mathf.Max(0.5f, height));
    }

    [Header("Refs")]
    [Tooltip("Child model. Empty = first child.")] public Transform model;

    [Header("Debug")]
    public bool showDebug = true;

    CharacterController cc;
    Transform visual;
    float vVel;
    float dist;
    int maxHp;
    float stunTimer;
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

    void Awake()
    {
        maxHp = hp;
        boss = GetComponent<BossBrain>();
        cc = GetComponent<CharacterController>();
        if (!model && transform.childCount > 0) model = transform.GetChild(0);
        visual = model ? model : transform;
        baseScale = visual.localScale;
        rends = GetComponentsInChildren<Renderer>();
        mpb = new MaterialPropertyBlock();
        if (!target) { var p = FindFirstObjectByType<PlayerMovement>(); if (p) target = p.transform; }
        if (!target) Debug.LogWarning("[Enemy] No Player found to follow.", this);

        foreach (var c in GetComponentsInChildren<Collider>())
            if (c.gameObject != gameObject)
                Debug.LogWarning($"[Enemy] Collider on '{c.name}' - belongs on '{name}'.", c);
    }

    /// Spawner hook (boss HP): sets HP and max HP after Awake already ran.
    public void SetMaxHp(int value) { hp = maxHp = value; }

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
        Juice.Blood(c, Vector3.up, boss ? 6f : 2.5f);
        Juice.Impact(boss ? 0.25f : 0.08f, boss ? 1f : 0.35f);
        Juice.SlowMo(boss ? 0.15f : 0.35f, boss ? 1.5f : 0.2f);   // a beat of slow motion on every kill
        Juice.FovKick(boss ? 10f : 3f);
        Juice.ScreenFlash(boss ? new Color(0.6f, 0f, 0f, 0.6f) : new Color(0.4f, 0f, 0f, 0.15f), boss ? 0.5f : 0.15f);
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

        if (followPlayer && target && stunTimer <= 0f && !Airborne)
        {
            Vector3 flat = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
            Vector3 dir = flat.normalized;
            // during an air combo, wait in a ring around it instead of crowding under the player's feet
            if (AirCombo.Shared.Active) { if (flat.magnitude < waitRadius) move -= dir * speed; }
            else if (flat.magnitude > stopDistance) move += dir * speed;
            if (dir != Vector3.zero)
                visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
        }

        if (Airborne && cc.isGrounded && vVel < 0f) Airborne = false;   // landed
        if (cc.isGrounded && vVel < 0f) vVel = -2f;
        else if (Airborne && vVel <= 0f && AirCombo.Shared.Active) vVel = 0f;   // hang at the top while the combo runs
        else vVel += gravity * Time.deltaTime;
        cc.Move((move + Vector3.up * vVel) * Time.deltaTime);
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
