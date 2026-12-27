using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Game;
using Game.GameMode;
using HarmonyLib;
using MapEditor.Discovery;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Format.Records;
using Player;
using UnityEngine;

namespace MapEditor.Patches
{
    /// <summary>
    /// A custom map's own ghosts. While a map is built, the time trial's personal best is the record file
    /// <c>BepInEx/config/MapEditor/records/&lt;id&gt;-&lt;layout&gt;.ghost.json</c> and its game ghost is the author
    /// ghost next to the map file; the stock level's ghosts are neither read nor written. Missing or unreadable files
    /// mean no ghost. <c>PlayerGhostUtils.Load</c> is not patched: unlock checks call it for every level.
    /// </summary>
    internal static class GhostRecords
    {
        private static string _authorFile, _authorLayout;
        private static Action<int> _onFinished;

        // Which map's ghosts the time trial holds (null: the stock level's).
        private static string _loaded;

        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>
        /// The next finished run is the author run of <paramref name="d"/>: it is written next to
        /// <paramref name="mapFile"/> instead of the record file, then <paramref name="onFinished"/> gets the time in
        /// ms. Call before the round restarts: the restart drops the personal best, which the game would otherwise
        /// require the run to beat before saving it.
        /// </summary>
        public static void BeginValidation(MapDocument d, string mapFile, Action<int> onFinished)
        {
            _authorFile = RecordPaths.Author(mapFile, d);
            _authorLayout = LayoutHash.Of(d);
            _onFinished = onFinished ?? (_ => { });
        }

        public static void CancelValidation()
        {
            _authorFile = _authorLayout = null;
            _onFinished = null;
        }

        /// <summary>The document being driven, or null when no map is built (stock behaviour).</summary>
        private static MapDocument Driven()
        {
            var built = InitLevelPatch.BuiltDoc;
            if (built == null) return null;
            var editor = MapEditor.Editor.EditorController.Instance;
            return editor ? editor.ShownDoc : built;
        }

        private static string Key(MapDocument d) =>
            d == null ? null : (_onFinished != null ? "validate|" : "") + d.Id + "|" + LayoutHash.Of(d);

        private static string RecordFile(MapDocument d)
        {
            try { return RecordPaths.Personal(Path.Combine(Paths.ConfigPath, "MapEditor", "records"), d); }
            catch (ArgumentException e)
            {
                LogOnce("record:" + d.Id, $"[Records] no personal best for this map: {e.Message}");
                return null;
            }
        }

        private static string AuthorFile(MapDocument d)
        {
            var repo = MapRepository.Instance;
            return repo != null && repo.TryGet(d.Id, out var entry) ? RecordPaths.Author(entry.FilePath, d) : null;
        }

        /// <summary>Replaces <c>PlayerGhostUtils.Save</c> while a map is built.</summary>
        internal static (bool, PlayerGhostUtils.PlayerGhost, string) Save(PlayerData player, LinkedList<PlayerNetworking.ClientData> contents)
        {
            var notSaved = (false, default(PlayerGhostUtils.PlayerGhost), (string)null);
            try
            {
                var doc = Driven();
                var onFinished = _onFinished;
                string path;
                if (onFinished != null)
                {
                    if (LayoutHash.Of(doc) != _authorLayout)
                    {
                        Plugin.Log.LogWarning("[Records] the map changed during validation: the run is not saved");
                        CancelValidation();
                        return notSaved;
                    }
                    path = _authorFile;
                }
                else path = RecordFile(doc);
                if (path == null) return notSaved;

                var ghost = PlayerGhostUtils.CreateGhost(player, contents);
                MapFileRules.WriteAtomic(path, JsonUtility.ToJson(ghost));
                Plugin.Log.LogInfo($"[Records] saved {path} ({ghost.finishTime} ms)");
                if (onFinished != null)
                {
                    CancelValidation();
                    try { onFinished((int)Math.Min(ghost.finishTime, int.MaxValue)); }
                    catch (Exception e) { Plugin.Log.LogError($"[Records] handling the validation run failed: {e}"); }
                }
                return (true, ghost, path);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Records] saving the ghost failed: {e}");
                MapEditor.Editor.UI.Toast.Show("Could not save the ghost of this run (see LogOutput.log)", 6);
                return notSaved;
            }
        }

