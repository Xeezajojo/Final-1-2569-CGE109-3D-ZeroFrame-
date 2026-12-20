using System.Collections.Generic;
using UnityEngine;

/// Spring bones for the coat: every bone named "Coat_..." under this object lags behind the animated pose,
/// swings with the body's motion, sags a little, flutters in a light wind and is pushed out of the legs.
/// Runs after the Animator (LateUpdate), so the clips still drive the base pose.
public class CoatSway : MonoBehaviour
{
    // time-based (same look at any frame rate): resting sag = gravity / spring, flutter size = wind / spring
    [Tooltip("Pull back to the animated shape. Higher = stiffer, less swing.")] public float spring = 150f;
    [Tooltip("How fast swinging dies out (per second).")] public float damping = 9f;
    public Vector3 gravity = new Vector3(0f, -3f, 0f);
    [Tooltip("Idle flutter strength (m/s²).")] public float wind = 5f;
    [Tooltip("Leg thickness the coat can't pass through (m).")] public float legRadius = 0.11f;
    [Tooltip("Max swing away from the animated pose (degrees).")] public float maxAngle = 25f;

    class Node { public Transform t; public Quaternion rest; public Vector3 localTail, tail, vel; public bool init; }
    readonly List<Node> nodes = new List<Node>();
    readonly List<(Transform a, Transform b)> legs = new List<(Transform, Transform)>();

    void Start()
    {
        var all = GetComponentsInChildren<Transform>();   // depth-first: parents come before children
        foreach (var t in all)
        {
            if (t.name.Contains("UpLeg") && t.childCount > 0)
            {
                var knee = t.GetChild(0);
                legs.Add((t, knee));
                if (knee.childCount > 0) legs.Add((knee, knee.GetChild(0)));
            }
            if (!t.name.Contains("Coat_")) continue;
            Transform child = null;
            foreach (Transform c in t) if (c.name.Contains("Coat_")) child = c;
            // the last bone in a chain has no child: reuse the previous link's length and direction
            Vector3 tail = child ? child.localPosition : (t.parent && t.parent.name.Contains("Coat_") ? t.localPosition : Vector3.up * 0.1f);
            nodes.Add(new Node { t = t, rest = t.localRotation, localTail = tail });
        }
        if (nodes.Count == 0) { Debug.LogWarning("[CoatSway] no Coat_ bones found", this); enabled = false; }
    }

    void LateUpdate()
    {
        float dt = Mathf.Min(Time.deltaTime, 1f / 30f);   // capped so a long frame can't blow the spring up
        if (dt <= 0f) return;   // hitstop: hold the pose
        Vector3 flutter = new Vector3(Mathf.PerlinNoise(Time.time * 1.3f, 0f) - 0.5f, 0f, Mathf.PerlinNoise(0f, Time.time * 1.7f) - 0.5f) * 2f * wind;
        foreach (var n in nodes)
        {
            // the clips hold the coat bones still, so the Animator doesn't reset them: start from rest each frame,
            // or the spring would build on its own last result and fold the coat up
            n.t.localRotation = n.rest;
            Vector3 root = n.t.position;
            Vector3 target = n.t.TransformPoint(n.localTail);   // tail where the animation puts it
            float len = (target - root).magnitude;
            if (!n.init || (n.tail - target).sqrMagnitude > len * len * 16f) { n.tail = target; n.vel = Vector3.zero; n.init = true; }   // first frame or teleport

            // the tail lives in world space, so it lags when the body moves; the spring pulls it back
            n.vel += ((target - n.tail) * spring + gravity + flutter) * dt;
            n.vel *= Mathf.Exp(-damping * dt);
            Vector3 before = n.tail;
            n.tail += n.vel * dt;

            foreach (var (a, b) in legs)   // stay outside each leg segment
            {
                Vector3 p = ClosestOnSegment(a.position, b.position, n.tail), d = n.tail - p;
                if (d.sqrMagnitude < legRadius * legRadius) n.tail = p + (d.sqrMagnitude > 1e-8f ? d.normalized : n.t.forward) * legRadius;
            }
            // bones don't stretch, and a hard shove can't flip the coat up past maxAngle
            n.tail = root + Vector3.RotateTowards(target - root, n.tail - root, maxAngle * Mathf.Deg2Rad, 0f).normalized * len;
            n.vel = (n.tail - before) / dt;                      // legs and length took some of the motion

            n.t.rotation = Quaternion.FromToRotation(target - root, n.tail - root) * n.t.rotation;
        }
    }

    static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        return a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-8f));
    }
}
