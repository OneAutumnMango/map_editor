using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Format.Catalog;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class ArrowShapeTests
    {
        public static IEnumerable<object[]> Kinds => new[] { "straight", "left", "right", "uturn" }.Select(k => new object[] { k });

        private static (float X, float Z) V(float[] xz, int i) => (xz[2 * i], xz[2 * i + 1]);

        /// <summary>Negative when a, b, c run clockwise seen from +Y (X right, Z forward).</summary>
        private static float Cross((float X, float Z) a, (float X, float Z) b, (float X, float Z) c) =>
            (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);

        private static IEnumerable<int[]> Triples(int[] t) =>
            Enumerable.Range(0, t.Length / 3).Select(i => new[] { t[3 * i], t[3 * i + 1], t[3 * i + 2] });

        private static float Area(float[] xz, int[] t) =>
            Triples(t).Sum(i => Math.Abs(Cross(V(xz, i[0]), V(xz, i[1]), V(xz, i[2]))) / 2);

        /// <summary>Clockwise everywhere, no T-junctions, one outline, and triangles that do not overlap.</summary>
        private static void AssertCleanMesh(float[] xz, int[] t)
        {
            var edges = new HashSet<(int, int)>();
            foreach (var i in Triples(t))
            {
                Assert.True(Cross(V(xz, i[0]), V(xz, i[1]), V(xz, i[2])) < -1e-6f, "not clockwise");
                for (int e = 0; e < 3; e++)
                    Assert.True(edges.Add((i[e], i[(e + 1) % 3])), "two triangles on the same side of an edge");
            }

            foreach (var (a, b) in edges)
                for (int v = 0; v < xz.Length / 2; v++)
                {
                    if (v == a || v == b) continue;
                    var (p, q, m) = (V(xz, a), V(xz, b), V(xz, v));
                    float dot = (m.X - p.X) * (q.X - p.X) + (m.Z - p.Z) * (q.Z - p.Z);
                    float len = (q.X - p.X) * (q.X - p.X) + (q.Z - p.Z) * (q.Z - p.Z);
                    Assert.False(Math.Abs(Cross(p, q, m)) < 1e-5f && dot > 0 && dot < len, $"vertex {v} inside edge {a}-{b}");
                }

            // The edges without a neighbour form one loop, whose area the triangles fill exactly once.
            var next = edges.Where(e => !edges.Contains((e.Item2, e.Item1))).ToDictionary(e => e.Item1, e => e.Item2);
            int first = next.Keys.First(), at = first, steps = 0;
            float loop = 0;
            do
            {
                var (p, q) = (V(xz, at), V(xz, next[at]));
                loop += p.X * q.Z - q.X * p.Z;
                at = next[at];
                steps++;
            } while (at != first && steps <= next.Count);
            Assert.Equal(next.Count, steps);
            Assert.Equal(Math.Abs(loop) / 2, Area(xz, t), 3);
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void Kind_IsCentredAndFitsFourBySix(string kind)
        {
            var (xz, _) = ArrowShapes.Get(kind);
            var x = xz.Where((_, i) => i % 2 == 0).ToArray();
            var z = xz.Where((_, i) => i % 2 == 1).ToArray();
            Assert.True(x.Max() - x.Min() <= 4.0001f);
            Assert.True(z.Max() - z.Min() <= 6.0001f);
            Assert.Equal(0, x.Max() + x.Min(), 4);
            Assert.Equal(0, z.Max() + z.Min(), 4);
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void Kind_IsOneCleanClockwiseMesh(string kind)
        {
            var (xz, t) = ArrowShapes.Get(kind);
            AssertCleanMesh(xz, t);
        }

        [Fact]
        public void Left_IsRightMirroredInX()
        {
            var left = ArrowShapes.Get("left");
            var right = ArrowShapes.Get("right");

            // Triangles as corner sets, so vertex and index order do not matter.
            List<string> Corners((float[] Xz, int[] Triangles) s, float sign) => Triples(s.Triangles)
                .Select(i => string.Join(";", i.Select(v => $"{sign * s.Xz[2 * v]:0.###},{s.Xz[2 * v + 1]:0.###}").OrderBy(c => c)))
                .OrderBy(c => c).ToList();

            Assert.Equal(Corners(right, -1), Corners(left, 1));
        }

        [Theory]
        [InlineData("straight", 0, 3)]
        [InlineData("right", 2, 1.5)]
        [InlineData("left", -2, 1.5)]
        [InlineData("uturn", -0.8, -2)]
        public void Kind_HasItsTipWhereItPoints(string kind, float x, float z)
        {
            var (xz, _) = ArrowShapes.Get(kind);
            Assert.Contains(Enumerable.Range(0, xz.Length / 2), i => Math.Abs(xz[2 * i] - x) < 1e-4f && Math.Abs(xz[2 * i + 1] - z) < 1e-4f);
        }

        [Fact]
        public void Get_UnknownKind_Throws() => Assert.Throws<ArgumentException>(() => ArrowShapes.Get("up"));

        [Theory]
        [MemberData(nameof(Kinds))]
        public void Split_ShortensEveryEdge_KeepsAreaAndMesh(string kind)
        {
            var (xz, t) = ArrowShapes.Get(kind);
            var s = MeshSubdivision.Split(xz, t, 0.5f);

            foreach (var i in Triples(s.Triangles))
                for (int e = 0; e < 3; e++)
                {
                    var (p, q) = (V(s.Xz, i[e]), V(s.Xz, i[(e + 1) % 3]));
                    Assert.True(Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Z - p.Z) * (q.Z - p.Z)) <= 0.5001);
                }
            Assert.InRange(Area(s.Xz, s.Triangles) - Area(xz, t), -1e-3f, 1e-3f);
            AssertCleanMesh(s.Xz, s.Triangles);
        }

        [Fact]
        public void Split_SourcesRebuildEveryVertexInOrder()
        {
            var (xz, t) = ArrowShapes.Get("uturn");
            var s = MeshSubdivision.Split(xz, t, 0.5f);
            int count = s.Xz.Length / 2, inputs = xz.Length / 2;
            Assert.Equal(count, s.FromA.Length);
            Assert.Equal(count, s.FromB.Length);
            Assert.Equal(count, s.T.Length);

            // A caller interpolating UVs does exactly this, here with the positions themselves.
            var rebuilt = new float[s.Xz.Length];
            for (int v = 0; v < count; v++)
                for (int c = 0; c < 2; c++)
                {
                    if (v < inputs)
                    {
                        Assert.Equal((v, v, 0f), (s.FromA[v], s.FromB[v], s.T[v]));
                        rebuilt[2 * v + c] = xz[2 * v + c];
                        continue;
                    }
                    Assert.True(s.FromA[v] < v && s.FromB[v] < v);
                    float a = rebuilt[2 * s.FromA[v] + c], b = rebuilt[2 * s.FromB[v] + c];
                    rebuilt[2 * v + c] = a + (b - a) * s.T[v];
                }
            Assert.Equal(s.Xz, rebuilt);
        }

        [Fact]
        public void Split_ShortMesh_IsUnchanged()
        {
            var xz = new[] { 0f, 0f, 0f, 0.3f, 0.3f, 0f };
            var s = MeshSubdivision.Split(xz, new[] { 0, 1, 2 }, 0.5f);
            Assert.Equal(xz, s.Xz);
            Assert.Equal(new[] { 0, 1, 2 }, s.Triangles);
        }

        [Fact]
        public void Split_NonPositiveMaxEdge_Throws() =>
            Assert.Throws<ArgumentOutOfRangeException>(() => MeshSubdivision.Split(new float[0], new int[0], 0));
    }
}
