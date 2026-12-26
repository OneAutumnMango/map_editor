using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class GridStepTests
    {
        [Theory]
        [InlineData(0.9f, 0.3f, 1f, 1f, 0f)]     // mostly +X
        [InlineData(-0.2f, 0.8f, 0.5f, 0f, 0.5f)] // mostly +Z
        [InlineData(0.1f, -0.7f, 2f, 0f, -2f)]   // mostly -Z
        [InlineData(-0.7f, 0.7f, 1f, -1f, 0f)]   // a tie goes to X
        public void Horizontal_StepsAlongNearestAxis(float dx, float dz, float size, float ex, float ez)
        {
            Assert.Equal(new Vec3(ex, 0f, ez), GridStep.Horizontal(new Vec3(dx, 5f, dz), size));
        }

        [Fact]
        public void Horizontal_NoDirectionOrSize_IsZero()
        {
            Assert.Equal(new Vec3(0f, 0f, 0f), GridStep.Horizontal(new Vec3(0f, 1f, 0f), 1f));
            Assert.Equal(new Vec3(0f, 0f, 0f), GridStep.Horizontal(new Vec3(1f, 0f, 0f), 0f));
        }

        // Regression (user report: "if i select it it moves and slightly raises"): a seeded selection keeps its
        // document pose exactly even with the grid on; the first input snaps as usual.
        [Fact]
        public void Output_SeededSelection_KeepsDocumentPose()
        {
            var doc = new Vec3(3.3f, 0.12f, -7.6f);
            Assert.Equal(doc, GridStep.Output(doc, gridOn: true, size: 1f, hold: true));
            Assert.Equal(new Vec3(3f, 0f, -8f), GridStep.Output(doc, gridOn: true, size: 1f, hold: false));
            Assert.Equal(doc, GridStep.Output(doc, gridOn: false, size: 1f, hold: false));
        }

        [Fact]
        public void KeyTap_PressStepsOnce_HoldRepeatsAfterThreshold()
        {
            var t = new KeyTap();
            Assert.False(t.Update(false, 0.016f));
            Assert.True(t.Update(true, 0.016f));   // press: one step
            Assert.False(t.Repeating);
            Assert.False(t.Update(true, 0.1f));    // still held, no second step
            Assert.False(t.Repeating);
            Assert.False(t.Update(true, 0.15f));   // 0.25 s held
            Assert.True(t.Repeating);
            Assert.False(t.Update(false, 0.016f)); // released
            Assert.False(t.Down);
            Assert.True(t.Update(true, 0.016f));   // next tap steps again
        }
    }
}
