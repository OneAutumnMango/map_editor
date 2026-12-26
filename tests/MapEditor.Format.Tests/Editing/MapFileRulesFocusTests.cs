using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MapFileRulesFocusTests
    {
        private static PieceRef Piece(float x, float y, float z) => new PieceRef { Piece = "Snake/tile/a", Pos = new[] { x, y, z } };

        [Fact]
        public void FocusPoint_StartMarker_IsTheStart()
        {
            var d = new MapDocument
            {
                Pieces = new List<PieceRef> { Piece(50, 1, 50) },
                Markers = new Markers { Start = new Pose { Pos = new[] { -4f, 30.65f, -5f } } },
            };
            Assert.Equal(new[] { -4f, 30.65f, -5f }, MapFileRules.FocusPoint(d));
        }

        [Fact]
        public void FocusPoint_NoStart_IsTheFirstPiece()
        {
            var d = new MapDocument
            {
                Pieces = new List<PieceRef> { Piece(10, 2, 3), Piece(99, 99, 99) },
                Markers = new Markers(),
            };
            Assert.Equal(new[] { 10f, 2f, 3f }, MapFileRules.FocusPoint(d));
        }

        [Fact]
        public void FocusPoint_Empty_IsNull()
        {
            Assert.Null(MapFileRules.FocusPoint(new MapDocument { Markers = new Markers() }));
            Assert.Null(MapFileRules.FocusPoint(new MapDocument { Markers = null }));
            Assert.Null(MapFileRules.FocusPoint(null));
        }

        [Fact]
        public void FocusPoint_MalformedStart_FallsBackToPiece()
        {
            var d = new MapDocument
            {
                Pieces = new List<PieceRef> { Piece(1, 2, 3) },
                Markers = new Markers { Start = new Pose { Pos = new[] { 1f } } },
            };
            Assert.Equal(new[] { 1f, 2f, 3f }, MapFileRules.FocusPoint(d));
        }

        [Fact]
        public void FocusPoint_ReturnsACopy()
        {
            var start = new[] { 1f, 2f, 3f };
            var d = new MapDocument { Markers = new Markers { Start = new Pose { Pos = start } } };
            var p = MapFileRules.FocusPoint(d);
            p[0] = 42f;
            Assert.Equal(1f, start[0]);
        }
    }
}
