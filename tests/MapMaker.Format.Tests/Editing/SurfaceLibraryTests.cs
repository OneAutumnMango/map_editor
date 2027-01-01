using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class SurfaceLibraryTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "surflib-" + Guid.NewGuid().ToString("N"));
        private string File_ => Path.Combine(_dir, SurfaceLibrary.FileName);

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static SurfacePreset Preset(string name, string surfaceBase = "Asphalt") =>
            new SurfacePreset { Name = name, Base = surfaceBase, Tint = "#40C0FF" };

        [Fact]
        public void RoundTrips_AndMissingFileIsEmpty()
        {
            Assert.Empty(SurfaceLibrary.Load(File_));
            var ice = Preset("Ice");
            ice.Friction = 0.1f;
            SurfaceLibrary.Write(File_, new[] { ice });
            SurfaceLibrary.Write(File_, new[] { ice, Preset("Glue") }); // over an existing file
            var back = SurfaceLibrary.Load(File_);
            Assert.Equal(new[] { "Ice", "Glue" }, back.Select(p => p.Name));
            Assert.Equal(0.1f, back[0].Friction);
        }

        [Fact]
        public void Load_DropsInvalidAndDuplicateEntries()
        {
            SurfaceLibrary.Write(File_, new[] { Preset("Ice"), null, Preset("ice"), Preset("<b>"), Preset("NoBase", "") });
            Assert.Equal(new[] { "Ice" }, SurfaceLibrary.Load(File_).Select(p => p.Name));
        }

        [Fact]
        public void Put_ReplacesByNameIgnoringCase_OrAppends()
        {
            var list = SurfaceLibrary.Put(new[] { Preset("Ice"), Preset("Glue") }, Preset("ICE", "Mud"));
            Assert.Equal(new[] { "ICE", "Glue" }, list.Select(p => p.Name));
            Assert.Equal("Mud", list[0].Base);
            Assert.Equal(3, SurfaceLibrary.Put(list, Preset("Sand")).Count);
        }

        [Fact]
        public void FromMaps_TakesTheFirstOfEachName()
        {
            MapDocument Map(params SurfacePreset[] s) => new MapDocument { Surfaces = s.ToList() };
            var list = SurfaceLibrary.FromMaps(new[] { Map(Preset("Ice")), Map(Preset("ice", "Mud"), Preset("Glue")) });
            Assert.Equal(new[] { "Ice", "Glue" }, list.Select(p => p.Name));
            Assert.Equal("Asphalt", list[0].Base);
        }

        [Fact]
        public void Assign_CopiesALibrarySurfaceIntoTheMap()
        {
            var doc = new MapDocument { Pieces = new List<PieceRef> { new PieceRef { Piece = "obstacle/a" } } };
            var ice = Preset("Ice");
            var s = new EditSession(doc, () => 0);
            s.Execute(PresetEdits.Assign(s.Doc, new[] { 0 }, "Ice", library: new[] { ice }));
            Assert.Equal("Ice", s.Doc.Pieces[0].Surface);
            Assert.NotSame(ice, s.Doc.FindSurface("Ice"));
        }
    }
}
