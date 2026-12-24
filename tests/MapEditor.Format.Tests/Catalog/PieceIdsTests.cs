using MapEditor.Format.Catalog;
using Xunit;

namespace MapEditor.Format.Tests.Catalog
{
    public class PieceIdsTests
    {
        [Theory]
        [InlineData(100f, 100f, 100f, "100x100x100")]
        [InlineData(99.96f, 100.04f, 1000f, "100x100x1000")]
        [InlineData(40f, 100f, 100f, "40x100x100")]
        [InlineData(-100f, 100f, 0.3f, "-100x100x0")]
        [InlineData(-0.2f, 999.4f, 1998.6f, "0x999x1999")]
        public void ScaleKey_RoundsToIntegers(float x, float y, float z, string expected) =>
            Assert.Equal(expected, PieceIds.ScaleKey(x, y, z));

        [Fact]
        public void TileId_Format() =>
            Assert.Equal("tile/R001B101/100x100x100/road/Sand storm", PieceIds.Tile("R001B101", "100x100x100", PieceUsage.Road, "Sand storm"));

        [Fact]
        public void TileId_SlashInNamesIsReplaced() =>
            Assert.Equal("tile/A_B/1x1x1/vertical/L_1", PieceIds.Tile("A/B", "1x1x1", PieceUsage.Vertical, "L/1"));

        [Fact]
        public void BiomeId_SiblingIndexOnlyForDuplicateNames()
        {
            string path = PieceIds.PathSegment("Mountains", 2, false) + "/" + PieceIds.PathSegment("Mountain_001", 4, true);
            Assert.Equal("biome/SandEnvironmentBiomeVisuals/Mountains/Mountain_001~4", PieceIds.Biome("SandEnvironmentBiomeVisuals", path));
        }

        [Theory]
        [InlineData("R001B101", "R001")]
        [InlineData("R018B001.001", "R018")]
        [InlineData("Border016B101I000", "Border016")]
        [InlineData("Cactus_003.002", "Cactus_003")]
        [InlineData("", "")]
        public void ShapeCode(string mesh, string code) => Assert.Equal(code, PieceIds.ShapeCode(mesh));

        [Theory]
        [InlineData(1f, PieceUsage.Road)]
        [InlineData(0.99f, PieceUsage.Road)]
        [InlineData(-1f, PieceUsage.UpsideDown)]
        [InlineData(0f, PieceUsage.Vertical)]
        [InlineData(0.15f, PieceUsage.Vertical)]
        [InlineData(0.7f, PieceUsage.Other)]
        public void Usage_FromUpAxis(float upY, string usage) => Assert.Equal(usage, PieceUsage.FromUpY(upY));

        [Fact]
        public void Legacy_ParsesOldIdsOnly()
        {
            Assert.True(PieceIds.TryParseLegacy("Snake/tile/937aee88-8809-43ac-b997-2bdf09025a51", out var lv, out var kind, out var key));
            Assert.Equal(("Snake", "tile", "937aee88-8809-43ac-b997-2bdf09025a51"), (lv, kind, key));
            Assert.True(PieceIds.TryParseLegacy("Snake/prop/SandEnvironmentBiomeVisuals/Cactus#2", out _, out kind, out key));
            Assert.Equal(("prop", "SandEnvironmentBiomeVisuals/Cactus#2"), (kind, key));
            Assert.False(PieceIds.TryParseLegacy("tile/R001B101/100x100x100/road/Snake", out _, out _, out _));
            Assert.False(PieceIds.TryParseLegacy("biome/X/prop/y", out _, out _, out _));
            Assert.False(PieceIds.TryParseLegacy("foo", out _, out _, out _));
        }

        [Fact]
        public void LegacyDuplicate_Suffix()
        {
            Assert.Equal("L/tile/a", PieceIds.LegacyDuplicate("L/tile/a", 1));
            Assert.Equal("L/tile/a#3", PieceIds.LegacyDuplicate("L/tile/a", 3));
        }
    }
}
