using UnityEngine;

/// Spins the mech boss's Gatling barrels: winds up through the spin-up (GunCharge), full speed while firing,
/// winds down after. Set after the Animator each frame, around the barrel bundle's own long axis.
public class GatlingSpin : MonoBehaviour
{
    [Tooltip("Parts that turn with the barrels. The first is the barrel bundle: its long axis is the spin axis.")]
    public string[] parts = { "polySurface41", "polySurface42", "polySurface36" };
    [Tooltip("Degrees per second at full fire.")] public float maxSpeed = 1440f;
    [Tooltip("Seconds to stop after firing.")] public float spinDown = 1.2f;

    BossBrain brain;
    Transform[] spin;
    Vector3[] pos0; Quaternion[] rot0;
    Vector3 axis, pivot;   // in the barrels' parent space
    Vector3 half;          // pivot -> one end of the bundle, parent space
    float speed, angle, kick;
    [Tooltip("How far (parent units) one round shoves the barrels back; it springs back in ~0.05 s.")] public float recoil = 0.04f;

    public bool HasMuzzle => enabled && spin != null && spin.Length > 0 && spin[0];

    /// World position of the barrels' tip. The bundle spins around its long axis, so the tip stays put while
    /// the barrels turn; the tip is the end farther from the boss's centre (the barrels stick out of the body).
    public Vector3 Muzzle => End(TipSign());

    /// One round fired: the barrels jolt back along their axis and settle.
    public void Kick() => kick = recoil;

    Vector3 End(float sign)
    {
        var p = spin[0].parent;
        Vector3 local = pivot + half * sign;
        return p ? p.TransformPoint(local) : local;
    }

    float TipSign()
    {
        Vector3 c = transform.position;
        return (End(1f) - c).sqrMagnitude >= (End(-1f) - c).sqrMagnitude ? 1f : -1f;
    }

    void Start()
    {
        brain = GetComponent<BossBrain>();
        var all = GetComponentsInChildren<Transform>();
        spin = new Transform[parts.Length];
        for (int i = 0; i < parts.Length; i++) foreach (var t in all) if (t.name == parts[i]) spin[i] = t;
        var mf = spin.Length > 0 && spin[0] ? spin[0].GetComponent<MeshFilter>() : null;
        if (!brain || !mf || !mf.sharedMesh) { enabled = false; return; }

        // long axis and centre of the barrel bundle, taken into its parent's space
        Bounds b = mf.sharedMesh.bounds; Vector3 e = b.size;
        Vector3 local = e.x >= e.y && e.x >= e.z ? Vector3.right : e.y >= e.z ? Vector3.up : Vector3.forward;
        Transform t0 = spin[0];
        axis = (t0.localRotation * Vector3.Scale(t0.localScale, local)).normalized;
        pivot = t0.localPosition + t0.localRotation * Vector3.Scale(t0.localScale, b.center);
        half = t0.localRotation * Vector3.Scale(t0.localScale, Vector3.Scale(local, b.extents));
        pos0 = new Vector3[spin.Length]; rot0 = new Quaternion[spin.Length];
        for (int i = 0; i < spin.Length; i++) if (spin[i]) { pos0[i] = spin[i].localPosition; rot0[i] = spin[i].localRotation; }
    }

    void LateUpdate()
    {
        bool firing = brain.Current == BossBrain.State.Shoot;
        float target = firing ? maxSpeed : 0f;
        float rate = firing ? maxSpeed / Mathf.Max(0.05f, brain.spinUpTime) : maxSpeed / Mathf.Max(0.05f, spinDown);
        speed = Mathf.MoveTowards(speed, target, rate * Time.deltaTime);
        kick = Mathf.MoveTowards(kick, 0f, recoil * 20f * Time.deltaTime);
        if (speed <= 0f && angle == 0f && kick <= 0f) return;
        angle = Mathf.Repeat(angle + speed * Time.deltaTime, 360f);
        var q = Quaternion.AngleAxis(angle, axis);
        Vector3 back = kick > 0f ? -half.normalized * TipSign() * kick : Vector3.zero;   // recoil: away from the tip
        for (int i = 0; i < spin.Length; i++)
        {
            if (!spin[i]) continue;
            spin[i].localRotation = q * rot0[i];
            spin[i].localPosition = pivot + q * (pos0[i] - pivot) + back;
        }
    }
}
