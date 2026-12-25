using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    /// <summary>E8 feedback: road-end anchor snap (<see cref="RoadEnds"/>), so slopes chain into one uniform slope.</summary>
    public class RoadEndsTests
    {
        private static readonly Vec3 Y = new Vec3(0, 1, 0);

        private static void Near(Vec3 e, Vec3 a, float tol = 2e-3f) =>
            Assert.True(Math.Abs(e.X - a.X) <= tol && Math.Abs(e.Y - a.Y) <= tol && Math.Abs(e.Z - a.Z) <= tol, $"expected {e}, got {a}");

        private static Vec3 N(float x, float y, float z) { var l = (float)Math.Sqrt(x * x + y * y + z * z); return new Vec3(x / l, y / l, z / l); }

        // A planar surface y = y0 + slope * (x - x0) over the box footprint (pose frame), as a "physics" cast down.
        private static Func<Vec3, float, (Vec3, Vec3)?> Plane(float slope, float y0, float x0, Vec3 min, Vec3 max) => (o, len) =>
        {
            if (o.X < min.X - 1e-4f || o.X > max.X + 1e-4f || o.Z < min.Z - 1e-4f || o.Z > max.Z + 1e-4f) return null;
            float y = y0 + slope * (o.X - x0);
            if (y > o.Y || y < o.Y - len) return null;
            return (new Vec3(o.X, y, o.Z), N(-slope, 1, 0));
        };

        // 45° slope: x 0..10 rises y 0..10, 10 wide in z (0..10). Pivot at the box corner.
        private static readonly Vec3 SMin = new Vec3(0, 0, 0), SMax = new Vec3(10, 10, 10);
        private static List<RoadConnector> Slope45() => RoadEnds.Detect(SMin, SMax, Plane(1f, 0f, 0f, SMin, SMax));
        // Flat tile pivoted on a top corner: x -10..0, z -10..0, top y 0.
        private static readonly Vec3 FMin = new Vec3(-10, -1, -10), FMax = new Vec3(0, 0, 0);
        private static List<RoadConnector> Flat() => RoadEnds.Detect(FMin, FMax, Plane(0f, 0f, 0f, FMin, FMax));

        // The joint: moving connector lands on the target connector, directions opposite, normals equal.
        private static void AssertJoined(ConnectedPiece target, IReadOnlyList<RoadConnector> moving, AnchorFit fit)
        {
            var tc = target.Connectors.Select(c => (P: target.Pos + target.Rot * c.Pos, T: target.Rot * c.Out, U: target.Rot * c.Up))
                .OrderBy(c => RoadEnds.Len(c.P - fit.FaceCentre)).First();
            var mc = moving.Select(c => (P: fit.Pos + fit.Rot * c.Pos, T: fit.Rot * c.Out, U: fit.Rot * c.Up))
                .OrderBy(c => RoadEnds.Len(c.P - tc.P)).First();
            Near(tc.P, mc.P);
            Near(RoadEnds.Mul(tc.T, -1f), mc.T);
            Near(tc.U, mc.U);
        }

        [Fact]
        public void Detect_FlatTile_HasFourLevelEnds()
        {
            var c = Flat();
            Assert.Equal(4, c.Count);
            foreach (var x in c) { Near(Y, x.Up); Assert.True(Math.Abs(x.Out.Y) < 1e-4f); Assert.Equal(0f, x.Pos.Y, 3); }
            Assert.Contains(c, x => Math.Abs(x.Pos.X) < 1e-3f && Math.Abs(x.Pos.Z + 5f) < 1e-3f && x.Out.X > 0.99f);
        }

        [Fact]
        public void Detect_Slope_HasTopAndBottomEnds_WithPitch()
        {
            var c = Slope45();
            Assert.Equal(2, c.Count); // the sides lean across: not ends
            var top = c.Single(x => x.Out.X > 0);
            var bottom = c.Single(x => x.Out.X < 0);
            Near(new Vec3(10, 10, 5), top.Pos);
            Near(N(1, 1, 0), top.Out);
            Near(N(-1, 1, 0), top.Up);
            Near(new Vec3(0, 0, 5), bottom.Pos);
            Near(N(-1, -1, 0), bottom.Out);
        }

        [Fact]
        public void SlopeToSlope_FormsOneStraightContinuousSlope()
        {
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Slope45());
            var moving = Slope45();
            // Roughly after the top end, a bit off and level-ish (yawed 8°).
            var fit = RoadEnds.Connect(new Vec3(11, 9, 0.5f), Quat.AngleAxis(8, Y), moving, new[] { target }).Value;
            Near(new Vec3(10, 10, 0), fit.Pos);
            Assert.True(Quat.Angle(Quat.Identity, fit.Rot) < 0.05f, $"rot {fit.Rot}");
            AssertJoined(target, moving, fit);
            // Collinear: the moving top end continues the same 45° line.
            var mTop = fit.Pos + fit.Rot * moving.Single(x => x.Out.X > 0).Pos;
            Near(new Vec3(20, 20, 5), mTop);
        }

        [Fact]
        public void FlatToSlope_EntryContinuesTheFlatRoad()
        {
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Flat());
            var moving = Slope45();
            var fit = RoadEnds.Connect(new Vec3(1, 0, -10), Quat.Identity, moving, new[] { target }).Value;
            AssertJoined(target, moving, fit);
            var bottom = moving.Single(x => x.Out.X < 0);
            Near(new Vec3(-1, 0, 0), fit.Rot * bottom.Out); // leaves the flat road level
        }

        [Fact]
        public void SlopeToFlat_FlatContinuesTheSlopeTop()
        {
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Slope45());
            var moving = Flat();
            // Near the slope's top end (10, 10, 5): the flat's -X end is at local (-10, 0, -5).
            var fit = RoadEnds.Connect(new Vec3(20.5f, 10, 10), Quat.Identity, moving, new[] { target }).Value;
            AssertJoined(target, moving, fit);
            Near(new Vec3(10, 10, 5), fit.FaceCentre);
        }

        [Fact]
        public void ReversedPiece_JoinsWithTheSmallerTurn()
        {
            // A flat tile turned 180° next to the target's +X end: its own +X end now faces the target, so it joins
            // reversed without turning back.
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Flat());
            var moving = Flat();
            var rot = Quat.AngleAxis(178, Y);
            var fit = RoadEnds.Connect(new Vec3(0.8f, 0.2f, -10.3f), rot, moving, new[] { target }).Value;
            AssertJoined(target, moving, fit);
            Assert.True(Quat.Angle(Quat.AngleAxis(180, Y), fit.Rot) < 0.05f, $"rot {fit.Rot}");
            Near(new Vec3(0, 0, -10), fit.Pos);
        }

        [Fact]
        public void ReversedSlope_TopToTop_FormsARidge()
        {
            // A slope turned 180° with its top end at the target's top end: the only joint within reach is top to top.
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Slope45());
            var moving = Slope45();
            var fit = RoadEnds.Connect(new Vec3(20.4f, 0, 10.2f), Quat.AngleAxis(180, Y), moving, new[] { target }).Value;
            AssertJoined(target, moving, fit);
        }

        [Fact]
        public void ScaledPiece_LongerSlope_StaysCollinear()
        {
            // Scale 2 along X: 20 m long, rises 10 m (26.6°).
            var min = new Vec3(0, 0, 0);
            var max = new Vec3(20, 10, 10);
            var c = RoadEnds.Detect(min, max, Plane(0.5f, 0f, 0f, min, max));
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, c);
            var fit = RoadEnds.Connect(new Vec3(20.5f, 10.5f, 0), Quat.Identity, c, new[] { target }).Value;
            Near(new Vec3(20, 10, 0), fit.Pos);
            AssertJoined(target, c, fit);
        }

        [Fact]
        public void YawedTarget_Joins()
        {
            var tRot = Quat.AngleAxis(37, Y);
            var target = new ConnectedPiece(new Vec3(4, -3, 7), tRot, Slope45());
            var moving = Slope45();
            var guess = target.Pos + tRot * new Vec3(10.5f, 10, 0.3f);
            var fit = RoadEnds.Connect(guess, Quat.AngleAxis(30, Y), moving, new[] { target }).Value;
            AssertJoined(target, moving, fit);
            Near(target.Pos + tRot * new Vec3(10, 10, 0), fit.Pos);
        }

        [Fact]
        public void OffsetPivot_Joins()
        {
            var min = new Vec3(5, 2, 3);
            var max = new Vec3(15, 12, 13); // pivot outside the box
            var c = RoadEnds.Detect(min, max, Plane(1f, 2f, 5f, min, max));
            Assert.Equal(2, c.Count);
            var target = new ConnectedPiece(new Vec3(-2, 1, 0), Quat.AngleAxis(-20, Y), c);
            var top = target.Pos + target.Rot * c.Single(x => x.Out.X > 0).Pos;
            var fit = RoadEnds.Connect(top + new Vec3(0.5f, 0.3f, 0.2f) - target.Rot * c.Single(x => x.Out.X < 0).Pos, target.Rot, c, new[] { target }).Value;
            AssertJoined(target, c, fit);
        }

        [Fact]
        public void OutOfReach_OrNoConnectors_ReturnsNull()
        {
            var target = new ConnectedPiece(new Vec3(0, 0, 0), Quat.Identity, Slope45());
            Assert.False(RoadEnds.Connect(new Vec3(30, 30, 0), Quat.Identity, Slope45(), new[] { target }).HasValue);
            Assert.False(RoadEnds.Connect(new Vec3(10, 10, 0), Quat.Identity, new RoadConnector[0], new[] { target }).HasValue);
            Assert.Empty(RoadEnds.Detect(SMin, SMax, (o, l) => null));
        }

        [Fact]
        public void LookRotation_MatchesUnity()
        {
            var q = Quat.LookRotation(new Vec3(1, 0, 0), Y);
            Near(new Vec3(1, 0, 0), q * new Vec3(0, 0, 1));
            Near(Y, q * Y);
            var f = N(1, 1, 0);
            var u = N(-1, 1, 0);
            var r = Quat.LookRotation(f, u);
            Near(f, r * new Vec3(0, 0, 1));
            Near(u, r * Y);
        }
    }
}
