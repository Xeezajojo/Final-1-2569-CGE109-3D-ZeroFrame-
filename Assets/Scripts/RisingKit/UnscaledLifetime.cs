using UnityEngine;

namespace RisingKit
{
    /// <summary>Destroys the object after <see cref="life"/> real seconds (works during Blade Mode slow-motion) and fades a LineRenderer.</summary>
    public class UnscaledLifetime : MonoBehaviour
    {
        public float life = 0.3f;

        float total;
        float startWidth;
        LineRenderer line;

        void Start()
        {
            total = Mathf.Max(0.01f, life);
            line = GetComponent<LineRenderer>();
            if (line != null) startWidth = line.startWidth;
        }

        void Update()
        {
            life -= Time.unscaledDeltaTime;
            if (line != null)
            {
                float k = Mathf.Clamp01(life / total);
                line.startWidth = line.endWidth = startWidth * k;
            }
            if (life <= 0f) Destroy(gameObject);
        }
    }
}
