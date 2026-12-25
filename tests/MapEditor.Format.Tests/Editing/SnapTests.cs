using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class SnapTests
    {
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
    }
}
