using System;
using System.Collections.Generic;
using Game;
using Game.Levels;
using HarmonyLib;
using MapEditor.Building;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Patches;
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

        public TestDrive(EditorController ctrl) { _ctrl = ctrl; }

        public bool HasTrail => _trail.PointCount > 0;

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
            _trail.BeginSegment();
            string back = Plugin.EditorToggleKey.Value.ToString();
            UI.Toast.Show($"Test drive from the {(fromCursor && cursor != null ? "cursor" : "start")}: press {back} to return to the editor", 5);
            Plugin.Log.LogInfo($"[Editor] test drive of '{snap.Id}' ({snap.Pieces.Count} pieces) from {(fromCursor ? "the cursor" : "the start")} at {pos}");
        }

        /// <summary>Back to Editing (toggle key or test-drive key while driving).</summary>
        public void Stop()
        {
            if (_ctrl.Mode != EditorMode.TestDrive) return;
            _trail.EndSegment();
            _ctrl.ResumeEditing();
        }

        /// <summary>Every TestDrive frame: records the trail.</summary>
        public void Tick()
        {
            var p = _ctrl.Player;
            var rb = p && p.controller ? p.controller.sphereRigidbody : null;
            if (rb) _trail.Record(rb.position, Time.unscaledTime, p);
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
            bool had = _trail.PointCount > 0;
            _trail.Clear();
            UI.Toast.Show(had ? "Trail cleared" : "No trail to clear", 2);
        }

        /// <summary>The level is going away (its objects go with it).</summary>
        internal void ForgetTrail() => _trail.Clear();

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
        private bool _useCubes;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        private sealed class Run
        {
            public GameObject Go;
            public LineRenderer Line;
            public readonly List<Vector3> Points = new List<Vector3>();
        }

        public int PointCount
        {
            get { int n = 0; foreach (var r in _runs) n += r.Points.Count; return n; }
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
}
