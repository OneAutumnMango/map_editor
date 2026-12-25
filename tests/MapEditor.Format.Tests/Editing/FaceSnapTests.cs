using System;
using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    /// <summary>E8 anchor snap by faces (<see cref="FaceSnap"/>): planar faces from a mesh, lowest corners joined.</summary>
    public class FaceSnapTests
    {
        private static readonly Vec3 X = new Vec3(1, 0, 0), Y = new Vec3(0, 1, 0), Z = new Vec3(0, 0, 1);

        private static void Near(Vec3 e, Vec3 a, float tol = 2e-3f) =>
            Assert.True(Math.Abs(e.X - a.X) <= tol && Math.Abs(e.Y - a.Y) <= tol && Math.Abs(e.Z - a.Z) <= tol, $"expected {e}, got {a}");

        // A box mesh (8 corners, 12 triangles wound outward), each vertex mapped by f (pose-frame transform).
        private static (List<Vec3> v, List<int> t) BoxMesh(Vec3 min, Vec3 max, Func<Vec3, Vec3> f = null, int split = 1)
        {
            f ??= p => p;
            var v = new List<Vec3>();
            var t = new List<int>();
            var c = new Vec3((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
            Vec3 P(float a, float b, int axis, float k)
            {
                float[] q = new float[3];
                int u = (axis + 1) % 3, w = (axis + 2) % 3;
                q[axis] = k;
                q[u] = Lerp(Get(min, u), Get(max, u), a);
                q[w] = Lerp(Get(min, w), Get(max, w), b);
                return new Vec3(q[0], q[1], q[2]);
            }
            for (int axis = 0; axis < 3; axis++)
                foreach (float k in new[] { Get(min, axis), Get(max, axis) })
                    for (int i = 0; i < split; i++)
                        for (int j = 0; j < split; j++)
                        {
                            float a0 = (float)i / split, a1 = (float)(i + 1) / split, b0 = (float)j / split, b1 = (float)(j + 1) / split;
                            var quad = new[] { P(a0, b0, axis, k), P(a1, b0, axis, k), P(a1, b1, axis, k), P(a0, b1, axis, k) };
                            var outward = Set(default, axis, k > Get(c, axis) ? 1 : -1);
                            AddTri(v, t, quad[0], quad[1], quad[2], outward, f);
                            AddTri(v, t, quad[0], quad[2], quad[3], outward, f);
                        }
            return (v, t);
        }

        private static void AddTri(List<Vec3> v, List<int> t, Vec3 a, Vec3 b, Vec3 c, Vec3 outward, Func<Vec3, Vec3> f)
        {
            if (V3.Dot(V3.Cross(b - a, c - a), outward) < 0) (b, c) = (c, b);
            int n = v.Count;
            v.Add(f(a)); v.Add(f(b)); v.Add(f(c));
            t.Add(n); t.Add(n + 1); t.Add(n + 2);
        }

        private static float Lerp(float a, float b, float k) => a + (b - a) * k;
        private static float Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
        private static Vec3 Set(Vec3 v, int i, float x) => i == 0 ? new Vec3(x, v.Y, v.Z) : i == 1 ? new Vec3(v.X, x, v.Z) : new Vec3(v.X, v.Y, x);

        private static List<FacePatch> Faces((List<Vec3> v, List<int> t) m) => FaceSnap.FromMesh(m.v, m.t);

        private static AnchorFit JoinOne(Vec3 pos, Quat rot, List<FacePatch> moving, FacedPiece target)
        {
            var fit = FaceSnap.Join(pos, rot, moving, new[] { target });
            Assert.True(fit.HasValue, "expected a fit");
            return fit.Value;
        }

        [Fact]
        public void Box_mesh_gives_six_merged_faces_and_drops_tiny_ones()
        {
            var m = BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4), split: 3); // each side split into 18 triangles
            var faces = Faces(m);
            Assert.Equal(6, faces.Count);
            var top = faces.Find(f => V3.Dot(f.Normal, Y) > 0.99f);
            Near(new Vec3(1, 1, 2), top.Centre);
            Assert.True(Math.Abs(top.Area - 8f) < 1e-3f);
            Assert.True(Math.Abs(V3.Dot(top.Axis, Z)) > 0.99f, "dominant edge runs along the long side");
            Assert.True(Math.Abs(top.HalfLength - 2f) < 1e-3f && Math.Abs(top.HalfWidth - 1f) < 1e-3f);

            // A sliver box next to it: its faces are below the minimum area and are dropped.
            var sliver = BoxMesh(new Vec3(5, 0, 0), new Vec3(5.05f, 0.05f, 0.05f));
            m.t.AddRange(sliver.t.ConvertAll(i => i + m.v.Count));
            m.v.AddRange(sliver.v);
            Assert.Equal(6, Faces(m).Count);
        }

        [Fact]
        public void Lowest_corner_ties_break_on_the_horizontal_side()
        {
            var faces = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var front = faces.Find(f => V3.Dot(f.Normal, Z) > 0.99f); // corners (0|2, 0|1, 4)
            var side = FaceSnap.SideOf(Z, front.Axis);
            Near(new Vec3(0, 0, 4), FaceSnap.LowestCorner(front, default, Quat.Identity, side));
            // Tilted a little about Z, the lowest corner is the one that dropped, whatever the side.
            var tilt = Quat.AngleAxis(-5f, Z); // the x = 2 end drops
            var low = FaceSnap.LowestCorner(front, default, tilt, side);
            Near(tilt * new Vec3(2, 0, 4), low);
        }

        [Fact]
        public void Closest_lowest_corners_win_and_different_sizes_align_at_the_base()
        {
            // A tall target (1 x 4 x 1) and a small cube (0.6) beside its +X face, gapped and raised.
            var target = new FacedPiece(default, Quat.Identity, Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(1, 4, 1))));
            var moving = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(0.6f, 0.6f, 0.6f)));
            var fit = JoinOne(new Vec3(1.2f, 0.5f, 0.2f), Quat.Identity, moving, target);
            Assert.True(Quat.Angle(Quat.Identity, fit.Rot) < 0.1f, $"no turn needed, got {Quat.Angle(Quat.Identity, fit.Rot)}");
            // Flush against x = 1, bottom on y = 0, level edge tie on the same side as the target's (its z = 1 corner).
            Near(new Vec3(1f, 0f, 0.4f), fit.Pos);
            Near(X, fit.FaceNormal);
            Near(new Vec3(1f, 2f, 0.5f), fit.FaceCentre);
        }

        [Fact]
        public void Faces_turn_opposite_and_lowest_corners_coincide_for_yawed_pieces()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var tRot = Quat.AngleAxis(30f, Y);
            var tPos = new Vec3(5, 1, -2);
            var target = new FacedPiece(tPos, tRot, mesh);
            // Behind its +Z face, yawed 12° off and lifted.
            var start = tPos + tRot * new Vec3(0.1f, 0.3f, 4.4f);
            var fit = JoinOne(start, Quat.AngleAxis(42f, Y), mesh, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f, $"turned to the target's heading, off by {Quat.Angle(tRot, fit.Rot)}");
            Near(tPos + tRot * new Vec3(0, 0, 4), fit.Pos);
            Near(tRot * Z, fit.FaceNormal);
        }

        [Fact]
        public void Twist_is_the_smallest_that_lines_the_edges_up()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            var target = new FacedPiece(default, Quat.Identity, mesh);
            // Twisted 70° about the face normal: back to square (-70°), not over to 180° (+110°).
            var fit = JoinOne(new Vec3(0.2f, 0.1f, 4.3f), Quat.AngleAxis(70f, Z), mesh, target);
            Assert.True(Quat.Angle(Quat.Identity, fit.Rot) < 0.1f, $"got {Quat.Angle(Quat.Identity, fit.Rot)}");
            Near(new Vec3(0, 0, 4), fit.Pos);
            // Twisted 110°: on over to 180° (upside down, edges parallel), occupying the same footprint.
            fit = JoinOne(new Vec3(1.8f, 0.9f, 4.3f), Quat.AngleAxis(110f, Z), mesh, target);
            Assert.True(Quat.Angle(Quat.AngleAxis(180f, Z), fit.Rot) < 0.1f, $"got {Quat.Angle(Quat.AngleAxis(180f, Z), fit.Rot)}");
            Near(new Vec3(2, 1, 4), fit.Pos);
        }

        // A 45° slope slab (2 wide, 0.5 thick, 4 long) rising along +Z, with an offset pivot, at a scale.
        private static List<FacePatch> Slope(float widthScale = 1f)
        {
            var tilt = Quat.AngleAxis(-45f, X);
            var pivot = new Vec3(0.3f, 0.2f, -0.5f);
            return Faces(BoxMesh(new Vec3(-1, 0, 0), new Vec3(1, 0.5f, 4), p => tilt * new Vec3(p.X * widthScale, p.Y, p.Z) + pivot));
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.5f)]
        public void Two_slopes_join_end_cap_to_end_cap_into_one_slope(float widthScale)
        {
            var faces = Slope(widthScale);
            var tRot = Quat.AngleAxis(-20f, Y);
            var tPos = new Vec3(3, 2, 1);
            var target = new FacedPiece(tPos, tRot, faces);
            var run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4); // one slab along the slope
            var start = tPos + tRot * (run + new Vec3(0.15f, 0.2f, 0.25f));
            var fit = JoinOne(start, Quat.AngleAxis(-28f, Y) * Quat.AngleAxis(4f, X), faces, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f, $"same heading and pitch, off by {Quat.Angle(tRot, fit.Rot)}");
            Near(tPos + tRot * run, fit.Pos);
            // The face matched is the upper end cap, square to the slope.
            Near(V3.Norm(tRot * run), fit.FaceNormal);
        }

        [Fact]
        public void Slopes_of_different_widths_still_chain_along_the_slope()
        {
            var tRot = Quat.Identity;
            var target = new FacedPiece(default, tRot, Slope(1.5f));
            var moving = Slope(1f);
            var run = Quat.AngleAxis(-45f, X) * new Vec3(0, 0, 4);
            var fit = JoinOne(run + new Vec3(0.2f, 0.1f, 0.1f), Quat.Identity, moving, target);
            Assert.True(Quat.Angle(tRot, fit.Rot) < 0.1f);
            // Lowest corners together: the narrow slab sits on the target's low-x edge, continuing the slope.
            var shift = fit.Pos - run;
            Assert.True(Math.Abs(shift.Y) < 2e-3f && Math.Abs(shift.Z) < 2e-3f, $"along-slope offset {shift}");
            Assert.True(Math.Abs(shift.X + 0.5f) < 2e-3f, $"low-x edges together (-1.5 vs -1), got {shift.X}");
        }

        [Fact]
        public void Nothing_within_reach_or_facing_gives_no_fit()
        {
            var mesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(1, 1, 1)));
            var target = new FacedPiece(default, Quat.Identity, mesh);
            Assert.False(FaceSnap.Join(new Vec3(20, 0, 0), Quat.Identity, mesh, new[] { target }).HasValue);
            Assert.False(FaceSnap.Join(default, Quat.Identity, new List<FacePatch>(), new[] { target }).HasValue);
        }

        [Fact]
        public void Box_faces_fallback_matches_the_mesh_faces()
        {
            var fromBox = FaceSnap.FromBox(new Vec3(0, 0, 0), new Vec3(2, 1, 4));
            var fromMesh = Faces(BoxMesh(new Vec3(0, 0, 0), new Vec3(2, 1, 4)));
            Assert.Equal(6, fromBox.Count);
            foreach (var b in fromBox)
            {
                var m = fromMesh.Find(f => V3.Dot(f.Normal, b.Normal) > 0.99f);
                Near(m.Centre, b.Centre);
                Assert.True(Math.Abs(m.Area - b.Area) < 1e-3f);
            }
        }
    }
}
