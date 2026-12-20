using UnityEngine;

/// Boss counting, with no scene access so EditMode tests can drive it.
/// Damage fills a meter; a full meter knocks the boss down. One hit while down (normal or Focus slice)
/// counts as a down-hit and stands it back up. The downsToKill-th down-hit kills it.
public class BossCycle
{
    public readonly int damageToDown, downsToKill;
    public int Meter { get; private set; }
    public int DownHits { get; private set; }
    public bool IsDown { get; private set; }
    public bool Dead { get; private set; }
    public bool IsFinalDown => IsDown && DownHits == downsToKill - 1;

    public BossCycle(int damageToDown, int downsToKill)
    {
        this.damageToDown = Mathf.Max(1, damageToDown);
        this.downsToKill = Mathf.Max(1, downsToKill);
    }

    public void Hit(int damage)
    {
        if (Dead) return;
        if (IsDown)
        {
            DownHits++;
            StandUp();
            Dead = DownHits >= downsToKill;
            return;
        }
        Meter += damage;
        if (Meter >= damageToDown) IsDown = true;
    }

    /// Down time ran out with no hit: back up, this down does not count.
    public void StandUp() { IsDown = false; Meter = 0; }
}

/// Boss pattern: approach -> wind up -> strike -> retreat, again and again.
/// Takes over EnemyFollow's movement (EnemyFollow keeps gravity and forwards hits here).
/// shortcut: the player has no HP yet, so the strike only knocks the player back and shakes the camera.
[RequireComponent(typeof(EnemyFollow))]
public class BossBrain : MonoBehaviour
{
    public enum State { Approach, Windup, Strike, Retreat, Down }

    [Header("Pattern")]
    public float approachSpeed = 4f;
    public float attackRange = 3.5f;
    public float windupTime = 0.7f;            // the player's cue to dodge
    public float strikeRecover = 0.3f;
    public float retreatSpeed = 6f;
    public float retreatTime = 1f;
    public float turnSpeed = 360f;

    [Header("Strike")]
    public Vector3 strikeSize = new Vector3(3f, 2.5f, 3f);
    public float strikeReach = 2f;
    public float knockback = 3f;

    [Header("Parried")]
    [Tooltip("Stagger added when the player parries a strike.")] public int parryStagger = 25;
    [Tooltip("Seconds the boss stands open after being parried.")] public float parryStun = 1.2f;

    [Header("Down")]
    [Tooltip("Damage needed to knock the boss down.")] public int damageToDown = 60;
    [Tooltip("Down-hits needed to kill it.")] public int downsToKill = 4;
    [Tooltip("Seconds it stays down waiting for a hit.")] public float downTime = 4f;

    [Header("Debug")]
    public bool showDebug = true;

    public BossCycle Cycle { get; private set; }
    public State Current { get; private set; }

    EnemyFollow follow;
    CharacterController cc;
    Transform visual;
    Transform player;
    float timer;

    void Awake()
    {
        follow = GetComponent<EnemyFollow>();
        cc = GetComponent<CharacterController>();
        follow.followPlayer = false;                   // this script moves the boss
        visual = follow.model ? follow.model : transform;
        Cycle = new BossCycle(damageToDown, downsToKill);
    }

    void Start()
    {
        player = follow.target;
        Enter(State.Approach, 0f);
    }

    /// Called by EnemyFollow.TakeHit (normal attacks and Focus slices that do not sever).
    public void TakeHit(int damage)
    {
        bool wasDown = Cycle.IsDown;
        Cycle.Hit(damage);
        Debug.Log($"[Boss] hit {damage}: meter {Cycle.Meter}/{Cycle.damageToDown}, downs {Cycle.DownHits}/{Cycle.downsToKill}", this);
        Vector3 head = transform.position + Vector3.up * 2.4f * transform.localScale.y;
        if (Cycle.Dead)
        {
            Debug.Log("[Boss] DEAD", this);
            Juice.Popup(head, "EXECUTED", new Color(0.75f, 0.02f, 0.02f), 40);
            follow.Die();
            return;
        }
        if (!wasDown && Cycle.IsDown)
        {
            Debug.Log("[Boss] DOWN", this);
            Juice.Popup(head, Cycle.IsFinalDown ? "END IT" : "BROKEN", new Color(0.9f, 0.9f, 0.9f), 34);
            Juice.Impact(0.18f, 0.7f);
            Juice.Blood(head - Vector3.up, Vector3.up, 2f);
            Juice.ScreenFlash(new Color(0.3f, 0f, 0f, 0.3f), 0.25f);
            Juice.FovKick(5f);
            follow.Flash(new Color(0.55f, 0.55f, 0.6f), downTime);  // drained grey while it can be punished
            Enter(State.Down, downTime);
        }
        else if (wasDown)                                          // hit while down: gets up and backs off
        {
            Juice.Popup(head, $"{Cycle.DownHits}/{Cycle.downsToKill}", new Color(0.8f, 0.05f, 0.05f), 32);
            Juice.Blood(head - Vector3.up, Vector3.up, 3f);
            Juice.Impact(0.15f, 0.6f);
            Enter(State.Retreat, retreatTime);
        }
    }

