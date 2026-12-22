using UnityEngine;
using UnityEngine.InputSystem;

/// Minimal orbit camera (mouse / right stick). shortcut: no wall collision, add Cinemachine if needed.
public class ThirdPersonCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 5f, height = 1.6f, mouseSens = 0.15f, stickSens = 150f;
    public float focusDistance = 2.5f;   // zoomed-in distance during Arcane Focus
    [Header("Sky drop (game start)")]
    [Tooltip("How high above the falling player the camera hangs, looking down.")] public float dropHeight = 3.5f;
    [Tooltip("How far in front of the player, so the face and crossed arms show.")] public float dropFront = 3f;
    [Tooltip("Aim this far beside the player, so the player sits on the right of the frame.")] public float dropSide = 1.6f;
    [Tooltip("Seconds after landing to glide back to the normal view.")] public float dropBlendTime = 1.2f;
    [Tooltip("Height on the player (from its origin) the shot is centred on.")] public float dropAimHeight = 0.5f;
    float yaw, pitch = 15f, currentDist;
    float dropBlend = 1f;   // 0 = sky-drop view, 1 = normal view
    LockOn lockOn;
    PlayerMovement player;

    void Start() { Cursor.lockState = CursorLockMode.Locked; currentDist = distance; }

    void LateUpdate()
    {
        if (!target) return;
        if (!lockOn) lockOn = target.GetComponent<LockOn>();
        if (!player) player = target.GetComponent<PlayerMovement>();
        bool dropping = player && player.Dropping;
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;

        if (dropping) yaw = Quaternion.LookRotation(player.Facing).eulerAngles.y;   // after landing, glide round to behind the player
        if (ArcaneFocus.Active || dropping) { /* hold still: the mouse draws the cut line / the drop shot is framed */ }
        else if (lockOn && lockOn.Target)
        {
            // swing behind the player so the target stays in view; mouse look is ignored while locked
            Vector3 d = lockOn.AimPoint - (target.position + Vector3.up * height);
            yaw = Mathf.LerpAngle(yaw, Quaternion.LookRotation(d).eulerAngles.y, 10f * Time.deltaTime);
            pitch = Mathf.Lerp(pitch, 20f, 10f * Time.deltaTime);
        }
        else
        {
            Vector2 look = Mouse.current != null ? Mouse.current.delta.ReadValue() * mouseSens : Vector2.zero;
            if (Gamepad.current != null) look += Gamepad.current.rightStick.ReadValue() * stickSens * Time.deltaTime;
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -20f, 70f);
        }
        // unscaled time so the zoom still animates while Focus slows the game to 5%
        currentDist = Mathf.Lerp(currentDist, ArcaneFocus.Active ? focusDistance : distance, 10f * Time.unscaledDeltaTime);
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0);
        Vector3 pivot = target.position + Vector3.up * height;
        Vector3 pos = pivot - rot * Vector3.forward * currentDist;

        // sky drop: from above and in front, looking down at the player, who sits on the right of the frame;
        // after landing the camera glides back to the normal view
        dropBlend = dropping ? 0f : Mathf.MoveTowards(dropBlend, 1f, Time.deltaTime / Mathf.Max(0.01f, dropBlendTime));
        if (dropBlend < 1f)
        {
            Vector3 f = player.Facing, r = Vector3.Cross(Vector3.up, f);   // in front of the face
            Vector3 dropPos = pivot + Vector3.up * dropHeight + f * dropFront;
            Vector3 dropAim = target.position + Vector3.up * dropAimHeight + r * dropSide;   // camera faces back at the player: +r is screen-left
            // swing round the player on an arc (not through its head), always looking at it, never rolling
            float k = Mathf.SmoothStep(0f, 1f, dropBlend);
            pos = pivot + Vector3.Slerp(dropPos - pivot, pos - pivot, k);
            rot = Quaternion.LookRotation(Vector3.Lerp(dropAim, pivot, k) - pos, Vector3.up);
        }
        transform.SetPositionAndRotation(pos + Juice.ShakeOffset, rot);
    }
}
