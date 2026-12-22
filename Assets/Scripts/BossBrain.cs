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

    /// 1 = melee, 2 = ranged once phase2AfterDowns down-hits have landed.
    public int Phase(int phase2AfterDowns) => DownHits >= phase2AfterDowns ? 2 : 1;
}

/// Robot boss with two phases, picked by how many down-hits have landed.
/// Phase 1 (melee):  Strafe (backs off, sliding sideways) -> Feint (snappy random left/right dashes)
///                   -> Charge (dash at the player) -> Windup (white glow = parry cue) -> Strike -> Strafe ...
/// Phase 2 (ranged): BackDash (far away) -> Shoot (Gatling: spin-up, then a stream that lags the player; immune) -> Reload (stands still, open) -> Feint -> BackDash ...
/// Any phase: a full stagger meter -> Down; a hit while down counts and stands it up.
/// Takes over EnemyFollow's movement (EnemyFollow keeps gravity and forwards hits here).
/// shortcut: the player has no HP yet, so strikes and bullets only knock the player back and shake the camera.
[RequireComponent(typeof(EnemyFollow))]
public class BossBrain : MonoBehaviour
{
    public enum State { Strafe, Feint, Charge, Windup, Strike, BackDash, Shoot, Reload, Down }

    [Header("Phases")]
    [Tooltip("Down-hits before phase 2 (ranged). 2 = downs 1-2 melee, 3-4 ranged.")] public int phase2AfterDowns = 2;
    public float turnSpeed = 720f;

    [Header("Phase 1: melee")]
    [Tooltip("Backs off to this distance while sliding sideways.")] public float strafeDistance = 7f;
    public float strafeSpeed = 6f;
    public float retreatSpeed = 6f;
    [Tooltip("Seconds of strafing (random between x and y).")] public Vector2 strafeTime = new Vector2(1.2f, 2f);
    [Tooltip("Random left/right dashes before the charge (min, max).")] public Vector2Int feints = new Vector2Int(2, 4);
    public float dashSpeed = 20f;
    public float dashTime = 0.16f;
    [Tooltip("Robot stop between dashes.")] public float dashPause = 0.22f;
    public float chargeSpeed = 18f;
    public float chargeMaxTime = 1.2f;
    public float attackRange = 3.5f;
    [Tooltip("White glow before the strike: the parry cue (same as normal NPCs).")] public float windupTime = 0.4f;
    public float strikeRecover = 0.3f;

    [Header("Strike")]
    public Vector3 strikeSize = new Vector3(3f, 2.5f, 3f);
    public float strikeReach = 2f;
    public float knockback = 3f;
    public int strikeDamage = 20;

    [Header("Parried")]
    [Tooltip("Stagger added when the player parries a strike.")] public int parryStagger = 25;
    [Tooltip("Seconds the boss stands open after being parried.")] public float parryStun = 1.2f;

    [Header("Phase 2: ranged")]
    public float shootDistance = 14f;
    public float backDashSpeed = 24f;
    public float backDashMaxTime = 1.2f;
    [Tooltip("Gatling spin-up (orange glow, barrel whir) before the stream: the cue to start running.")] public float spinUpTime = 0.9f;
    [Tooltip("Seconds of continuous fire.")] public float fireTime = 3.5f;
    [Tooltip("Bullets per second.")] public float fireRate = 14f;
    [Tooltip("Base swing speed of the stream after the player (deg/s).")]
    public float gatlingTurnSpeed = 32f;
    [Tooltip("Extra swing speed per degree the gun is off the player. The further off, the faster it catches up, so going behind it is " +
             "no hiding spot (180 deg off -> ~200 deg/s), but a sideways sprint (~40 deg/s at 14 m) still stays ~20 deg ahead of the stream.")]
    public float gatlingCatchUp = 1.6f;
    [Tooltip("Further off than this (e.g. the player got behind it) and it snaps round at full turnSpeed.")]
    public float gatlingSnapAngle = 60f;
    [Tooltip("Random spread of each bullet (degrees).")] public float gatlingJitter = 3f;
    public float bulletSpeed = 24f;
    [Tooltip("Knock per bullet: small, there are many.")] public float bulletKnock = 0.8f;
    [Tooltip("Stands still and open after shooting: the time to run in and hit it.")] public float reloadTime = 3f;

