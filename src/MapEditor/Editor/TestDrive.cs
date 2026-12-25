using System;
using System.Collections.Generic;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Building;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Patches;
using Player;
using UnityEngine;
using UObject = UnityEngine.Object;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapEditor.Editor
{
    /// <summary>
    /// Test drive (spike §6): rebuilds the level in place from a snapshot of the edited document (the bytes a save
    /// would write), resets the race objects, and drops the car at the cursor or the Start marker with input and
    /// camera given back. The toggle key (or the test-drive key) returns to Editing; the live scene follows the new
    /// map root through <see cref="InitLevelPatch.Rebuilt"/>. Never uses <c>SceneManager.StartLevel</c>, which would
    /// spawn new cars.
    /// </summary>
    public sealed class TestDrive
    {
        /// <summary>From the cursor, the car is dropped this far above the cursor pose.</summary>
        public const float CursorLift = 1f;

        private readonly EditorController _ctrl;
        private readonly Trail _trail = new Trail();
        private readonly GameRecap _recap = new GameRecap();

        public TestDrive(EditorController ctrl) { _ctrl = ctrl; }

        public bool HasTrail => _trail.PointCount > 0 || _recap.HasRun;

        /// <summary>
        /// Starts a test drive from the cursor (<paramref name="fromCursor"/>) or the Start marker. Refuses with a
        /// toast when the map cannot be built (no pieces, no Start or Finish marker, another host level).
        /// </summary>
        public void Start(bool fromCursor)
        {
            var c = _ctrl;
            if (c.Mode != EditorMode.Editing || c.Session == null || !c.Player) return;
            var doc = c.Session.Doc;

            string refuse = FinishedRunReason(c.Player);
            if (refuse == null && doc.Pieces.Count == 0) refuse = "place at least one piece first";
            else if (refuse == null && (doc.Markers?.Start == null || doc.Markers.Finish == null))
                refuse = "set the Start and Finish markers first (Mode: Start / Finish); the game needs both";
            else if (refuse == null && !InitLevelPatch.IsHostLevel(doc.Host, LiveScene.LevelDef()))
                refuse = $"the map is for level '{doc.Host}', not this one";
            MapDocument snap = null;
            if (refuse == null)
            {
                c.Placement?.FinishDrag(); // a sphere drag in progress is committed before the snapshot
                try
                {
                    snap = MapFileRules.Snapshot(doc);
                    var v = MapValidator.Validate(snap);
                    foreach (var issue in v.Issues)
                        if (issue.IsError) { refuse = $"{issue.Path}: {issue.Message}"; break; }
                }
                catch (MapFormatException e) { refuse = e.Message; }
            }
            if (refuse != null)
            {
                UI.Toast.Show($"Can't test drive: {refuse}", 5);
                return;
            }

            // The previous run's replay and fallback trail go: each test drive shows its own run.
            _recap.Clear();
            _trail.Clear();

            // Where the car goes: the cursor (yaw only, a little above) or the Start marker.
            Vector3 pos;
            Quaternion rot;
            var cursor = c.Placement;
            if (fromCursor && cursor != null)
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

            c.SuspendForTestDrive();
            InitLevelPatch.SetEditorMap(snap);
            try
            {
                LevelManager.InitLevel(); // prefix: UndoLast + Build(snap); then Init; postfix: live scene re-attach
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] test drive rebuild failed: {e}");
            }
            if (!ReferenceEquals(InitLevelPatch.BuiltDoc, snap))
            {
                // The build failed (the log says why) and the level is stock again: keep it so, and go back.
                InitLevelPatch.SetEditorMap(null);
                UI.Toast.Show("Test drive: the map could not be built (see LogOutput.log); back to the editor", 6);
                c.ResumeEditing();
                return;
            }

            ResetRaceObjects();
            MarkRunForbidden();
            PlaceCar(c.Player, pos, rot);
            _trail.SetVisible(false); // only a fallback for the game's recap, shown after the run if that fails
            _trail.BeginSegment();
            _recap.BeginCapture(c.Player);
            string back = Plugin.EditorToggleKey.Value.ToString();
            UI.Toast.Show($"Test drive from the {(fromCursor && cursor != null ? "cursor" : "start")}: press {back} to return to the editor", 5);
            Plugin.Log.LogInfo($"[Editor] test drive of '{snap.Id}' ({snap.Pieces.Count} pieces) from {(fromCursor ? "the cursor" : "the start")} at {pos}");
        }

        /// <summary>Back to Editing (toggle key or test-drive key while driving).</summary>
        public void Stop()
        {
            if (_ctrl.Mode != EditorMode.TestDrive) return;
            _trail.EndSegment();
            _recap.EndCapture();
            _ctrl.ResumeEditing();
            if (_ctrl.Mode != EditorMode.Editing) return;
            _lostHandled = _reshowTried = false;
            if (_recap.Show(_ctrl.Player))
            {
                string reset = ResetGhostsKey();
                UI.Toast.Show($"Replay of your run: the ghost car loops it. Press {reset} to restart it near the cursor, Backspace clears it", 6);
            }
            else if (_trail.PointCount > 0)
            {
                _trail.SetVisible(true);
                if (Logged.Add("recapFallback"))
                    Plugin.Log.LogWarning("[Editor] the game's race recap could not show this run; showing the editor's own trail instead (logged once; see above)");
            }
        }

        /// <summary>
        /// The game's ResetGhosts (X / R3, the ObstaclePlacement map): restarts the replay ghost from the recorded
        /// point nearest <paramref name="position"/>, as an obstacle does with its own position (Obstacle.cs:2214-2220).
        /// </summary>
        public void ResetGhosts(Vector3 position)
        {
            if (!_recap.Shown)
            {
                UI.Toast.Show(_trail.Visible ? "Replay unavailable (trail only)" : "No replay to restart: test drive first", 2);
                return;
            }
            try { GameManager.ResetGhosts(position); }
            catch (Exception e)
            {
                if (Logged.Add("resetGhosts")) Plugin.Log.LogWarning($"[Editor] ResetGhosts failed (logged once): {e.Message}");
            }
        }

        private bool _lostHandled, _reshowTried;

        /// <summary>
        /// Every Editing frame. The game can hide the replay behind our back: <c>GameManager.ResetPlayers</c> calls
        /// <c>HideAllPlayerRacingPositions</c> (GameManager.cs:613), e.g. when a round restarts after a finish. Then the
        /// fallback trail shows at once, and the replay is shown again once (when the game is racing again).
        /// </summary>
        public void EditTick()
        {
            if (!_recap.Lost) return;
            if (!_lostHandled)
            {
                _lostHandled = true;
                if (_trail.PointCount > 0) _trail.SetVisible(true);
                Plugin.Log.LogInfo("[Editor] recap: the game hid the replay (round reset); showing the trail" + (_reshowTried ? "" : " until the race runs again"));
            }
            if (_reshowTried) return;
            try
            {
                var gm = GameManager.instance;
                var p = _ctrl.Player;
                if (!gm || !gm.networkVariables || gm.networkVariables.state.Value != GameManager.GameState.Racing || !p || p.finishedRace.Value) return;
                _reshowTried = true;
                if (_recap.Show(p))
                {
                    _trail.SetVisible(false);
                    _lostHandled = false;
                    Plugin.Log.LogInfo("[Editor] recap: replay shown again");
                }
            }
            catch (Exception e)
            {
                _reshowTried = true;
                if (Logged.Add("reshow")) Plugin.Log.LogWarning($"[Editor] recap: showing the replay again failed (logged once): {e.Message}");
            }
        }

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

        /// <summary>Every TestDrive frame: records the trail.</summary>
        public void Tick()
        {
            var p = _ctrl.Player;
            var rb = p && p.controller ? p.controller.sphereRigidbody : null;
            if (rb) _trail.Record(rb.position, Time.unscaledTime, p);
            _recap.Tick(p);
            KeepRunForbidden();
        }

        /// <summary>
        /// Every TestDrive LateUpdate: the timer stays shown as forbidden. RaceCountdown sets it valid again every
        /// countdown frame (GameModeStateMachineTimeTrial.cs:118), e.g. after a finished test-drive run resets.
        /// </summary>
        public void LateTick()
        {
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

        public void ClearTrail()
        {
            bool had = _trail.PointCount > 0 || _recap.HasRun;
            _trail.Clear();
            _recap.Clear();
            UI.Toast.Show(had ? "Trail and replay cleared" : "No trail to clear", 2);
        }

        /// <summary>
        /// Hides and forgets the replay and the trail: the level is going away, another map is loaded (New/Load), or
        /// the editor closes (the replay must never stay up in a normal race).
        /// </summary>
        internal void ForgetTrail()
        {
            _trail.Clear();
            _recap.Clear();
        }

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
                    return $"the run has finished: close the editor ({Plugin.EditorToggleKey.Value}), press Close on the results to restart, then test drive again";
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

        // GameManager.PlacePlayerAtSpawn's call (GameManager.cs:648-654) + Revive, as the spike's F5 probe did.
        private static void PlaceCar(Player.PlayerData player, Vector3 pos, Quaternion rot)
        {
            var car = player.controller;
            Try("Revive", car.Revive);
            Try("Teleport", () => car.Teleport(pos, rot, rot * Vector3.forward, Vector3.zero, Vector3.zero));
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
    /// The test-drive trail (spike §7): the car position every 0.1 s while driving, drawn with a
    /// <c>LineRenderer</c> per run in the material of the game's own race recap line; small marker cubes if the line
    /// cannot be made. It lives in the level scene (unloads with it), has no colliders, and stays visible in the
    /// editor until cleared.
    /// </summary>
    internal sealed class Trail
    {
        public const float SampleSeconds = 0.1f;
        public const float MinStep = 0.3f;     // closer samples are skipped
        public const float BreakDistance = 25f; // a longer jump (respawn) starts a new line
        public const int MaxPoints = 20000;     // over all runs
        public const int MaxRuns = 8;
        public const float Width = 0.35f;

        private readonly List<Run> _runs = new List<Run>();
        private Run _current;
        private float _nextSample;
        private GameObject _root;
        private Material _material;
        private bool _useCubes, _visible = true;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private sealed class Run
        {
            public GameObject Go;
            public LineRenderer Line;
            public readonly List<Vector3> Points = new List<Vector3>();
        }

        /// <summary>Shown (not hidden as a mere fallback) and has points.</summary>
        public bool Visible => _visible && PointCount > 0;

        public int PointCount
        {
            get { int n = 0; foreach (var r in _runs) n += r.Points.Count; return n; }
        }

        /// <summary>Shows or hides every run (the trail keeps recording either way).</summary>
        public void SetVisible(bool visible)
        {
            _visible = visible;
            if (_root && _root.activeSelf != visible) _root.SetActive(visible);
        }

        public void BeginSegment()
        {
            _current = null;
            _nextSample = 0f;
        }

        public void EndSegment() => _current = null;

        public void Record(Vector3 p, float now, Player.PlayerData player)
        {
            if (now < _nextSample) return;
            _nextSample = now + SampleSeconds;
            try
            {
                if (_current != null && _current.Points.Count > 0)
                {
                    float d = Vector3.Distance(_current.Points[_current.Points.Count - 1], p);
                    if (d < MinStep) return;
                    if (d > BreakDistance) _current = null;
                }
                if (PointCount >= MaxPoints) return;
                if (_current == null) _current = NewRun(player);
                _current.Points.Add(p);
                Draw(_current, p);
            }
            catch (Exception e)
            {
                if (Logged.Add("record")) Plugin.Log.LogWarning($"[Editor] trail recording failed (logged once): {e}");
            }
        }

        public void Clear()
        {
            foreach (var r in _runs) if (r.Go) { r.Go.SetActive(false); UObject.Destroy(r.Go); }
            _runs.Clear();
            _current = null;
            if (_root) UObject.Destroy(_root);
            _root = null;
            if (_material) UObject.Destroy(_material);
            _material = null;
        }

        private Run NewRun(Player.PlayerData player)
        {
            while (_runs.Count >= MaxRuns)
            {
                var old = _runs[0];
                _runs.RemoveAt(0);
                if (old.Go) UObject.Destroy(old.Go);
            }
            EnsureRoot(player);
            var run = new Run { Go = new GameObject("Run" + _runs.Count) };
            run.Go.layer = 2;
            run.Go.transform.SetParent(_root.transform, false);
            if (!_useCubes)
            {
                try
                {
                    var line = run.Go.AddComponent<LineRenderer>();
                    line.useWorldSpace = true;
                    line.widthMultiplier = Width;
                    line.numCapVertices = 2;
                    line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    line.receiveShadows = false;
                    if (_material) line.sharedMaterial = _material;
                    line.positionCount = 0;
                    run.Line = line;
                }
                catch (Exception e)
                {
                    _useCubes = true;
                    if (Logged.Add("line")) Plugin.Log.LogWarning($"[Editor] trail: LineRenderer unavailable, using marker cubes (logged once): {e.Message}");
                }
            }
            _runs.Add(run);
            return run;
        }

        private void Draw(Run run, Vector3 p)
        {
            if (run.Line)
            {
                run.Line.positionCount = run.Points.Count;
                run.Line.SetPosition(run.Points.Count - 1, p + Vector3.up * 0.15f);
                return;
            }
            // Fallback: a small cube every few samples.
            if (run.Points.Count % 3 != 1) return;
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var col = cube.GetComponent<Collider>();
            if (col) UObject.Destroy(col);
            cube.layer = 2;
            cube.name = "TrailMark";
            cube.transform.SetParent(run.Go.transform, false);
            cube.transform.position = p + Vector3.up * 0.15f;
            cube.transform.localScale = Vector3.one * 0.3f;
            var r = cube.GetComponent<Renderer>();
            if (r && _material) r.sharedMaterial = _material;
        }

        private void EnsureRoot(Player.PlayerData player)
        {
            if (_root) return;
            _root = new GameObject("MapEditorTrail") { layer = 2 };
            _root.SetActive(_visible);
            var def = LiveScene.LevelDef();
            if (def) USceneManager.MoveGameObjectToScene(_root, def.gameObject.scene); // unloads with the level
            if (!_material) _material = MakeMaterial(player);
        }

        // The game's race recap line material (GameManager.playerRaceRecapDisplays[i].lineRenderer), coloured with the
        // player's colours as PlayerRaceRecapDisplay.Display does; else an unlit colour.
        private static Material MakeMaterial(Player.PlayerData player)
        {
            var accent = new Color(1f, 0.78f, 0.2f, 1f);
            try
            {
                var displays = GameManager.instance ? GameManager.instance.playerRaceRecapDisplays : null;
                LineRenderer src = null;
                if (displays != null)
                    foreach (var d in displays)
                        if (d && d.lineRenderer && d.lineRenderer.sharedMaterial) { src = d.lineRenderer; break; }
                if (src)
                {
                    var m = new Material(src.sharedMaterial) { name = "MapEditorTrail" };
                    Color a = accent, b = accent;
                    try { if (player) { a = player.primaryColor.Value; b = player.secondaryColor.Value; } } catch { }
                    if (m.HasProperty("_ColorPrimary")) m.SetColor("_ColorPrimary", a);
                    if (m.HasProperty("_ColorSecondary")) m.SetColor("_ColorSecondary", b);
                    if (Logged.Add("mat")) Plugin.Log.LogInfo($"[Editor] trail uses the game's race recap line material '{src.sharedMaterial.name}'");
                    return m;
                }
            }
            catch (Exception e)
            {
                if (Logged.Add("matfail")) Plugin.Log.LogWarning($"[Editor] trail: the game's recap line material is unavailable (logged once): {e.Message}");
            }
            foreach (var name in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
            {
                var sh = Shader.Find(name);
                if (sh == null || !sh.isSupported) continue;
                var m = new Material(sh) { name = "MapEditorTrail" };
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", accent);
                if (m.HasProperty("_Color")) m.SetColor("_Color", accent);
                if (Logged.Add("mat")) Plugin.Log.LogInfo($"[Editor] trail uses shader '{name}'");
                return m;
            }
            if (Logged.Add("mat")) Plugin.Log.LogWarning("[Editor] trail: no material found; default material");
            return null;
        }
    }
    /// <summary>
    /// The game's own race recap for a test-drive run (E7): the line in the player's colours and the looping ghost
    /// car of <c>PlayerRaceRecapDisplay</c>, as shown in the obstacle phase (GameModeStateMachineClassic.cs:250-268).
    /// <list type="bullet">
    /// <item>Recording: the game records the run itself (<c>PlayerNetworking._ghostContents</c>, every 0.05 s while
    /// recording, PlayerNetworking.cs:306-321). Nothing in the game's recording is changed: while driving, the samples
    /// newer than the test-drive start are copied from <c>PlayerNetworking.GhostContents</c> into our own list. A
    /// respawn makes the game start a new list (WipeGhostContents, PlayerData.cs:739, :754): the copy restarts with
    /// it, so the replay is the run since the last respawn, as the game's own recap would be. The copy stops at the
    /// finish line, before the round restart replaces the list again; a run that did not finish is kept as it is.</item>
    /// <item>Display: a ghost built with the game's <c>PlayerGhostUtils.CreateGhost</c> is put in
    /// <c>PlayerNetworking.ghost</c> (what <c>PlayerRaceRecapDisplay</c> reads, PlayerRaceRecapDisplay.cs:35) and
    /// <c>Display(player, duration)</c> draws it and loops the ghost car (:42-67, :194-204). The previous ghost is
    /// put back on <see cref="Hide"/> unless the game has replaced it meanwhile. Nothing is saved.</item>
    /// </list>
    /// </summary>
    internal sealed class GameRecap
    {
        public const int MaxSamples = 36000; // 30 min at the game's 20 samples/s

        private readonly LinkedList<PlayerNetworking.ClientData> _captured = new LinkedList<PlayerNetworking.ClientData>();
        private double _lastTime = double.NegativeInfinity;
        private LinkedList<PlayerNetworking.ClientData> _source; // the game's list being copied
        private bool _capturing;
        private PlayerRaceRecapDisplay _display;
        private PlayerData _player;
        private PlayerGhostUtils.PlayerGhost _prevGhost;
        private PlayerGhostUtils.SimpleClientData[] _ourContents;
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly System.Reflection.FieldInfo GhostCarField =
            AccessTools.Field(typeof(PlayerRaceRecapDisplay), "_playerGhostCarController");
        private static readonly System.Reflection.FieldInfo DisplayedField =
            AccessTools.Field(typeof(PlayerRaceRecapDisplay), "_displayed");

        /// <summary>Our replay is up: the display is ours and still displayed (the game may have hidden it).</summary>
        public bool Shown => _display && IsDisplayed(_display);
        /// <summary>Our replay was hidden by the game (not by us).</summary>
        public bool Lost => _display && !IsDisplayed(_display);

        private static bool IsDisplayed(PlayerRaceRecapDisplay d)
        {
            try { return DisplayedField == null || (bool)DisplayedField.GetValue(d); }
            catch { return true; }
        }
        public bool HasRun => _captured.Count > 0 || Shown;

        /// <summary>Test drive start: only samples recorded from now on belong to this run.</summary>
        public void BeginCapture(PlayerData player)
        {
            Hide();
            _captured.Clear();
            _lastTime = double.NegativeInfinity;
            _capturing = false;
            try
            {
                var list = player && player.playerNetworking ? player.playerNetworking.GhostContents : null;
                if (list != null && list.Last != null) _lastTime = list.Last.Value.time;
                _source = list;
                _capturing = true;
            }
            catch (Exception e) { LogOnce("begin", $"[Editor] recap: reading the game's run recording failed (logged once): {e.Message}"); }
        }

        /// <summary>Every test-drive frame: copies the game's new samples; stops at the finish line.</summary>
        public void Tick(PlayerData player)
        {
            if (!_capturing) return;
            try
            {
                var net = player ? player.playerNetworking : null;
                var list = net ? net.GhostContents : null;
                if (list != null && !ReferenceEquals(list, _source))
                {
                    // ResetGhostContents made a new list (respawn): the run starts again from there.
                    if (_source != null) _captured.Clear();
                    _source = list;
                }
                if (list != null)
                {
                    var node = list.Last;
                    while (node != null && node.Value.time > _lastTime) node = node.Previous;
                    node = node == null ? list.First : node.Next;
                    for (; node != null && _captured.Count < MaxSamples; node = node.Next)
                    {
                        _captured.AddLast(node.Value);
                        _lastTime = node.Value.time;
                    }
                }
                if (player && player.finishedRace.Value) _capturing = false; // the run ended at the finish line
                if (_captured.Count >= MaxSamples) _capturing = false;
            }
            catch (Exception e)
            {
                _capturing = false;
                LogOnce("tick", $"[Editor] recap: copying the game's run recording failed (logged once): {e.Message}");
            }
        }

        public void EndCapture()
        {
            _capturing = false;
            _source = null;
        }

        /// <summary>Shows the captured run with the game's recap display. False if there is nothing to show or it failed.</summary>
        public bool Show(PlayerData player)
        {
            Hide();
            if (!player || _captured.Count < 2) return false;
            PlayerRaceRecapDisplay display = null;
            var net = player.playerNetworking;
            bool swapped = false;
            try
            {
                var gm = GameManager.instance;
                var displays = gm ? gm.playerRaceRecapDisplays : null;
                int i = player.playerIndex.Value;
                if (displays == null || i < 0 || i >= displays.Length || !displays[i]) throw new InvalidOperationException($"no race recap display for player {i}");
                if (!net) throw new InvalidOperationException("the player has no PlayerNetworking");
                display = displays[i];
                if (!display.gameObject.activeInHierarchy) throw new InvalidOperationException($"race recap display {i} is inactive");
                var ghost = PlayerGhostUtils.CreateGhost(player, _captured);
                if (ghost.ghostContents == null || ghost.ghostContents.Length < 2)
                {
                    LogInfoOnce("still", "[Editor] recap: the car did not move during the test drive; nothing to replay");
                    return false;
                }
                display.Hide(); // Display returns early while something is shown (PlayerRaceRecapDisplay.cs:44-47)
                _prevGhost = net.ghost;
                net.ghost = ghost;
                swapped = true;
                _ourContents = ghost.ghostContents;
                _player = player;
                _display = display;
                display.Display(player, ghost.duration);
                if (display.lineRenderer && display.lineRenderer.positionCount == 0) throw new InvalidOperationException("the recap line is empty");
                Plugin.Log.LogInfo($"[Editor] recap: showing the test-drive run ({ghost.ghostContents.Length} samples, {ghost.duration:0.0} s) with the game's race recap");
                return true;
            }
            catch (Exception e)
            {
                LogOnce("show", $"[Editor] recap: the game's race recap failed (logged once): {e}");
                // Display may have thrown half-way (ghost car active, nothing marked shown): undo what it did.
                try { display?.Hide(); } catch { }
                try
                {
                    var car = display && GhostCarField != null ? GhostCarField.GetValue(display) as GhostCarController : null;
                    if (car) { car.Stop(); car.gameObject.SetActive(false); }
                    if (display && display.lineRenderer) display.lineRenderer.positionCount = 0;
                }
                catch { }
                if (swapped) RestoreGhost();
                _display = null;
                _player = null;
                _ourContents = null;
                return false;
            }
        }

        /// <summary>Hides the line and the ghost car and gives the player its own ghost back. Keeps the captured run.</summary>
        public void Hide()
        {
            if (!_display && _player == null) return;
            try { if (_display) _display.Hide(); }
            catch (Exception e)
            {
                // E.g. the ghost car went with an unloaded scene (Hide's '?.' does not see a destroyed object). Leave the
                // display as Hide would, or the game's next Display returns early (PlayerRaceRecapDisplay.cs:44-47).
                LogOnce("hide", $"[Editor] recap: hiding the game's race recap failed, cleared by hand (logged once): {e.Message}");
                try
                {
                    if (_display.lineRenderer) _display.lineRenderer.positionCount = 0;
                    var car = GhostCarField?.GetValue(_display) as GhostCarController;
                    if (car) car.gameObject.SetActive(false);
                    DisplayedField?.SetValue(_display, false);
                }
                catch (Exception e2) { LogOnce("hide2", $"[Editor] recap: clearing the race recap by hand failed (logged once): {e2.Message}"); }
            }
            RestoreGhost();
            _display = null;
            _player = null;
            _ourContents = null;
        }

        /// <summary>Hides and forgets the run.</summary>
        public void Clear()
        {
            Hide();
            _captured.Clear();
            _capturing = false;
            _source = null;
            _lastTime = double.NegativeInfinity;
        }

        private void RestoreGhost()
        {
            try
            {
                var net = _player ? _player.playerNetworking : null;
                if (net && _ourContents != null && ReferenceEquals(net.ghost.ghostContents, _ourContents)) net.ghost = _prevGhost;
            }
            catch (Exception e) { LogOnce("restore", $"[Editor] recap: restoring the player's ghost failed (logged once): {e.Message}"); }
            _prevGhost = default;
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(msg);
        }

        private static void LogInfoOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogInfo(msg);
        }
    }
}
