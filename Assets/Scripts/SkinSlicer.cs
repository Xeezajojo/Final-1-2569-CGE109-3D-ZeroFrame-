using System.Collections.Generic;
using UnityEngine;

/// Cuts a skinned body with a world-space plane into two halves that keep their bone weights,
/// so each half is its own ragdoll (limbs still flop at the joints) instead of a rigid chunk.
/// shortcut: a new vertex on the cut takes the bone weights of the nearer original vertex, so the cut
/// edge can stretch a little when a joint bends right at the cut; blend shapes are dropped.
public static class SkinSlicer
{
    struct V { public Vector3 w, p, n; public Vector2 uv; public BoneWeight bw; }   // w = where it is drawn now, p/n = bind pose

    static V Lerp(V a, V b, float k) => new V
    {
        w = Vector3.Lerp(a.w, b.w, k), p = Vector3.Lerp(a.p, b.p, k), n = Vector3.Lerp(a.n, b.n, k).normalized,
        uv = Vector2.Lerp(a.uv, b.uv, k), bw = k < 0.5f ? a.bw : b.bw
    };

    class Side
    {
        readonly List<Vector3> p = new(), n = new();
        readonly List<Vector2> uv = new();
        readonly List<BoneWeight> bw = new();
        public readonly List<int>[] t;
        public Side(int subs) { t = new List<int>[subs]; for (int i = 0; i < subs; i++) t[i] = new List<int>(); }

        public bool Empty { get { foreach (var l in t) if (l.Count > 0) return false; return true; } }

        public void Fan(List<V> poly, int sub)
        {
            if (poly.Count < 3) return;
            int b = p.Count;
            foreach (var v in poly) Add(v, v.n);
            for (int j = 1; j < poly.Count - 1; j++) { t[sub].Add(b); t[sub].Add(b + j); t[sub].Add(b + j + 1); }
        }

        public void Tri(V a, V b, V c, Vector3 normal)
        {
            t[0].Add(p.Count); Add(a, normal); t[0].Add(p.Count); Add(b, normal); t[0].Add(p.Count); Add(c, normal);
        }

        void Add(V v, Vector3 normal) { p.Add(v.p); n.Add(normal); uv.Add(v.uv); bw.Add(v.bw); }

        public Mesh Build(Mesh src)
        {
            if (Empty) return null;
            var m = new Mesh { name = src.name + " (cut)" };
            if (p.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(p); m.SetNormals(n); m.SetUVs(0, uv);
            m.boneWeights = bw.ToArray();
            m.bindposes = src.bindposes;
            m.subMeshCount = t.Length;
            for (int i = 0; i < t.Length; i++) m.SetTriangles(t[i], i);
            m.RecalculateBounds();
            return m;
        }
    }

    /// Cuts every skinned mesh of the body under `root`; each side becomes a copy of the body that ragdolls,
    /// can be cut again, and spurts blood from near the cut. False if there is no readable skinned mesh.
    public static bool Cut(Transform root, Plane plane, float push)
    {
        var first = root.GetComponentInChildren<SkinnedMeshRenderer>();
        if (!first) return false;
        // a living enemy: copy only its model, not the enemy object (scripts, controller, health bar)
        Transform model = root;
        if (root.GetComponent<EnemyFollow>()) { model = first.transform; while (model != root && model.parent != root) model = model.parent; }

        var skins = model.GetComponentsInChildren<SkinnedMeshRenderer>();
        var pos = new Mesh[skins.Length]; var neg = new Mesh[skins.Length];
        for (int i = 0; i < skins.Length; i++)
        {
            var mesh = skins[i].sharedMesh;
            if (!mesh || !mesh.isReadable) { Debug.LogWarning($"[SkinSlicer] mesh '{(mesh ? mesh.name : "null")}' is not readable - enable Read/Write in its import settings"); return false; }
            // bake the current pose for where each vertex is now (same order as mesh.vertices); baked meshes come out world-sized
            var baked = new Mesh(); skins[i].BakeMesh(baked, false);
            var t = skins[i].transform; var toWorld = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            var world = baked.vertices;
            for (int k = 0; k < world.Length; k++) world[k] = toWorld.MultiplyPoint3x4(world[k]);
            Object.Destroy(baked);
            Slice(mesh, world, plane, out pos[i], out neg[i]);
        }
        Half(model, pos, plane, plane.normal, push);
        Half(model, neg, plane, -plane.normal, push);
        return true;
    }

