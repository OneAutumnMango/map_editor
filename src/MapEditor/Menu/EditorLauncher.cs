using System;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Catalog;
using MapEditor.Editor;
using MapEditor.Editor.UI;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Patches;
using Menus;
using Unity.Netcode;
using UnityEngine;
using GameModeType = Game.GameMode.GameMode.GameModeType;

namespace MapEditor.Menu
{
    /// <summary>
    /// The only way into the editor: the main menu's Map Editor screen calls <see cref="Launch"/>, which starts a solo
    /// (local host) Time Trial, starts the race on the map's host level straight from the lobby, builds the map there
    /// (the editor's build override, set in <see cref="LaunchInitLevelPatch"/>) and opens the editor once the race runs.
    /// A new map starts with no pieces on the chosen host level.
    /// </summary>
    public static class EditorLauncher
    {
        private enum Stage { Idle, WaitLobby, WaitRace, WaitEditor }

        private static Stage _stage;
        private static MapDocument _doc;
        private static string _file;       // the file the map may be saved over; null for a new map
        private static bool _dirty;        // the document carries unsaved changes (a relaunch or a recovery)
        private static string _autosave;   // the autosave the session takes over
        private static (MapDocument doc, string file, bool dirty, Level host, string autosave)? _pending; // Relaunch, waiting for the main menu
        private static float _pendingSince;
        private static Level _host;
        private static float _stageSince;
        private static bool _toldToJoin;
        private static string _lastReason;

        private const float LobbyTimeout = 30f, RaceTimeout = 60f, EditorTimeout = 15f, JoinHintAfter = 4f, ReturnTimeout = 30f;

        /// <summary>True from <see cref="Launch"/> or <see cref="Relaunch"/> until the editor is open or the launch failed.</summary>
        public static bool Busy => _stage != Stage.Idle || _pending != null;

        /// <summary>The map being opened while a launch is under way.</summary>
        internal static MapDocument Doc => _doc;
        internal static Level Host => _host;

        /// <summary>Starts opening the editor; returns null, or why it can't start (nothing changed then).</summary>
        public static string Launch(MapEntry entry, Level host) => entry != null && entry.IsAutosave
            ? Launch(entry.Doc, entry.OriginPath, true, host, entry.FilePath)
            : Launch(entry?.Doc, entry?.FilePath, false, host);

        /// <summary>
        /// Opens <paramref name="doc"/> (null: a new empty map) on <paramref name="host"/>. The editor session then
        /// saves over <paramref name="file"/> and starts unsaved when <paramref name="dirty"/>;
        /// <paramref name="autosave"/> is the autosave file it takes over.
        /// </summary>
        public static string Launch(MapDocument doc, string file, bool dirty, Level host, string autosave = null)
        {
            if (Busy) return "the editor is already starting";
            if (host == null) return "the map's level was not found";
            var cat = PieceCatalog.Instance;
            if (!cat.IsReady || cat.Count == 0) return "the piece catalog is still being built, try again in a few seconds";
            var nm = NetworkManager.Singleton;
            if (nm == null) return "the game's network manager is missing";
            if (nm.IsListening) return "a session is already running";
            var hostLocal = AccessTools.Method(typeof(MainMenu), "HostLocalGame");
            if (hostLocal == null) return "MainMenu.HostLocalGame was not found (game update?)";

            try
            {
                _doc = doc != null ? MapFileRules.Snapshot(doc) : MapFileRules.NewEmpty(host.name, Application.buildGUID);
                _file = file;
                _dirty = dirty;
                _autosave = autosave;
                _host = host;
                InitLevelPatch.PendingMap = null; // the editor's override decides the build, not a level select pick
                GameManager.SetGameMode(GameModeType.TimeTrial);
                SetStage(Stage.WaitLobby);
                Plugin.Log.LogInfo($"[Launcher] opening the editor on '{host.name}' with {(doc != null ? $"map '{_doc.Id}' ({file ?? "not saved"})" : "a new map")}");
                hostLocal.Invoke(null, null);
                // StartHost is synchronous: not listening now means it failed.
                if (!NetworkManager.Singleton.IsListening)
                {
                    Plugin.Log.LogWarning("[Launcher] the solo session could not start");
                    Reset();
                    return "the solo session could not start";
                }
            }
            catch (Exception e)
            {
                // No toast here: the caller shows the returned reason.
                var cause = e.InnerException ?? e;
                Plugin.Log.LogWarning($"[Launcher] could not start the solo session: {cause}");
                Reset();
                return $"starting the solo session failed ({cause.Message})";
            }
            return null;
        }

