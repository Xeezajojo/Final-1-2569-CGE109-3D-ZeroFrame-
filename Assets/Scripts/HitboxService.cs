using System;
using UnityEngine;

/// One-shot box hit detection. You give it a position, a size and a function; every collider
/// found inside the box gets passed to that function once.
///
/// Example (in an attack):
///   HitboxService.Check(transform.position + transform.forward * 1.5f + Vector3.up,
///                       new Vector3(2f, 2f, 2f), transform.rotation,
///                       hit => Debug.Log("hit " + hit.name), ignore: transform);
public static class HitboxService
{
    /// <param name="center">World position of the box centre.</param>
    /// <param name="size">Full size of the box (x, y, z), not half-extents.</param>
    /// <param name="rotation">Box rotation, e.g. the attacker's rotation so the box follows facing.</param>
    /// <param name="onHit">Called once per collider found inside the box.</param>
    /// <param name="layerMask">Which layers can be hit. Default: all.</param>
    /// <param name="ignore">Everything under this transform is skipped (pass the attacker).</param>
    /// <param name="debug">Draw the box in the Scene/Game view (Gizmos on) for debugTime seconds.</param>
    /// <returns>How many colliders were hit.</returns>
    public static int Check(Vector3 center, Vector3 size, Quaternion rotation, Action<Collider> onHit,
                            int layerMask = ~0, Transform ignore = null, bool debug = true, float debugTime = 0.3f)
    {
        var cols = Physics.OverlapBox(center, size * 0.5f, rotation, layerMask, QueryTriggerInteraction.Ignore);
        int count = 0;
        foreach (var c in cols)
        {
            if (ignore && c.transform.IsChildOf(ignore)) continue;
            count++;
            onHit?.Invoke(c);
        }
        if (debug) Draw(center, size, rotation, count > 0 ? Color.red : Color.yellow, debugTime);
        return count;
    }

    static void Draw(Vector3 center, Vector3 size, Quaternion rot, Color col, float time)
    {
        Vector3 h = size * 0.5f;
        Vector3 P(int x, int y, int z) => center + rot * new Vector3(h.x * x, h.y * y, h.z * z);
        // 4 edges along each axis
        for (int a = -1; a <= 1; a += 2)
            for (int b = -1; b <= 1; b += 2)
            {
                Debug.DrawLine(P(-1, a, b), P(1, a, b), col, time);
                Debug.DrawLine(P(a, -1, b), P(a, 1, b), col, time);
                Debug.DrawLine(P(a, b, -1), P(a, b, 1), col, time);
            }
    }
}
