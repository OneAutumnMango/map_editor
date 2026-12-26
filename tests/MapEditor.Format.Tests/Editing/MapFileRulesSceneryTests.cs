using System;
using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MapFileRulesSceneryTests
    {
        private static MapDocument Document() => new MapDocument
        {
            Id = "m",
            Host = "Snake",
            Pieces = new List<PieceRef>
            {
                new PieceRef { Piece = "L/tile/a", Pos = new[] { 0f, 0f, 0f }, Rot = new[] { 0f, 0f, 0f, 1f }, Scale = new[] { 1f, 1f, 1f } },
            },
            Markers = new Markers { Start = new Pose { Pos = new[] { 1f, 2f, 3f } } },
        };

        [Fact]
        public void NewEmpty_HasHostNoMarkersNoPieces()
        {
            var d = MapFileRules.NewEmpty("Snake", "b1");
            Assert.Equal("untitled", d.Id);
            Assert.Equal("Untitled", d.Name);
            Assert.Equal("", d.Author);
            Assert.Equal("Snake", d.Host);
            Assert.Equal("b1", d.GameBuild);
            Assert.NotNull(d.Markers);
            Assert.Null(d.Markers.Start);
            Assert.Null(d.Markers.Finish);
            Assert.Empty(d.Pieces);
            Assert.Equal(1, d.Difficulty);
            Assert.Equal("1.0.0", d.Version);
        }

        [Fact]
        public void WithHost_ChangesOnlyHost_AndCopies()
        {
            var doc = Document();
            var c = MapFileRules.WithHost(doc, "Taiga");
            Assert.Equal("Taiga", c.Host);
            Assert.Equal("Snake", doc.Host);
            Assert.Equal("m", c.Id);
            Assert.Single(c.Pieces);
            Assert.NotSame(doc.Pieces[0], c.Pieces[0]);
            Assert.Equal(new[] { 1f, 2f, 3f }, c.Markers.Start.Pos);
        }

        [Fact]
        public void WithHost_RejectsNullDocAndBlankHost()
        {
            Assert.Throws<ArgumentNullException>(() => MapFileRules.WithHost(null, "Snake"));
            Assert.Throws<ArgumentException>(() => MapFileRules.WithHost(Document(), " "));
        }
    }
}
