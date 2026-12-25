using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MapIdsTests
    {
        [Theory]
        [InlineData("My Cool Map!", "my-cool-map")]
        [InlineData("author.map_v2", "author.map_v2")]
        [InlineData("  ..Hello -- World..  ", "hello-world")]
        [InlineData("Crème Brûlée", "creme-brulee")]
        [InlineData("İstanbul", "istanbul")]
        [InlineData("日本 track", "track")]
        [InlineData("日本", "map")]
        [InlineData("", "map")]
        [InlineData(null, "map")]
        [InlineData("ab", "map-ab")]
        [InlineData("bad\uD800name", "bad-name")]
        public void FromName_MakesValidId(string name, string expected)
        {
            var id = MapIds.FromName(name);
            Assert.Equal(expected, id);
            Assert.True(MapValidator.IsValidId(id));
        }

        [Fact]
        public void FromName_TruncatesTo64()
        {
            Assert.Equal(new string('a', 64), MapIds.FromName(new string('a', 100)));
            Assert.Equal(new string('a', 63), MapIds.FromName(new string('a', 63) + " b"));
        }

        [Fact]
        public void FromName_Collisions_GetSuffix_IgnoringCase()
        {
            Assert.Equal("track-3", MapIds.FromName("Track", new[] { "TRACK", "track-2", null }));
        }

        [Fact]
        public void FromName_LongCollision_StaysWithin64AndUnique()
        {
            var existing = new HashSet<string>();
            for (int i = 0; i < 12; i++)
            {
                var id = MapIds.FromName(new string('a', 100), existing);
                Assert.True(MapValidator.IsValidId(id));
                Assert.True(existing.Add(id));
            }
        }
    }
}
