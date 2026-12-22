using System.Collections.Generic;
using UnityEngine;

/// Turns a dead enemy's model into a physics ragdoll: detaches it, adds a Rigidbody + collider + CharacterJoint
/// per main bone (Mixamo-style names), pushes it, and removes it after `life` seconds.
/// Models without those bones just tumble as one rigid body.
/// shortcut: bones are built at death (a few ms per enemy) and there is no pooling; pre-build in the prefab if many die at once.
public static class Ragdoll
{
    // bone name -> mass. Order matters: parents before children.
    static readonly (string name, float mass)[] Parts =
    {
        ("Hips", 3f), ("Spine1", 2.5f), ("Head", 1f),
        ("LeftArm", 0.6f), ("LeftForeArm", 0.4f), ("RightArm", 0.6f), ("RightForeArm", 0.4f),
        ("LeftUpLeg", 1.2f), ("LeftLeg", 0.8f), ("RightUpLeg", 1.2f), ("RightLeg", 0.8f),
    };

    public static void Spawn(Transform model, Vector3 push, float life = 6f)
    {
        model.SetParent(null, true);
        foreach (var a in model.GetComponentsInChildren<Animator>()) a.enabled = false;   // else it keeps posing the bones over the physics
        foreach (var r in model.GetComponentsInChildren<Renderer>())
        {
            r.SetPropertyBlock(null);   // drop any hit-flash tint
            if (r is SkinnedMeshRenderer sm) sm.updateWhenOffscreen = true;   // bounds follow the falling bones
        }

        // skinned bones only (skips helper objects); Find still has to skip the kfc rigs' unweighted guide bones
        var all = new List<Transform>();
        foreach (var sm in model.GetComponentsInChildren<SkinnedMeshRenderer>()) all.AddRange(sm.bones);
        if (all.Count == 0) all.AddRange(model.GetComponentsInChildren<Transform>());
        var bodies = new Dictionary<Transform, Rigidbody>();
        foreach (var (name, mass) in Parts)
        {
            var bone = Find(all, name);
            if (!bone) continue;
            var rb = bone.gameObject.AddComponent<Rigidbody>();
            rb.mass = mass;
            AddCollider(bone, name);
            var parent = Parent(bone, bodies);
            if (parent)
            {
                var j = bone.gameObject.AddComponent<CharacterJoint>();
                j.connectedBody = parent;
                j.enableProjection = true;   // keeps limbs from stretching apart on big hits
            }
            bodies[bone] = rb;
        }

        if (bodies.Count == 0)   // no rig: one tumbling body
        {
            var rb = model.gameObject.AddComponent<Rigidbody>();
            if (!model.GetComponent<Collider>()) model.gameObject.AddComponent<BoxCollider>();
            bodies[model] = rb;
        }

        foreach (var rb in bodies.Values) rb.linearVelocity = push;

        // the player walks through corpses, like cut pieces
        var player = Object.FindAnyObjectByType<PlayerMovement>();
        var playerCol = player ? player.GetComponent<Collider>() : null;
        if (playerCol) foreach (var c in model.GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(c, playerCol);
        Object.Destroy(model.gameObject, life);
    }

    /// Robots do not flop: every mesh part breaks off as its own rigid chunk (no joints, so nothing stretches)
    /// and flies out from the centre. Skinned meshes are baked in their current pose first. Removes model.
    public static void Shatter(Transform model, Vector3 push, float burst = 5f, float life = 12f)
    {
        var rs = model.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) { Object.Destroy(model.gameObject); return; }
        Bounds all = rs[0].bounds; foreach (var r in rs) all.Encapsulate(r.bounds);
        var player = Object.FindAnyObjectByType<PlayerMovement>();
        var playerCol = player ? player.GetComponent<Collider>() : null;

        foreach (var r in rs)
        {
            Mesh mesh; Vector3 scale;
            if (r is SkinnedMeshRenderer sm) { mesh = new Mesh(); sm.BakeMesh(mesh, true); scale = Vector3.one; }
            else if (r is MeshRenderer && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh) { mesh = mf.sharedMesh; scale = r.transform.lossyScale; }
            else continue;
            if (mesh.vertexCount == 0) continue;

            var go = new GameObject(r.name + "_part");
            go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
            var col = go.AddComponent<BoxCollider>();   // sized to the mesh bounds
            var rb = go.AddComponent<Rigidbody>();
            Vector3 size = Vector3.Scale(mesh.bounds.size, scale);
            rb.mass = Mathf.Clamp(size.x * size.y * size.z * 20f, 0.2f, 20f);
            Vector3 c = go.GetComponent<Renderer>().bounds.center;
            Vector3 outward = (c - all.center).sqrMagnitude > 0.001f ? (c - all.center).normalized : Random.onUnitSphere;
            rb.linearVelocity = push + (outward + Vector3.up * 0.6f) * burst * Random.Range(0.6f, 1.2f);
            rb.angularVelocity = Random.insideUnitSphere * 8f;
            if (playerCol) Physics.IgnoreCollision(col, playerCol);
            Object.Destroy(go, life + Random.Range(0f, 2f));
        }
        Object.Destroy(model.gameObject);
    }

    // other rigs' names for the same bones (the mech boss: Center, LeftShoulder, LeftKnee...)
    static readonly Dictionary<string, string> Alias = new()
    {
        { "Hips", "Center" }, { "Spine1", "CenterSpine" },
        { "LeftArm", "LeftShoulder" }, { "LeftForeArm", "LeftElbow" }, { "RightArm", "RightShoulder" }, { "RightForeArm", "RightElbow" },
        { "LeftUpLeg", "LeftHip" }, { "LeftLeg", "LeftKnee" }, { "RightUpLeg", "RightHip1" }, { "RightLeg", "RightKnee" },
    };

    static Transform Find(List<Transform> all, string name) =>
        FindNamed(all, name) ?? (Alias.TryGetValue(name, out var alt) ? FindNamed(all, alt) : null);

    static Transform FindNamed(List<Transform> all, string name)
    {
        // prefixed names first (mixamorig:Hips, QuickRigCharacter_Hips): the kfc rigs also carry plain-named guide bones that move no skin
        foreach (var t in all) if (t && (t.name.EndsWith(":" + name) || t.name.EndsWith("_" + name))) return t;
        foreach (var t in all) if (t && t.name == name) return t;
        return null;
    }

    static Rigidbody Parent(Transform bone, Dictionary<Transform, Rigidbody> bodies)
    {
        for (var p = bone.parent; p; p = p.parent) if (bodies.TryGetValue(p, out var rb)) return rb;
        return null;
    }

    // Capsule from the bone to its first child bone, in the bone's own space (so import scale doesn't matter).
    static void AddCollider(Transform bone, string name)
    {
        Vector3 to = bone.childCount > 0 ? bone.GetChild(0).localPosition : Vector3.up * 0.1f;
        float len = to.magnitude;
        if (name == "Head") { var s = bone.gameObject.AddComponent<SphereCollider>(); s.radius = len * 0.5f; s.center = to * 0.5f; return; }
        var c = bone.gameObject.AddComponent<CapsuleCollider>();
        Vector3 a = new Vector3(Mathf.Abs(to.x), Mathf.Abs(to.y), Mathf.Abs(to.z));
        c.direction = a.x > a.y && a.x > a.z ? 0 : a.y > a.z ? 1 : 2;
        c.center = to * 0.5f;
        c.height = len;
        c.radius = len * (name == "Hips" || name == "Spine1" ? 0.5f : 0.2f);
    }
}
