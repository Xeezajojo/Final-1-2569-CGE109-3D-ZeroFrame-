using UnityEngine;
using UnityEngine.InputSystem;

/// Minimal orbit camera (mouse / right stick). shortcut: no wall collision, add Cinemachine if needed.
public class ThirdPersonCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 5f, height = 1.6f, mouseSens = 0.15f, stickSens = 150f;
    public float focusDistance = 2.5f;   // zoomed-in distance during Arcane Focus
    float yaw, pitch = 15f, currentDist;
    LockOn lockOn;

    void Start() { Cursor.lockState = CursorLockMode.Locked; currentDist = distance; }

    void LateUpdate()
    {
        if (!target) return;
        if (!lockOn) lockOn = target.GetComponent<LockOn>();
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;

        if (ArcaneFocus.Active) { /* hold still: the mouse draws the cut line */ }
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
        transform.SetPositionAndRotation(pivot - rot * Vector3.forward * currentDist + Juice.ShakeOffset, rot);
    }
}
