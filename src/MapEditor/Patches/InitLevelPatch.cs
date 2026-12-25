using System;
using System.IO;
using System.Linq;
using Game.Levels;
using HarmonyLib;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using MapEditor.Network;
using UnityEngine;

namespace MapEditor.Patches
{
    /// <summary>
    /// Builds <see cref="PendingMap"/> when its host level is initialised.
    ///
    /// A Harmony <b>prefix</b> on <c>LevelManager.InitLevel</c> (not a postfix): InitLevel runs
    /// <c>LevelDefinition.Init()</c>, which builds the tile id lookup from <c>tiles</c>, refreshes the scene
    /// (counting tile surfaces) and spawns in-scene obstacles. Building first means Init sees exactly the map's
    /// tiles, and on failure the restored host tiles go through Init unchanged. The clones' <c>Start</c> (which
    /// assigns <c>SurfaceInfo</c>) is invoked by the builder, so no frame wait or coroutine is needed.
    /// It is still before any player is placed: <c>SceneManager.LoadLevel</c> calls InitLevel and only then sets
    /// <c>GameState.WaitingForMapLoaded</c>; players are spawned/teleported by later states.
    ///
    /// Online (see <see cref="MapSync"/>): a host builds its own <see cref="PendingMap"/> and re-announces it first;
    /// a client ignores its own ActiveMap and builds the host's map (<see cref="MapSync.ClientMap"/>). A client
    /// whose transfer is still running skips this call and has it resumed by <see cref="ResumeInitLevel"/>.
    /// </summary>
    [HarmonyPatch(typeof(LevelManager), nameof(LevelManager.InitLevel))]
    public static class InitLevelPatch
    {
        /// <summary>Map to build when its host level loads (set from the ActiveMap config by <see cref="Plugin"/>).</summary>
        public static MapDocument PendingMap;

        /// <summary>Report of the last build attempt, or null.</summary>
        public static BuildReport LastReport;

        // InitLevel runs again without a scene reload when the next round is on the same level, and PendingMap can
        // change between rounds (F8 rescan, ActiveMap edit). So remember which level instance AND which document
        // (by reference: a rescan loads a fresh object, which also picks up edits to the file) is built.
        private static LevelDefinition _builtDef;
        private static MapDocument _builtDoc;

        // True while ResumeInitLevel re-enters InitLevel after a hold, so the prefix does not hold again.
        private static bool _resuming;

        /// <summary>Runs <c>LevelManager.InitLevel</c> (this prefix included) after <see cref="MapSync"/> held it.</summary>
        public static void ResumeInitLevel()
        {
            _resuming = true;
            try { LevelManager.InitLevel(); }
            finally { _resuming = false; }
        }

        /// <returns>False only when <see cref="MapSync"/> holds InitLevel for an unfinished transfer.</returns>
        [HarmonyPrefix]
        private static bool Prefix()
        {
            try
            {
                var def = UnityEngine.Object.FindObjectOfType<LevelDefinition>();
                if (def == null) return true;

                if (!_resuming && MapSync.ShouldHoldInitLevel(def) && MapSync.HoldInitLevel(def))
                    return false;
                BuildForLevel(def);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"InitLevel map hook failed: {e}");
            }
            return true;
        }

