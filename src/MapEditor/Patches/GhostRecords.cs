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
            _loaded = null; // the next countdown reloads, also for a second validation of the same layout
        }

        // The author ghost is written but its run is still on screen (results panel).
        private static bool _authorRunOnScreen;

        /// <summary>The next finished run is the author run.</summary>
        internal static bool AwaitingAuthorRun => _onFinished != null;

        /// <summary>An author run is awaited or not yet left: no cheats, restarts or forbidding.</summary>
        internal static bool Validating => AwaitingAuthorRun || _authorRunOnScreen;

        public static void CancelValidation()
        {
            _authorFile = _authorLayout = null;
            _onFinished = null;
            _authorRunOnScreen = false;
        }

        /// <summary>The document being driven, or null when no map is built (stock behaviour).</summary>
        internal static MapDocument Driven()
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
                else if (Key(doc) != _loaded)
                {
                    // The run was not raced against this map's record (the level was rebuilt mid-run).
                    Plugin.Log.LogInfo("[Records] the map changed during the run: not saved");
                    return notSaved;
                }
                else path = RecordFile(doc);
                if (path == null) return notSaved;

                var ghost = PlayerGhostUtils.CreateGhost(player, contents);
                var ms = (int)Math.Min(ghost.finishTime, int.MaxValue);
                // A validation slower than the author run still validates, but replaces nothing.
                if (onFinished != null && !AuthorRun.Beats(doc, ms))
                {
                    CancelValidation();
                    _authorRunOnScreen = true;
                    Finish(onFinished, ms);
                    return notSaved;
                }
                // The game compared with the ghost in memory: never replace a faster record on disk.
                var best = onFinished == null ? Read(path).finishTime : 0;
                if (best != 0 && best <= ghost.finishTime) return notSaved;
                MapFileRules.WriteAtomic(path, JsonUtility.ToJson(ghost));
                Plugin.Log.LogInfo($"[Records] saved {path} ({ghost.finishTime} ms)");
                if (onFinished != null)
                {
                    CancelValidation();
                    _authorRunOnScreen = true;
                    Finish(onFinished, ms);
                }
                else Promote(doc, ghost);
                return (true, ghost, path);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Records] saving the ghost failed: {e}");
                MapEditor.Editor.UI.Toast.Show("Could not save the ghost of this run (see LogOutput.log)", 6);
                return notSaved;
            }
        }

        private static void Finish(Action<int> onFinished, int ms)
        {
            try { onFinished(ms); }
            catch (Exception e) { Plugin.Log.LogError($"[Records] handling the validation run failed: {e}"); }
        }

        /// <summary>
        /// A run faster than the author run of an own map becomes the author run. Package maps keep their author's.
        /// </summary>
        private static void Promote(MapDocument doc, PlayerGhostUtils.PlayerGhost ghost)
        {
            try
            {
                var ms = (int)Math.Min(ghost.finishTime, int.MaxValue);
                var repo = MapRepository.Instance;
                if (ms <= 0 || repo == null || !repo.TryGet(doc.Id, out var entry) || !entry.FromUserFolder || entry.IsAutosave) return;
                if (!AuthorRun.Promote(entry.FilePath, doc, ms, JsonUtility.ToJson(ghost))) return;
                doc.AuthorTimeMs = ms;
                doc.AuthorLayout = LayoutHash.Of(doc);
                _loaded = null; // the next countdown races the new ghost
                Plugin.Log.LogInfo($"[Records] new author time of '{doc.Id}': {ms} ms");
                MapEditor.Editor.UI.Toast.Show($"New author time {Medals.Format(ms)}", 6);
                Plugin.Instance.StartCoroutine(RescanNextFrame()); // the caller is inside a game state change
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Records] setting the author time of '{doc?.Id}' failed: {e}");
            }
        }

        private static System.Collections.IEnumerator RescanNextFrame()
        {
            yield return null;
            try { Plugin.Instance.Rescan("new author time"); }
            catch (Exception e) { Plugin.Log.LogError($"[Records] rescan after the new author time failed: {e}"); }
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
                var custom = false;
                try
                {
                    _loaded = null;
                    custom = InitLevelPatch.BuiltDoc != null;
                    if (!custom) return true;
                    // No ghost until the map's files are read: a failure must not leave the stock ones.
                    GameGhost.SetValue(__instance, default(PlayerGhostUtils.PlayerGhost));
                    PlayerGhost.SetValue(__instance, default(PlayerGhostUtils.PlayerGhost));
                    GameReady.SetValue(__instance, true);
                    PlayerReady.SetValue(__instance, true);

                    var doc = Driven();
                    var record = Read(RecordFile(doc));
                    // A record from before it was faster than the author run.
                    if (_onFinished == null && record.ghostContents != null) Promote(doc, record);
                    _loaded = Key(doc);
                    var author = Read(AuthorFile(doc));
                    // Recorded under the host's name, which would dress the car in the stock level's unlock reward.
                    author.levelName = doc.Id;
                    GameGhost.SetValue(__instance, author);
                    // Validating: no personal best, or a slower run than it would never reach Save.
                    if (_onFinished == null) PlayerGhost.SetValue(__instance, record);
                    return false;
                }
                catch (Exception e)
                {
                    LogOnce("load", $"[Records] loading the map's ghosts failed (logged once): {e}");
                    // Without the fields the time trial would wait forever on a skipped load.
                    return !custom || GameGhost == null || PlayerGhost == null || GameReady == null || PlayerReady == null;
                }
            }
        }

        private static readonly System.Reflection.FieldInfo UsedRewindSpot = Field("_hasUsedRewindSpot");

        // Every finish, not only the personal bests that reach Save. A rewound or test-driven run earns nothing.
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.FinishRace))]
        private static class MedalPatch
        {
            private static void Prefix(PlayerData __instance, out bool __state) => __state = __instance.finishedRace.Value;

            private static void Postfix(PlayerData __instance, bool __state)
            {
                try
                {
                    // Not finished by this call (a missed checkpoint returns early).
                    if (__state || !__instance.finishedRace.Value || !__instance.IsOwner || Validating) return;
                    var gm = GameManager.instance;
                    var sm = gm && gm.currentGameMode ? gm.currentGameMode.stateMachine as GameModeStateMachineTimeTrial : null;
                    var doc = Driven();
                    if (sm == null || doc == null || (bool)UsedRewindSpot.GetValue(sm) || !Medals.HasAuthorTime(doc)) return;
                    var ms = __instance.finishedRaceTime.Value - __instance.startedRaceTimeMs.Value;
                    var text = Medals.Describe((int)Math.Min(ms, int.MaxValue), doc.AuthorTimeMs);
                    if (text != null) MapEditor.Editor.UI.Toast.Show(text, 6);
                }
                catch (Exception e) { LogOnce("medal", $"[Records] the medal toast failed (logged once): {e}"); }
            }
        }

        // Leaving the race ends a validation: a later run must not be taken as the author run.
        [HarmonyPatch(typeof(GameModeStateMachineTimeTrial), nameof(GameModeStateMachineTimeTrial.CleanUp))]
        private static class CleanUpPatch
        {
            private static void Postfix()
            {
                CancelValidation();
                _loaded = null;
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
                _authorRunOnScreen = false; // the next round starts: the author run is left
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