    [Header("Down")]
    [Tooltip("Damage needed to knock the boss down.")] public int damageToDown = 60;
    [Tooltip("Down-hits needed to kill it.")] public int downsToKill = 4;
    [Tooltip("Seconds it stays down waiting for a hit.")] public float downTime = 4f;

    [Header("Debug")]
    public bool showDebug = false;

    public BossCycle Cycle { get; private set; }
    public State Current { get; private set; }
    public int Phase => Cycle.Phase(phase2AfterDowns);
    /// Backing off to shoot, or shooting: hits bounce off.
    public bool Immune => Current == State.BackDash || Current == State.Shoot;

    static readonly Color Glow = new Color(2.5f, 2.5f, 2.5f);       // HDR white, same cue as normal NPCs
    static readonly Color ShotGlow = new Color(2.5f, 1.6f, 0.6f);   // orange-white: a volley is coming, dodge

    EnemyFollow follow;
    CharacterController cc;
    Transform visual;
    Transform player;
    float timer;
    int left;            // feint dashes still to come
    float shotTimer;     // time to the next Gatling bullet
    float strafeSide;    // +1 slides right, -1 left
    Vector3 dashVel;
    Animator anim;       // optional: states as named in Animate()
    string animCur;
    Vector3 lastPos;
    GatlingSpin gatling;
    bool strikePending;   // in Strike: the punch waits for the clip's OnHitFrame event
    float strikeLead = 0.15f;   // seconds from the start of the Strike clip to its OnHitFrame (read from the clip)

    void Awake()
    {
        anim = GetComponentInChildren<Animator>();
        HitFrameRelay.Attach(anim, transform);
        if (anim && anim.runtimeAnimatorController)
            foreach (var c in anim.runtimeAnimatorController.animationClips)
                if (c.name == "Strike") foreach (var ev in c.events) if (ev.functionName == "OnHitFrame") strikeLead = ev.time;
        gatling = gameObject.AddComponent<GatlingSpin>();   // spins the mech's barrels while it shoots (does nothing on a body without them)
        follow = GetComponent<EnemyFollow>();
        cc = GetComponent<CharacterController>();
        follow.followPlayer = false;                   // this script moves the boss
        visual = follow.model ? follow.model : transform;
        Cycle = new BossCycle(damageToDown, downsToKill);
    }

    void Start()
    {
        player = follow.target;
        Strafe();
    }

    Vector3 Head => transform.position + Vector3.up * 2.4f * transform.localScale.y;

    /// Called by EnemyFollow.TakeHit (normal attacks and Focus slices that do not sever).
    public void TakeHit(int damage)
    {
        if (Immune && damage > 0)
        {
            Juice.Sparks(Head - Vector3.up, player ? (player.position - transform.position).normalized : visual.forward, Color.white, 8);
            Juice.Popup(Head, "BLOCKED", new Color(0.7f, 0.75f, 0.8f), 24);
            Sfx.Play("parry", transform.position, 0.6f, 1.4f);
            return;
        }
        bool wasDown = Cycle.IsDown;
        int phaseBefore = Phase;
        Cycle.Hit(damage);
        Debug.Log($"[Boss] hit {damage}: meter {Cycle.Meter}/{Cycle.damageToDown}, downs {Cycle.DownHits}/{Cycle.downsToKill}, phase {Phase}", this);
        if (Cycle.Dead)
        {
            Debug.Log("[Boss] DEAD", this);
            Juice.Popup(Head, "SHUTDOWN", new Color(1f, 0.6f, 0.2f), 40);
            Juice.Popup(Head + Vector3.up, "FINISH IT  [Q]", Color.white, 30);
            // the wreck stands for a few seconds (EnemyFollow.Die -> MechWreck): a full Focus bar to cut it apart
            var focus = player ? player.GetComponent<ArcaneFocus>() : null;
            if (focus) focus.Refill();
            follow.Die();
            return;
        }
        if (!wasDown && Cycle.IsDown)
        {
            Debug.Log("[Boss] DOWN", this);
            Juice.Popup(Head, Cycle.IsFinalDown ? "END IT" : "BROKEN", new Color(0.9f, 0.9f, 0.9f), 34);
            Juice.Impact(0.18f, 0.7f);
            Juice.Sparks(Head - Vector3.up, Vector3.up, new Color(1f, 0.65f, 0.25f), 30);   // a robot: sparks, not blood
            Juice.ScreenFlash(new Color(0.3f, 0f, 0f, 0.3f), 0.25f);
            Juice.FovKick(5f);
            follow.Flash(new Color(0.55f, 0.55f, 0.6f), downTime);  // drained grey while it can be punished
            Enter(State.Down, downTime);
        }
        else if (wasDown)                                          // hit while down: gets up and goes on
        {
            Juice.Popup(Head, $"{Cycle.DownHits}/{Cycle.downsToKill}", new Color(0.8f, 0.05f, 0.05f), 32);
            Juice.Sparks(Head - Vector3.up, Vector3.up, new Color(1f, 0.65f, 0.25f), 40);
            Juice.Impact(0.15f, 0.6f);
            if (Phase == 2 && phaseBefore == 1)
            {
                Juice.Popup(Head + Vector3.up, "PHASE 2", new Color(1f, 0.6f, 0.2f), 30);
                Enter(State.BackDash, backDashMaxTime);           // first time in phase 2: straight out to range
            }
            else Resume();
        }
    }

