using System.Collections.Generic;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class LavaTests
    {
        private static MapDocument Doc() => new MapDocument
        {
            Id = "a.b", Name = "n", Author = "a", Version = "1", Host = "level", Difficulty = 1,
            Pieces = new List<PieceRef> { new PieceRef { Piece = "obstacle/a" }, new PieceRef { Piece = "obstacle/b" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
        };

        [Fact]
        public void Lava_round_trips_as_version_2_and_is_omitted_when_off()
        {
            var d = Doc();
            d.Pieces[0].Lava = true;
            var json = JObject.Parse(MapSerializer.Save(d));
            Assert.Equal(2, (int)json["formatVersion"]);
            Assert.Null(json["pieces"][1]["lava"]);
            var back = MapSerializer.Load(json.ToString());
            Assert.True(back.Pieces[0].Lava);
            Assert.False(back.Pieces[1].Lava);
        }

        [Fact]
        public void Map_without_lava_stays_version_1()
        {
            Assert.Equal(1, (int)JObject.Parse(MapSerializer.Save(Doc()))["formatVersion"]);
        }

        [Fact]
        public void Lava_changes_the_layout_hash()
        {
            var d = Doc();
            string before = LayoutHash.Of(d);
            d.Pieces[0].Lava = true;
            Assert.NotEqual(before, LayoutHash.Of(d));
        }

        [Fact]
        public void SetLava_marks_several_pieces_as_one_undo_step_and_copies_keep_it()
        {
            var s = new EditSession(Doc());
            s.Execute(GroupEdits.SetLava(s.Doc, new[] { 0, 1 }, true));
            Assert.True(s.Doc.Pieces[0].Lava && s.Doc.Pieces[1].Lava);
            Assert.Null(GroupEdits.SetLava(s.Doc, new[] { 0 }, true)); // nothing to change
            s.Execute(new Paste(new[] { s.Doc.Pieces[0] }, new Vec3(1f, 0f, 0f)));
            Assert.True(s.Doc.Pieces[2].Lava);
            s.Undo();
            s.Undo();
            Assert.False(s.Doc.Pieces[0].Lava || s.Doc.Pieces[1].Lava);
        }
    }
}
