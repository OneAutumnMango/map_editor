using Xunit;

namespace MapEditor.Format.Tests
{
    public class DeathPlaneTests
    {
        [Theory]
        [InlineData(2f, 100f, -50f, -48f)] // below the lowest piece; the sign of the depth does not matter
        [InlineData(2f, 100f, 50f, -48f)]
        [InlineData(null, 100f, -50f, 50f)] // no pieces: below the start
        [InlineData(2f, 100f, -1f, -3f)]   // never shallower than 5 m
        public void Height(float? lowest, float startY, float depth, float expected) =>
            Assert.Equal(expected, DeathPlane.Height(lowest, startY, depth));
    }
}