    /// After a down: phase 1 backs off strafing, phase 2 dashes left/right and then backs off to shoot.
    void Resume()
    {
        if (Phase == 2) StartFeints();
        else Strafe();
    }

    void Enter(State s, float time)
    {
        if (s is State.BackDash or State.Charge)
        {
            Sfx.Play("dash_air", transform.position, 1f, 0.8f, 0.05f);   // bigger thrust, lower blast
            Juice.Dust(transform.position, Vector3.zero, 18, 1.4f, new Color(0.85f, 0.92f, 1f, 0.35f));   // pressure vented all round
        }
        Current = s; timer = time;
    }

    void Update()
    {
        if (!player) return;
        timer -= Time.deltaTime;
        Vector3 flat = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up);
        float dist = flat.magnitude;
        Vector3 dir = dist > 0.001f ? flat / dist : visual.forward;

        switch (Current)
        {
            case State.Strafe:
                Face(dir);
                Vector3 v = Side(dir) * strafeSide * strafeSpeed;
                if (dist < strafeDistance) v -= dir * retreatSpeed;
                Move(v);
                if (timer <= 0f) StartFeints();
                break;
            case State.Feint:
                Face(dir);
                if (timer > dashPause) Move(dashVel);              // dash, then a dead stop: robot
                if (timer <= 0f)
                {
                    if (--left > 0) NextDash(dir);
                    // phase 2: hugging it no longer keeps you safe from the gun; close in and it punches instead
                    else if (Phase == 2 && dist >= strafeDistance) Enter(State.BackDash, backDashMaxTime);
                    else Enter(State.Charge, chargeMaxTime);
                }
                break;
            case State.Charge:
                Face(dir);
                if (dist <= attackRange || timer <= 0f)
                {
                    follow.Flash(Glow, windupTime + strikeLead);   // white until the punch connects = parry now-ish
                    Juice.Sparks(Head, Vector3.up, Color.white, 6);
                    Enter(State.Windup, windupTime);
                }
                else Move(dir * chargeSpeed);
                break;
            case State.Windup:
                Face(dir);
                if (dist > attackRange * 0.7f) Move(dir * 2f);      // creep in so the strike still reaches
                if (timer <= 0f)
                {
                    // the punch lands on the Strike clip's OnHitFrame (HitFrame); the timer is only the fallback
                    strikePending = true;
                    Enter(State.Strike, strikeLead + 0.1f + strikeRecover);
                }
                break;
            case State.Strike:
                if (strikePending && timer <= strikeRecover) Punch();   // no event came (no Animator / interrupted)
                else if (!strikePending && timer <= 0f) Strafe();
                break;
            case State.BackDash:
                Face(dir);
                Move(-dir * backDashSpeed);
                if (dist >= shootDistance || timer <= 0f) StartGatling();
                break;
            case State.Shoot:
                if (timer > fireTime) { Face(dir); break; }            // spinning up: still turns freely
                float off = Vector3.Angle(Vector3.ProjectOnPlane(visual.forward, Vector3.up), dir);
                Face(dir, off > gatlingSnapAngle ? turnSpeed : gatlingTurnSpeed + off * gatlingCatchUp);   // lags a sprint, snaps round if far off
                for (shotTimer -= Time.deltaTime; shotTimer <= 0f; shotTimer += 1f / Mathf.Max(1f, fireRate)) Fire();
                if (timer <= 0f)
                {
                    Juice.Popup(Head, "RELOADING", new Color(0.6f, 0.8f, 1f), 26);
                    Sfx.Play("land", transform.position, 1f, 0.6f);   // barrels clunk to a stop
                    Enter(State.Reload, reloadTime);
                }
                break;
            case State.Reload:
                if (timer <= 0f) StartFeints();                    // not put down in time: dash about, back off, shoot again
                break;
            case State.Down:
                if (timer <= 0f)
                {
                    Cycle.StandUp(); Debug.Log("[Boss] got up (no hit)", this);
                    Juice.Popup(Head, "RECOVERED", Color.gray, 26);
                    Resume();
                }
                break;
        }
        Animate();
    }

    // Mech clips. It never walks: every move is a thruster dash, picked by where it moves relative to where it faces
    // (DashF/DashB/DashL/DashR). Windup cocks the pile bunker, Strike punches; GunCharge raises the gun and holds it through the stream, then Reload.
    void Animate()
    {
        Vector3 moved = Vector3.ProjectOnPlane(transform.position - lastPos, Vector3.up);
        lastPos = transform.position;
        if (!anim || Time.deltaTime <= 0f) return;
        string clip;
        // GunCharge does not loop: it ends raised and aimed and holds that pose through the whole stream
        // (the looping Shoot clip shook the gun). GatlingSpin adds a small recoil kick per round instead.
        if (Current == State.Shoot) clip = "GunCharge";
        else if (Current == State.Reload) clip = "Reload";   // 3 s, made for the default reloadTime
        else if (Current == State.Windup) clip = "Windup";
        else if (Current == State.Strike) clip = "Strike";
        else if (moved.magnitude / Time.deltaTime <= 0.5f) clip = "Idle";
        else
        {
            float f = Vector3.Dot(moved, visual.forward), s = Vector3.Dot(moved, visual.right);
            clip = Mathf.Abs(f) >= Mathf.Abs(s) ? (f >= 0f ? "DashF" : "DashB") : (s >= 0f ? "DashR" : "DashL");
        }
        if (clip == animCur || !anim.HasState(0, Animator.StringToHash(clip))) return;
        bool snap = clip is "Windup" or "Strike" or "GunCharge";   // attack poses cut in fast
        anim.CrossFadeInFixedTime(clip, snap ? 0.06f : 0.12f, 0, 0f);
        animCur = clip;
    }

    void Strafe()
    {
        strafeSide = Random.value < 0.5f ? -1f : 1f;
        Enter(State.Strafe, Random.Range(strafeTime.x, strafeTime.y));
    }

    void StartFeints()
    {
        left = Random.Range(feints.x, feints.y + 1);
        Vector3 to = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up);
        NextDash(to.sqrMagnitude > 0.001f ? to.normalized : visual.forward);
        Current = State.Feint;
    }

    // one snappy dash to a random side, drifting a little in or out
    void NextDash(Vector3 dir)
    {
        float side = Random.value < 0.5f ? -1f : 1f;
        dashVel = (Side(dir) * side + dir * Random.Range(-0.3f, 0.5f)).normalized * dashSpeed;
        timer = dashTime + dashPause;
        Sfx.Play("dash_air", transform.position, 0.8f, 1f, 0.1f);
        Juice.Dust(transform.position, -dashVel, 10, 1.1f, new Color(0.85f, 0.92f, 1f, 0.35f));   // jet of air out the far side
    }

    void StartGatling()
    {
        shotTimer = 0f;
        follow.Flash(ShotGlow, spinUpTime);
        Juice.Popup(Head, "!", ShotGlow, 34);
        Sfx.Play("gatling_spin", transform.position, 1f, 0.95f / spinUpTime, 0f);   // stretched to fit spinUpTime
        Enter(State.Shoot, spinUpTime + fireTime);
    }

    /// Animation Event (via HitFrameRelay): the Strike clip's contact frame.
    void HitFrame(AnimationEvent e)
    {
        if (Current == State.Strike && strikePending && e.animatorClipInfo.clip && e.animatorClipInfo.clip.name == "Strike") Punch();
    }

    void Punch()
    {
        strikePending = false;
        Juice.SlashArc(transform.position + Vector3.up * 1.2f * transform.localScale.y, visual.rotation,
                       strikeReach + 1.5f, new Color(1f, 0.2f, 0.1f), 0.6f);
        if (!Strike()) timer = strikeRecover;   // parried: Strike() already set the reel time
    }

    // one Gatling round from the barrels' tip to the point dead ahead of the boss (its facing lags the player), at the player's range and
    // chest height. The gun hangs at its side, so a shot parallel to the facing would pass beside a player it is looking straight at.
    void Fire()
    {
        float s = transform.localScale.y;
        Vector3 origin = gatling && gatling.HasMuzzle ? gatling.Muzzle
                       : transform.position + Vector3.up * 1.4f * s + visual.forward * 0.8f * s;
        if (gatling) gatling.Kick();
        float flat = Vector3.ProjectOnPlane(player.position - transform.position, Vector3.up).magnitude;
        float reach = Vector3.Dot(origin - transform.position, visual.forward);
        Vector3 at = transform.position + visual.forward * Mathf.Max(flat, reach + 2f);   // never behind the muzzle
        at.y = player.position.y + 1f;
        Vector3 aim = (at - origin).normalized;
        aim = Quaternion.Euler(Random.Range(-gatlingJitter, gatlingJitter), Random.Range(-gatlingJitter, gatlingJitter), 0f) * aim;
        BossBullet.Fire(origin, aim * bulletSpeed, bulletKnock);
        Sfx.Play("gatling_shot", origin, 0.6f, 1f, 0.08f);
        Juice.Sparks(origin, aim, ShotGlow, 2);
        Juice.Glow(origin, Random.Range(0.6f, 0.9f) * s, ShotGlow, 0.04f);   // muzzle flash
    }

    static Vector3 Side(Vector3 dir) => Vector3.Cross(Vector3.up, dir);   // to the boss's right when facing dir

    void Move(Vector3 v) => cc.Move(v * Time.deltaTime);   // EnemyFollow adds gravity

    void Face(Vector3 dir, float speed = -1f) =>
        visual.rotation = Quaternion.RotateTowards(visual.rotation, Quaternion.LookRotation(dir), (speed < 0f ? turnSpeed : speed) * Time.deltaTime);

    /// Swings at the player. True if the player parried it (the boss is then staggered here).
    bool Strike()
    {
        Vector3 center = transform.position + visual.forward * strikeReach + Vector3.up * strikeSize.y * 0.5f;
        PlayerMovement parriedBy = null;
        Sfx.Play("swing_heavy", transform.position, 1f, 0.7f);
        HitboxService.Check(center, strikeSize, visual.rotation, hit =>
        {
            var p = hit.GetComponentInParent<PlayerMovement>();
            if (!p || parriedBy || p.CurrentState == PlayerMovement.State.Dodge) return;   // dodge i-frames, same rule as BossBullet
            if (p.TryParry()) { parriedBy = p; return; }
            p.Knock(visual.forward, knockback);
            p.Hurt(strikeDamage);
            Sfx.Play("hurt", p.transform.position, 1f, 0.85f);
            Sfx.Play("metal_hit", p.transform.position, 0.8f, 0.7f, 0.1f);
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
            $"BOSS  phase {Phase}  {Current}{(Immune ? " (IMMUNE)" : "")}  downs {Cycle.DownHits}/{Cycle.downsToKill}\n" +
            $"stagger {Cycle.Meter}/{Cycle.damageToDown}{(Cycle.IsDown || Current == State.Reload ? $"  {timer:F1}s" : "")}");
    }
}
