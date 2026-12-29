using System.Collections.Generic;
using System.Linq;
using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class PresetEditsTests
    {
        private double _now;
        private readonly List<EditChange> _changes = new List<EditChange>();

        private EditSession Session(params SurfacePreset[] presets)
        {
            var doc = new MapDocument
            {
                Pieces = new List<PieceRef>
                {
                    new PieceRef { Piece = "obstacle/a" },
                    new PieceRef { Piece = "obstacle/b" },
                    new PieceRef { Piece = "obstacle/c", Surface = "Ice" },
                },
                Surfaces = presets.ToList(),
            };
            var s = new EditSession(doc, () => _now);
            s.Changed += _changes.Add;
            return s;
        }

        private static SurfacePreset Preset(string name, string surfaceBase = "Asphalt") =>
            new SurfacePreset { Name = name, Base = surfaceBase, Tint = "#112233" };

        private static string Names(EditSession s) => string.Join(",", s.Doc.Surfaces.Select(p => p.Name));
        private static string[] OnPieces(EditSession s) => s.Doc.Pieces.Select(p => p.Surface).ToArray();

        private static void Run(EditSession s, IEditCommand c)
        {
            Assert.NotNull(c);
            s.Execute(c);
        }

        [Fact]
        public void Add_then_undo_leaves_no_preset()
        {
            var s = Session();
            Run(s, PresetEdits.Add(s.Doc, Preset("Glue")));
            Assert.Equal("Glue", Names(s));
            Assert.Equal(EditChangeKind.PresetsChanged, Assert.Single(_changes).Kind);
            Assert.True(s.Undo());
            Assert.Empty(s.Doc.Surfaces);
            Assert.True(s.Redo());
            Assert.Equal("Glue", Names(s));
        }

        [Fact]
        public void Add_refuses_a_duplicate_name_and_a_33rd_preset()
        {
            var s = Session(Preset("Glue"));
            Assert.Null(PresetEdits.Add(s.Doc, Preset("GLUE")));

            var full = Session(Enumerable.Range(0, SurfacePreset.MaxPerMap).Select(i => Preset("p" + i)).ToArray());
            Assert.Null(PresetEdits.Add(full.Doc, Preset("Glue")));
            Assert.Null(PresetEdits.Assign(full.Doc, new[] { 0 }, "Magnet"));
        }

        public static IEnumerable<object[]> Unsavable()
        {
            SurfacePreset With(System.Action<SurfacePreset> change)
            {
                var p = Preset("Bad");
                change(p);
                return p;
            }
            yield return new object[] { With(p => p.Name = null) };
            yield return new object[] { With(p => p.Name = " padded") };
            yield return new object[] { With(p => p.Name = "<b>") };
            yield return new object[] { With(p => p.Name = new string('n', SurfacePreset.MaxNameLength + 1)) };
            yield return new object[] { With(p => p.Base = "") };
            yield return new object[] { With(p => p.Base = new string('b', SurfacePreset.MaxBaseLength + 1)) };
            yield return new object[] { With(p => p.Base = "As\nphalt") };
            yield return new object[] { With(p => p.Tint = "red") };
            yield return new object[] { With(p => p.Grip = float.NaN) };
            yield return new object[] { With(p => p.Magnet = float.PositiveInfinity) };
        }

        [Theory]
        [MemberData(nameof(Unsavable))]
        public void Add_and_Change_refuse_a_preset_that_could_not_be_saved(SurfacePreset bad)
        {
            var s = Session(Preset("Bad"));
            Assert.Null(PresetEdits.Add(Session().Doc, bad));
            Assert.Null(PresetEdits.Change(s.Doc, "Bad", bad));
        }

        [Fact]
        public void Rename_refuses_an_invalid_or_taken_name()
        {
            var s = Session(Preset("Glue"), Preset("Soap"));
            Assert.Null(PresetEdits.Rename(s.Doc, "Glue", "soap"));
            Assert.Null(PresetEdits.Rename(s.Doc, "Glue", ""));
            Assert.Null(PresetEdits.Rename(s.Doc, "Glue", new string('n', SurfacePreset.MaxNameLength + 1)));
            Assert.Null(PresetEdits.Rename(s.Doc, "Glue", "Glue"));
            Assert.Null(PresetEdits.Rename(s.Doc, "Nope", "Other"));
            Assert.NotNull(PresetEdits.Rename(s.Doc, "Glue", "GLUE")); // only the case
        }

        [Fact]
        public void Change_replaces_the_values_and_is_null_when_nothing_differs()
        {
            var s = Session(Preset("Glue"));
            Assert.Null(PresetEdits.Change(s.Doc, "Glue", Preset("Glue")));
            Assert.Null(PresetEdits.Change(s.Doc, "Glue", Preset("Other")));
            Assert.Null(PresetEdits.Change(s.Doc, "Nope", Preset("Nope")));
            var after = Preset("Glue");
            after.Grip = 2f;
            Run(s, PresetEdits.Change(s.Doc, "Glue", after));
            Assert.Equal(2f, s.Doc.Surfaces[0].Grip);
            s.Undo();
            Assert.Null(s.Doc.Surfaces[0].Grip);
        }

        [Fact]
        public void Rename_moves_the_pieces_and_undo_restores_both()
        {
            var s = Session(Preset("Glue"));
            s.Doc.Pieces[0].Surface = "Glue";
            s.Doc.Pieces[1].Surface = "glue";
            Run(s, PresetEdits.Rename(s.Doc, "Glue", "Tar"));
            Assert.Equal("Tar", Names(s));
            Assert.Equal(new[] { "Tar", "Tar", "Ice" }, OnPieces(s));
            s.Undo();
            Assert.Equal("Glue", Names(s));
            Assert.Equal(new[] { "Glue", "glue", "Ice" }, OnPieces(s));
        }

        [Fact]
        public void Delete_returns_pieces_to_their_base_surface()
        {
            var s = Session(Preset("Glue", "Mud"));
            s.Doc.Pieces[0].Surface = "Glue";
            Assert.Null(PresetEdits.Delete(s.Doc, "Nope"));
            Run(s, PresetEdits.Delete(s.Doc, "Glue"));
            Assert.Empty(s.Doc.Surfaces);
            Assert.Equal(new[] { "Mud", null, "Ice" }, OnPieces(s));
            s.Undo();
            Assert.Equal("Glue", Names(s));
            Assert.Equal(new[] { "Glue", null, "Ice" }, OnPieces(s));
        }

        [Fact]
        public void Assign_Magnet_adds_the_built_in_once_as_one_undo_step()
        {
            var s = Session();
            Assert.Null(PresetEdits.Assign(s.Doc, new[] { 99 }, "Magnet"));
            Run(s, PresetEdits.Assign(s.Doc, new[] { 0 }, "Magnet"));
            Assert.Equal("Magnet", Names(s));
            Assert.Equal(new[] { "Magnet", null, "Ice" }, OnPieces(s));
            s.Undo();
            Assert.Empty(s.Doc.Surfaces);
            Assert.Equal(new[] { null, null, "Ice" }, OnPieces(s));
            Assert.False(s.Undo());

            s.Redo();
            _now = 10;
            Run(s, PresetEdits.Assign(s.Doc, new[] { 1 }, "magnet"));
            Assert.Equal("Magnet", Names(s));
            Assert.Equal("Magnet", s.Doc.Pieces[1].Surface);
            Assert.Null(PresetEdits.Assign(s.Doc, new[] { 0, 1 }, "Magnet"));
        }

        [Fact]
        public void Assign_refuses_a_preset_the_map_does_not_have()
        {
            var s = Session();
            Assert.Null(PresetEdits.Assign(s.Doc, new[] { 0 }, "Glue"));
        }

        private static IEditCommand Paste(EditSession s, out IReadOnlyList<string> missing, params string[] surfaces) =>
            PresetEdits.Paste(s.Doc, surfaces.Select(n => new PieceRef { Piece = "obstacle/d", Surface = n }), new Vec3(1f, 2f, 3f),
                name => name == "Ice", out missing);

        [Fact]
        public void Paste_keeps_known_surfaces_and_drops_unknown_ones()
        {
            var s = Session(Preset("Glue"));
            var source = new PieceRef { Piece = "obstacle/d", Surface = "Gone" };
            Run(s, PresetEdits.Paste(s.Doc, new[] { source }, new Vec3(1f, 2f, 3f), _ => false, out var missing));
            Assert.Equal(new[] { "Gone" }, missing);
            Assert.Null(s.Doc.Pieces[3].Surface);
            Assert.Equal(new[] { 1f, 2f, 3f }, s.Doc.Pieces[3].Pos);
            Assert.Equal("Gone", source.Surface); // the clipboard's own piece is not changed

            _now = 10;
            Run(s, Paste(s, out missing, null, "", "Ice", "glue", "Gone", "GONE", "Lost"));
            Assert.Equal(new[] { "Gone", "Lost" }, missing);
            Assert.Equal(new[] { null, "", "Ice", "Glue", null, null, null }, OnPieces(s).Skip(4));
            Assert.Equal("Glue", Names(s));
        }

        [Fact]
        public void Paste_adds_a_missing_Magnet_once_in_the_same_undo_step()
        {
            var s = Session();
            Run(s, Paste(s, out var missing, "Magnet", "magnet"));
            Assert.Empty(missing);
            Assert.Equal("Magnet", Names(s));
            Assert.Equal(new[] { "Magnet", "Magnet" }, OnPieces(s).Skip(3));
            s.Undo();
            Assert.Empty(s.Doc.Surfaces);
            Assert.Equal(3, s.Doc.Pieces.Count);
            Assert.False(s.Undo());
        }

        [Fact]
        public void Paste_drops_Magnet_when_the_map_has_no_room_for_a_preset()
        {
            var s = Session(Enumerable.Range(0, SurfacePreset.MaxPerMap).Select(i => Preset("p" + i)).ToArray());
            Run(s, Paste(s, out var missing, "Magnet"));
            Assert.Equal(new[] { "Magnet" }, missing);
            Assert.Null(s.Doc.Pieces[3].Surface);
        }

        [Fact]
        public void Paste_into_a_full_map_adds_no_preset()
        {
            var s = Session();
            while (s.Doc.Pieces.Count < MapSerializer.MaxPieces) s.Doc.Pieces.Add(new PieceRef { Piece = "obstacle/a" });
            s.Execute(Paste(s, out _, "Magnet"));
            Assert.Empty(s.Doc.Surfaces);
            Assert.False(s.Dirty);
        }

        [Fact]
        public void Changes_in_one_gesture_undo_as_one_step()
        {
            var s = Session(Preset("Glue"));
            s.BeginGesture();
            for (int i = 1; i <= 3; i++)
            {
                _now += 10;
                var after = Preset("Glue");
                after.Grip = i;
                Run(s, PresetEdits.Change(s.Doc, "Glue", after));
            }
            s.EndGesture();
            Assert.Equal(3f, s.Doc.Surfaces[0].Grip);
            s.Undo();
            Assert.Null(s.Doc.Surfaces[0].Grip);
            Assert.False(s.Undo());
            s.Redo();
            Assert.Equal(3f, s.Doc.Surfaces[0].Grip);
        }

        [Fact]
        public void Quick_adds_stay_separate_undo_steps()
        {
            var s = Session();
            Run(s, PresetEdits.Add(s.Doc, Preset("Glue")));
            Run(s, PresetEdits.Add(s.Doc, Preset("Soap")));
            s.Undo();
            Assert.Equal("Glue", Names(s));
        }

        [Fact]
        public void History_does_not_share_preset_objects()
        {
            var s = Session();
            var passed = Preset("Glue");
            Run(s, PresetEdits.Add(s.Doc, passed));
            passed.Name = "Changed";
            s.Doc.Surfaces[0].Grip = 3f;
            s.Undo();
            s.Redo();
            Assert.Equal("Glue", Names(s));
            Assert.Null(s.Doc.Surfaces[0].Grip);
        }

        [Fact]
        public void FreeName_numbers_from_2()
        {
            var s = Session();
            Assert.Equal("Glue", PresetEdits.FreeName(s.Doc, "Glue"));
            s.Doc.Surfaces.Add(Preset("glue"));
            Assert.Equal("Glue 2", PresetEdits.FreeName(s.Doc, "Glue"));
            s.Doc.Surfaces.Add(Preset("Glue 2"));
            Assert.Equal("Glue 3", PresetEdits.FreeName(s.Doc, "Glue"));
        }

        [Fact]
        public void FreeName_stays_within_the_name_limit()
        {
            var s = Session();
            string longest = new string('n', SurfacePreset.MaxNameLength);
            Assert.Equal(longest, PresetEdits.FreeName(s.Doc, longest + "xyz"));
            s.Doc.Surfaces.Add(Preset(longest));
            Assert.Equal(new string('n', SurfacePreset.MaxNameLength - 2) + " 2", PresetEdits.FreeName(s.Doc, longest));

            // Cutting must leave neither a space before the number nor half a surrogate pair.
            string spaced = new string('a', 29) + " bc";
            s.Doc.Surfaces.Add(Preset(spaced));
            Assert.Equal(new string('a', 29) + " 2", PresetEdits.FreeName(s.Doc, spaced));
            string paired = new string('a', 29) + "\ud83d\ude00z";
            s.Doc.Surfaces.Add(Preset(paired));
            Assert.Equal(new string('a', 29) + " 2", PresetEdits.FreeName(s.Doc, paired));
        }
    }
}
