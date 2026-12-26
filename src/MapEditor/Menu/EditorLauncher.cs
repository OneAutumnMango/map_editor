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
    /// A new map starts on the stock host level.
    /// </summary>
    public static class EditorLauncher
    {
        private enum Stage { Idle, WaitLobby, WaitRace, WaitEditor }

        private static Stage _stage;
        private static MapDocument _doc;   // null: a new map on the stock level
        private static Level _host;
        private static float _stageSince;
        private static bool _toldToJoin;
        private static string _lastReason;

        private const float LobbyTimeout = 30f, RaceTimeout = 60f, EditorTimeout = 15f, JoinHintAfter = 4f;

        /// <summary>True from <see cref="Launch"/> until the editor is open or the launch failed.</summary>
        public static bool Busy => _stage != Stage.Idle;

        /// <summary>The map being opened (null for a new map) while <see cref="Busy"/>.</summary>
        internal static MapDocument Doc => _doc;
        internal static Level Host => _host;

        /// <summary>Starts opening the editor; returns null, or why it can't start (nothing changed then).</summary>
        public static string Launch(MapEntry entry, Level host)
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
                _doc = entry != null ? MapFileRules.Snapshot(entry.Doc) : null;
                _host = host;
                InitLevelPatch.PendingMap = null; // the editor's override decides the build, not a level select pick
                GameManager.SetGameMode(GameModeType.TimeTrial);
                SetStage(Stage.WaitLobby);
                Plugin.Log.LogInfo($"[Launcher] opening the editor on '{host.name}' with {(_doc != null ? $"map '{_doc.Id}' ({entry.FilePath})" : "a new map")}");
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
            if (_stage == Stage.Idle) return;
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
            Reset();
        }

        private static void Fail(string why)
        {
            Plugin.Log.LogWarning($"[Launcher] could not open the editor: {why}{(_lastReason != null && _lastReason != why ? $" (last: {_lastReason})" : "")}");
            Toast.Show($"Couldn't open the map editor: {why}", 6);
            // The race is under way: disarm the build override, or round restarts keep building the launched map.
            if (_stage == Stage.WaitRace || _stage == Stage.WaitEditor) InitLevelPatch.ClearEditorMap();
            Reset();
        }

        private static void Reset()
        {
            _stage = Stage.Idle;
            _doc = null;
            _host = null;
            _lastReason = null;
        }
    }

    /// <summary>
    /// Runs before <see cref="InitLevelPatch"/>: while a launch is under way and its host level is the one being
    /// initialised, the editor's build override carries the launched map (or the stock level for a new map).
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
