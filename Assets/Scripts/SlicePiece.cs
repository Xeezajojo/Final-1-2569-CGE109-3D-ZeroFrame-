using UnityEngine;

/// Marks a piece made by MeshSlicer so Arcane Focus can cut it again.
/// A fresh piece spurts blood out of its cut face in heartbeat pulses, weaker each time
/// (scaled time, so it spurts slowly during Focus).
public class SlicePiece : MonoBehaviour
{
    [Tooltip("Seconds the cut face keeps spurting after the piece is severed.")] public float spurtTime = 2.5f;
    [HideInInspector] public Vector3 localCut;   // cut-face direction in the piece's local space
    float left, next;

    void Start() => left = spurtTime;

    void Update()
    {
        if (left <= 0f) return;
        left -= Time.deltaTime;
        if ((next -= Time.deltaTime) > 0f) return;
        next = Random.Range(0.28f, 0.42f);
        Vector3 dir = transform.TransformDirection(localCut);
        Juice.Blood(transform.position + dir * 0.15f, dir + Vector3.up * 0.4f, 0.6f * left / spurtTime + 0.1f);
    }
}
