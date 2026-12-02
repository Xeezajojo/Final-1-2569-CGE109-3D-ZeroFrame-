using UnityEngine;

namespace RisingKit
{
    /// <summary>Created automatically by <see cref="RisingTime"/>; expires hit-stop and restores time on exit.</summary>
    [DefaultExecutionOrder(-200)]
    public class RisingTimeDriver : MonoBehaviour
    {
        void Update() => RisingTime.Apply();

        void OnDestroy() => RisingTime.ResetAll();
    }
}
