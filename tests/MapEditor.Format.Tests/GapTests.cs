using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class GapTests
    {
        [Fact]
        public void TooLarge_IsAboveTheScannersByteLimit()
        {
            Assert.False(MapFileRules.TooLarge(new string('a', (int)MapFileScanner.MaxFileBytes)));
            Assert.True(MapFileRules.TooLarge(new string('a', (int)MapFileScanner.MaxFileBytes + 1)));
            Assert.True(MapFileRules.TooLarge(new string('é', (int)MapFileScanner.MaxFileBytes / 2 + 1))); // bytes, not chars
        }

        [Theory]
        [InlineData(@"C:\a\maps\loop.ssmap.json: host: Unknown host level 'x'.", "loop.ssmap.json: host: Unknown host level 'x'.")]
        [InlineData(@"C:\a\maps\loop.SSMAP.JSON: invalid map; id: bad", "loop.SSMAP.JSON: invalid map; id: bad")]
        [InlineData("Map scan failed: boom", "Map scan failed: boom")]
        public void ShortError_DropsTheFolder(string error, string expected) =>
            Assert.Equal(expected, MapFileScanner.ShortError(error));
    }
}