    static void Slice(Mesh mesh, Vector3[] world, Plane plane, out Mesh pos, out Mesh neg)
    {
        var verts = mesh.vertices; var norms = mesh.normals; var uvs = mesh.uv; var bws = mesh.boneWeights;
        bool hasN = norms.Length == verts.Length, hasUv = uvs.Length == verts.Length, hasW = bws.Length == verts.Length;
        var all = new V[verts.Length]; var d = new float[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            all[i] = new V { w = world[i], p = verts[i], n = hasN ? norms[i] : Vector3.up, uv = hasUv ? uvs[i] : Vector2.zero, bw = hasW ? bws[i] : default };
            d[i] = plane.GetDistanceToPoint(world[i]);
        }

        var P = new Side(mesh.subMeshCount); var N = new Side(mesh.subMeshCount); var cut = new List<V>();
        var pp = new List<V>(4); var np = new List<V>(4);
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            var tris = mesh.GetTriangles(sub);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                pp.Clear(); np.Clear();
                for (int k = 0; k < 3; k++)
                {
                    int a = tris[i + k], b = tris[i + (k + 1) % 3];
                    if (d[a] >= 0) pp.Add(all[a]);
                    if (d[a] <= 0) np.Add(all[a]);
                    if (d[a] == 0) cut.Add(all[a]);
                    if (d[a] * d[b] < 0)   // edge crosses the plane
                    {
                        var x = Lerp(all[a], all[b], d[a] / (d[a] - d[b]));
                        pp.Add(x); np.Add(x); cut.Add(x);
                    }
                }
                P.Fan(pp, sub); N.Fan(np, sub);
            }
        }
        if (!P.Empty && !N.Empty) Cap(P, N, cut, plane.normal);
        pos = P.Build(mesh); neg = N.Build(mesh);
    }

    // a fan around the cut outline, as MeshSlicer.Cap, but every cap vertex also carries bind pose and bone weights
    static void Cap(Side pos, Side neg, List<V> raw, Vector3 n)
    {
        var pts = new List<V>();
        foreach (var v in raw)
        {
            bool dup = false;
            foreach (var q in pts) if ((v.w - q.w).sqrMagnitude < 1e-8f) { dup = true; break; }
            if (!dup) pts.Add(v);
        }
        if (pts.Count < 3) return;

        var c = new V { bw = pts[0].bw };
        foreach (var v in pts) { c.w += v.w; c.p += v.p; }
        c.w /= pts.Count; c.p /= pts.Count;

        Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(n, u);
        pts.Sort((a, b) => Mathf.Atan2(Vector3.Dot(a.w - c.w, w), Vector3.Dot(a.w - c.w, u))
                    .CompareTo(Mathf.Atan2(Vector3.Dot(b.w - c.w, w), Vector3.Dot(b.w - c.w, u))));

        for (int i = 0; i < pts.Count; i++)
        {
            V a = pts[i], b = pts[(i + 1) % pts.Count];
            // the cap's normal in bind space, pointing the way +n points in the world
            Vector3 nb = Vector3.Cross(a.p - c.p, b.p - c.p).normalized;
            if (Vector3.Dot(Vector3.Cross(a.w - c.w, b.w - c.w), n) < 0f) nb = -nb;
            neg.Tri(c, a, b, nb);    // the lower piece's cut face looks toward +n
            pos.Tri(c, b, a, -nb);   // the upper piece's cut face looks toward -n
        }
    }

    // one side: a stripped copy of the body wearing only its half of the skin, turned into a ragdoll
    static void Half(Transform model, Mesh[] meshes, Plane plane, Vector3 dir, float push)
    {
        bool any = false;
        foreach (var m in meshes) if (m) any = true;
        if (!any) return;

        // copied under an inactive holder so none of the copied scripts wake up; then keep only bones and skin
        var holder = new GameObject("CutHalf"); holder.SetActive(false);
        var copy = Object.Instantiate(model.gameObject, holder.transform, true).transform;
        foreach (var c in copy.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(c);
        foreach (var c in copy.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(c);
        foreach (var c in copy.GetComponentsInChildren<Component>(true))
            if (c && c is not Transform && c is not SkinnedMeshRenderer) Object.DestroyImmediate(c);
        var skins = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < skins.Length; i++)
            if (meshes[i]) skins[i].sharedMesh = meshes[i]; else Object.DestroyImmediate(skins[i]);
        copy.name = model.name + " (cut)";
        copy.SetParent(null, true);
        Object.Destroy(holder);

        // shortcut: halves vanish after a minute so repeated cuts don't pile up ragdolls
        Ragdoll.Spawn(copy, dir * push + Vector3.up * push * 0.3f, 60f);
        copy.gameObject.AddComponent<SliceCorpse>();   // Arcane Focus can cut it again

        // bones on the far side have no skin here: drop their colliders so the invisible part doesn't prop the half up
        var cols = copy.GetComponentsInChildren<Collider>();
        Collider nearest = null; float best = float.MaxValue; int kept = 0;
        foreach (var c in cols) { float s = SideOf(c, plane, dir); if (s >= 0f) { kept++; if (s < best) { best = s; nearest = c; } } }
        foreach (var c in cols)
        {
            if (kept == 0 || SideOf(c, plane, dir) >= 0f) continue;
            if (c.TryGetComponent(out Rigidbody rb)) rb.mass = 0.05f;
            Object.Destroy(c);
        }
        if (!nearest && cols.Length > 0) nearest = cols[0];
        // blood spurts from the bone nearest the cut
        if (nearest && nearest.GetComponent<Rigidbody>())
            nearest.gameObject.AddComponent<SlicePiece>().localCut = nearest.transform.InverseTransformDirection(-dir);
    }

    // signed distance of a collider's centre from the cut, positive on this half's side
    static float SideOf(Collider c, Plane plane, Vector3 dir)
    {
        Vector3 center = c is CapsuleCollider cap ? cap.center : c is SphereCollider sph ? sph.center : c is BoxCollider box ? box.center : Vector3.zero;
        return plane.GetDistanceToPoint(c.transform.TransformPoint(center)) * Mathf.Sign(Vector3.Dot(dir, plane.normal));
    }
}