        private static PlayerGhostUtils.PlayerGhost Read(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return default;
                var ghost = JsonUtility.FromJson<PlayerGhostUtils.PlayerGhost>(File.ReadAllText(path));
                // The ghost car indexes the samples: a file without them is no ghost.
                return ghost.ghostContents != null && ghost.ghostContents.Length > 0 ? ghost : default;
            }
            catch (Exception e)
            {
                LogOnce("read:" + path, $"[Records] ignoring the unreadable ghost '{path}': {e.Message}");
                return default;
            }
        }

        private static readonly System.Reflection.FieldInfo GameGhost = Field("_gameGhost");
        private static readonly System.Reflection.FieldInfo PlayerGhost = Field("_playerGhost");
        private static readonly System.Reflection.FieldInfo GameReady = Field("_isGameGhostReady");
        private static readonly System.Reflection.FieldInfo PlayerReady = Field("_isPlayerGhostReady");
        private static readonly System.Reflection.MethodInfo Load =
            AccessTools.Method(typeof(GameModeStateMachineTimeTrial), "LoadGhostContents");

        private static System.Reflection.FieldInfo Field(string name) =>
            AccessTools.Field(typeof(GameModeStateMachineTimeTrial), name);

        [HarmonyPatch(typeof(GameModeStateMachineTimeTrial), "LoadGhostContents")]
        private static class LoadPatch
        {
            private static bool Prefix(GameModeStateMachineTimeTrial __instance)
            {
                try
                {
                    var doc = Driven();
                    _loaded = Key(doc);
                    if (doc == null) return true;

                    var author = Read(AuthorFile(doc));
                    // Recorded under the host's name, which would dress the car in the stock level's unlock reward.
                    author.levelName = doc.Id;
                    // Validating: no personal best, or a slower run than it would never reach Save.
                    var personal = _onFinished != null ? default : Read(RecordFile(doc));

                    GameGhost.SetValue(__instance, author);
                    PlayerGhost.SetValue(__instance, personal);
                    GameReady.SetValue(__instance, true);
                    PlayerReady.SetValue(__instance, true);
                    return false;
                }
                catch (Exception e)
                {
                    LogOnce("load", $"[Records] loading the map's ghosts failed (logged once): {e}");
                    return true;
                }
            }
        }

        // Ghosts are only loaded when the time trial starts. The editor can rebuild the level later, and a validation
        // run replaces the personal best in memory: load again before the countdown sets up the ghost cars.
        [HarmonyPatch(typeof(GameModeStateMachineTimeTrial), nameof(GameModeStateMachineTimeTrial.UpdateState))]
        private static class ReloadPatch
        {
            private static void Prefix(GameModeStateMachineTimeTrial __instance, GameManager.GameState state, GameManager.GameState lastState)
            {
                if (state != GameManager.GameState.RaceCountdown ||
                    (lastState != GameManager.GameState.WaitingForPlayerToBeReady && lastState != GameManager.GameState.ResetPlayers))
                    return;
                try
                {
                    if (Key(Driven()) == _loaded) return;
                    // The stock load only assigns what it finds: clear first.
                    GameGhost.SetValue(__instance, default(PlayerGhostUtils.PlayerGhost));
                    PlayerGhost.SetValue(__instance, default(PlayerGhostUtils.PlayerGhost));
                    Load.Invoke(__instance, null);
                }
                catch (Exception e) { LogOnce("reload", $"[Records] reloading the ghosts failed (logged once): {e}"); }
            }
        }

        private static void LogOnce(string key, string message)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(message);
        }
    }
}
