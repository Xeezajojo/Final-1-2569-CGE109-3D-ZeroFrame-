using System.Collections.Generic;
using UnityEngine;

/// Cuts a mesh with a world-space plane into two solid pieces (cut face capped) that fall apart
/// with physics. shortcut: single material for the whole piece, and the cap is a fan around the cut
/// outline, so it is correct for convex cross-sections (limbs, torso) but wrong for concave ones.
public static class MeshSlicer
{
    struct Vert
    {
        public Vector3 p, n; public Vector2 uv;
        public static Vert Lerp(Vert a, Vert b, float t) =>
            new Vert { p = Vector3.Lerp(a.p, b.p, t), n = Vector3.Lerp(a.n, b.n, t).normalized, uv = Vector2.Lerp(a.uv, b.uv, t) };
    }

    class Side
    {
        public List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<int> t = new List<int>();

        public void Fan(List<Vert> poly)
        {
            if (poly.Count < 3) return;
            int b = v.Count;
            foreach (var x in poly) { v.Add(x.p); n.Add(x.n); uv.Add(x.uv); }
            for (int j = 1; j < poly.Count - 1; j++) { t.Add(b); t.Add(b + j); t.Add(b + j + 1); }
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(normal); n.Add(normal); n.Add(normal);
            uv.Add(Vector2.zero); uv.Add(Vector2.zero); uv.Add(Vector2.zero);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }
    }

    /// Slices `mesh` (placed in the world by `toWorld`) and spawns the pieces as rigidbodies.
    /// Returns false if the mesh could not be read.
    public static bool Spawn(Mesh mesh, Matrix4x4 toWorld, Material mat, Plane plane, float push)
    {
        if (!mesh || !mesh.isReadable) { Debug.LogWarning($"[Slicer] mesh '{(mesh ? mesh.name : "null")}' is not readable - enable Read/Write in its import settings"); return false; }

        var verts = mesh.vertices; var norms = mesh.normals; var uvs = mesh.uv; var tris = mesh.triangles;
        bool hasN = norms.Length == verts.Length, hasUv = uvs.Length == verts.Length;
        var all = new Vert[verts.Length]; var d = new float[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            all[i] = new Vert
            {
                p = toWorld.MultiplyPoint3x4(verts[i]),
                n = hasN ? toWorld.MultiplyVector(norms[i]).normalized : Vector3.up,
                uv = hasUv ? uvs[i] : Vector2.zero
            };
            d[i] = plane.GetDistanceToPoint(all[i].p);
        }

        var pos = new Side(); var neg = new Side(); var cut = new List<Vector3>();
        var pp = new List<Vert>(4); var np = new List<Vert>(4);
        for (int i = 0; i + 2 < tris.Length; i += 3)
        {
            pp.Clear(); np.Clear();
            for (int k = 0; k < 3; k++)
            {
                int a = tris[i + k], b = tris[i + (k + 1) % 3];
                if (d[a] >= 0) pp.Add(all[a]);
                if (d[a] <= 0) np.Add(all[a]);
                if (d[a] == 0) cut.Add(all[a].p);
                if (d[a] * d[b] < 0) // edge crosses the plane
                {
                    var x = Vert.Lerp(all[a], all[b], d[a] / (d[a] - d[b]));
                    pp.Add(x); np.Add(x); cut.Add(x.p);
                }
            }
            pos.Fan(pp); neg.Fan(np);
        }

        // cap the cut with a fan around the outline (only when the mesh really got cut in two)
        if (pos.t.Count > 0 && neg.t.Count > 0) Cap(pos, neg, cut, plane.normal);

        Make(pos, mat, plane.normal, push);
        Make(neg, mat, -plane.normal, push);
        return true;
    }

    static void Cap(Side pos, Side neg, List<Vector3> raw, Vector3 n)
    {
        var pts = new List<Vector3>();
        foreach (var p in raw)
        {
            bool dup = false;
            foreach (var q in pts) if ((p - q).sqrMagnitude < 1e-8f) { dup = true; break; }
            if (!dup) pts.Add(p);
        }
        if (pts.Count < 3) return;

        Vector3 c = Vector3.zero;
        foreach (var p in pts) c += p;
        c /= pts.Count;

        Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(n, u);
        pts.Sort((a, b) => Mathf.Atan2(Vector3.Dot(a - c, w), Vector3.Dot(a - c, u))
                    .CompareTo(Mathf.Atan2(Vector3.Dot(b - c, w), Vector3.Dot(b - c, u))));

        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 a = pts[i], b = pts[(i + 1) % pts.Count];
            neg.Tri(c, a, b, n);    // the lower piece's cut face looks toward +n
            pos.Tri(c, b, a, -n);   // the upper piece's cut face looks toward -n
        }
    }

    static void Make(Side s, Material mat, Vector3 dir, float push)
    {
        if (s.t.Count == 0) return;

        Vector3 center = Vector3.zero;
        foreach (var p in s.v) center += p;
        center /= s.v.Count;
        for (int i = 0; i < s.v.Count; i++) s.v[i] -= center; // pivot at the piece centre so it tumbles naturally

        var m = new Mesh { name = "Piece" };
        if (s.v.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(s.v); m.SetNormals(s.n); m.SetUVs(0, s.uv); m.SetTriangles(s.t, 0);
        m.RecalculateBounds();

        var go = new GameObject("Piece") { transform = { position = center } };
        go.AddComponent<SlicePiece>().localCut = -dir; // cut again by Arcane Focus; spurts out of the cut face (piece starts unrotated)
        go.AddComponent<MeshFilter>().sharedMesh = m;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = m; mc.convex = true;
        var rb = go.AddComponent<Rigidbody>();
        rb.AddForce(dir * push + Vector3.up * push * 0.3f, ForceMode.Impulse);
        rb.AddTorque(Random.insideUnitSphere * push, ForceMode.Impulse);
        // no auto-destroy: pieces stay so they can be cut again (shortcut: they pile up, add a cap if FPS drops)
    }
}
