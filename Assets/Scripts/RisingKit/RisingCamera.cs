using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Third-person orbit camera with lock-on, collision, Ninja Run pull-back, Blade Mode zoom and screen shake.
    /// Runs on unscaled time so it stays smooth during slow-motion and hit-stop.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(Camera))]
    public class RisingCamera : MonoBehaviour
    {
        public static RisingCamera Instance { get; private set; }

        public Transform target;
        public Vector3 pivotOffset = new Vector3(0f, 1.5f, 0f);
        public float distance = 5.2f;
        public float shoulderOffset = 0.45f;
        public float minPitch = -25f;
        public float maxPitch = 70f;
        public float mouseSensitivity = 0.12f;
        public float stickSensitivity = 200f;
        public float baseFov = 65f;
        public float ninjaFovBoost = 12f;
        public LayerMask collisionMask = ~0;

        [Header("Blade Mode")]
        public float bladeDistance = 3.4f;
        public float bladeShoulder = 0.9f;
        public float bladeFov = 48f;

        RisingInput input;
        RaidenMotor motor;
        TargetLock targetLock;
        BladeMode blade;
        Camera cam;

        float yaw, pitch = 15f;
        float distCur, shoulderCur, fovCur;
        Vector3 smoothPivot;
        float shakeAmp, shakeTime, shakeDuration, recenterTime;
        readonly RaycastHit[] hits = new RaycastHit[8];

        void Awake()
        {
            Instance = this;
            cam = GetComponent<Camera>();
            distCur = distance;
            shoulderCur = shoulderOffset;
            fovCur = baseFov;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            if (target == null) return;
            Resolve();
            yaw = target.eulerAngles.y;
            smoothPivot = target.position + pivotOffset;
        }

        void Resolve()
        {
            if (target == null) return;
            input = target.GetComponent<RisingInput>();
            motor = target.GetComponent<RaidenMotor>();
            targetLock = target.GetComponent<TargetLock>();
            blade = target.GetComponent<BladeMode>();
        }

        /// <summary>Swing the camera back behind the player (lock-on pressed with nothing to lock).</summary>
        public void Recenter() => recenterTime = 0.35f;

        public void Shake(float amplitude, float duration)
        {
            if (amplitude * 1f < shakeAmp * (shakeDuration > 0f ? Mathf.Clamp01(shakeTime / shakeDuration) : 0f)) return;
            shakeAmp = amplitude;
            shakeDuration = Mathf.Max(0.01f, duration);
            shakeTime = shakeDuration;
        }

        void LateUpdate()
        {
            if (target == null) return;
            if (input == null) Resolve();

            float dt = Time.unscaledDeltaTime;
            bool bladeOn = blade != null && blade.Active;
            Health locked = bladeOn ? blade.CurrentTarget : (targetLock != null ? targetLock.Current : null);

            // ----- orbit -----
            if (locked != null)
            {
                Vector3 to = locked.Center - target.position;
                float wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                float k = 1f - Mathf.Exp(-(bladeOn ? 8f : 6f) * dt);
                yaw = Mathf.LerpAngle(yaw, wantYaw, k);
                Vector3 up = locked.Center - (target.position + pivotOffset);
                float elevation = Mathf.Atan2(up.y, new Vector2(up.x, up.z).magnitude) * Mathf.Rad2Deg;
                float wantPitch = Mathf.Clamp((bladeOn ? 8f : 14f) - elevation, minPitch, maxPitch);
                pitch = Mathf.Lerp(pitch, wantPitch, k);
            }
            else if (recenterTime > 0f)
            {
                recenterTime -= dt;
                float k = 1f - Mathf.Exp(-14f * dt);
                yaw = Mathf.LerpAngle(yaw, target.eulerAngles.y, k);
                pitch = Mathf.Lerp(pitch, 15f, k);
            }
            else if (!bladeOn && input != null && RisingInput.CursorLocked)
            {
                Vector2 m = input.LookMouse;
                Vector2 s = input.LookStick;
                yaw += m.x * mouseSensitivity + s.x * stickSensitivity * dt;
                pitch -= m.y * mouseSensitivity + s.y * stickSensitivity * dt;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            }

            // ----- follow & zoom -----
            smoothPivot = Vector3.Lerp(smoothPivot, target.position + pivotOffset, 1f - Mathf.Exp(-20f * dt));

            float ninja = motor != null ? motor.NinjaBlend : 0f;
            float wantDist = bladeOn ? bladeDistance : distance + ninja * 0.9f;
            float wantShoulder = bladeOn ? bladeShoulder : shoulderOffset;
            float wantFov = bladeOn ? bladeFov : baseFov + ninja * ninjaFovBoost;
            float z = 1f - Mathf.Exp(-9f * dt);
            distCur = Mathf.Lerp(distCur, wantDist, z);
            shoulderCur = Mathf.Lerp(shoulderCur, wantShoulder, z);
            fovCur = Mathf.Lerp(fovCur, wantFov, z);
            cam.fieldOfView = fovCur;

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 origin = smoothPivot + rot * Vector3.right * shoulderCur;
            Vector3 back = rot * Vector3.back;
            float len = distCur;

            // ----- collision (ignore the player and enemies) -----
            int n = Physics.SphereCastNonAlloc(origin, 0.25f, back, hits, distCur, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c.transform.IsChildOf(target) || c.GetComponentInParent<Health>() != null) continue;
                if (hits[i].distance > 0f) len = Mathf.Min(len, Mathf.Max(0.4f, hits[i].distance - 0.05f));
            }

            Vector3 pos = origin + back * len;

            // ----- shake -----
            if (shakeTime > 0f)
            {
                shakeTime -= dt;
                float f = Mathf.Clamp01(shakeTime / shakeDuration);
                pos += Random.insideUnitSphere * (shakeAmp * f);
            }

            transform.SetPositionAndRotation(pos, rot);
        }
    }
}
