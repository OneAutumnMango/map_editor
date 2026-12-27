using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapEditor.Format.Editing;
using Xunit;

namespace MapEditor.Format.Tests.Editing
{
    public class MapFileRulesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mapfilerules-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
        }

        private static MapDocument Doc(string id = "my-map", string name = "My Map") => new MapDocument
        {
            Id = id, Name = name, Author = "a", Version = "1.0.0", Host = "Level", Difficulty = 1,
            Pieces = { new PieceRef { Piece = "Level/tile/k1", Pos = new[] { 1f, 2f, 3f } } },
            Markers = new Markers { Start = new Pose(), Finish = new Pose { Pos = new[] { 10f, 0f, 0f } } },
        };

        private string P(string id) => Path.Combine(_dir, id + ".ssmap.json");

        [Theory]
        [InlineData("con", true)]
        [InlineData("nul", true)]
        [InlineData("com1", true)]
        [InlineData("lpt9", true)]
        [InlineData("con.track", true)]
        [InlineData("console", false)]
        [InlineData("my-map", false)]
        [InlineData(null, false)]
        public void IsReservedName(string id, bool expected) => Assert.Equal(expected, MapFileRules.IsReservedName(id));

        [Fact]
        public void TargetPath_IsUserDirIdAndExtension() =>
            Assert.Equal(Path.Combine("u", "my-map.ssmap.json"), MapFileRules.TargetPath("u", "my-map"));

        [Fact]
        public void Check_NewId_NoFile_IsAllowed()
        {
            var err = MapFileRules.CheckSaveTarget("my-map", _dir, null, _ => null, _ => false, out var target);
            Assert.Null(err);
            Assert.Equal(P("my-map"), target);
        }

        [Theory]
        [InlineData("A B")]
        [InlineData("ab")]
        [InlineData("")]
        [InlineData(null)]
        public void Check_InvalidId_IsRefused(string id)
        {
            Assert.NotNull(MapFileRules.CheckSaveTarget(id, _dir, null, _ => null, _ => false, out var target));
            Assert.Null(target);
        }

        [Fact]
        public void Check_ReservedId_IsRefused() =>
            Assert.Contains("reserved", MapFileRules.CheckSaveTarget("aux", _dir, null, _ => null, _ => false, out _));

        [Fact]
        public void Check_OwnFile_MayBeOverwritten()
        {
            var err = MapFileRules.CheckSaveTarget("my-map", _dir, P("my-map"), id => P(id), _ => true, out var target);
            Assert.Null(err);
            Assert.Equal(P("my-map"), target);
        }

        [Fact]
        public void Check_OwnFile_PathCaseIgnored() =>
            Assert.Null(MapFileRules.CheckSaveTarget("my-map", _dir, P("my-map").ToUpperInvariant(), id => P(id), _ => true, out _));

        [Fact]
        public void Check_IdOfAnotherRepositoryMap_IsRefused()
        {
            // A new map (no origin) whose id is already a saved map: must not overwrite it.
            var err = MapFileRules.CheckSaveTarget("my-map", _dir, null, id => P(id), _ => true, out var target);
            Assert.Contains("already used by another map", err);
            Assert.Null(target);
        }

        [Fact]
        public void Check_IdOfPackageMap_IsRefused()
        {
            // The id belongs to a map in a plugin folder: a user copy would shadow it, even when it was loaded from there.
            var pkg = Path.Combine(_dir, "plugins", "pack", "maps", "my-map.ssmap.json");
            Assert.Contains("another map", MapFileRules.CheckSaveTarget("my-map", _dir, null, _ => pkg, _ => false, out _));
            Assert.Contains("outside the user maps folder", MapFileRules.CheckSaveTarget("my-map", _dir, pkg, _ => pkg, _ => false, out var t));
            Assert.Null(t);
        }

        [Fact]
        public void Check_RenamedMap_ToFreeId_IsAllowed() =>
            Assert.Null(MapFileRules.CheckSaveTarget("new-id", _dir, P("old-id"), id => id == "old-id" ? P(id) : null, _ => false, out _));

        [Fact]
        public void Check_UnlistedFileAtTarget_IsRefusedUnlessOwn()
        {
            // A file the scan rejected (invalid) still sits at the target path.
            Assert.Contains("already exists", MapFileRules.CheckSaveTarget("my-map", _dir, null, _ => null, p => p == P("my-map"), out _));
            Assert.Null(MapFileRules.CheckSaveTarget("my-map", _dir, P("my-map"), _ => null, p => p == P("my-map"), out _));
        }

        [Fact]
        public void SaveAsId_FreeOwnId_IsKept() =>
            Assert.Equal("fresh-id", MapFileRules.SaveAsId(Doc("fresh-id"), _dir, null, new[] { "other" }, _ => false));

        [Fact]
        public void SaveAsId_OwnFile_GetsNewIdFromName()
        {
            var doc = Doc("my-map", "My Map");
            Assert.Equal("my-map-2", MapFileRules.SaveAsId(doc, _dir, P("my-map"), new[] { "my-map" }, p => p == P("my-map")));
        }

        [Fact]
        public void SaveAsId_SkipsTakenIdsAndFiles()
        {
            var doc = Doc("my-map", "My Map");
            var files = new HashSet<string> { P("my-map"), P("my-map-3") };
            var id = MapFileRules.SaveAsId(doc, _dir, P("my-map"), new[] { "my-map", "MY-MAP-2" }, files.Contains);
            Assert.Equal("my-map-4", id);
        }

        [Fact]
        public void SaveAsId_ReservedName_IsAvoided()
        {
            var id = MapFileRules.SaveAsId(Doc("taken", "Con"), _dir, null, new[] { "taken" }, _ => false);
            Assert.Equal("con-2", id);
            Assert.False(MapFileRules.IsReservedName(id));
            Assert.True(MapValidator.IsValidId(id));
        }

        [Fact]
        public void WriteAtomic_CreatesFolderAndFile_NoTempLeft()
        {
            var path = Path.Combine(_dir, "sub", "a.ssmap.json");
            MapFileRules.WriteAtomic(path, "{\"x\":1}");
            Assert.Equal("{\"x\":1}", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
            var bytes = File.ReadAllBytes(path);
            Assert.NotEqual(0xEF, bytes[0]); // no BOM
        }

        [Fact]
        public void WriteAtomic_ReplacesExisting()
        {
            var path = P("a");
            MapFileRules.WriteAtomic(path, "old");
            MapFileRules.WriteAtomic(path, "new");
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(_dir));
        }

        [Fact]
        public void WriteAtomic_SavedMap_IsFoundByTheScanner()
        {
            var doc = Doc();
            MapFileRules.WriteAtomic(P(doc.Id), MapSerializer.Save(doc));
            var scan = MapFileScanner.Scan(_dir, null, _ => true);
            Assert.Empty(scan.Errors);
            Assert.Equal("my-map", Assert.Single(scan.Maps).Doc.Id);
        }

        [Fact]
        public void Snapshot_IsFreshEqualCopy()
        {
            var doc = Doc();
            var a = MapFileRules.Snapshot(doc);
            var b = MapFileRules.Snapshot(doc);
            Assert.NotSame(doc, a);
            Assert.NotSame(a, b);
            Assert.NotSame(doc.Pieces[0], a.Pieces[0]);
            Assert.Equal(MapSerializer.Save(doc), MapSerializer.Save(a));
            a.Pieces[0].Pos[0] = 99;
            Assert.Equal(1f, doc.Pieces[0].Pos[0]);
        }

        [Fact]
        public void Snapshot_KeepsNewFields()
        {
            var doc = Doc();
            doc.Description = "d";
            doc.Laps = 3;
            doc.AuthorTimeMs = 61234;
            doc.AuthorLayout = "a1b2c3d4";
            var a = MapFileRules.Snapshot(doc);
            Assert.Equal(("d", 3, 61234, "a1b2c3d4"), (a.Description, a.Laps, a.AuthorTimeMs, a.AuthorLayout));
        }

        [Fact]
        public void Snapshot_PassesValidator()
        {
            Assert.True(MapValidator.Validate(MapFileRules.Snapshot(Doc())).IsValid);
        }

        [Fact]
        public void ConfirmGate_SecondPressWithinWindow_Confirms()
        {
            double now = 0;
            var g = new ConfirmGate(() => now, 4);
            Assert.False(g.Confirm("new"));
            now = 3;
            Assert.True(g.Confirm("new"));
            Assert.False(g.Confirm("new")); // used up: arms again
        }

        [Fact]
        public void ConfirmGate_Expires()
        {
            double now = 0;
            var g = new ConfirmGate(() => now, 4);
            Assert.False(g.Confirm("new"));
            now = 4.5;
            Assert.False(g.Confirm("new"));
            now = 5;
            Assert.True(g.Confirm("new"));
        }

        [Fact]
        public void ConfirmGate_OtherKey_Rearms()
        {
            double now = 0;
            var g = new ConfirmGate(() => now);
            Assert.False(g.Confirm("load:a"));
            Assert.False(g.Confirm("load:b"));
            Assert.True(g.Confirm("load:b"));
            g.Confirm("x");
            g.Reset();
            Assert.False(g.Confirm("x"));
        }
    }
}
