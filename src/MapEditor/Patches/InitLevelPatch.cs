using System;
using System.IO;
using Game.Levels;
using HarmonyLib;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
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
        /// <summary>Map to build when its host level loads (set by Task 9's ActiveMap config).</summary>
        public static MapDocument PendingMap;

        /// <summary>Report of the last build attempt, or null.</summary>
        public static BuildReport LastReport;

        // InitLevel runs again without a reload when the next round is on the same scene.
        private static LevelDefinition _builtDef;

        [HarmonyPrefix]
        private static void Prefix()
        {
            try
            {
                var doc = PendingMap;
                if (doc == null) return;
                var def = UnityEngine.Object.FindObjectOfType<LevelDefinition>();
                if (def == null) return;

                string scene = def.gameObject.scene.name;
                string level = LevelNameForScene(scene);
                if (!string.Equals(doc.Host, level, StringComparison.Ordinal) && !string.Equals(doc.Host, scene, StringComparison.Ordinal))
                {
                    Plugin.Log.LogInfo($"Pending map '{doc.Id}' is for host '{doc.Host}'; level '{level}' stays stock");
                    return;
                }
                if (_builtDef != null && _builtDef == def)
                {
                    Plugin.Log.LogInfo($"Map '{doc.Id}' is already built on this '{level}' instance");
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
