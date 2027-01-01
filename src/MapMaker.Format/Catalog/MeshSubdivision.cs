using System;
using System.Collections.Generic;

namespace MapMaker.Format.Catalog
{
    /// <summary>Cuts a flat mesh finer, so it can bend over a surface.</summary>
    public static class MeshSubdivision
    {
        /// <summary>
        /// Bisects the longest edge until none exceeds <paramref name="maxEdge"/>. Triangles sharing an edge
        /// share its midpoint, and keep their winding.
        /// <para>The input vertices come first, unchanged (FromA = FromB = own index, T = 0). Each later vertex v is
        /// <c>lerp(out[FromA[v]], out[FromB[v]], T[v])</c> of two earlier <em>output</em> vertices (a point inside
        /// a triangle is not between any two input ones), so fill UVs and colours in index order.</para>
        /// </summary>
        public static (float[] Xz, int[] Triangles, int[] FromA, int[] FromB, float[] T) Split(float[] xz, int[] triangles, float maxEdge)
        {
            if (!(maxEdge > 0))
                throw new ArgumentOutOfRangeException(nameof(maxEdge));

            var points = new List<float>(xz);
            var tris = new List<int>(triangles);
            var fromA = new List<int>();
            var fromB = new List<int>();
            var t = new List<float>();
            for (int i = 0; i < xz.Length / 2; i++)
            {
                fromA.Add(i);
                fromB.Add(i);
                t.Add(0f);
            }

            float LengthSquared(int a, int b)
            {
                float dx = points[2 * b] - points[2 * a], dz = points[2 * b + 1] - points[2 * a + 1];
                return dx * dx + dz * dz;
            }

            // shortcut: rescans every edge per cut, quadratic; fine for arrows and a line of text, keep an
            // edge queue if large meshes show up.
            while (true)
            {
                int a = -1, b = -1;
                float longest = maxEdge * maxEdge;
                for (int i = 0; i < tris.Count; i++)
                {
                    int p = tris[i], q = tris[i % 3 == 2 ? i - 2 : i + 1];
                    float length = LengthSquared(p, q);
                    if (length > longest)
                        (a, b, longest) = (p, q, length);
                }
                if (a < 0)
                    break;

                int mid = fromA.Count;
                points.Add(points[2 * a] + (points[2 * b] - points[2 * a]) * 0.5f);
                points.Add(points[2 * a + 1] + (points[2 * b + 1] - points[2 * a + 1]) * 0.5f);
                fromA.Add(a);
                fromB.Add(b);
                t.Add(0.5f);

                for (int i = 0, count = tris.Count; i < count; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int p = tris[i + e], q = tris[i + (e + 1) % 3], r = tris[i + (e + 2) % 3];
                        if (!(p == a && q == b) && !(p == b && q == a))
                            continue;
                        // (p, q, r) becomes (p, mid, r) and (mid, q, r).
                        tris[i] = p;
                        tris[i + 1] = mid;
                        tris[i + 2] = r;
                        tris.Add(mid);
                        tris.Add(q);
                        tris.Add(r);
                        break;
                    }
            }

            return (points.ToArray(), tris.ToArray(), fromA.ToArray(), fromB.ToArray(), t.ToArray());
        }
    }
}
