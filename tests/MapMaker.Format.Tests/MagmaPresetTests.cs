using System.Collections.Generic;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class MagmaPresetTests
    {
        private static MapDocument Doc() => new MapDocument
        {
            Id = "a.b", Name = "n", Author = "a", Version = "1", Host = "level", Difficulty = 1,
            Pieces = new List<PieceRef> { new PieceRef { Piece = "obstacle/a", Surface = "Magnet" } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 5f, 0f, 0f } } },
            Surfaces = new List<SurfacePreset> { SurfacePreset.BuiltInMagnet() },
        };

        [Fact]
        public void Save_applies_name_and_values_as_one_undo_step()
        {
            var s = new EditSession(Doc());
            var draft = s.Doc.Surfaces[0].Clone();
            Assert.Null(PresetEdits.Save(s.Doc, "Magnet", draft)); // nothing changed

            draft.Name = "Hot";
            draft.Magma = true;
            s.Execute(PresetEdits.Save(s.Doc, "Magnet", draft));
            Assert.Equal(("Hot", true, "Hot"), (s.Doc.Surfaces[0].Name, s.Doc.Surfaces[0].Magma, s.Doc.Pieces[0].Surface));

            s.Undo();
            Assert.Equal(("Magnet", false, "Magnet"), (s.Doc.Surfaces[0].Name, s.Doc.Surfaces[0].Magma, s.Doc.Pieces[0].Surface));
        }

        [Fact]
        public void Magma_tick_is_an_undoable_change_that_saves_and_changes_the_hash()
        {
            var s = new EditSession(Doc());
            string before = LayoutHash.Of(s.Doc);
            Assert.Null(JObject.Parse(MapSerializer.Save(s.Doc))["surfaces"][0]["magma"]);

            var after = s.Doc.Surfaces[0].Clone();
            after.Magma = true;
            s.Execute(PresetEdits.Change(s.Doc, "Magnet", after));

            Assert.NotEqual(before, LayoutHash.Of(s.Doc));
            Assert.True(MapSerializer.Load(MapSerializer.Save(s.Doc)).Surfaces[0].Magma);
            s.Undo();
            Assert.False(s.Doc.Surfaces[0].Magma);
        }

        [Fact]
        public void Magma_time_saves_clamps_and_changes_the_hash()
        {
            var doc = Doc();
            doc.Surfaces[0].Magma = true;
            string before = LayoutHash.Of(doc);
            Assert.Null(JObject.Parse(MapSerializer.Save(doc))["surfaces"][0]["magmaTime"]);

            doc.Surfaces[0].MagmaTime = 7.5f;
            Assert.NotEqual(before, LayoutHash.Of(doc));
            Assert.Equal(7.5f, MapSerializer.Load(MapSerializer.Save(doc)).Surfaces[0].MagmaTime);

            doc.Surfaces[0].MagmaTime = 0f;
            Assert.Equal(SurfacePreset.MinMagmaTime, MapSerializer.Load(MapSerializer.Save(doc)).Surfaces[0].MagmaTime);
        }

        [Fact]
        public void Locked_tick_saves_and_changes_the_hash()
        {
            var doc = Doc();
            doc.Surfaces[0].Locked = false; // the built-in magnet starts locked
            var s = new EditSession(doc);
            string before = LayoutHash.Of(s.Doc);
            Assert.Null(JObject.Parse(MapSerializer.Save(s.Doc))["surfaces"][0]["locked"]);

            var draft = s.Doc.Surfaces[0].Clone();
            draft.Locked = true;
            s.Execute(PresetEdits.Save(s.Doc, "Magnet", draft));

            Assert.NotEqual(before, LayoutHash.Of(s.Doc));
            Assert.True(MapSerializer.Load(MapSerializer.Save(s.Doc)).Surfaces[0].Locked);
        }
    }
}
