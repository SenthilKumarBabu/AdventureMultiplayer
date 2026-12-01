using UnityEngine;

namespace AdventureMultiplayer
{
    // Editor-baked collider geometry: imported meshes need not be CPU-readable in builds.
    [DisallowMultipleComponent]
    public sealed class BotHazardShape : MonoBehaviour
    {
        [SerializeField] private bool allowConditionalJump;
        [SerializeField] private Collider raisedSupport;
        public bool AllowConditionalJump => allowConditionalJump;
        public Collider RaisedSupport => raisedSupport;
        [SerializeField, HideInInspector] private Vector3[] vertices;
        [SerializeField, HideInInspector] private int[] triangles;
        private Vector3[] m_scaled;
        private Bounds[] m_bounds;
        private Vector3 m_scale;
        private int[] m_order;
        private sealed class Branch { public Bounds bounds; public int start, count, left = -1, right = -1; }
        private readonly System.Collections.Generic.List<Branch> m_tree = new();
        public bool IsReady => vertices != null && triangles != null && triangles.Length >= 3;

        public float Clearance(Vector3 point)
        {
            if (!IsReady) return 0f;
            if (m_scaled == null || m_tree.Count == 0 || m_order == null || m_scale != transform.lossyScale)
            {
                m_scale = transform.lossyScale;
                m_scaled = new Vector3[vertices.Length];
                var inverse = Quaternion.Inverse(transform.rotation);
                for (int i = 0; i < vertices.Length; i++)
                    m_scaled[i] = inverse * (transform.TransformPoint(vertices[i]) - transform.position);
                m_bounds = new Bounds[triangles.Length / 3];
                for (int i = 0; i < m_bounds.Length; i++)
                {
                    var b = new Bounds(m_scaled[triangles[i * 3]], Vector3.zero);
                    b.Encapsulate(m_scaled[triangles[i * 3 + 1]]); b.Encapsulate(m_scaled[triangles[i * 3 + 2]]);
                    m_bounds[i] = b;
                }
                m_order = new int[m_bounds.Length];
                for (int i = 0; i < m_order.Length; i++) m_order[i] = i;
                m_tree.Clear(); Build(0, m_order.Length);
            }
            var p = Quaternion.Inverse(transform.rotation) * (point - transform.position);
            float best = float.MaxValue;
            int crossings = 0;
            var ray = new Ray(p, new Vector3(1f, .137f, .219f).normalized);
            Visit(0, p, ray, ref best, ref crossings);
            return (crossings & 1) != 0 ? 0f : Mathf.Sqrt(best);
        }

        private int Build(int start, int count)
        {
            var bounds = m_bounds[m_order[start]];
            for (int i = start + 1; i < start + count; i++) bounds.Encapsulate(m_bounds[m_order[i]]);
            var branch = new Branch { bounds = bounds, start = start, count = count };
            int index = m_tree.Count; m_tree.Add(branch);
            if (count > 8)
            {
                int axis = bounds.size.x >= bounds.size.y && bounds.size.x >= bounds.size.z ? 0 : bounds.size.y >= bounds.size.z ? 1 : 2;
                System.Array.Sort(m_order, start, count, System.Collections.Generic.Comparer<int>.Create(
                    (a, b) => m_bounds[a].center[axis].CompareTo(m_bounds[b].center[axis])));
                branch.left = Build(start, count / 2); branch.right = Build(start + count / 2, count - count / 2);
            }
            return index;
        }

        private void Visit(int index, Vector3 p, Ray ray, ref float best, ref int crossings)
        {
            var branch = m_tree[index];
            if (branch.bounds.SqrDistance(p) >= best && !branch.bounds.IntersectRay(ray)) return;
            if (branch.left >= 0)
            {
                int first = branch.left, second = branch.right;
                if (m_tree[second].bounds.SqrDistance(p) < m_tree[first].bounds.SqrDistance(p)) { first = branch.right; second = branch.left; }
                Visit(first, p, ray, ref best, ref crossings); Visit(second, p, ray, ref best, ref crossings);
                return;
            }
            for (int k = branch.start; k < branch.start + branch.count; k++)
            {
                int i = m_order[k];
                Vector3 a = m_scaled[triangles[i * 3]], b = m_scaled[triangles[i * 3 + 1]], c = m_scaled[triangles[i * 3 + 2]];
                if (m_bounds[i].SqrDistance(p) < best) best = Mathf.Min(best, (Closest(p, a, b, c) - p).sqrMagnitude);
                if (m_bounds[i].IntersectRay(ray) && Intersects(ray, a, b, c)) crossings++;
            }
        }

        private static bool Intersects(Ray ray, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 e = b - a, f = c - a, h = Vector3.Cross(ray.direction, f);
            float det = Vector3.Dot(e, h);
            if (Mathf.Abs(det) < .000001f) return false;
            Vector3 s = ray.origin - a;
            float u = Vector3.Dot(s, h) / det;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e);
            float v = Vector3.Dot(ray.direction, q) / det;
            return v >= 0f && u + v <= 1f && Vector3.Dot(f, q) / det > .00001f;
        }

        private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
            float sum = va + vb + vc;
            if (Mathf.Abs(sum) < .0000001f) return a;
            return a + ab * (vb / sum) + ac * (vc / sum);
        }
    }
}
