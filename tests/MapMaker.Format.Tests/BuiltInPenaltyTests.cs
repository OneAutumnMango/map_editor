using System.Collections.Generic;
using System.Linq;
using MapMaker.Format;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class BuiltInPenaltyTests
    {
        private static EditSession Session() => new EditSession(new MapDocument
        {
            Pieces = new List<PieceRef> { new PieceRef { Piece = "obstacle/a" } },
        });

        [Fact]
        public void Is_green_asphalt_with_slowdown_1()
        {
            var p = SurfacePreset.BuiltIn("penalty");
            Assert.Equal(("Penalty", "Asphalt", "#40E070", 1f), (p.Name, p.Base, p.Tint, p.Slowdown));
        }

        [Fact]
        public void Assigning_it_adds_it_to_the_map()
        {
            var s = Session();
            s.Execute(PresetEdits.Assign(s.Doc, new[] { 0 }, "Penalty"));
            Assert.Equal("Penalty", s.Doc.Surfaces.Single().Name);
            Assert.Equal("Penalty", s.Doc.Pieces[0].Surface);
        }

        [Fact]
        public void Pasting_both_built_ins_adds_both_in_one_undo_step()
        {
            var s = Session();
            var pieces = new[] { new PieceRef { Piece = "obstacle/a", Surface = "Magnet", EdgeSurface = "Penalty" } };
            s.Execute(PresetEdits.Paste(s.Doc, pieces, new Vec3(0, 0, 0), _ => false, out var missing));
            Assert.Empty(missing);
            Assert.Equal(new[] { "Magnet", "Penalty" }, s.Doc.Surfaces.Select(x => x.Name).OrderBy(x => x));
            s.Undo();
            Assert.Empty(s.Doc.Surfaces);
        }
    }
}
