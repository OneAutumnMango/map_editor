using System;
using System.IO;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using Unity.Netcode;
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

        [HarmonyPrefix]
        private static void Prefix()
        {
            try
            {
                var def = UnityEngine.Object.FindObjectOfType<LevelDefinition>();
                if (def == null) return;
                var doc = PendingMap;

                // Core builds locally only: other clients would not have the map. Treat an online session as "no
                // map wanted" so the code below undoes any earlier build and leaves the level stock.
                MapDocument ignoredOnline = null;
                if (doc != null && IsOnlineSession())
                {
                    ignoredOnline = doc;
                    doc = null;
                }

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
                if (ignoredOnline != null)
                {
                    if (HostMatches(ignoredOnline, scene, level))
                        Plugin.Log.LogInfo($"ActiveMap '{ignoredOnline.Id}' ignored: online session (Core supports solo/local play only)");
                    return;
                }
                if (doc == null) return;

                if (!HostMatches(doc, scene, level))
                {
                    Plugin.Log.LogInfo($"ActiveMap '{doc.Id}' is for host '{doc.Host}', current level is '{level}' \u2014 playing stock");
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
                }
                else
                    Plugin.Log.LogError($"Map '{doc.Id}' failed to build on '{doc.Host}'; level stays stock");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"InitLevel map hook failed: {e}");
            }
        }

        private static bool HostMatches(MapDocument doc, string scene, string level) =>
            string.Equals(doc.Host, level, StringComparison.Ordinal) || string.Equals(doc.Host, scene, StringComparison.Ordinal);

        /// <summary>Id of the map currently built on the level, or null.</summary>
        public static string BuiltMapId => MapBuilder.LastRoot ? _builtDoc?.Id : null;

        /// <summary>
        /// True when other players may be involved: the network is listening and this peer is a client, or a host
        /// that is in an online (Steam) session or has more than itself connected. Solo / time-trial / tutorial /
        /// local play start a host on the local transport (<c>MainMenu.HostLocalGame</c> -> <c>StartHost</c>) whose
        /// only connected client is the host itself (<c>NetworkConnectionManager.AddClient(0)</c>) and which sets
        /// <c>GameManager.GameType.Local</c> on <c>OnServerStarted</c>, so none of those count as online. A Steam
        /// lobby host sets <c>GameType.Online</c> there instead, even while still alone.
        /// </summary>
        public static bool IsOnlineSession()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return false;
            return !nm.IsServer || nm.ConnectedClientsIds.Count > 1 || IsOnlineGameType();
        }

        private static bool IsOnlineGameType()
        {
            var gm = GameManager.instance;
            var vars = gm != null ? gm.networkVariables : null;
            return vars != null && vars.gameType != null && vars.gameType.Value == GameManager.GameType.Online;
        }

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
