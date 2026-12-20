using UnityEngine;

/// Boss energy bullet: flies straight and knocks the player back on touch. Dashing (dodge) passes through it.
/// shortcut: a per-frame distance check to the player instead of physics, and it flies through walls; fine for a few bullets in an open arena.
public class BossBullet : MonoBehaviour
{
    const float Radius = 0.6f, Life = 3f;
    const int Damage = 2;   // per round: ~28/s at full stream, so standing in it for the whole burst nearly kills
    static Material mat;

    Vector3 vel;
    float knock, age;
    PlayerMovement player;

    public static void Fire(Vector3 pos, Vector3 velocity, float knock)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(go.GetComponent<Collider>());
        go.name = "BossBullet";
        go.transform.position = pos;
        go.transform.localScale = Vector3.one * 0.3f;
        if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")); mat.SetColor("_BaseColor", new Color(3f, 2f, 0.8f)); }
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var tr = go.AddComponent<TrailRenderer>();   // tracer streak
        tr.sharedMaterial = mat;
        tr.time = 0.07f;
        tr.widthCurve = AnimationCurve.Linear(0f, 0.22f, 1f, 0f);
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var b = go.AddComponent<BossBullet>();
        b.vel = velocity; b.knock = knock;
        b.player = FindAnyObjectByType<PlayerMovement>();
    }

    void Update()
    {
        transform.position += vel * Time.deltaTime;
        if ((age += Time.deltaTime) > Life) { Destroy(gameObject); return; }
        if (!player) return;

        // distance to the player's body: a vertical segment from shins to head
        Vector3 p = transform.position, feet = player.transform.position;
        Vector3 body = new Vector3(feet.x, Mathf.Clamp(p.y, feet.y + 0.3f, feet.y + 1.7f), feet.z);
        if ((body - p).sqrMagnitude > Radius * Radius) return;
        if (player.CurrentState == PlayerMovement.State.Dodge) return;   // dashed through it

        Vector3 push = Vector3.ProjectOnPlane(vel, Vector3.up).normalized;
        player.Knock(push, knock, flinch: false);
        player.Hurt(Damage);
        // Gatling rate: light per-round feedback, no hitstop (a stream of freezes would stutter)
        Sfx.Play("hit", p, 0.5f, 1.5f, 0.15f);
        Juice.Impact(0f, 0.15f);
        Juice.ScreenFlash(new Color(1f, 0.4f, 0.1f, 0.12f), 0.08f);
        Juice.Sparks(p, -push, new Color(1f, 0.7f, 0.3f), 4);
        Destroy(gameObject);
    }
}
