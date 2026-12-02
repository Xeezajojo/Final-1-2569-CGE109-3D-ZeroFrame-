using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RisingKit
{
    /// <summary>
    /// Cuts a mesh with a plane (given in the mesh's local space) into two capped halves.
    /// Capping assumes the cut cross-section is convex (true for capsules, cubes, spheres, most limbs).
    /// The source mesh must have Read/Write enabled (Unity primitives do).
    /// </summary>
    public static class MeshSlicer
    {
        struct Vtx
        {
            public Vector3 p, n;
            public Vector2 uv;

            public static Vtx Lerp(in Vtx a, in Vtx b, float t) => new Vtx
            {
                p = Vector3.Lerp(a.p, b.p, t),
                n = Vector3.Lerp(a.n, b.n, t).normalized,
                uv = Vector2.Lerp(a.uv, b.uv, t),
            };
        }

        sealed class Side
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int>[] tris;

            public Side(int submeshes)
            {
                tris = new List<int>[submeshes];
                for (int i = 0; i < submeshes; i++) tris[i] = new List<int>();
            }

            public void Tri(int sub, in Vtx a, in Vtx b, in Vtx c)
            {
                int i = v.Count;
                Add(a); Add(b); Add(c);
                tris[sub].Add(i); tris[sub].Add(i + 1); tris[sub].Add(i + 2);
            }

            void Add(in Vtx x)
            {
                v.Add(x.p);
                n.Add(x.n);
                uv.Add(x.uv);
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.subMeshCount = tris.Length;
                for (int s = 0; s < tris.Length; s++) m.SetTriangles(tris[s], s, false);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        /// <param name="plane">Local-space plane.</param>
        /// <param name="above">Half on the positive side of the plane normal.</param>
        /// <param name="below">Half on the negative side.</param>
        public static bool Slice(Mesh mesh, Plane plane, out Mesh above, out Mesh below)
        {
            above = below = null;
            if (mesh == null) return false;
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"[RisingKit] Mesh '{mesh.name}' is not readable; enable Read/Write in its import settings to slice it.");
                return false;
            }

            Vector3[] vs = mesh.vertices;
            Vector3[] ns = mesh.normals;
            Vector2[] uvs = mesh.uv;
            bool hasN = ns != null && ns.Length == vs.Length;
            bool hasUV = uvs != null && uvs.Length == vs.Length;
            int subs = Mathf.Max(1, mesh.subMeshCount);

            var A = new Side(subs);
            var B = new Side(subs);
            var cut = new List<Vector3>();
            var tv = new Vtx[3];
            var d = new float[3];

            for (int s = 0; s < subs; s++)
            {
                int[] idx = mesh.GetTriangles(s);
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = idx[i + k];
                        tv[k] = new Vtx
                        {
                            p = vs[vi],
                            n = hasN ? ns[vi] : Vector3.up,
                            uv = hasUV ? uvs[vi] : Vector2.zero,
                        };
                        d[k] = plane.GetDistanceToPoint(tv[k].p);
                    }

                    bool a0 = d[0] >= 0f, a1 = d[1] >= 0f, a2 = d[2] >= 0f;
                    if (a0 && a1 && a2) { A.Tri(s, tv[0], tv[1], tv[2]); continue; }
                    if (!a0 && !a1 && !a2) { B.Tri(s, tv[0], tv[1], tv[2]); continue; }

                    // exactly one vertex is alone on its side
                    int lone = (a0 == a1) ? 2 : (a0 == a2 ? 1 : 0);
                    int q = (lone + 1) % 3, r = (lone + 2) % 3;

                    float t1 = d[lone] / (d[lone] - d[q]);
                    Vtx i1 = Vtx.Lerp(tv[lone], tv[q], t1);
                    float t2 = d[r] / (d[r] - d[lone]);
                    Vtx i2 = Vtx.Lerp(tv[r], tv[lone], t2);
                    cut.Add(i1.p);
                    cut.Add(i2.p);

                    Side loneSide = d[lone] >= 0f ? A : B;
                    Side other = ReferenceEquals(loneSide, A) ? B : A;
                    loneSide.Tri(s, tv[lone], i1, i2);
                    other.Tri(s, i1, tv[q], tv[r]);
                    other.Tri(s, i1, tv[r], i2);
                }
            }

            if (A.v.Count == 0 || B.v.Count == 0) return false;   // plane missed the mesh

            Cap(cut, plane, A, B);
            above = A.Build("SliceA");
            below = B.Build("SliceB");
            return true;
        }

        static void Cap(List<Vector3> points, Plane plane, Side above, Side below)
        {
            var u = new List<Vector3>();
            foreach (var p in points)
            {
                bool dup = false;
                for (int i = 0; i < u.Count; i++)
                    if ((u[i] - p).sqrMagnitude < 1e-6f) { dup = true; break; }
                if (!dup) u.Add(p);
            }
            if (u.Count < 3) return;

            Vector3 c = Vector3.zero;
            foreach (var p in u) c += p;
            c /= u.Count;

            Vector3 n = plane.normal;
            Vector3 ax = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 ay = Vector3.Cross(n, ax);

            u.Sort((a, b) =>
            {
                float aa = Mathf.Atan2(Vector3.Dot(a - c, ay), Vector3.Dot(a - c, ax));
                float bb = Mathf.Atan2(Vector3.Dot(b - c, ay), Vector3.Dot(b - c, ax));
                return aa.CompareTo(bb);
            });

            var center = new Vtx { p = c, uv = new Vector2(0.5f, 0.5f) };
            for (int i = 0; i < u.Count; i++)
            {
                Vector3 p0 = u[i], p1 = u[(i + 1) % u.Count];
                var v0 = new Vtx { p = p0, uv = CapUV(p0 - c, ax, ay) };
                var v1 = new Vtx { p = p1, uv = CapUV(p1 - c, ax, ay) };

                // the upper half's opening faces -n, the lower half's faces +n
                var up = center; up.n = -n; var a0 = v0; a0.n = -n; var a1 = v1; a1.n = -n;
                above.Tri(0, up, a1, a0);

                var dn = center; dn.n = n; var b0 = v0; b0.n = n; var b1 = v1; b1.n = n;
                below.Tri(0, dn, b0, b1);
            }
        }

        static Vector2 CapUV(Vector3 rel, Vector3 ax, Vector3 ay) =>
            new Vector2(Vector3.Dot(rel, ax), Vector3.Dot(rel, ay)) * 0.5f + new Vector2(0.5f, 0.5f);
    }
}
