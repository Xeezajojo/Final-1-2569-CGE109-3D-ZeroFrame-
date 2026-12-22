using UnityEngine;

/// Spins the mech boss's Gatling barrels: winds up through the spin-up (GunCharge), full speed while firing,
/// winds down after. Added on top of the Animator's pose each frame, around the barrels' own axis.
public class GatlingSpin : MonoBehaviour
{
    [Tooltip("Parts that turn with the barrels: the barrel bundle, its front ring, its rear ring. The spin axis runs through the two rings.")]
    public string[] parts = { "polySurface41", "polySurface42", "polySurface36" };
    [Tooltip("Degrees per second at full fire.")] public float maxSpeed = 1440f;
    [Tooltip("Seconds to stop after firing.")] public float spinDown = 1.2f;

    BossBrain brain;
    Transform[] spin;
    Vector3[] pos0, posSet; Quaternion[] rot0, rotSet;   // the Animator's pose, and what this script last wrote over it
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
        if (!brain || !mf || !mf.sharedMesh || spin.Length < 3 || !Center(spin[1], out Vector3 front) || !Center(spin[2], out Vector3 rear)) { enabled = false; return; }

        // the barrels sit slightly tilted in the mesh, so the axis goes ring to ring, not along the bounding box (the tip would wobble)
        axis = (front - rear).normalized;
        Center(spin[0], out Vector3 mid);
        pivot = rear + Vector3.Project(mid - rear, axis);
        Vector3 e = Vector3.Scale(spin[0].localScale, mf.sharedMesh.bounds.extents);
        half = axis * Mathf.Max(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z));
        pos0 = new Vector3[spin.Length]; rot0 = new Quaternion[spin.Length];
        posSet = new Vector3[spin.Length]; rotSet = new Quaternion[spin.Length];
        for (int i = 0; i < spin.Length; i++) if (spin[i]) { pos0[i] = posSet[i] = spin[i].localPosition; rot0[i] = rotSet[i] = spin[i].localRotation; }
    }

    /// Centre of a part's mesh in its parent's space.
    static bool Center(Transform t, out Vector3 c)
    {
        c = default;
        var mf = t ? t.GetComponent<MeshFilter>() : null;
        if (!mf || !mf.sharedMesh) return false;
        c = t.localPosition + t.localRotation * Vector3.Scale(t.localScale, mf.sharedMesh.bounds.center);
        return true;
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
            // the Animator wrote a new pose (the reload slides the barrels); unchanged = it was culled, so keep the last one
            if (spin[i].localPosition != posSet[i] || spin[i].localRotation != rotSet[i]) { pos0[i] = spin[i].localPosition; rot0[i] = spin[i].localRotation; }
            spin[i].localRotation = rotSet[i] = q * rot0[i];
            spin[i].localPosition = posSet[i] = pivot + q * (pos0[i] - pivot) + back;
        }
    }
}
