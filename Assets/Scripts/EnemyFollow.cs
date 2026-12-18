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
    public float turnSpeed = 540f;
    public float gravity = -30f;

    [Header("Health")]
    public int hp = 30;

    [Header("Stun")]
    [Tooltip("Fraction of max HP where the enemy stops and is stunned (once).")]
    [Range(0f, 1f)] public float stunHpPercent = 0.1f;
    [Tooltip("Seconds the enemy stays stunned.")] public float stunDuration = 4f;
    public bool IsStunned => stunTimer > 0f;
    public float HpRatio => maxHp > 0 ? (float)hp / maxHp : 1f;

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

    void Awake()
    {
        maxHp = hp;
        cc = GetComponent<CharacterController>();
        if (!model && transform.childCount > 0) model = transform.GetChild(0);
        visual = model ? model : transform;
        if (!target) { var p = FindFirstObjectByType<PlayerMovement>(); if (p) target = p.transform; }
        if (!target) Debug.LogWarning("[Enemy] No Player found to follow.", this);

        foreach (var c in GetComponentsInChildren<Collider>())
            if (c.gameObject != gameObject)
                Debug.LogWarning($"[Enemy] Collider on '{c.name}' - belongs on '{name}'.", c);
    }

    /// Spawner hook (boss HP): sets HP and max HP after Awake already ran.
    public void SetMaxHp(int value) { hp = maxHp = value; }

    /// Finisher hook: the only way to kill a stunned enemy.
    public void Kill() { Debug.Log($"[Enemy] '{name}' killed", this); Destroy(gameObject); }

    public void TakeHit(int damage)
    {
        // after the stun, HP stays stuck at the threshold: normal hits no longer lower it (use Kill())
        if (stunUsed) { Debug.Log($"[Enemy] '{name}' hit ignored, hp stays {hp}", this); return; }

        int floor = Mathf.CeilToInt(maxHp * stunHpPercent);
        // a hit that would take HP down to the threshold (or past it) leaves it there and stuns instead
        if (!stunUsed && hp > floor && hp - damage <= floor)
        {
            hp = floor; stunUsed = true; stunTimer = stunDuration;
            Debug.Log($"[Enemy] '{name}' STUNNED at hp={hp} for {stunDuration}s", this);
            return;
        }
        hp -= damage;
        Debug.Log($"[Enemy] '{name}' took {damage}, hp={hp}", this);
        if (hp <= 0) Destroy(gameObject); // LockOn releases itself when its target is gone
    }

    void Update()
    {
        Vector3 move = Vector3.zero;
        dist = target ? Vector3.Distance(transform.position, target.position) : 0f;

        if (stunTimer > 0f) stunTimer -= Time.deltaTime;

        if (followPlayer && target && stunTimer <= 0f && dist > stopDistance)
        {
            Vector3 dir = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up).normalized;
            move = dir * speed;
            visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
        }

        vVel = cc.isGrounded ? -2f : vVel + gravity * Time.deltaTime;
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