        /// <summary>
        /// Leaves the open editor for the main menu and launches <paramref name="doc"/> again on <paramref name="host"/>
        /// (a level cannot be swapped in place). Returns null, or why it can't (nothing changed then).
        /// </summary>
        public static string Relaunch(MapDocument doc, string file, bool dirty, Level host, string autosave)
        {
            if (Busy) return "the editor is already starting";
            if (host == null) return "the map's level was not found";
            var ctrl = EditorController.Instance;
            if (!ctrl || ctrl.Mode != EditorMode.Editing) return "the editor is not in editing mode";
            // The game drops a transition started during another one: the main menu would never load.
            if (Transitioning()) return "the screen is still changing, try again in a moment";
            _pending = (doc, file, dirty, host, autosave);
            _pendingSince = Time.unscaledTime;
            ctrl.ExitToMainMenu(skipConfirm: true);
            return null;
        }

        /// <summary>True while the game's screen transition runs (or its menu is missing).</summary>
        private static bool Transitioning()
        {
            var gm = GameManager.instance;
            return !gm || !gm.inGameMenu || gm.inGameMenu.IsTransitioning;
        }

        // Launches the pending relaunch once the main menu is up, the old session has stopped and the transition is
        // over: starting the host during it drops the game's own transition to the lobby.
        private static void TickPending()
        {
            try
            {
                var nm = NetworkManager.Singleton;
                if (!MainMenu.instance || nm == null || nm.IsListening || Transitioning())
                {
                    if (Time.unscaledTime - _pendingSince > ReturnTimeout) FailRelaunch("the main menu was not reached");
                    return;
                }
                var p = _pending.Value;
                _pending = null;
                var reason = Launch(p.doc, p.file, p.dirty, p.host, p.autosave);
                if (reason != null) FailRelaunch(reason);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Launcher] relaunch failed: {e}");
                FailRelaunch(e.Message);
            }
        }

        private static void FailRelaunch(string why)
        {
            _pending = null;
            Plugin.Log.LogWarning($"[Launcher] could not change the scenery: {why}");
            Toast.Show($"Couldn't change the scenery: {why}. Your changes were not saved", 6);
        }

        /// <summary>
        /// True when every local player is initialised and has bound inputs. A local player without inputs gets the
        /// device it already has, or the keyboard or gamepad used last, bound the way the lobby binds it on a button press.
        /// </summary>
        private static bool LocalPlayersReady(System.Collections.Generic.List<Player.PlayerData> players)
        {
            bool anyLocal = false;
            foreach (var p in players)
            {
                if (!p || p.type != Player.PlayerData.PlayerType.Local) continue;
                anyLocal = true;
                if (p.isInit == null || !p.isInit.Value) return false;
                if (p.inputs != null && p.boundInputs) continue;
                var device = p.device ?? LastUsedDevice();
                if (device == null) return false;
                p.InitInputs(device);
                if (!LobbyMenu.instance || p.inputs == null) return false;
                LobbyMenu.instance.BindInputs(p);
                Plugin.Log.LogInfo($"[Launcher] bound player {p.LocalIndex} to '{device.name}'");
                if (p.inputs == null || !p.boundInputs) return false;
            }
            return anyLocal;
        }