        private static void BuildForLevel(LevelDefinition def)
        {
            // The host decides online: a client builds the host's map and ignores its own ActiveMap.
            var doc = PendingMap;
            bool client = MapSync.IsClientSession;
            if (client)
            {
                doc = MapSync.ClientMap;
                Plugin.Log.LogInfo($"[MapSync] InitLevel as client: {MapSync.ClientStatus}" +
                                   (PendingMap != null && !ReferenceEquals(PendingMap, doc) ? $"; own ActiveMap '{PendingMap.Id}' ignored (the host decides)" : ""));
            }
            else
                MapSync.AnnounceBeforeBuild();

            // Same level instance as the last build: undo that build unless the same document is still wanted.
            if (_builtDef != null && _builtDef == def)
            {
                if (doc != null && ReferenceEquals(doc, _builtDoc) && MapBuilder.LastRoot)
                {
                    Plugin.Log.LogInfo($"Map '{doc.Id}' is already built on this '{LevelNameForScene(def.gameObject.scene.name)}' instance");
                    return;
                }
                Plugin.Log.LogInfo(doc == null
                    ? $"Round start on the same level: map '{_builtDoc?.Id}' is no longer active; restoring the stock level"
                    : $"Round start on the same level: switching from map '{_builtDoc?.Id}' to '{doc.Id}'; restoring the stock level first");
                MapBuilder.UndoLast();
                _builtDef = null;
                _builtDoc = null;
            }
            else
            {
                // A different level instance: the old scene is gone along with its map root, so drop the stale
                // references (nothing to restore).
                _builtDef = null;
                _builtDoc = null;
                MapBuilder.Forget();
            }

            string scene = def.gameObject.scene.name;
            string level = LevelNameForScene(scene);
            if (doc == null) return;

            if (!HostMatches(doc, scene, level))
            {
                Plugin.Log.LogInfo($"{(client ? "Host map" : "ActiveMap")} '{doc.Id}' is for host '{doc.Host}', current level is '{level}' \u2014 playing stock");
                return;
            }
            var catalog = PieceCatalog.Instance;
            if (!catalog.IsReady)
            {
                Plugin.Log.LogError($"Piece catalog is not ready (harvest not finished); map '{doc.Id}' not built, '{level}' stays stock");
                return;
            }

            var report = MapBuilder.Build(doc, def, catalog, beforeInit: true);
            LastReport = report;
            if (report.Succeeded)
            {
                _builtDef = def;
                _builtDoc = doc;
                Plugin.Log.LogInfo($"Built {doc.Id} on '{doc.Host}': {report.Spawned} pieces, {report.MissingPieces.Count} missing, {report.Warnings.Count} warnings");
                if (report.MissingPieces.Count > 0)
                {
                    var kinds = report.MissingPieces.Distinct().ToList();
                    MapEditor.Editor.UI.Toast.Show($"Map '{doc.Name ?? doc.Id}': {report.MissingPieces.Count} piece(s) missing from the catalog " +
                                                   $"({string.Join(", ", kinds.Take(3))}{(kinds.Count > 3 ? ", ..." : "")})", 8);
                }
            }
            else
                Plugin.Log.LogError($"Map '{doc.Id}' failed to build on '{doc.Host}'; level stays stock");
        }

        /// <summary>True when <paramref name="host"/> (a map's host level name) names the level of <paramref name="def"/>.</summary>
        public static bool IsHostLevel(string host, LevelDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(host)) return false;
            string scene = def.gameObject.scene.name;
            return host == scene || host == LevelNameForScene(scene);
        }

        private static bool HostMatches(MapDocument doc, string scene, string level) =>
            string.Equals(doc.Host, level, StringComparison.Ordinal) || string.Equals(doc.Host, scene, StringComparison.Ordinal);

        /// <summary>Id of the map currently built on the level, or null.</summary>
        public static string BuiltMapId => MapBuilder.LastRoot ? _builtDoc?.Id : null;

        /// <summary>Document currently built on the level (the editor edits a copy of it), or null.</summary>
        public static MapDocument BuiltDoc => MapBuilder.LastRoot ? _builtDoc : null;

        /// <summary>Host level name for the level of <paramref name="def"/> (the <c>Level</c> asset name, else the scene name).</summary>
        public static string HostNameFor(LevelDefinition def) => def == null ? null : LevelNameForScene(def.gameObject.scene.name);

        private static string LevelNameForScene(string scene)
        {
            var levels = LevelManager.instance != null ? LevelManager.instance.levels : null;
            if (levels != null)
                foreach (var l in levels)
                    if (l != null && !string.IsNullOrEmpty(l.sceneName) && Path.GetFileNameWithoutExtension(l.sceneName) == scene)
                        return l.name;
            return scene;
        }
    }
}