    void Enter(State s, float time) { Current = s; timer = time; }

    void Update()
    {
        if (!player) return;
        timer -= Time.deltaTime;
        Vector3 flat = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up);
        Vector3 dir = flat.sqrMagnitude > 0.001f ? flat.normalized : visual.forward;

        switch (Current)
        {
            case State.Approach:
                Face(dir);
                if (flat.magnitude <= attackRange)
                {
                    follow.Flash(new Color(1f, 0.15f, 0.1f), windupTime);   // red = about to strike
                    Enter(State.Windup, windupTime);
                }
                else Move(dir * approachSpeed);
                break;
            case State.Windup:
                Face(dir);
                if (timer <= 0f)
                {
                    Juice.SlashArc(transform.position + Vector3.up * 1.2f * transform.localScale.y, visual.rotation,
                                   strikeReach + 1.5f, new Color(1f, 0.2f, 0.1f), 0.6f);
                    if (!Strike()) Enter(State.Strike, strikeRecover);
                }
                break;
            case State.Strike:
                if (timer <= 0f) Enter(State.Retreat, retreatTime);
                break;
            case State.Retreat:
                Face(dir);
                Move(-dir * retreatSpeed);
                if (timer <= 0f) Enter(State.Approach, 0f);
                break;
            case State.Down:
                if (timer <= 0f)
                {
                    Cycle.StandUp(); Debug.Log("[Boss] got up (no hit)", this);
                    Juice.Popup(transform.position + Vector3.up * 2.4f * transform.localScale.y, "RECOVERED", Color.gray, 26);
                    Enter(State.Approach, 0f);
                }
                break;
        }
    }

    void Move(Vector3 v) => cc.Move(v * Time.deltaTime);   // EnemyFollow adds gravity

    void Face(Vector3 dir) =>
        visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);

    /// Swings at the player. True if the player parried it (the boss is then staggered here).
    bool Strike()
    {
        Vector3 center = transform.position + visual.forward * strikeReach + Vector3.up * strikeSize.y * 0.5f;
        PlayerMovement parriedBy = null;
        Sfx.Play("swing_heavy", transform.position, 1f, 0.7f);
        HitboxService.Check(center, strikeSize, visual.rotation, hit =>
        {
            var p = hit.GetComponentInParent<PlayerMovement>();
            if (!p || parriedBy) return;
            if (p.TryParry()) { parriedBy = p; return; }
            p.Knock(visual.forward, knockback);
            Sfx.Play("hurt", p.transform.position, 1f, 0.85f);
            Juice.Impact(0.12f, 0.8f);
            Juice.ScreenFlash(new Color(1f, 0.1f, 0.05f, 0.35f), 0.25f);   // the player got hit
            Juice.Blood(hit.ClosestPoint(center), visual.forward, 1.5f);
            Debug.Log("[Boss] strike hit the player", this);
        }, ignore: transform);
        if (!parriedBy) return false;

        // parried: blades clash, the boss reels and stands open (or goes down if the stagger fills)
        Vector3 clash = Vector3.Lerp(parriedBy.transform.position, transform.position, 0.35f) + Vector3.up * 1.3f;
        Juice.Sparks(clash, -visual.forward, new Color(1f, 0.85f, 0.4f), 18);
        Juice.Popup(clash + Vector3.up, "PARRY", Color.white, 34);
        Sfx.Play("parry", clash, 1f, 0.85f);
        Juice.Impact(0.15f, 0.5f);
        Juice.ScreenFlash(new Color(1f, 1f, 1f, 0.3f), 0.1f);
        Juice.SlowMo(0.3f, 0.35f);
        Juice.FovKick(5f);
        Juice.ComboHit();
        Debug.Log("[Boss] strike PARRIED", this);
        follow.TakeHit(parryStagger);
        if (!Cycle.IsDown && !Cycle.Dead) Enter(State.Strike, parryStun);   // stands reeling: punish window
        return true;
    }

    void OnGUI()
    {
        if (!showDebug || !Application.isPlaying || Cycle == null) return;
        GUI.Label(new Rect(Screen.width / 2f - 150, 10, 300, 44),
            $"BOSS  {Current}  downs {Cycle.DownHits}/{Cycle.downsToKill}\nstagger {Cycle.Meter}/{Cycle.damageToDown}{(Cycle.IsDown ? $"  DOWN {timer:F1}s" : "")}");
    }
}
