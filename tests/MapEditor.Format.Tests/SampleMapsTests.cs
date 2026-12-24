using System;
using System.IO;
using System.Linq;
using Xunit;

namespace MapEditor.Format.Tests
{
    /// <summary>The repo's sample-maps/ files must stay loadable and valid (structure only; piece ids are not checked).</summary>
    public class SampleMapsTests
    {
        private static MapDocument LoadSample(string file) =>
            MapSerializer.Load(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SampleMaps", file)));

        [Theory]
        [InlineData("straight3.ssmap.json", "straight3", 3)]
        [InlineData("missing-piece.ssmap.json", "missing-piece", 4)]
        public void SampleMap_LoadsAndValidates(string file, string id, int pieces)
        {
            var doc = LoadSample(file);
            var r = MapValidator.Validate(doc, h => h == "Snake");
            Assert.True(r.IsValid, string.Join("; ", r.Issues));
            Assert.Equal(id, doc.Id);
            Assert.Equal("Snake", doc.Host);
            Assert.Equal(pieces, doc.Pieces.Count);
        }

        [Fact]
        public void Straight3_UsesPiecesFromAnotherLevelThanHost()
        {
            var doc = LoadSample("straight3.ssmap.json");
            // Canonical tile ids end with the source level: tile/<mesh>/<scale>/<usage>/<level>.
            Assert.All(doc.Pieces, p => Assert.StartsWith("tile/", p.Piece));
            Assert.Contains(doc.Pieces, p => p.Piece.Substring(p.Piece.LastIndexOf('/') + 1) != doc.Host);
        }

        [Fact]
        public void MissingPiece_IsStraight3PlusNope()
        {
            var a = LoadSample("straight3.ssmap.json");
            var b = LoadSample("missing-piece.ssmap.json");
            Assert.Equal(a.Pieces.Select(p => p.Piece), b.Pieces.Take(3).Select(p => p.Piece));
            Assert.Equal("tile/R999B000/100x100x100/road/Nope", b.Pieces[3].Piece);
        }
    }
}
