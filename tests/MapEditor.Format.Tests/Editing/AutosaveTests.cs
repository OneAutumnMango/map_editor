using System;
using System.IO;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class AutosaveTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "autosave-" + Guid.NewGuid().ToString("N"));

        public AutosaveTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
        }

        private static MapDocument Doc(string id = "my-map", string name = "My Map") => new MapDocument
        {
            Id = id, Name = name, Author = "a", Version = "1.0.0", Host = "Level", Difficulty = 1,
            Markers = new Markers { Start = new Pose() },
        };

        private string Real(string id) => Path.Combine(_dir, id + ".ssmap.json");

        private string WriteReal(string id, string name = "Real")
        {
            MapFileRules.WriteAtomic(Real(id), MapSerializer.Save(Doc(id, name)));
            return Real(id);
        }

        [Fact]
        public void AutosavePath_IsInTheAutosaveSubfolder() =>
            Assert.Equal(Path.Combine(_dir, "autosave", "my-map.ssmap.json"), MapFileRules.AutosavePath(_dir, "my-map"));

        [Theory]
        [InlineData("../evil")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("con")]
        public void AutosavePath_UnusableIdIsUntitled(string id) =>
            Assert.Equal(Path.Combine(_dir, "autosave", "untitled.ssmap.json"), MapFileRules.AutosavePath(_dir, id));

        [Theory]
        [InlineData(60.0, 0.0, true, true)]
        [InlineData(59.9, 0.0, true, false)]
        [InlineData(600.0, 0.0, false, false)]
        [InlineData(160.0, 100.0, true, true)]
        public void AutosaveDue(double now, double last, bool dirty, bool expected) =>
            Assert.Equal(expected, MapFileRules.AutosaveDue(now, last, dirty));

        [Fact]
        public void Scanner_DoesNotListTheSubfolder()
        {
            Autosaves.Write(_dir, Doc(), null, null);
            Assert.Empty(MapFileScanner.Scan(_dir, null, null).Maps);
            Assert.Empty(MapFileScanner.EnumerateMapFiles(_dir, null).UserFiles);
        }

        [Fact]
        public void Write_NeverTouchesTheRealFile()
        {
            var real = WriteReal("my-map");
            var before = File.ReadAllText(real);
            var path = Autosaves.Write(_dir, Doc("my-map", "Edited"), real, null);
            Assert.Equal(MapFileRules.AutosavePath(_dir, "my-map"), path);
            Assert.Equal(before, File.ReadAllText(real));
            var e = Assert.Single(Autosaves.List(_dir));
            Assert.Equal("Edited", e.Doc.Name);
            Assert.True(e.IsAutosave);
            Assert.Equal(path, e.FilePath);
            Assert.True(MapFileRules.SamePath(real, e.OriginPath));
        }

        [Fact]
        public void Write_AnotherSessionsLeftoverIsKept()
        {
            Autosaves.Write(_dir, Doc("untitled", "First"), null, null);
            var second = Autosaves.Write(_dir, Doc("untitled", "Second"), null, null);
            Autosaves.Write(_dir, Doc("untitled", "Second again"), null, second);
            var third = Autosaves.Write(_dir, Doc("untitled", "Third"), null, null);
            Assert.Equal(new[] { "First", "Second again", "Third" },
                Autosaves.List(_dir).Select(e => e.Doc.Name).OrderBy(n => n).ToArray());
            Assert.Equal(MapFileRules.AutosavePath(_dir, "untitled"), third);
        }

        [Fact]
        public void Write_SetAsideLeftoverKeepsItsOrigin()
        {
            var real = WriteReal("my-map");
            Autosaves.Write(_dir, Doc("my-map", "First"), real, null);
            Autosaves.Write(_dir, Doc("my-map", "Second"), null, null);
            var list = Autosaves.List(_dir);
            Assert.True(MapFileRules.SamePath(real, list.Single(e => e.Doc.Name == "First").OriginPath));
            Assert.Null(list.Single(e => e.Doc.Name == "Second").OriginPath);
        }

        [Fact]
        public void Write_IdChangeRemovesTheSessionsOldAutosave()
        {
            var old = Autosaves.Write(_dir, Doc("old-id"), null, null);
            Autosaves.Write(_dir, Doc("new-id"), null, old);
            Assert.False(File.Exists(old));
            Assert.Equal("new-id", Assert.Single(Autosaves.List(_dir)).Doc.Id);
        }

        [Fact]
        public void Write_ThatFailsKeepsThePreviousAutosave()
        {
            var path = Autosaves.Write(_dir, Doc("my-map", "Good"), null, null);
            var bad = Doc("my-map", "Bad");
            bad.Pieces.Add(new PieceRef { Piece = "x", Pos = new[] { float.NaN, 0f, 0f } });
            Assert.ThrowsAny<Exception>(() => Autosaves.Write(_dir, bad, null, path));
            Assert.Equal("Good", Assert.Single(Autosaves.List(_dir)).Doc.Name);
        }

        [Fact]
        public void Delete_RemovesTheAutosaveAndItsOrigin()
        {
            var real = WriteReal("my-map");
            var path = Autosaves.Write(_dir, Doc(), real, null);
            Autosaves.Delete(path);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)));
            Assert.True(File.Exists(real));
            Autosaves.Delete(null);
        }

        [Fact]
        public void List_OriginNewerThanTheAutosaveIsNotOverwritable()
        {
            var real = WriteReal("my-map");
            var path = Autosaves.Write(_dir, Doc(), real, null);
            File.SetLastWriteTimeUtc(real, File.GetLastWriteTimeUtc(path).AddMinutes(1));
            Assert.Null(Assert.Single(Autosaves.List(_dir)).OriginPath);
        }

        [Fact]
        public void List_SkipsUnreadableFilesAndReportsThem()
        {
            var path = Autosaves.Write(_dir, Doc(), null, null);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), "broken.ssmap.json"), "{");
            var errors = new System.Collections.Generic.List<string>();
            Assert.Single(Autosaves.List(_dir, errors));
            Assert.Single(errors);
            Assert.Empty(Autosaves.List(Path.Combine(_dir, "nowhere")));
        }

        [Fact]
        public void RecoveredAutosaveSavesToItsNormalFile()
        {
            var real = WriteReal("my-map");
            Autosaves.Write(_dir, Doc(), real, null);
            var e = Assert.Single(Autosaves.List(_dir));
            var refused = MapFileRules.CheckSaveTarget(e.Doc.Id, _dir, e.OriginPath, _ => real, File.Exists, out var target);
            Assert.Null(refused);
            Assert.Equal(real, target);
        }

        [Fact]
        public void RecoveredNewMapDoesNotOverwriteAnotherMapWithItsId()
        {
            var real = WriteReal("untitled");
            Autosaves.Write(_dir, Doc("untitled"), null, null);
            var e = Assert.Single(Autosaves.List(_dir));
            Assert.NotNull(MapFileRules.CheckSaveTarget("untitled", _dir, e.OriginPath, _ => real, File.Exists, out _));
        }
    }
}
