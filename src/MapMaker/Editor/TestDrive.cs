using System;
using System.Collections.Generic;
using Game;
using Game.Levels;
using HarmonyLib;
using MapMaker.Building;
using MapMaker.Discovery;
using MapMaker.Format;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using MapMaker.Patches;
using Player;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapMaker.Editor
{
    /// <summary>
    /// Test drive (spike §6): rebuilds the level in place from a snapshot of the edited document (the bytes a save
    /// would write), resets the race objects, and drops the car at the cursor or the Start marker with input and
    /// camera given back. The test-drive key returns to Editing; the live scene follows the new
    /// map root through <see cref="InitLevelPatch.Rebuilt"/>. Never uses <c>SceneManager.StartLevel</c>, which would
    /// spawn new cars.
    /// </summary>
    public sealed class TestDrive
    {
        /// <summary>From here, the car is dropped this far off the face looked at (or above the cursor).</summary>
        public const float CursorLift = 1f;

        private readonly EditorController _ctrl;
        private readonly GameRecap _recap = new GameRecap();
        private Vector3 _origin;      // where this drive began: R goes back here on a map with no Start marker
        private Quaternion _originRot;
        private bool _originOnMagnet;

        public TestDrive(EditorController ctrl) { _ctrl = ctrl; }

        /// <summary>A test drive is on (read from the editor's mode, so it cannot stay set after the editor closes).</summary>
        public static bool Running => EditorController.Instance && EditorController.Instance.Mode == EditorMode.TestDrive;

        /// <summary>A test-drive run is recorded (the replay shows it while editing).</summary>
        public bool HasReplay => _recap.HasRun;

        /// <summary>
        /// Starts a test drive from the cursor (<paramref name="fromCursor"/>) or the Start marker (the cursor too
        /// while there is none). The markers are optional here: only Validate needs both. Refuses with a toast when
        /// the map cannot be built (no pieces, another host level).
        /// </summary>
        public void Start(bool fromCursor)
        {
            var c = _ctrl;
            if (c.Mode != EditorMode.Editing || c.Session == null || !c.Player) return;
            var doc = c.Session.Doc;

            MapDocument snap = null;
            string refuse = FinishedRunReason(c.Player) ?? CheckMap(doc, needMarkers: false, out snap);
            if (refuse != null)
            {
                UI.Toast.Show($"Can't test drive: {refuse}", 5);
                return;
            }

            // The previous run's replay goes: each test drive shows its own run.
            _recap.Clear();

            // Where the car goes: the cursor (yaw only, a little above) or the Start marker.
            Vector3 pos;
            Quaternion rot;
            bool onMagnet = false;
            var cursor = c.Placement;
            if (snap.Markers.Start == null) fromCursor = true;
            // From here: on whatever the screen centre looks at, facing the camera's way; the cursor if it sees nothing.
            if (fromCursor && cursor != null && cursor.SightHit(out var hit, out var normal, out var look, out var surface))
            {
                var fwd = Vector3.ProjectOnPlane(look, Vector3.up);
                rot = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
                pos = hit + normal * CursorLift; // off the face, so a wall hit does not put the car inside it
                onMagnet = MagnetPatch.IsMagnet(surface); // asked before the build, which can replace the surfaces
                if (onMagnet)
                {
                    rot = OnFace(look, normal);
                    // The magnet is looked for no farther than the car's ground ray: halfway between that and touching.
                    var car = c.Player.controller;
                    pos = hit + normal * Mathf.Min(CursorLift, (car.SphereRadius + car.floorRaycastDistance) / 2f);
                }
            }
            else if (fromCursor && cursor != null)
            {
                var fwd = Vector3.ProjectOnPlane(cursor.Rotation * Vector3.forward, Vector3.up);
                rot = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
                pos = cursor.Position + Vector3.up * CursorLift;
            }
            else
            {
                pos = HostLevelAdapter.ToVec(snap.Markers.Start.Pos);
                rot = HostLevelAdapter.ToQuat(snap.Markers.Start.Rot);
            }

            if (!Build(snap))
            {
                UI.Toast.Show("Test drive: the map could not be built (see LogOutput.log); back to the editor", 6);
                c.ResumeEditing();
                return;
            }

            ResetRaceObjects();
            MarkRunForbidden();
            _origin = pos;
            _originRot = rot;
            _originOnMagnet = onMagnet;
            PlaceCar(c.Player, pos, rot, onMagnet);
            _recap.BeginCapture(c.Player);
            UI.Toast.Show($"Test drive from {(fromCursor ? "here" : "the start")}: press {Plugin.EditorTestDriveKey.Value} to return to the editor", 5);
            Plugin.Log.LogInfo($"[Editor] test drive of '{snap.Id}' ({snap.Pieces.Count} pieces) from {(fromCursor ? "the cursor" : "the start")} at {pos}");
        }

        /// <summary>
        /// The author run (Map panel's Validate): builds as a test drive does, then restarts the round through the
        /// game's death path for a fresh countdown. The run is not marked forbidden and has no cheats; finishing it
        /// writes the author ghost, sets the map's author time and saves. The test-drive key cancels.
        /// </summary>
        public bool Validate(out string refusal)
        {
            var c = _ctrl;
            MapDocument snap = null;
            if (c.Mode != EditorMode.Editing || c.Session == null || !c.Player) refusal = "the editor is not editing";
            else refusal = FinishedRunReason(c.Player) ?? RaceReason(c.Player) ?? CheckMap(c.Session.Doc, needMarkers: true, out snap) ?? UnsavedReason();
            if (refusal != null) return false;

            _recap.Clear();
            var session = c.Session;
            var doc = session.Doc;
            if (!Build(snap))
            {
                c.ResumeEditing();
                refusal = "the map could not be built (see LogOutput.log)";
                return false;
            }
            try
            {
                ResetRaceObjects();
                // A rewind spot set before would turn the game's reset into a rewind, which forbids the run.
                TimeTrial()?.ToggleRewindSpot(c.Player, false);
                PlaceCar(c.Player, HostLevelAdapter.ToVec(snap.Markers.Start.Pos), HostLevelAdapter.ToQuat(snap.Markers.Start.Rot));
                GhostRecords.BeginValidation(doc, c.SessionFile, ms => Validated(session, ms));
                c.Player.Die(bypassLives: true);
                if (!c.Player.isDead.Value) throw new InvalidOperationException("the round could not be restarted");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] starting validation failed: {e}");
                GhostRecords.CancelValidation();
                c.ResumeEditing();
                refusal = e.Message;
                return false;
            }
            _recap.BeginCapture(c.Player);
            UI.Toast.Show($"Validating: drive from the start to the finish. {Plugin.EditorTestDriveKey.Value} cancels", 5);
            Plugin.Log.LogInfo($"[Editor] validating '{doc.Id}'");
            return true;
        }

        // Runs inside the game's ScoreBoard state: the save (with its rescan) waits for the next editor frame.
        private void Validated(EditSession session, int ms)
        {
            if (!ReferenceEquals(_ctrl.Session, session)) return; // another map is open: the time is not its own
            var doc = session.Doc;
            if (!AuthorRun.Beats(doc, ms))
            {
                UI.Toast.Show($"Validated in {Medals.Format(ms)}; the author time stays {Medals.Format(doc.AuthorTimeMs)}", 8);
                return;
            }
            doc.AuthorTimeMs = ms;
            doc.AuthorLayout = LayoutHash.Of(doc);
            session.MarkDirty(); // if the save fails, New / Load / Exit still ask before dropping the time
            _ctrl.Defer("Saving the author time", () =>
            {
                if (!ReferenceEquals(_ctrl.Session, session)) return;
                bool saved = _ctrl.Files.Save(saveAs: false, validated: true);
                UI.Toast.Show(saved ? $"Validated: author time {Medals.Format(ms)}"
                    : $"Author time {Medals.Format(ms)}, but the map was not saved: go back to the editor and press Save", 8);
            });
        }

        /// <summary>Why the map cannot be driven, or null with the snapshot to build.</summary>
        private string CheckMap(MapDocument doc, bool needMarkers, out MapDocument snap)
        {
            snap = null;
            if (doc.Pieces.Count == 0) return "place at least one piece first";
            if (needMarkers && (doc.Markers?.Start == null || doc.Markers.Finish == null))
                return "set the Start and Finish markers first (press Start / Finish in the Map panel); validating needs both";
            if (!InitLevelPatch.IsHostLevel(doc.Host, LiveScene.LevelDef())) return $"the map is for level '{doc.Host}', not this one";
            _ctrl.Placement?.FinishDrag(); // a sphere drag in progress is committed before the snapshot
            try
            {
                snap = MapFileRules.Snapshot(doc);
                foreach (var issue in MapValidator.Validate(snap).Issues)
                    if (issue.IsError && (needMarkers || (issue.Path != "markers.start" && issue.Path != "markers.finish")))
                        return $"{issue.Path}: {issue.Message}";
            }
            catch (MapFormatException e) { return e.Message; }
            return null;
        }

        // The restart is a death in a time trial's Racing state (PlayerData.Die does nothing otherwise).
        private static string RaceReason(Player.PlayerData player)
        {
            if (TimeTrial() == null) return "validating needs a Time Trial race";
            if (GameManager.instance.networkVariables.state.Value != GameManager.GameState.Racing) return "wait for the countdown to finish";
            return player.isDead.Value ? "the car is dead (wait for the respawn)" : null;
        }

        // The author time is saved into the map's own file, and the author ghost goes next to it.
        private string UnsavedReason()
        {
            var s = _ctrl.Session;
            var file = _ctrl.SessionFile;
            if (s.Dirty || file == null || !System.IO.File.Exists(file)) return "save first";
            var repo = MapRepository.Instance;
            if (repo == null || !repo.TryGet(s.Doc.Id, out var entry) || !MapFileRules.SamePath(entry.FilePath, file)) return "save first";
            return MapFileRules.CheckSaveTarget(s.Doc.Id, MapRepository.UserMapsDir, file, _ => file, System.IO.File.Exists, out var target) != null
                || !MapFileRules.SamePath(target, file) ? "this map is not in your maps folder: use Save As first" : null;
        }

        private static Game.GameMode.GameModeStateMachineTimeTrial TimeTrial()
        {
            var gm = GameManager.instance;
            return gm && gm.networkVariables && gm.currentGameMode ? gm.currentGameMode.stateMachine as Game.GameMode.GameModeStateMachineTimeTrial : null;
        }

        // Leaves Editing and rebuilds the level with the snapshot. False: the level is stock again (the log says why).
        private bool Build(MapDocument snap)
        {
            _ctrl.SuspendForTestDrive();
            InitLevelPatch.SetEditorMap(snap);
            try
            {
                LevelManager.InitLevel(); // prefix: UndoLast + Build(snap); then Init; postfix: live scene re-attach
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] test drive rebuild failed: {e}");
            }
            if (ReferenceEquals(InitLevelPatch.BuiltDoc, snap)) return true;
            InitLevelPatch.SetEditorMap(null);
            return false;
        }

        /// <summary>
        /// R while test driving: the car goes back to the Start marker (without one, to where the drive began) with the race objects, checkpoints, timer and
        /// replay as a fresh test drive from the start has them. The level is not rebuilt.
        /// </summary>
        public void Restart()
        {
            if (GhostRecords.Validating) return;
            var c = _ctrl;
            var start = c.Session?.Doc.Markers?.Start;
            string refuse = c.Mode != EditorMode.TestDrive || !c.Player ? "not test driving" : FinishedRunReason(c.Player);
            if (refuse != null)
            {
                UI.Toast.Show($"Can't restart: {refuse}", 5);
                return;
            }
            ResetRaceObjects();
            Try("ResetObstacles", ResetObstacles);
            Try("ClearCheckpoints", c.Player.ClearCheckpoints); // Start gets this from the level rebuild
            Try("Timer.Reset", () => GameManager.instance.Timer.Reset());
            MarkRunForbidden();
            if (start != null) PlaceCar(c.Player, HostLevelAdapter.ToVec(start.Pos), HostLevelAdapter.ToQuat(start.Rot));
            else PlaceCar(c.Player, _origin, _originRot, _originOnMagnet);
            _recap.BeginCapture(c.Player); // forgets the aborted run
            UI.Toast.Show("Restarted at the start", 2);
        }

        /// <summary>Back to Editing (test-drive key while driving).</summary>
        public void Stop()
        {
            if (_ctrl.Mode != EditorMode.TestDrive) return;
            bool cancelled = GhostRecords.AwaitingAuthorRun;
            GhostRecords.CancelValidation();
            _recap.EndCapture(_ctrl.Player);
            Try("close the results", CloseResults);
            _ctrl.ResumeEditing();
            if (_ctrl.Mode != EditorMode.Editing) return;
            if (_recap.Show(_ctrl.Player))
                UI.Toast.Show($"Replay of your run: the ghost car loops it. Press {ResetGhostsKey()} to restart it near the cursor, Backspace clears it", 6);
            else if (!_recap.HasRun)
                UI.Toast.Show("No replay: the car did not record a run (drive after the countdown)", 4);
            if (cancelled) UI.Toast.Show("Validation cancelled", 4);
        }

        /// <summary>
        /// The editor's screen has no Close for the time trial's results panel, and the game waits for it: press it, as
        /// the panel's own button does (GameManager.cs:3004-3012).
        /// </summary>
        private static void CloseResults()
        {
            var gm = GameManager.instance;
            if (gm && gm.IsServer && gm.inGameMenu && gm.inGameMenu.isGameEnding && TimeTrial() != null)
                gm.networkVariables.skipMenu.Value = true;
        }

        /// <summary>
        /// The game's ResetGhosts (X / R3, the ObstaclePlacement map): restarts the replay ghost from the recorded
        /// point nearest <paramref name="position"/>, as an obstacle does with its own position (Obstacle.cs:2214-2220).
        /// </summary>
        public void ResetGhosts(Vector3 position)
        {
            if (!_recap.HasRun) { UI.Toast.Show("Test drive first", 2); return; }
            try
            {
                if (!_recap.Shown) _recap.Show(_ctrl.Player);
                if (!_recap.ResetGhosts(position)) UI.Toast.Show("Replay: no recorded point near the cursor", 2);
            }
            catch (Exception e)
            {
                if (Logged.Add("resetGhosts")) Plugin.Log.LogWarning($"[Editor] ResetGhosts failed (logged once): {e.Message}");
            }
        }

        /// <summary>
        /// Every Editing frame: the replay is always on while a run exists. It uses a private display the game's
        /// HideAllPlayerRacingPositions cannot reach; if it is gone anyway it is shown again.
        /// </summary>
        public void EditTick() => _recap.EnsureShown(_ctrl.Player);

        private string ResetGhostsKey()
        {
            try
            {
                var a = _ctrl.Input.FindPlacementAction("ResetGhosts");
                if (a != null)
                    foreach (var ctl in a.controls)
                        if (ctl != null && ctl.device is UnityEngine.InputSystem.Keyboard) return ctl.displayName;
            }
            catch { }
            return "X";
        }

        /// <summary>Every TestDrive frame: copies the game's run recording.</summary>
        public void Tick()
        {
            // Editor input is detached while driving, so the keys are read raw, as R is.
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && !_ctrl.Input.UiHasTextFocus && !Menus.SettingsMenu.IsOpen)
            {
                if (kb.iKey.wasPressedThisFrame) ToggleInfiniteJumps();
                if (kb.oKey.wasPressedThisFrame) ToggleInfiniteDashes();
                if (kb.pKey.wasPressedThisFrame) ToggleMagmaImmunity();
            }
            _recap.Tick(_ctrl.Player);
            if (GhostRecords.Validating) return;
            TopUpDashes();
            KeepRunForbidden();
        }

        /// <summary>I, or the strip's button.</summary>
        public static void ToggleInfiniteJumps() => Toggle(Plugin.TestDriveInfiniteJumps, "Infinite jumps");

        /// <summary>O, or the strip's button.</summary>
        public static void ToggleInfiniteDashes() => Toggle(Plugin.TestDriveInfiniteDashes, "Infinite dashes");

        /// <summary>P, or the strip's button.</summary>
        public static void ToggleMagmaImmunity() => Toggle(Plugin.TestDriveMagmaImmunity, "Magma immunity");

        private static void Toggle(BepInEx.Configuration.ConfigEntry<bool> entry, string name)
        {
            if (GhostRecords.Validating) return;
            entry.Value = !entry.Value;
            UI.Toast.Show($"{name} {(entry.Value ? "on" : "off")}", 2);
        }

        // Only the two fields a dash reads. Not ResetDashCount: it also drops a dash press not yet simulated.
        private void TopUpDashes()
        {
            if (!Plugin.TestDriveInfiniteDashes.Value || !_ctrl.Player || !_ctrl.Player.controller) return;
            var car = _ctrl.Player.controller;
            car.boostPhase = 0;
            car.CanBoost = true;
        }

        /// <summary>
        /// Every TestDrive LateUpdate: the timer stays shown as forbidden. RaceCountdown sets it valid again every
        /// countdown frame (GameModeStateMachineTimeTrial.cs:118), e.g. after a finished test-drive run resets.
        /// </summary>
        public void LateTick()
        {
            if (GhostRecords.Validating) return;
            try
            {
                var gm = GameManager.instance;
                if (gm && gm.inGameMenu && gm.inGameMenu.timerMenu) gm.inGameMenu.timerMenu.SetForbidden(forbidden: true);
            }
            catch (Exception e)
            {
                if (Logged.Add("keepTimerForbidden")) Plugin.Log.LogWarning($"[Editor] test drive: keeping the timer forbidden failed (logged once): {e.Message}");
            }
        }

        // The time trial clears _hasUsedRewindSpot when a new countdown starts (GameModeStateMachineTimeTrial.cs:125-129),
        // e.g. after a finished test-drive run resets: keep it set for as long as the test drive lasts.
        private static void KeepRunForbidden()
        {
            try
            {
                var gm = GameManager.instance;
                var sm = gm && gm.currentGameMode ? gm.currentGameMode.stateMachine as Game.GameMode.GameModeStateMachineTimeTrial : null;
                if (sm == null || UsedRewindSpot == null) return;
                if (!(bool)UsedRewindSpot.GetValue(sm)) UsedRewindSpot.SetValue(sm, true);
            }
            catch (Exception e)
            {
                if (Logged.Add("keepForbidden")) Plugin.Log.LogWarning($"[Editor] test drive: keeping the run marked failed (logged once): {e.Message}");
            }
        }

        /// <summary>Backspace / the map panel's Clear replay button (action name kept: <c>EditorUiActions.ClearTrail</c>).</summary>
        public void ClearTrail()
        {
            bool had = _recap.HasRun;
            _recap.Clear();
            UI.Toast.Show(had ? "Replay cleared" : "No replay to clear", 2);
        }

        /// <summary>
        /// Hides and forgets the replay: the level is going away, another map is loaded (New/Load), or the editor
        /// closes (the replay must never stay up in a normal race).
        /// </summary>
        internal void ForgetTrail() => _recap.Clear();

        /// <summary>
        /// The run has ended (the car crossed the finish, or the game is in its ScoreBoard / reset states): the game
        /// waits for its results panel's Close, and a teleported car cannot drive (the timer is stopped and car
        /// control is off, GameModeStateMachineTimeTrial.cs:163-171). A test drive is refused until the round restarts.
        /// </summary>
        private static string FinishedRunReason(Player.PlayerData player)
        {
            try
            {
                var gm = GameManager.instance;
                var state = gm && gm.networkVariables ? gm.networkVariables.state.Value : GameManager.GameState.Racing;
                bool finished = player && player.finishedRace.Value;
                if (finished || state == GameManager.GameState.ScoreBoard || state == GameManager.GameState.ResetPlayers)
                    return "the run has finished: close the results (Close), then test drive again";
            }
            catch (Exception e)
            {
                if (Logged.Add("finishedCheck")) Plugin.Log.LogWarning($"[Editor] test drive: reading the race state failed (logged once): {e.Message}");
            }
            return null;
        }

        private static readonly System.Reflection.FieldInfo UsedRewindSpot =
            AccessTools.Field(typeof(Game.GameMode.GameModeStateMachineTimeTrial), "_hasUsedRewindSpot");

        /// <summary>
        /// Marks the run as not a clean run, exactly as the time trial's rewind does (HandlePlayerReset,
        /// GameModeStateMachineTimeTrial.cs:445-458): timer stopped, timer shown as forbidden, and
        /// <c>_hasUsedRewindSpot</c> set. At the finish the ScoreBoard then saves no ghost, fires no Steam event and
        /// skips the results panel, going straight to ResetPlayers (:198, :218, :238-241), so the car is put back at
        /// the start and can drive again.
        /// </summary>
        private static void MarkRunForbidden()
        {
            var gm = GameManager.instance;
            if (!gm) return;
            Try("Timer.Stop", () => { if (gm.Timer != null && gm.Timer.IsRunning) gm.Timer.Stop(); });
            Try("timerMenu.SetForbidden", () => { if (gm.inGameMenu && gm.inGameMenu.timerMenu) gm.inGameMenu.timerMenu.SetForbidden(forbidden: true); });
            Try("_hasUsedRewindSpot", () =>
            {
                var sm = gm.currentGameMode ? gm.currentGameMode.stateMachine as Game.GameMode.GameModeStateMachineTimeTrial : null;
                if (sm == null) return; // classic modes: the custom-map record guard still blocks ghost saves
                if (UsedRewindSpot == null) throw new MissingFieldException("GameModeStateMachineTimeTrial._hasUsedRewindSpot");
                UsedRewindSpot.SetValue(sm, true);
            });
        }

        // As GameManager.ResetPlayers does for the owner (GameManager.cs:600-603).
        private static void ResetRaceObjects()
        {
            var def = LiveScene.LevelDef();
            if (!def) return;
            Try("ResetCheckPoints", def.ResetCheckPoints);
            Try("ResetScorePointZones", def.ResetScorePointZones);
            Try("ResetSpeedCameras", def.ResetSpeedCameras);
        }

        // Broken and pushed traps go back. ResetObstacles leaves rigidbodies kinematic; the game frees them when its
        // countdown ends (GameManager.cs:1519-1522), which a restart has not got.
        private static void ResetObstacles()
        {
            Obstacles.ObstacleManager.ResetObstacles(occludeObstacles: false); // occlusion here (before PlaceCar) would hide traps near the start
            foreach (var o in Obstacles.ObstacleManager.CurrentObstacles) o.ToggleStaticState(isStatic: false);
        }

        // Wheels on the face, looking the camera's way along it (up the face when the camera looks straight at it).
        private static Quaternion OnFace(Vector3 look, Vector3 normal)
        {
            var fwd = Vector3.ProjectOnPlane(look, normal);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(Vector3.forward, normal);
            return Quaternion.LookRotation(fwd.normalized, normal);
        }

        // GameManager.PlacePlayerAtSpawn's call (GameManager.cs:648-654) + Revive, as the spike's F5 probe did.
        private static void PlaceCar(Player.PlayerData player, Vector3 pos, Quaternion rot, bool onMagnet = false)
        {
            var car = player.controller;
            Try("Revive", car.Revive);
            // Dashes and jumps as a race start leaves them (GameManager's AllowBoost; jumps refill on the ground).
            Try("AllowBoost", car.AllowBoost);
            car.jumpPhase = 0;
            Try("Teleport", () => car.Teleport(pos, rot, rot * Vector3.forward, Vector3.zero, Vector3.zero));
            // Teleport sets only the car's forward: a magnet wall is found along the car's own down.
            // On the ground of that face already, or frames before the first physics tick would turn the car upright.
            if (onMagnet)
                Try("car on the magnet", () =>
                {
                    car.car.rotation = rot;
                    MagnetPatch.SetFloorNormal(car, rot * Vector3.up);
                    car.OnGround = true;
                });
            Try("ResetInputsToPlayer", player.ResetInputsToPlayer);
            Try("ResetOrbitalInputs", CameraUtils.CameraManager.ResetOrbitalInputs);
        }

        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                if (Logged.Add(what)) Plugin.Log.LogWarning($"[Editor] test drive: {what} failed (logged once): {e.Message}");
            }
        }
    }

    /// <summary>
    /// The test-drive replay (E7, always on since E8): the game's race recap line in the player's colours and its
    /// looping ghost car, for the last test-drive run.
    /// <list type="bullet">
    /// <item><b>Recording.</b> The game records the run itself (<c>PlayerNetworking._ghostContents</c>, a sample every
    /// 0.05 s while recording, PlayerNetworking.cs:306-321); nothing in it is changed. While driving, new samples are
    /// copied into our own segments. The game replaces its list on a respawn (WipeGhostContents, PlayerData.cs:739,
    /// :754) and on every round restart (StartRoundCoroutine → ResetGhostContents, GameManager.cs:1457; recording
    /// starts again only when the countdown ends, :1539). A death in a time trial restarts the round (Racing →
    /// ScoreBoard → ResetPlayers → RaceCountdown, see the user's log), so the list that is current when the user
    /// returns to the editor often holds only the car sitting at the spawn ("2 samples"). Each list is therefore a
    /// segment: the old list is flushed before switching, and the replay is the <b>last segment in which the car
    /// really moved</b> (<see cref="MinRunPath"/>), else the longest one. A segment closes at the finish line.</item>
    /// <item><b>Display.</b> The game's <c>GameManager.ResetPlayers</c> hides every display in
    /// <c>playerRaceRecapDisplays</c> (HideAllPlayerRacingPositions, GameManager.cs:613, :639-646; also the time
    /// trial reset, GameModeStateMachineTimeTrial.cs:414), which killed the E7 replay after each death. The replay
    /// now uses a private clone of the player's <c>PlayerRaceRecapDisplay</c>: it is not in that array, so the game
    /// never hides it. Its <c>Display</c> (PlayerRaceRecapDisplay.cs:42-67) and <c>GetClosestSegmentFromPosition</c>
    /// (:236-300) read <c>_player.playerNetworking.ghost</c> (:35), so our ghost is put there only for the duration of
    /// those calls and the player's own ghost is restored right after (the ghost car keeps its own copy,
    /// GhostCarController.Init :83-85). The clone and its ghost car (InitGhost, :206-217) are destroyed on Hide.
    /// <see cref="EnsureShown"/> re-shows the replay whenever it is gone (e.g. its ghost car was destroyed).</item>
    /// </list>
    /// </summary>
    internal sealed class GameRecap
    {
        public const int MaxSamples = 36000;  // 30 min at the game's 20 samples/s
        public const float MinRunPath = 3f;   // metres driven for a segment to count as a run
        public const float RetrySeconds = 2f;  // EnsureShown retry after a failed show

        private LinkedList<PlayerNetworking.ClientData> _segment = new LinkedList<PlayerNetworking.ClientData>();
        private LinkedList<PlayerNetworking.ClientData> _run;      // last segment that moved
        private LinkedList<PlayerNetworking.ClientData> _fallback; // longest segment otherwise
        private bool _segmentClosed;
        private double _lastTime = double.NegativeInfinity;
        private LinkedList<PlayerNetworking.ClientData> _source; // the game's list being copied
        private bool _capturing, _wanted;
        private float _nextRetry;
        private PlayerRaceRecapDisplay _display; // our private clone
        private PlayerData _player;
        private PlayerGhostUtils.PlayerGhost _ghost;
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly System.Reflection.FieldInfo GhostCarField =
            AccessTools.Field(typeof(PlayerRaceRecapDisplay), "_playerGhostCarController");
        private static readonly System.Reflection.FieldInfo DisplayedField =
            AccessTools.Field(typeof(PlayerRaceRecapDisplay), "_displayed");

        /// <summary>A recorded run with at least 2 samples exists.</summary>
        public bool HasRun => Chosen() != null;

        /// <summary>Our replay is up (clone alive, displayed, active).</summary>
        public bool Shown
        {
            get
            {
                if (!_display || !_display.gameObject.activeInHierarchy) return false;
                try { return DisplayedField == null || (bool)DisplayedField.GetValue(_display); }
                catch { return true; }
            }
        }

        private LinkedList<PlayerNetworking.ClientData> Chosen()
        {
            if (_run != null && _run.Count >= 2) return _run;
            if (Meaningful(_segment)) return _segment;
            var best = _fallback;
            if (_segment.Count > (best?.Count ?? 0)) best = _segment;
            return best != null && best.Count >= 2 ? best : null;
        }

        /// <summary>Path length of a segment ≥ <see cref="MinRunPath"/>.</summary>
        private static bool Meaningful(LinkedList<PlayerNetworking.ClientData> seg)
        {
            if (seg == null || seg.Count < 2) return false;
            float d = 0f;
            var n = seg.First;
            for (var next = n.Next; next != null; n = next, next = next.Next)
            {
                d += Vector3.Distance(n.Value.position, next.Value.position);
                if (d >= MinRunPath) return true;
            }
            return false;
        }

        /// <summary>Test drive start: forgets the previous run; only samples recorded from now on belong to this one.</summary>
        public void BeginCapture(PlayerData player)
        {
            Clear();
            try
            {
                var list = player && player.playerNetworking ? player.playerNetworking.GhostContents : null;
                if (list != null && list.Last != null) _lastTime = list.Last.Value.time;
                _source = list;
                _capturing = true;
            }
            catch (Exception e) { LogOnce("begin", $"[Editor] replay: reading the game's run recording failed (logged once): {e.Message}"); }
        }

        /// <summary>Every test-drive frame: copies the game's new samples; a new game list starts a new segment.</summary>
        public void Tick(PlayerData player)
        {
            if (!_capturing) return;
            try
            {
                var net = player ? player.playerNetworking : null;
                var list = net ? net.GhostContents : null;
                if (list != null && !ReferenceEquals(list, _source))
                {
                    // Respawn or round restart: the old list may still hold samples we have not copied yet.
                    if (_source != null) Copy(_source);
                    CloseSegment();
                    _source = list;
                    _lastTime = double.NegativeInfinity; // the new list is all ours
                }
                if (list != null) Copy(list);
                if (player && player.finishedRace.Value && !_segmentClosed)
                {
                    _segmentClosed = true; // the run ended at the finish line; the next list starts a new segment
                    Plugin.Log.LogInfo($"[Editor] replay: run finished ({_segment.Count} samples)");
                }
            }
            catch (Exception e)
            {
                _capturing = false;
                LogOnce("tick", $"[Editor] replay: copying the game's run recording failed (logged once): {e.Message}");
            }
        }

        private void Copy(LinkedList<PlayerNetworking.ClientData> list)
        {
            if (_segmentClosed) { if (list.Last != null) _lastTime = Math.Max(_lastTime, list.Last.Value.time); return; }
            var node = list.Last;
            while (node != null && node.Value.time > _lastTime) node = node.Previous;
            node = node == null ? list.First : node.Next;
            for (; node != null && _segment.Count < MaxSamples; node = node.Next)
            {
                _segment.AddLast(node.Value);
                _lastTime = node.Value.time;
            }
        }

        private void CloseSegment()
        {
            if (Meaningful(_segment)) _run = _segment;
            else if (_segment.Count >= 2 && _segment.Count > (_fallback?.Count ?? 0)) _fallback = _segment;
            if (_segment.Count > 0)
                Plugin.Log.LogInfo($"[Editor] replay: segment of {_segment.Count} samples {(ReferenceEquals(_run, _segment) ? "kept as the run" : "ignored (the car did not move)")}");
            _segment = new LinkedList<PlayerNetworking.ClientData>();
            _segmentClosed = false;
        }

        public void EndCapture(PlayerData player)
        {
            if (_capturing)
            {
                try
                {
                    var list = player && player.playerNetworking ? player.playerNetworking.GhostContents : null;
                    if (list != null && ReferenceEquals(list, _source)) Copy(list);
                }
                catch { }
                CloseSegment();
            }
            _capturing = false;
            _source = null;
        }

        /// <summary>Shows the run (and keeps it shown, <see cref="EnsureShown"/>). False if there is nothing to show or it failed.</summary>
        public bool Show(PlayerData player)
        {
            _wanted = true;
            return ShowNow(player);
        }

        /// <summary>Every Editing frame: the replay is wanted but gone (the game destroyed its ghost car, ...): show it again.</summary>
        public void EnsureShown(PlayerData player)
        {
            if (!_wanted || Shown || Time.unscaledTime < _nextRetry) return;
            if (ShowNow(player)) Plugin.Log.LogInfo("[Editor] replay: shown again");
        }

        private bool ShowNow(PlayerData player)
        {
            DestroyDisplay();
            var run = Chosen();
            if (!player || run == null) return false;
            var net = player.playerNetworking;
            GameObject holder = null, clone = null;
            try
            {
                var gm = GameManager.instance;
                var displays = gm ? gm.playerRaceRecapDisplays : null;
                int i = player.playerIndex.Value;
                if (displays == null || displays.Length == 0) throw new InvalidOperationException("the game has no race recap display");
                var src = i >= 0 && i < displays.Length && displays[i] ? displays[i] : null;
                if (!src) foreach (var d in displays) if (d) { src = d; break; }
                if (!src) throw new InvalidOperationException($"no race recap display for player {i}");
                if (!net) throw new InvalidOperationException("the player has no PlayerNetworking");
                _ghost = PlayerGhostUtils.CreateGhost(player, run);
                if (_ghost.ghostContents == null || _ghost.ghostContents.Length < 2) throw new InvalidOperationException("the run has fewer than 2 samples");

                // Cloned under an inactive holder so its Awake waits until we are ready.
                holder = new GameObject("MapMakerReplayHolder");
                holder.SetActive(false);
                clone = UObject.Instantiate(src.gameObject, holder.transform);
                var go = clone;
                go.name = "MapMakerReplay";
                var display = go.GetComponent<PlayerRaceRecapDisplay>();
                if (!display) throw new InvalidOperationException("the recap display clone has no PlayerRaceRecapDisplay");
                // A clone of a displayed source carries its _displayed flag and line: start from a hidden state.
                DisplayedField?.SetValue(display, false);
                GhostCarField?.SetValue(display, null); // never share the source's ghost car
                if (display.lineRenderer)
                {
                    display.lineRenderer.positionCount = 0;
                    // Awake does material = Instantiate(material) (PlayerRaceRecapDisplay.cs:37-40); the getter makes a
                    // renderer-owned copy first. Make that copy now and keep it, so both copies are ours to destroy.
                    _ownedMaterial = display.lineRenderer.material;
                }
                go.transform.SetParent(null, true);
                UObject.Destroy(holder);
                holder = null;
                go.SetActive(true);
                _display = display;
                clone = null; // owned by _display now (DestroyDisplay)
                _player = player;
                WithOurGhost(net, () => display.Display(player, _ghost.duration));
                if (display.lineRenderer && display.lineRenderer.positionCount == 0) throw new InvalidOperationException("the recap line is empty");
                Plugin.Log.LogInfo($"[Editor] replay: showing the test-drive run ({_ghost.ghostContents.Length} samples, {_ghost.duration:0.0} s) with a private copy of the game's race recap");
                return true;
            }
            catch (Exception e)
            {
                LogOnce("show", $"[Editor] replay: showing the run failed (logged once; retried every {RetrySeconds} s): {e}");
                DestroyDisplay();
                _nextRetry = Time.unscaledTime + RetrySeconds;
                return false;
            }
            finally
            {
                // A failure before the clone was handed to _display: remove the clone and its holder.
                if (clone) UObject.Destroy(clone);
                if (holder) UObject.Destroy(holder);
            }
        }

        /// <summary>The game's ResetGhosts (GameManager.cs:3156-3187) on our display: the ghost restarts at the point nearest <paramref name="position"/>.</summary>
        public bool ResetGhosts(Vector3 position)
        {
            if (!Shown) return false;
            var net = _player ? _player.playerNetworking : null;
            if (!net) return false;
            bool ok = false;
            WithOurGhost(net, () =>
            {
                var (_, data, start) = _display.GetClosestSegmentFromPosition(position, useSearchRadius: true, 4f);
                if (start < 0.0) return;
                _display.ResetGhosts(data, start);
                ok = true;
            });
            return ok;
        }

        // The display reads the player's ghost (PlayerRaceRecapDisplay.cs:35): ours only for the call.
        private void WithOurGhost(PlayerNetworking net, Action a)
        {
            var prev = net.ghost;
            net.ghost = _ghost;
            try { a(); }
            finally { net.ghost = prev; }
        }

        /// <summary>Hides the replay (it stays recorded) until the next <see cref="Show"/>.</summary>
        public void Hide()
        {
            _wanted = false;
            DestroyDisplay();
        }

        private Material _ownedMaterial;

        private void DestroyDisplay()
        {
            var d = _display;
            _display = null;
            _player = null;
            if (!d)
            {
                if (_ownedMaterial) UObject.Destroy(_ownedMaterial);
                _ownedMaterial = null;
                return;
            }
            try
            {
                var car = GhostCarField?.GetValue(d) as GhostCarController;
                if (car) UObject.Destroy(car.gameObject);
                var mat = d.lineRenderer ? d.lineRenderer.sharedMaterial : null;
                if (mat) UObject.Destroy(mat); // Awake's copy
                if (_ownedMaterial && _ownedMaterial != mat) UObject.Destroy(_ownedMaterial); // the getter's copy
                UObject.Destroy(d.gameObject);
            }
            catch (Exception e) { LogOnce("destroy", $"[Editor] replay: removing the replay failed (logged once): {e.Message}"); }
            _ownedMaterial = null;
        }

        /// <summary>Hides and forgets the run.</summary>
        public void Clear()
        {
            Hide();
            _segment = new LinkedList<PlayerNetworking.ClientData>();
            _run = _fallback = null;
            _segmentClosed = false;
            _capturing = false;
            _source = null;
            _lastTime = double.NegativeInfinity;
            _ghost = default;
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(msg);
        }
    }
}
