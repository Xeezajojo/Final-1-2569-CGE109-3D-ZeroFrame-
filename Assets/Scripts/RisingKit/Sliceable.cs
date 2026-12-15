using UnityEngine;

namespace RisingKit
{
    /// <summary>Put on a GameObject that has a MeshFilter + MeshRenderer. Cut() splits it into two physics pieces.</summary>
    public class Sliceable : MonoBehaviour
    {
        public float separationSpeed = 2.5f;
        public float lifetime = 6f;
        public float pieceMass = 3f;

        static readonly System.Collections.Generic.List<Sliceable> pieces = new System.Collections.Generic.List<Sliceable>();
        static readonly System.Collections.Generic.List<Sliceable> snapshot = new System.Collections.Generic.List<Sliceable>();

        void OnDestroy() => pieces.Remove(this);

        /// <summary>Slices every live piece (made by an earlier Cut) that the plane passes through. Returns how many were cut.</summary>
        public static int CutPieces(Plane worldPlane, float minSize)
        {
            snapshot.Clear();
            snapshot.AddRange(pieces);
            int cut = 0;
            foreach (Sliceable s in snapshot)
            {
                if (s == null) continue;
                Bounds b = s.GetComponent<MeshRenderer>().bounds;
                if (b.size.magnitude < minSize) continue;
                Vector3 n = worldPlane.normal;
                float reach = Mathf.Abs(n.x) * b.extents.x + Mathf.Abs(n.y) * b.extents.y + Mathf.Abs(n.z) * b.extents.z;
                if (Mathf.Abs(worldPlane.GetDistanceToPoint(b.center)) > reach) continue;
                if (s.Cut(worldPlane) == null) continue;
                Destroy(s.gameObject);
                cut++;
            }
            return cut;
        }

        /// <summary>Slices along a world-space plane. The original object is left untouched — hide or destroy it yourself.</summary>
        public GameObject[] Cut(Plane worldPlane)
        {
            var filter = GetComponent<MeshFilter>();
            var rend = GetComponent<MeshRenderer>();
            if (filter == null || rend == null || filter.sharedMesh == null) return null;

            // world plane (n.p + d = 0) -> local plane: n' = M3^T n, d' = d + n.t
            Matrix4x4 m = transform.localToWorldMatrix;
            Vector3 nl = m.transpose.MultiplyVector(worldPlane.normal);
            float len = nl.magnitude;
            if (len < 1e-6f) return null;
            float dl = worldPlane.distance + Vector3.Dot(worldPlane.normal, (Vector3)m.GetColumn(3));
            var local = new Plane(nl / len, dl / len);

            if (!MeshSlicer.Slice(filter.sharedMesh, local, out Mesh above, out Mesh below)) return null;

            Vector3 baseVel = Vector3.zero;
            if (TryGetComponent(out Rigidbody src) && !src.isKinematic) baseVel = src.linearVelocity;

            return new[]
            {
                MakePiece("Slice A", above, rend, baseVel + worldPlane.normal * separationSpeed),
                MakePiece("Slice B", below, rend, baseVel - worldPlane.normal * separationSpeed),
            };
        }

        GameObject MakePiece(string pieceName, Mesh mesh, MeshRenderer source, Vector3 velocity)
        {
            var go = new GameObject(pieceName);
            go.transform.SetPositionAndRotation(transform.position, transform.rotation);
            go.transform.localScale = transform.lossyScale;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = source.sharedMaterials;

            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.05f);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = pieceMass;
            rb.linearVelocity = velocity + Vector3.up * 1.5f;
            rb.angularVelocity = Random.insideUnitSphere * 3f;

            var piece = go.AddComponent<Sliceable>();
            piece.separationSpeed = separationSpeed;
            piece.lifetime = lifetime;
            piece.pieceMass = pieceMass;
            pieces.Add(piece);

            Destroy(go, lifetime);
            return go;
        }
    }
}
