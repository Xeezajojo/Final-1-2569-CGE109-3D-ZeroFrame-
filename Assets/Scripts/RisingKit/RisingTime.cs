using UnityEngine;

namespace RisingKit
{
    /// <summary>
    /// Single owner of Time.timeScale. Combines Blade Mode slow-motion with hit-stop,
    /// so the two systems never fight over the value.
    /// </summary>
    public static class RisingTime
    {
        static float bladeScale = 1f;
        static float hitstopEnd;
        static RisingTimeDriver driver;

        public static float BladeScale
        {
            get => bladeScale;
            set
            {
                bladeScale = value;
                Ensure();
                Apply();
            }
        }

        /// <summary>Freeze-frame for a short real-time duration.</summary>
        public static void Hitstop(float seconds)
        {
            if (seconds <= 0f) return;
            hitstopEnd = Mathf.Max(hitstopEnd, Time.unscaledTime + seconds);
            Ensure();
            Apply();
        }

        public static void Apply()
        {
            Time.timeScale = Time.unscaledTime < hitstopEnd ? Mathf.Min(0.03f, bladeScale) : bladeScale;
        }

        public static void ResetAll()
        {
            bladeScale = 1f;
            hitstopEnd = 0f;
            Time.timeScale = 1f;
        }

        static void Ensure()
        {
            if (driver != null || !Application.isPlaying) return;
            var go = new GameObject("[RisingTime]") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(go);
            driver = go.AddComponent<RisingTimeDriver>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void DomainReset()
        {
            bladeScale = 1f;
            hitstopEnd = 0f;
            driver = null;
        }
    }
}
