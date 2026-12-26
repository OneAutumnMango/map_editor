using System.Collections.Generic;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MapFileRulesUnfinishedTests
    {
        private static MapDocument Document() => new MapDocument
        {
            Id = "map-one",
            Host = "Level1",
            Difficulty = 3,
            Pieces = new List<PieceRef> { new PieceRef { Piece = "Level1/tile/abc" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose(), Podium = new Pose() },
        };

        [Fact]
        public void IsUnfinished_NoFinish_True()
        {
            var d = Document();
            d.Markers.Finish = null;
            Assert.True(MapFileRules.IsUnfinished(d));
        }

        [Fact]
        public void IsUnfinished_WithFinish_False() => Assert.False(MapFileRules.IsUnfinished(Document()));

        [Fact]
        public void IsUnfinished_NullMarkers_True()
        {
            var d = Document();
            d.Markers = null;
            Assert.True(MapFileRules.IsUnfinished(d));
        }

        [Fact]
        public void SaveBlockingErrors_OnlyFinishMissing_Empty()
        {
            var d = Document();
            d.Markers.Finish = null;
            var v = MapValidator.Validate(d);
            Assert.False(v.IsValid);
            Assert.Empty(MapFileRules.SaveBlockingErrors(v, saveAs: false));
        }

        [Fact]
        public void SaveBlockingErrors_KeepsOtherErrors()
        {
            var d = Document();
            d.Markers.Finish = null;
            d.Pieces[0].Piece = "";
            var errors = MapFileRules.SaveBlockingErrors(MapValidator.Validate(d), saveAs: false);
            Assert.Equal("pieces[0].piece", Assert.Single(errors).Path);
        }

        [Fact]
        public void SaveBlockingErrors_SaveAsDropsIdError()
        {
            var d = Document();
            d.Id = "";
            var v = MapValidator.Validate(d);
            Assert.Equal("id", Assert.Single(MapFileRules.SaveBlockingErrors(v, saveAs: false)).Path);
            Assert.Empty(MapFileRules.SaveBlockingErrors(v, saveAs: true));
        }
    }
}
