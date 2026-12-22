using UnityEngine;

/// The dead mech boss: frozen in its last pose, still standing, sparking. It is a SliceCorpse, so Arcane Focus
/// can cut it apart (that destroys this object). Left alone for `life` seconds of game time it blows apart into
/// rigid parts (Ragdoll.Shatter). Game time: during Focus slow-mo the window stretches with it.
/// Added by EnemyFollow.Die for the boss; shortcut: one per boss, nothing pooled.
public class MechWreck : MonoBehaviour
{
    public float life = 3f;
    public Vector3 push;

    float age, nextSpark;
    Renderer[] rends;
    static readonly Color Spark = new Color(1f, 0.65f, 0.25f);

    void Start() => rends = GetComponentsInChildren<Renderer>();

    void Update()
    {
        age += Time.deltaTime;
        if (age >= nextSpark && rends.Length > 0)   // shorting out: sparks pop off random parts, faster near the end
        {
            nextSpark = age + Mathf.Lerp(0.18f, 0.05f, age / life);
            var r = rends[Random.Range(0, rends.Length)];
            if (r)
            {
                Vector3 at = r.bounds.center + Vector3.Scale(r.bounds.extents, Random.insideUnitSphere);
                Juice.Sparks(at, Random.onUnitSphere + Vector3.up, Spark, 6);
                if (Random.value < 0.3f) { Juice.Glow(at, 0.8f, Spark, 0.06f); Sfx.Play("metal_hit", at, 0.35f, 1.6f, 0.2f); }
            }
        }
        if (age < life) return;

        Vector3 c = transform.position + Vector3.up * 2f;
        if (rends.Length > 0) { Bounds b = rends[0].bounds; foreach (var r in rends) if (r) b.Encapsulate(r.bounds); c = b.center; }
        Juice.Shockwave(transform.position, 9f, new Color(1f, 0.55f, 0.2f, 0.9f), 0.5f);
        Juice.Glow(c, 6f, Spark, 0.15f);
        for (int i = 0; i < 8; i++) Juice.Sparks(c, Random.onUnitSphere + Vector3.up * 0.5f, Spark, 10);
        Juice.Dust(transform.position, Vector3.zero, 30, 2f);
        Juice.Impact(0.12f, 1.4f);
        Juice.FovKick(10f);
        Sfx.Play("death", c, 1f, 0.6f);
        Sfx.Play("metal_hit", c, 1f, 0.5f);
        enabled = false;
        Ragdoll.Shatter(transform, push);
    }
}
