using System;
using System.IO;
using System.Linq;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Xunit;

namespace MapMaker.Format.Tests.Editing
{
    public class DeleteDuplicateTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "mapops-" + Guid.NewGuid().ToString("N"));
        private readonly string _dir;

        public DeleteDuplicateTests()
        {
            _dir = Path.Combine(_root, "maps");
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
        }

        private static MapDocument Doc(string id = "my-map", string name = "My Map") => new MapDocument
        {
            Id = id, Name = name, Author = "a", Version = "1.0.0", Host = "Level", Difficulty = 1,
            Markers = new Markers { Start = new Pose() },
        };

        private string Write(string stem, MapDocument doc = null)
        {
            var path = Path.Combine(_dir, stem + ".ssmap.json");
            MapFileRules.WriteAtomic(path, MapSerializer.Save(doc ?? Doc(stem)));
            return path;
        }

        private string[] Files() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Select(f => f.Substring(_root.Length + 1).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        [Fact]
        public void CopyAuthorGhost_FollowsTheMapToItsNewName()
        {
            var doc = Doc();
            var from = Write("my-map", doc);
            var to = Path.Combine(_dir, "other.ssmap.json");
            MapFileRules.CopyAuthorGhost(from, to, doc); // no ghost: nothing happens
            Assert.False(File.Exists(RecordPaths.Author(to, doc)));

            File.WriteAllText(RecordPaths.Author(from, doc), "ghost");
            MapFileRules.CopyAuthorGhost(null, to, doc);
            MapFileRules.CopyAuthorGhost(from, from, doc);
            MapFileRules.CopyAuthorGhost(from, to, doc);
            Assert.Equal("ghost", File.ReadAllText(RecordPaths.Author(to, doc)));
            Assert.True(File.Exists(RecordPaths.Author(from, doc)));
        }

        [Fact]
        public void DeletedPath_CountsUpFromTwo()
        {
            string At(string name) => Path.Combine(_dir, "deleted", name);
            Assert.Equal(At("my-map.ssmap.json"), MapFileRules.DeletedPath(_dir, "my-map", _ => false));
            Assert.Equal(At("my-map-2.ssmap.json"), MapFileRules.DeletedPath(_dir, "my-map", p => p == At("my-map.ssmap.json")));
            Assert.Equal(At("my-map-3.ssmap.json"), MapFileRules.DeletedPath(_dir, "my-map", p => !p.EndsWith("-3.ssmap.json")));
        }

        [Theory]
        [InlineData("../evil")]
        [InlineData(null)]
        [InlineData("con")]
        public void DeletedPath_UnusableIdIsUntitled(string id) =>
            Assert.Equal(Path.Combine(_dir, "deleted", "untitled.ssmap.json"), MapFileRules.DeletedPath(_dir, id, _ => false));

        [Theory]
        [InlineData("my-map.ssmap.json", true)]
        [InlineData("autosave/my-map.ssmap.json", true)]
        [InlineData("autosave/untitled~2.ssmap.json", true)]
        [InlineData("received/my-map.ssmap.json", false)]
        [InlineData("deleted/my-map.ssmap.json", false)]
        [InlineData("sub/autosave/my-map.ssmap.json", false)]
        [InlineData("../my-map.ssmap.json", false)]
        [InlineData("autosave/../../my-map.ssmap.json", false)]
        [InlineData("../plugins/Author-Pack/maps/my-map.ssmap.json", false)]
        [InlineData("my-map.json", false)]
        [InlineData(".ssmap.json", false)]
        public void CanDelete(string relative, bool expected) =>
            Assert.Equal(expected, MapFileRules.CanDelete(Path.Combine(_dir, relative), _dir));

        [Fact]
        public void CanDelete_FalseForNothing()
        {
            Assert.False(MapFileRules.CanDelete(null, _dir));
            Assert.False(MapFileRules.CanDelete(Path.Combine(_dir, "a.ssmap.json"), null));
            Assert.True(MapFileRules.CanDelete(Path.Combine(_dir, "a.ssmap.json"), _dir + Path.DirectorySeparatorChar));
        }

        [Fact]
        public void Delete_MovesOnlyThatMapAndItsGhost()
        {
            var file = Write("foo");
            Write("foo-12345678");
            File.WriteAllText(Path.Combine(_dir, "foo-0123abcd.author.ghost"), "g");
            File.WriteAllText(Path.Combine(_dir, "foo-12345678-0123abcd.author.ghost"), "other");
            File.WriteAllText(Path.Combine(_dir, "foo-notahash.author.ghost"), "x");
            var moved = MapFileRules.Delete(file, _dir, "foo");
            Assert.Equal(Path.Combine(_dir, "deleted", "foo.ssmap.json"), moved);
            Assert.Equal(new[]
            {
                "maps/deleted/foo-0123abcd.author.ghost", "maps/deleted/foo.ssmap.json",
                "maps/foo-12345678-0123abcd.author.ghost", "maps/foo-12345678.ssmap.json", "maps/foo-notahash.author.ghost",
            }, Files());
        }

        [Fact]
        public void Delete_NeverOverwritesAnEarlierDeletion()
        {
            MapFileRules.Delete(Write("foo", Doc("foo", "First")), _dir, "foo");
            var second = MapFileRules.Delete(Write("foo", Doc("foo", "Second")), _dir, "foo");
            Assert.Equal(Path.Combine(_dir, "deleted", "foo-2.ssmap.json"), second);
            Assert.Equal("First", MapSerializer.Load(File.ReadAllText(Path.Combine(_dir, "deleted", "foo.ssmap.json"))).Name);
        }

        [Fact]
        public void Delete_AutosaveKeepsTheRealMap()
        {
            var real = Write("my-map");
            var auto = Autosaves.Write(_dir, Doc(), real, null);
            MapFileRules.Delete(auto, _dir, "my-map");
            Assert.Equal(new[] { "maps/deleted/my-map.ssmap.json", "maps/my-map.ssmap.json" }, Files());
        }

        [Fact]
        public void Delete_RefusesAPackageMap()
        {
            var dir = Path.Combine(_root, "plugins", "maps");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "my-map.ssmap.json");
            File.WriteAllText(file, "{}");
            Assert.Throws<InvalidOperationException>(() => MapFileRules.Delete(file, _dir, "my-map"));
            Assert.True(File.Exists(file));
        }

        [Fact]
        public void DuplicateId_CountsUp()
        {
            Assert.Equal("my-map-copy", MapFileRules.DuplicateId("my-map", _ => false));
            Assert.Equal("my-map-copy-2", MapFileRules.DuplicateId("my-map", i => i == "my-map-copy"));
        }

        [Fact]
        public void DuplicateId_StaysWithin64()
        {
            var id = new string('a', 64);
            var first = MapFileRules.DuplicateId(id, _ => false);
            Assert.Equal(new string('a', 59) + "-copy", first);
            var second = MapFileRules.DuplicateId(id, i => i == first);
            Assert.Equal(new string('a', 57) + "-copy-2", second);
        }

        [Theory]
        [InlineData("con.abc")]
        [InlineData("../evil")]
        [InlineData(null)]
        public void DuplicateId_UnusableIdBecomesMap(string id) =>
            Assert.Equal("map-copy", MapFileRules.DuplicateId(id, _ => false));

        [Fact]
        public void DuplicateId_GivesUp() =>
            Assert.Throws<InvalidOperationException>(() => MapFileRules.DuplicateId("my-map", _ => true));

        [Fact]
        public void Duplicate_WritesACopyWithTheAuthorGhost()
        {
            var doc = Doc();
            doc.AuthorTimeMs = 1000;
            doc.AuthorLayout = LayoutHash.Of(doc);
            var file = Write("my-map", doc);
            File.WriteAllText(RecordPaths.Author(file, doc), "ghost");
            var before = File.ReadAllText(file);

            var path = MapFileRules.Duplicate(doc, file, _dir, _ => false);

            Assert.Equal(Path.Combine(_dir, "my-map-copy.ssmap.json"), path);
            var copy = MapSerializer.Load(File.ReadAllText(path));
            Assert.Equal("my-map-copy", copy.Id);
            Assert.Equal("My Map copy", copy.Name);
            Assert.True(Medals.HasAuthorTime(copy));
            Assert.Equal("ghost", File.ReadAllText(RecordPaths.Author(path, copy)));
            Assert.Equal(before, File.ReadAllText(file));
            Assert.Equal("My Map", doc.Name);
            Assert.Equal("my-map", doc.Id);
        }

        [Fact]
        public void Duplicate_NeverOverwrites()
        {
            var file = Write("my-map");
            var existing = Write("my-map-copy", Doc("my-map-copy", "Keep"));
            File.WriteAllText(RecordPaths.Author(Path.Combine(_dir, "my-map-copy-2.ssmap.json"), Doc()), "orphan");
            var path = MapFileRules.Duplicate(Doc(), file, _dir, i => i == "my-map-copy-3");
            Assert.Equal(Path.Combine(_dir, "my-map-copy-4.ssmap.json"), path);
            Assert.Equal("Keep", MapSerializer.Load(File.ReadAllText(existing)).Name);
        }

        [Fact]
        public void Duplicate_RefusesAMapTheScanWouldReject()
        {
            var doc = Doc();
            doc.Markers.Start = null;
            Assert.Throws<InvalidOperationException>(() => MapFileRules.Duplicate(doc, Path.Combine(_dir, "x.ssmap.json"), _dir, _ => false));
            Assert.Empty(Files());
        }

        [Fact]
        public void Rename_ChangesOnlyTheName()
        {
            var doc = Doc();
            var file = Write("my-map", doc);
            MapFileRules.Rename(doc, file, "  New Name ", _dir);

            var saved = MapSerializer.Load(File.ReadAllText(file));
            Assert.Equal("New Name", saved.Name);
            Assert.Equal("my-map", saved.Id);
            Assert.Equal("My Map", doc.Name);
        }

        [Fact]
        public void Rename_RefusesABlankNameAndOthersMaps()
        {
            var file = Write("my-map");
            var before = File.ReadAllText(file);
            Assert.Throws<InvalidOperationException>(() => MapFileRules.Rename(Doc(), file, "   ", _dir));
            Assert.Throws<InvalidOperationException>(() => MapFileRules.Rename(Doc(), file, "x", Path.Combine(_dir, "other")));
            Assert.Equal(before, File.ReadAllText(file));
        }

        [Fact]
        public void Rename_KeepsAutosavesAbleToSaveOverTheMap()
        {
            var file = Write("my-map");
            var auto = Autosaves.Write(_dir, Doc(), file, null);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-2));
            File.SetLastWriteTimeUtc(auto, DateTime.UtcNow.AddHours(-1));

            MapFileRules.Rename(Doc(), file, "New Name", _dir);

            var left = Assert.Single(Autosaves.List(_dir));
            Assert.Equal("New Name", left.Doc.Name);
            Assert.True(MapFileRules.SamePath(left.OriginPath, file));
        }

        [Fact]
        public void Rename_LeavesAStaleAutosaveAlone()
        {
            var file = Write("my-map");
            var auto = Autosaves.Write(_dir, Doc(), file, null);
            File.SetLastWriteTimeUtc(auto, DateTime.UtcNow.AddHours(-2));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1));
            var before = File.ReadAllText(auto);

            MapFileRules.Rename(Doc(), file, "New Name", _dir);

            Assert.Equal(before, File.ReadAllText(auto));
            Assert.Null(Assert.Single(Autosaves.List(_dir)).OriginPath);
        }

        [Fact]
        public void OverwriteTarget_IsOnlyAnotherMapInTheUserFolder()
        {
            var other = Write("my-map");
            string Target(string origin, string owner) =>
                MapFileRules.OverwriteTarget("my-map", _dir, origin, _ => owner, File.Exists);

            Assert.Equal(other, Target(null, other));
            Assert.Equal(other, Target(Path.Combine(_dir, "mine.ssmap.json"), null));
            Assert.Null(Target(other, other));
            Assert.Null(Target(null, Path.Combine(_dir, "package", "my-map.ssmap.json")));
            Assert.Null(MapFileRules.OverwriteTarget("free-id", _dir, null, _ => null, File.Exists));
        }

        [Fact]
        public void ConfirmGate_IgnoresADoubleClick()
        {
            double now = 0;
            var gate = new ConfirmGate(() => now, minDelay: 0.5);
            Assert.False(gate.Confirm("a"));
            now = 0.2;
            Assert.False(gate.Confirm("a"));
            now = 0.6;
            Assert.True(gate.Confirm("a"));
            Assert.False(gate.Confirm("a"));
            now = 4.7;
            Assert.False(gate.Confirm("a"));
        }
    }
}
