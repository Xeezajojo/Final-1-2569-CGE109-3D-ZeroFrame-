using UnityEngine;

/// Marks a piece made by MeshSlicer so Arcane Focus can cut it again.
/// A fresh piece spurts blood out of its cut face in heartbeat pulses, weaker each time
/// (scaled time, so it spurts slowly during Focus).
public class SlicePiece : MonoBehaviour
{
    [Tooltip("Seconds the cut face keeps spurting after the piece is severed.")] public float spurtTime = 2.5f;
    [Tooltip("Speed (m/s) a piece gets when the player walks into it.")] public float kick = 2.5f;
    [HideInInspector] public Vector3 localCut;   // cut-face direction in the piece's local space
    float left, next, kickCd, thudCd;
    Rigidbody rb;
    static PlayerMovement player;
    static Collider playerCol;

    void Start()
    {
        left = spurtTime;
        rb = GetComponent<Rigidbody>();
        if (!player) { player = FindAnyObjectByType<PlayerMovement>(); playerCol = player ? player.GetComponent<Collider>() : null; }
        // the player walks through pieces instead of getting stuck on them
        if (playerCol && TryGetComponent(out Collider c)) Physics.IgnoreCollision(c, playerCol);
    }

    // walking into a piece knocks it a little, like kicking it
    void FixedUpdate()
    {
        if (!rb || !player || (kickCd -= Time.fixedDeltaTime) > 0f) return;
        Vector3 d = transform.position - player.transform.position;
        if (d.y < -0.3f || d.y > 1.5f) return;   // only near the legs
        d.y = 0f;
        if (d.sqrMagnitude > 0.8f * 0.8f) return;
        Vector3 away = d.sqrMagnitude > 0.0001f ? d.normalized : Random.insideUnitSphere.normalized;
        rb.AddForce(away * kick + Vector3.up * kick * 0.4f, ForceMode.VelocityChange);
        rb.AddTorque(Random.insideUnitSphere * kick, ForceMode.VelocityChange);
        kickCd = 0.4f;
    }

    // thud when the piece lands or bounces hard; quiet rolls and slides make no sound
    void OnCollisionEnter(Collision c)
    {
        float v = c.relativeVelocity.magnitude;
        if (v < 1.5f || Time.time < thudCd) return;
        thudCd = Time.time + 0.15f;
        Sfx.Play("piece_" + Random.Range(1, 4), c.GetContact(0).point, Mathf.Clamp01(v / 8f), 1f, 0.1f);
    }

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