        private static UnityEngine.InputSystem.InputDevice LastUsedDevice()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (pad != null && (kb == null || pad.lastUpdateTime > kb.lastUpdateTime)) return pad;
            return kb;
        }

        /// <summary>Called every frame by the plugin.</summary>
        public static void Tick()
        {
            if (_stage == Stage.Idle)
            {
                if (_pending != null) TickPending();
                return;
            }
            try
            {
                float waited = Time.unscaledTime - _stageSince;
                var gm = GameManager.instance;
                var nm = NetworkManager.Singleton;
                if (nm == null || !nm.IsListening) { Fail("the session stopped"); return; }
                if (MainMenu.instance && _stage != Stage.WaitLobby) { Fail("back at the main menu"); return; }

                switch (_stage)
                {
                    case Stage.WaitLobby:
                        if (waited > LobbyTimeout) { Fail("the lobby did not open"); return; }
                        if (!gm || !LobbyMenu.instance || !gm.networkVariables || gm.inGameMenu == null || gm.inGameMenu.IsTransitioning) return;
                        if (gm.networkVariables.state.Value != GameManager.GameState.InMenu) return;
                        var players = GameManager.Players;
                        if (players == null || players.Count == 0)
                        {
                            if (!_toldToJoin && waited > JoinHintAfter)
                            {
                                _toldToJoin = true;
                                Toast.Show("Press a button to join: the editor opens as soon as you have joined", 6);
                            }
                            return;
                        }
                        // A local player exists right after StartHost, but its inputs are only made when a button is
                        // pressed in the lobby; starting before that crashes the car spawn (BindToNetworkPlayer).
                        if (!LocalPlayersReady(players)) return;
                        GameManager.SelectLevel(_host);
                        GameManager.StartGame();
                        SetStage(Stage.WaitRace);
                        Plugin.Log.LogInfo($"[Launcher] race started on '{_host.name}'");
                        break;

                    case Stage.WaitRace:
                        if (waited > RaceTimeout) { Fail("the race did not start"); return; }
                        if (!gm || !gm.networkVariables || gm.networkVariables.state.Value != GameManager.GameState.Racing) return;
                        SetStage(Stage.WaitEditor);
                        break;

                    case Stage.WaitEditor:
                        var ctrl = EditorController.Instance;
                        if (!ctrl) { Fail("the editor is missing"); return; }
                        if (ctrl.Mode != EditorMode.Off) { Done(); return; }
                        if (ctrl.TryEnter(out var reason)) { Done(); return; }
                        _lastReason = reason;
                        if (waited > EditorTimeout) Fail(reason);
                        break;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Launcher] {e}");
                Fail(e.Message);
            }
        }

        private static void SetStage(Stage s)
        {
            _stage = s;
            _stageSince = Time.unscaledTime;
            _toldToJoin = false;
        }

        private static void Done()
        {
            Plugin.Log.LogInfo($"[Launcher] editor open on '{_host?.name}'");
            var ctrl = EditorController.Instance;
            // Only a session made from the launched document may take its file: after a failed build the editor holds
            // a blank map, and saving that over the file would lose it.
            if (ctrl && ctrl.Session != null && ReferenceEquals(InitLevelPatch.BuiltDoc, _doc))
            {
                ctrl.SessionFile = _file;
                if (_dirty) ctrl.Session.MarkDirty();
                ctrl.Files.Adopt(ctrl.Session, _autosave);
            }
            else
            {
                Plugin.Log.LogWarning($"[Launcher] map '{_doc?.Id}' was not built: the editor does not hold it");
                Toast.Show($"The map could not be built (see LogOutput.log){(_dirty ? ". Your changes were not saved" : "")}", 6);
            }
            Reset();
        }

        private static void Fail(string why)
        {
            Plugin.Log.LogWarning($"[Launcher] could not open the editor: {why}{(_lastReason != null && _lastReason != why ? $" (last: {_lastReason})" : "")}");
            Toast.Show($"Couldn't open the map editor: {why}{(_dirty ? ". Your changes were not saved" : "")}", 6);
            // The race is under way: disarm the build override, or round restarts keep building the launched map.
            if (_stage == Stage.WaitRace || _stage == Stage.WaitEditor) InitLevelPatch.ClearEditorMap();
            Reset();
        }

        private static void Reset()
        {
            _stage = Stage.Idle;
            _doc = null;
            _file = null;
            _dirty = false;
            _autosave = null;
            _host = null;
            _lastReason = null;
        }
    }

    /// <summary>
    /// Runs before <see cref="InitLevelPatch"/>: while a launch is under way and its host level is the one being
    /// initialised, the editor's build override carries the launched map.
    /// </summary>
    [HarmonyPatch(typeof(LevelManager), nameof(LevelManager.InitLevel))]
    internal static class LaunchInitLevelPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            try
            {
                if (!EditorLauncher.Busy || EditorLauncher.Host == null) return;
                var def = UnityEngine.Object.FindObjectOfType<LevelDefinition>();
                if (def == null || !InitLevelPatch.IsHostLevel(EditorLauncher.Host.name, def)) return;
                InitLevelPatch.SetEditorMap(EditorLauncher.Doc);
            }
            catch (Exception e) { Plugin.Log.LogError($"[Launcher] InitLevel hook failed: {e}"); }
        }
    }
}
