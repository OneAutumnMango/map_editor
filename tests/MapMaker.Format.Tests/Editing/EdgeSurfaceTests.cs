using System.Collections.Generic;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class EdgeSurfaceTests
    {
        private static MapDocument Doc(params SurfacePreset[] presets) => new MapDocument
        {
            Pieces = new List<PieceRef> { new PieceRef { Piece = "tile/a" } },
            Surfaces = new List<SurfacePreset>(presets),
        };

        private static SurfacePreset Glue() => new SurfacePreset { Name = "Glue", Base = "Asphalt", Tint = "#112233" };

        private static void Run(MapDocument d, IEditCommand c)
        {
            Assert.NotNull(c);
            new EditSession(d, () => 0).Execute(c);
        }

        [Fact]
        public void Round_trips_and_needs_format_3()
        {
            var d = Doc();
            d.Pieces[0].EdgeSurface = "Ice";
            var back = MapSerializer.Load(MapSerializer.Save(d));
            Assert.Equal("Ice", back.Pieces[0].EdgeSurface);
            Assert.Null(back.Pieces[0].Surface);
            Assert.Equal(3, back.FormatVersion);
        }

        [Fact]
        public void A_map_without_edge_surfaces_stays_as_before()
        {
            string json = MapSerializer.Save(Doc());
            Assert.Contains("\"formatVersion\": 1", json);
            Assert.DoesNotContain("edgeSurface", json);
        }

        [Fact]
        public void Changes_the_layout_hash()
        {
            var d = Doc();
            string plain = LayoutHash.Of(d);
            d.Pieces[0].EdgeSurface = "Ice";
            string ice = LayoutHash.Of(d);
            d.Pieces[0].EdgeSurface = null;
            d.Pieces[0].Surface = "Ice";
            Assert.NotEqual(plain, ice);
            Assert.NotEqual(ice, LayoutHash.Of(d));
        }

        [Fact]
        public void Set_leaves_the_road_and_undoes()
        {
            var d = Doc();
            d.Pieces[0].Surface = "Sand";
            var s = new EditSession(d, () => 0);
            s.Execute(GroupEdits.SetSurfaces(d, new[] { 0 }, "Ice", edges: true));
            Assert.Equal(("Sand", "Ice"), (d.Pieces[0].Surface, d.Pieces[0].EdgeSurface));
            Assert.True(s.Undo());
            Assert.Null(d.Pieces[0].EdgeSurface);
            Assert.Equal("Sand", d.Pieces[0].Surface);
        }

        [Fact]
        public void Assigning_the_built_in_magnet_to_edges_adds_it()
        {
            var d = Doc();
            Run(d, PresetEdits.Assign(d, new[] { 0 }, "Magnet", edges: true));
            Assert.Equal("Magnet", d.Pieces[0].EdgeSurface);
            Assert.Null(d.Pieces[0].Surface);
            Assert.NotNull(d.FindSurface("Magnet"));
        }

        [Fact]
        public void Renaming_and_deleting_a_preset_follow_the_edges()
        {
            var d = Doc(Glue());
            d.Pieces[0].EdgeSurface = "Glue";
            Run(d, PresetEdits.Rename(d, "Glue", "Tar"));
            Assert.Equal("Tar", d.Pieces[0].EdgeSurface);
            Run(d, PresetEdits.Delete(d, "Tar"));
            Assert.Equal("Asphalt", d.Pieces[0].EdgeSurface);
        }

        [Fact]
        public void Paste_drops_an_unknown_edge_surface()
        {
            var d = Doc();
            var held = new PieceRef { Piece = "tile/b", EdgeSurface = "Gone" };
            Run(d, PresetEdits.Paste(d, new[] { held }, default, n => false, out var missing));
            Assert.Null(d.Pieces[1].EdgeSurface);
            Assert.Equal(new[] { "Gone" }, missing);
        }

        [Fact]
        public void A_blueprint_brings_its_edge_preset()
        {
            var source = Doc(Glue());
            source.Pieces[0].EdgeSurface = "Glue";
            var blueprint = Blueprints.Create(source, new[] { 0 }, default);
            var d = Doc();
            Run(d, Blueprints.Place(d, blueprint, default, Quat.Identity, n => false, out var missing));
            Assert.Empty(missing);
            Assert.Equal("Glue", d.Pieces[1].EdgeSurface);
            Assert.NotNull(d.FindSurface("Glue"));
        }
    }
}
