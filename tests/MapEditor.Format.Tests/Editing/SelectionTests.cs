using System.Collections.Generic;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class SelectionTests
    {
        private int _events;

        private static PieceRef Piece() => new PieceRef { Piece = "L/tile/a", Pos = new[] { 0f, 0f, 0f } };

        private EditSession Session()
        {
            var s = new EditSession(new MapDocument { Pieces = new List<PieceRef> { Piece(), Piece(), Piece(), Piece(), Piece() } });
            s.Selection.Changed += () => _events++;
            return s;
        }

        private static void Select(EditSession s, params int[] indexes)
        {
            foreach (int i in indexes) s.Selection.Toggle(i);
        }

        [Fact]
        public void Set_ReplacesSelection()
        {
            var s = Session();
            Select(s, 1, 3);
            s.Selection.Set(2);
            Assert.Equal(new[] { 2 }, s.Selection.Indexes);
            Assert.Equal(2, s.Selection.Primary);
            Assert.Equal(1, s.Selection.Count);
            Assert.True(s.Selection.Contains(2));
            Assert.False(s.Selection.Contains(1));
            Assert.Equal(3, _events);
            s.Selection.Set(2); // no change, no event
            Assert.Equal(3, _events);
        }

        [Fact]
        public void Toggle_AddsAsPrimary_ThenRemoves()
        {
            var s = Session();
            Select(s, 3, 0, 1);
            Assert.Equal(1, s.Selection.Primary);
            Assert.Equal(new[] { 0, 1, 3 }, s.Selection.Indexes);
            s.Selection.Toggle(1);
            Assert.Equal(0, s.Selection.Primary);
            s.Selection.Toggle(3);
            Assert.Equal(0, s.Selection.Primary);
            s.Selection.Toggle(0);
            Assert.Null(s.Selection.Primary);
            Assert.Equal(0, s.Selection.Count);
            Assert.Equal(6, _events);
        }

        [Fact]
        public void SelectAll_SelectsEveryPiece_PrimaryLast()
        {
            var s = Session();
            s.Selection.Set(1);
            s.Selection.SelectAll();
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, s.Selection.Indexes);
            Assert.Equal(4, s.Selection.Primary);
            s.Selection.Clear();
            Assert.Empty(s.Selection.Indexes);
            Assert.Null(s.Selection.Primary);
            Assert.Equal(3, _events);
            s.Selection.Clear();
            Assert.Equal(3, _events);
        }

        [Fact]
        public void OutOfRange_Ignored()
        {
            var s = Session();
            s.Selection.Set(1);
            s.Selection.Set(5);
            s.Selection.Set(-1);
            s.Selection.Toggle(5);
            s.Selection.Toggle(-1);
            Assert.Equal(new[] { 1 }, s.Selection.Indexes);
            Assert.Equal(1, _events);
        }

        [Fact]
        public void Remove_ShiftsIndexes()
        {
            var s = Session();
            Select(s, 1, 3);
            s.Execute(new RemovePiece(2));
            Assert.Equal(new[] { 1, 2 }, s.Selection.Indexes);
            Assert.Equal(2, s.Selection.Primary);
            Assert.Equal(3, _events);
        }

        [Fact]
        public void Remove_SelectedPiece_Drops()
        {
            var s = Session();
            Select(s, 1, 3);
            s.Execute(new RemovePiece(3));
            Assert.Equal(new[] { 1 }, s.Selection.Indexes);
            Assert.Equal(1, s.Selection.Primary);
        }

        [Fact]
        public void Insert_ShiftsIndexes()
        {
            var s = Session();
            Select(s, 2);
            s.Execute(new AddPiece(Piece(), 0));
            Assert.Equal(new[] { 3 }, s.Selection.Indexes);
        }

        [Fact]
        public void UndoRedo_KeepsSelectionOnPieces()
        {
            var s = Session();
            Select(s, 4, 2);
            s.Execute(new AddPiece(Piece(), 0));
            Assert.Equal(new[] { 3, 5 }, s.Selection.Indexes);
            s.Undo();
            Assert.Equal(new[] { 2, 4 }, s.Selection.Indexes);
            Assert.Equal(2, s.Selection.Primary);
            s.Redo();
            Assert.Equal(new[] { 3, 5 }, s.Selection.Indexes);
            Assert.Equal(3, s.Selection.Primary);
        }
    }
}
