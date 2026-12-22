using UnityEngine;
using UnityEngine.InputSystem;

/// Lock-on for the Player. Tab / middle mouse / right-stick click toggles; locks the enemy
/// nearest to the screen centre. While locked, flick the mouse (or right stick) toward another
/// enemy to switch to it. Auto-released if the target dies or gets too far.
public class LockOn : MonoBehaviour
{
    public float range = 20f;
    public float lockHeight = 1.2f;   // aim point above the target's feet
    public bool showDebug = false;

    [Header("Switch target (stickiness)")]
    [Tooltip("Mouse movement (pixels) needed to switch. Higher = stickier lock.")]
    public float stickiness =  200f;
    [Tooltip("How fast built-up mouse movement fades (pixels/s). Higher = slow drift never switches.")]
    public float decay = 300f;
    public float switchCooldown = 0.3f;
    public float stickScale = 800f;   // right stick full tilt counts as this many pixels/s

    public Transform Target { get; private set; }
    public Vector3 AimPoint => Target ? Target.position + Vector3.up * lockHeight : transform.position;

    float charge;       // signed built-up horizontal movement
    float cooldown;
    bool wasLocked;     // true while a lock exists, so a destroyed target can be told apart from a release

    void Update()
    {
        var kb = Keyboard.current; var ms = Mouse.current; var gp = Gamepad.current;
        bool pressed = (kb != null && kb.tabKey.wasPressedThisFrame)
                    || (ms != null && ms.middleButton.wasPressedThisFrame)
                    || (gp != null && gp.rightStickButton.wasPressedThisFrame);

        // target died -> lock the nearest enemy (nothing left = lock simply ends)
        if (wasLocked && !Target)
        {
            Target = Nearest();
            charge = 0;
            Debug.Log(Target ? $"[LockOn] target died, locked nearest '{Target.name}'" : "[LockOn] target died, none left", this);
        }
        wasLocked = Target;

        if (Target && Vector3.Distance(transform.position, Target.position) > range * 1.5f) Release("too far");

        if (pressed)
        {
            if (Target) Release("toggled");
            else
            {
                var best = Pick(0, new Vector2(.5f, .5f));
                if (best) { Target = best; charge = 0; Debug.Log($"[LockOn] locked '{best.name}'", this); }
                else Debug.Log("[LockOn] no target in range/view", this);
            }
            return;
        }

        if (!Target || ArcaneFocus.Active) return; // mouse movement draws the cut line during Focus

        // --- switch by moving the mouse toward another enemy ---
        cooldown -= Time.deltaTime;
        float move = (ms != null ? ms.delta.ReadValue().x : 0f)
                   + (gp != null ? gp.rightStick.ReadValue().x * stickScale * Time.deltaTime : 0f);
        charge = Mathf.MoveTowards(charge + move, 0f, decay * Time.deltaTime);
        if (cooldown > 0f || Mathf.Abs(charge) < stickiness) return;

        var cam = Camera.main;
        Vector2 cur = cam ? (Vector2)cam.WorldToViewportPoint(AimPoint) : new Vector2(.5f, .5f);
        var next = Pick(Mathf.Sign(charge), cur);
        charge = 0;
        if (next) { Target = next; cooldown = switchCooldown; Debug.Log($"[LockOn] switched to '{next.name}'", this); }
    }

    /// dir 0 = nearest to `from` on screen; dir +-1 = nearest on that side of `from` (screen x).
    Transform Pick(float dir, Vector2 from)
    {
        Transform best = null; float bestScore = float.MaxValue;
        var cam = Camera.main;
        foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None))
        {
            if (e.transform == Target) continue;
            float d = Vector3.Distance(transform.position, e.transform.position);
            if (d > range) continue;
            Vector3 vp = cam ? cam.WorldToViewportPoint(e.transform.position + Vector3.up * lockHeight) : new Vector3(.5f, .5f, 1);
            if (vp.z <= 0) continue;
            float dx = vp.x - from.x;
            if (dir != 0 && (Mathf.Sign(dx) != dir || Mathf.Abs(dx) < 0.01f)) continue;
            float score = dir == 0 ? Vector2.Distance(vp, from) * 10f + d * 0.1f
                                   : Mathf.Abs(dx) + Mathf.Abs(vp.y - from.y) * 0.5f;
            if (score < bestScore) { bestScore = score; best = e.transform; }
        }
        return best;
    }

    /// Closest enemy to the player within range, or null.
    Transform Nearest()
    {
        Transform best = null; float bestD = range;
        foreach (var e in FindObjectsByType<EnemyFollow>(FindObjectsSortMode.None))
        {
            float d = Vector3.Distance(transform.position, e.transform.position);
            if (d <= bestD) { bestD = d; best = e.transform; }
        }
        return best;
    }

    void Release(string why) { Debug.Log($"[LockOn] released ({why})", this); Target = null; wasLocked = false; charge = 0; }

    void OnGUI()
    {
        if (!showDebug || !Target || !Camera.main) return;
        Vector3 p = Camera.main.WorldToScreenPoint(AimPoint);
        if (p.z > 0) GUI.Label(new Rect(p.x - 50, Screen.height - p.y - 12, 100, 40),
            $"[ + ]\nswitch {Mathf.Clamp(charge / stickiness, -1f, 1f):+0.00;-0.00;0.00}");
    }

    void OnDrawGizmos()
    {
        if (!showDebug) return;
        Gizmos.color = new Color(1, 0.5f, 0, 0.4f);
        Gizmos.DrawWireSphere(transform.position, range);
        if (Target) { Gizmos.color = Color.red; Gizmos.DrawLine(transform.position + Vector3.up, AimPoint); }
    }
}
