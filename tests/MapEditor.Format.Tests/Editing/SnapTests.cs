using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class SnapTests
    {
        private static Bounds3 Box(float x, float y = 0, float z = 0, float size = 10) =>
            Bounds3.FromCenterSize(new Vec3(x, y, z), new Vec3(size, size, size));

        [Fact]
        public void Grid_RoundsEachAxis()
        {
            var p = Snap.Grid(new Vec3(1.2f, -1.3f, 2.5f), 1f);
            Assert.Equal(new Vec3(1f, -1f, 3f), p);
            Assert.Equal(new Vec3(5f, -5f, 0f), Snap.Grid(new Vec3(3f, -3f, 2f), 5f));
        }

        [Fact]
        public void Grid_NonPositiveSize_LeavesPoint()
        {
            var p = new Vec3(1.2f, 3.4f, 5.6f);
            Assert.Equal(p, Snap.Grid(p, 0f));
            Assert.Equal(p, Snap.Grid(p, -1f));
        }

        [Theory]
        [InlineData(22f, 15f, 15f)]
        [InlineData(23f, 15f, 30f)]
        [InlineData(-23f, 15f, -30f)]
        [InlineData(359f, 90f, 360f)]
        [InlineData(12.3f, 0f, 12.3f)]
        public void Angle_RoundsToStep(float deg, float step, float expected) =>
            Assert.Equal(expected, Snap.Angle(deg, step));

        [Fact]
        public void Anchor_JoinsFacingFaces()
        {
            // moving box's -x face centre is at (5.5, 0.5, 0), neighbour's +x face centre at (5, 0, 0)
            var offset = Snap.Anchor(new[] { Box(10.5f, 0.5f) }, new[] { Box(0) });
            Assert.Equal(new Vec3(-0.5f, -0.5f, 0f), offset);
        }

        [Fact]
        public void Anchor_PicksNearestNeighbourAndAnyMovingBox()
        {
            var offset = Snap.Anchor(new[] { Box(100), Box(11f) }, new[] { Box(-0.5f), Box(0) });
            Assert.Equal(new Vec3(-1f, 0f, 0f), offset);
        }

        [Fact]
        public void Anchor_IgnoresSideToTopPairs()
        {
            // the side face is 0.51 m from the neighbour's top face, nearer than the bottom-to-top join at 0.6 m
            var offset = Snap.Anchor(new[] { Box(0.6f, 1.5f, 0, 1) }, new[] { Box(0, 0.5f, 0, 1) }).Value;
            Assert.Equal(-0.6f, offset.X, 4);
            Assert.Equal(0f, offset.Y, 4);
            Assert.Equal(0f, offset.Z, 4);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.1f)]
        [InlineData(-0.1f)]
        public void Anchor_NearlyCoincidentBoxes_EndUpTouching(float x)
        {
            var offset = Snap.Anchor(new[] { Box(x, 0, 0, 1) }, new[] { Box(0, 0, 0, 1) }).Value;
            // one box width apart on some axis (all tie when exactly coincident): touching, not on top of each other
            float apart = System.Math.Max(System.Math.Abs(x + offset.X),
                System.Math.Max(System.Math.Abs(offset.Y), System.Math.Abs(offset.Z)));
            Assert.Equal(1f, apart, 4);
        }

        [Fact]
        public void Anchor_TwoMetreLimit()
        {
            Assert.Equal(new Vec3(-2f, 0f, 0f), Snap.Anchor(new[] { Box(12) }, new[] { Box(0) }));
            Assert.Null(Snap.Anchor(new[] { Box(12.1f) }, new[] { Box(0) }));
            Assert.Null(Snap.Anchor(new[] { Box(0) }, new Bounds3[0]));
        }
    }
}
