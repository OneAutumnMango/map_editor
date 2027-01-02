using System;
using System.Linq;
using Game;
using Game.Levels;
using MapMaker.Building;
using MapMaker.Catalog;
using MapMaker.Format;
using MapMaker.Format.Editing;
using MapMaker.Network;
using MapMaker.Patches;
using Player;
using Unity.Netcode;
using UnityEngine;
using UScene = UnityEngine.SceneManagement.Scene;
using Pose = MapMaker.Format.Pose;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapMaker.Editor
{
    public enum EditorMode { Off, Editing, TestDrive }

    /// <summary>
    /// Editor mode state machine (spec "Safety", spike §2 and §4). <see cref="TryEnter"/> takes over the local
    /// player's input (ObstaclePlacement map), parks the car (kinematic), shows the cursor and drives the camera on
    /// an editor-owned target. <see cref="Exit"/> restores every piece independently, so one failing step does not
    /// skip the rest. While editing, the cursor, action map and kinematic flag are re-asserted every frame, because
    /// the game keeps re-hiding the cursor and forcing the Player map back.
    /// </summary>
    public class EditorController : MonoBehaviour
    {
        public static EditorController Instance { get; private set; }

        public EditorMode Mode { get; private set; }
        public event Action<EditorMode> ModeChanged;

        /// <summary>Input while the editor is open (always non-null; attached only while editing).</summary>
        public EditorInput Input { get; } = new EditorInput();
        /// <summary>Camera while the editor is open; null when Off.</summary>
        public EditorCamera Camera { get; private set; }
        /// <summary>Editor-owned transform the camera follows (the placement cursor moves it); null when Off.</summary>
        public Transform Target { get; private set; }
        /// <summary>The local player the editor borrowed; null when Off.</summary>
        public PlayerData Player { get; private set; }
        /// <summary>The edited document. Kept while the editor is closed and the level stays loaded; null before the first open.</summary>
        public EditSession Session { get; private set; }
        /// <summary>Live objects of <see cref="Session"/>; kept with it.</summary>
        public LiveScene Scene { get; private set; }
        /// <summary>Placement cursor while Editing; null otherwise.</summary>
        public PlacementCursor Placement { get; private set; }
        public Picker Picker { get; private set; }
        /// <summary>The file <see cref="Session"/> was loaded from or last saved to (it may overwrite only that one); null for a new map.</summary>
        public string SessionFile { get; internal set; }
        /// <summary>Save, load and new (E5).</summary>
        public MapFiles Files { get; private set; }
        /// <summary>Test drive and its replay (E5, E8).</summary>
        public TestDrive Drive { get; private set; }

        private bool _entered; // something was taken over (also during a failed TryEnter)
        private bool _rbSaved, _prevKinematic;
        private Vector3 _prevVelocity, _prevAngularVelocity, _parkPos;
        private Quaternion _parkRot;
        private Rigidbody _parkedBody;
        private bool _cursorSaved, _prevCursorVisible;
        private CursorLockMode _prevLock;
        private bool _loggedUpdateError, _loggedMuteError;
        private Effects.CarEffects _mutedCar; // the car whose audio we muted; null: none
        private readonly System.Collections.Generic.Queue<(string what, Action a)> _deferred =
            new System.Collections.Generic.Queue<(string, Action)>();

        public static void Init(GameObject host)
        {
            if (Instance) return;
            host.AddComponent<EditorController>();
        }

        private void Awake()
        {
            Instance = this;
            USceneManager.sceneUnloaded += OnSceneUnloaded;
            InitLevelPatch.Rebuilt += OnLevelRebuilt;
            InitLevelPatch.PendingMapChanged += OnMapSourceChanged;
            Files = new MapFiles(this);
            Drive = new TestDrive(this);
            UI.EditorCanvas.Init(this);
        }

        private void OnDestroy()
        {
            USceneManager.sceneUnloaded -= OnSceneUnloaded;
            InitLevelPatch.Rebuilt -= OnLevelRebuilt;
            InitLevelPatch.PendingMapChanged -= OnMapSourceChanged;
            Exit();
            if (Instance == this) Instance = null;
        }

        private void OnSceneUnloaded(UScene scene)
        {
            if (Mode != EditorMode.Off || _entered)
            {
                Plugin.Log.LogInfo($"[Editor] scene '{scene.name}' unloaded: leaving the editor");
                Exit();
            }
            // Only when the level went (its live root with it): an unrelated additive scene keeps the session and
            // the editor's build override.
            if (Scene == null || !Scene.Root || Scene.Root.gameObject.scene.handle == scene.handle) DropSession();
        }

        private void OnApplicationQuit() => Files?.Autosave();

        private void DropSession()
        {
            Files?.Autosave();
            // The editor's build override belongs to the session: without one the level select decides again.
            InitLevelPatch.ClearEditorMap();
            Drive?.ForgetTrail();
            if (Scene == null && Session == null) return;
            try
            {
                Scene?.Detach();
                // Our own root (no built map) goes with the session; an adopted root is the built map and stays.
                if (Scene != null && !Scene.Adopted && Scene.Root) Destroy(Scene.Root.gameObject);
            }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] dropping the live scene failed: {e}"); }
            Scene = null;
            Session = null;
            SessionFile = null;
            Picker = null;
        }

        // ------------------------------------------------------------ frame

        private void Update()
        {
            // Here, in every mode: it must come off as soon as the test drive is over or validating starts.
            try { MagmaImmunity.Sync(Mode == EditorMode.TestDrive && !GhostRecords.Validating && Plugin.TestDriveMagmaImmunity.Value); }
            catch (System.Exception e) { Plugin.Log.LogError($"[Editor] magma immunity failed: {e}"); }
            try
            {
                RunDeferred();
                // Not while typing: the keys can be rebound to letters.
                bool typing = Mode != EditorMode.Off && Input.UiHasTextFocus;
                if (Mode != EditorMode.Off && !typing && MapMaker.Input.Keys.WasPressed(Plugin.EditorTestDriveKey.Value))
                {
                    if (Mode == EditorMode.Editing) Drive.Start(fromCursor: true);
                    else Drive.Stop();
                }
                if (Mode == EditorMode.Off) return;
                Files.AutosaveTick();

                if (ShouldLeave(out var why))
                {
                    Plugin.Log.LogInfo($"[Editor] leaving the editor: {why}");
                    Exit();
                    return;
                }
                if (Mode == EditorMode.Editing)
                {
                    Input.Reassert();
                    SetCarMuted(true); // every frame: a disabled source comes back unmuted
                    Placement?.Tick(Time.unscaledDeltaTime);
                    Camera?.Reassert();
                    Camera?.Tick(Input);
                    Drive.EditTick();
                    if (Input.ClearTrail) Drive.ClearTrail();
                    if (Input.ResetGhostsPressed && Placement != null) Drive.ResetGhosts(Placement.Position);
                    if (Input.ToggleGrid && Placement != null)
                    {
                        Placement.GridOn = !Placement.GridOn;
                        Plugin.Log.LogInfo($"[Editor] grid: {(Placement.GridOn ? $"on ({Placement.GridSize} m)" : "off")}");
                    }
                    if (Session != null && Session.Dirty && !InitLevelPatch.EditorOverride) ArmOverride("unsaved edits");
                }
                else if (Mode == EditorMode.TestDrive)
                {
                    // Editor input is detached while driving, so R is read raw and never also turns the cursor.
                    if (!typing && !Menus.SettingsMenu.IsOpen && UnityEngine.InputSystem.Keyboard.current?.rKey.wasPressedThisFrame == true) Drive.Restart();
                    Drive.Tick();
                }
            }
            catch (Exception e)
            {
                if (!_loggedUpdateError) { _loggedUpdateError = true; Plugin.Log.LogError($"[Editor] editor frame failed, leaving the editor: {e}"); }
                bool wasOpen = Mode != EditorMode.Off;
                Exit();
                // After Exit: the toast has its own overlay canvas, independent of the (now hidden) editor canvas.
                if (wasOpen)
                {
                    try { UI.Toast.Show("The editor hit an error and closed (see LogOutput.log)", 6); }
                    catch (Exception te) { Plugin.Log.LogWarning($"[Editor] error toast failed: {te.Message}"); }
                }
            }
        }

        // InGameMenu's InputSystem.onEvent hook calls HideCursor() every 0.1 s outside menus (spike §2): re-show it.
        private void LateUpdate()
        {
            if (Mode == EditorMode.TestDrive) Drive.LateTick();
            if (Mode != EditorMode.Editing) return;
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        }

        /// <summary>
        /// Physics-step park, called from the <c>PlayerNetworking.FixedUpdate</c> postfix
        /// (<see cref="EditorParkPatch"/>): the game rewrites <c>isKinematic</c> there every step
        /// (PlayerNetworking.cs:437), so a write from Update never holds. Pins the car to its entry pose.
        /// Only while Editing; a test drive must let the car move.
        /// </summary>
        internal void ApplyPark(Rigidbody rb)
        {
            if (Mode != EditorMode.Editing || !_parkedBody || !ReferenceEquals(rb, _parkedBody)) return;
            rb.isKinematic = true;
            rb.position = _parkPos;
            rb.rotation = _parkRot;
        }

        /// <summary>
        /// The game teleported the parked car (respawn, round restart; <see cref="EditorTeleportPatch"/>): park it
        /// there instead of snapping it back, and drop the motion saved on entry so exiting does not restore it.
        /// </summary>
        internal void RecaptureParkIfParked(Rigidbody rb)
        {
            if (Mode != EditorMode.Editing || !_parkedBody || !ReferenceEquals(rb, _parkedBody)) return;
            _parkPos = rb.position;
            _parkRot = rb.rotation;
            _prevVelocity = _prevAngularVelocity = Vector3.zero;
            Plugin.Log.LogInfo($"[Editor] the game moved the car to {_parkPos}: parked there, saved motion cleared");
        }

        /// <summary>
        /// The editor is open with a clean session and the level was rebuilt with another map (the level select decides
        /// again): edit that build (or a new map on a stock level) instead, so nothing is shown twice.
        /// </summary>
        private void FollowBuild(Transform builtRoot)
        {
            var settings = Placement != null ? CursorSettings.From(Placement) : null;
            settings?.ForgetSurface();
            _suspended?.ForgetSurface(); // rebuilt during a test drive
            var placement = Placement;
            Placement = null;
            Step("placement", () => placement?.Dispose());
            var oldRoot = Scene.Root;
            bool oldOwn = oldRoot && !Scene.Adopted;
            Scene.Detach();
            if (oldOwn && oldRoot != builtRoot) { oldRoot.gameObject.SetActive(false); Destroy(oldRoot.gameObject); }
            var bd = InitLevelPatch.BuiltDoc;
            if (builtRoot && bd != null)
            {
                Session = new EditSession(MapFileRules.Snapshot(bd));
                var repo = MapMaker.Discovery.MapRepository.Instance;
                SessionFile = repo != null && repo.TryGet(bd.Id, out var entry) ? entry.FilePath : null;
                Scene.Attach(Session, builtRoot);
            }
            else
            {
                Session = new EditSession(NewDoc(Player));
                SessionFile = null;
                Scene.Attach(Session, null);
            }
            if (Mode == EditorMode.Editing)
                CreatePlacement(settings?.Rotation ?? Quaternion.identity, settings);
            Plugin.Log.LogInfo($"[Editor] the level was rebuilt with {(bd != null ? $"map '{bd.Id}'" : "the stock level")}: now editing that");
            UI.Toast.Show($"The level was rebuilt with {(bd != null ? $"'{bd.Name ?? bd.Id}'" : "the stock level")}: the editor now edits it", 5);
        }

        /// <summary>
        /// The document whose pieces are the children of the built map root: the session's while the live scene has
        /// adopted that root (unsaved edits change it), else the built one.
        /// </summary>
        public MapDocument ShownDoc
        {
            get
            {
                var built = MapBuilder.LastRoot;
                return built && Scene != null && Scene.Adopted && Scene.Root == built.transform && Scene.Session != null
                    ? Scene.Session.Doc : InitLevelPatch.BuiltDoc;
            }
        }

        /// <summary>True when the editor's live session shows pieces on the loaded level (the level differs from stock).</summary>
        public bool HasLiveEdits => Session != null && Session.Doc.Pieces.Count > 0 && Scene != null && Scene.Root;

        /// <summary>
        /// Makes the level keep this session's build (the same document reference, so no rebuild) from now on, so a
        /// rescan or round restart does not swap the level under the edits.
        /// </summary>
        private void ArmOverride(string why)
        {
            if (Session == null || InitLevelPatch.EditorOverride) return;
            var doc = Scene != null && Scene.Adopted && Scene.Root ? InitLevelPatch.BuiltDoc : null;
            InitLevelPatch.SetEditorMap(doc);
            Plugin.Log.LogInfo($"[Editor] the level now keeps the editor's map ({(doc != null ? $"built '{doc.Id}'" : "stock + live pieces")}; {why})");
        }

        /// <summary>
        /// The level select picked another map or a rescan replaced <see cref="InitLevelPatch.PendingMap"/>. With the
        /// editor open it keeps the level (a save rescans). With it closed, a clean session lets the level select
        /// decide again; unsaved edits keep the level and say so.
        /// </summary>
        private void OnMapSourceChanged()
        {
            try
            {
                if (Session == null) return;
                if (Mode != EditorMode.Off)
                {
                    // Open: unsaved edits keep the level; a clean session lets the level select decide (a rebuild that
                    // is not the editor's is then followed by OnLevelRebuilt).
                    if (Session.Dirty) ArmOverride("map list changed with unsaved edits");
                    else if (InitLevelPatch.EditorOverride)
                    {
                        InitLevelPatch.ClearEditorMap();
                        Plugin.Log.LogInfo("[Editor] map list changed with a clean session: the level select decides the next build again");
                    }
                    return;
                }
                if (!InitLevelPatch.EditorOverride) return;
                if (Session.Dirty)
                {
                    UI.Toast.Show("The selected map changed, but the editor has unsaved changes on this level: the level keeps them " +
                                  "until you save or discard them (editor: New) or reload the level", 7);
                    Plugin.Log.LogInfo("[Editor] map list changed with unsaved editor changes: the editor's build override stays");
                    return;
                }
                InitLevelPatch.ClearEditorMap();
                Plugin.Log.LogInfo("[Editor] map list changed while the editor is closed: the level select decides the next build again");
            }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] map source change handling failed: {e}"); }
        }

        /// <summary>Runs <paramref name="a"/> at the start of the next editor frame (UI callbacks must not rebuild the level mid-click).</summary>
        internal void Defer(string what, Action a) => _deferred.Enqueue((what, a));

        private void RunDeferred()
        {
            int n = _deferred.Count;
            while (n-- > 0)
            {
                var (what, a) = _deferred.Dequeue();
                try { a(); }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"[Editor] {what} failed: {e}");
                    UI.Toast.Show($"{what} failed: {e.Message}", 5);
                }
            }
        }

        private bool ShouldLeave(out string why)
        {
            why = null;
            if (!Player || !Player.controller || !Player.inputs) why = "the local player car is gone";
            else if (!NetworkActive()) why = "the network session stopped";
            else if (MapSync.IsClientSession || IsOnlineGame()) why = "the session is online";
            else if (IsPartyPlacementPhase()) why = "the party placement phase started";
            return why != null;
        }

        // ------------------------------------------------------------ enter / exit

        /// <summary>Opens the editor, or returns false with a reason and changes nothing.</summary>
        public bool TryEnter(out string reason)
        {
            reason = null;
            if (Mode != EditorMode.Off) { reason = "the editor is already open"; return false; }

            var cat = PieceCatalog.Instance;
            if (!cat.IsReady || cat.Count == 0) reason = "the piece catalog is not ready yet (wait a moment after the main menu loads)";
            else if (!NetworkActive() || !MapSync.IsHostSession) reason = "not hosting a session (start a solo or local race)";
            else if (MapSync.IsClientSession || IsOnlineGame()) reason = "the editor is not available online";
            else if (IsPartyPlacementPhase()) reason = "not available during the party placement phase";
            if (reason != null) return false;

            var player = FindLocalPlayer();
            if (!player || !player.controller || !player.controller.sphereRigidbody || !player.inputs)
            { reason = "no local player car (enter a race first)"; return false; }
            if (player.isDead.Value) { reason = "the car is dead (wait for the respawn)"; return false; }
            if (player.finishedRace.Value) { reason = "the car has finished the race (restart first)"; return false; }
            if (CameraUtils.CameraManager.instance == null)
            { reason = "no level camera (enter a race first)"; return false; }

            try
            {
                Enter(player);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] entering failed: {e}");
                Exit();
                reason = $"entering failed ({e.Message})";
                return false;
            }
            _loggedUpdateError = false; // a new session logs its first frame error again
            SetMode(EditorMode.Editing);
            Plugin.Log.LogInfo($"[Editor] opened (previous action map '{Input.PreviousMap}', camera {(Camera.IsFallback ? "free fallback" : "obstacle rig")})");
            return true;
        }

        private void Enter(PlayerData player)
        {
            _entered = true;
            Player = player;
            TakeOver(player, keepVelocity: true);

            // 5. Document, live scene and placement cursor.
            OpenSession(player);
            var rb = player.controller.sphereRigidbody;
            var fwd = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, Vector3.up);
            var yaw = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
            CreatePlacement(yaw, null);
        }

        /// <summary>
        /// Steps 1-4 of entering: input, car park, cursor, camera. <paramref name="keepVelocity"/> false (back from a
        /// test drive) parks the car where it is now and saves zero motion, so exiting does not replay stale motion.
        /// </summary>
        private void TakeOver(PlayerData player, bool keepVelocity)
        {
            // 1. Input: save the map, switch to ObstaclePlacement, subscribe.
            Input.Attach(player.inputs);

            // 2. Car: save the rigidbody state, park it.
            var rb = player.controller.sphereRigidbody;
            _prevKinematic = rb.isKinematic;
            _prevVelocity = keepVelocity ? rb.velocity : Vector3.zero;
            _prevAngularVelocity = keepVelocity ? rb.angularVelocity : Vector3.zero;
            _parkPos = rb.position;
            _parkRot = rb.rotation;
            _parkedBody = rb;
            _rbSaved = true;
            rb.isKinematic = true;

            // 3. Cursor: save, show and unlock (re-asserted in LateUpdate).
            _prevCursorVisible = Cursor.visible;
            _prevLock = Cursor.lockState;
            _cursorSaved = true;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            // 4. Camera on an editor-owned target (kept across a test drive, so the cursor comes back where it was).
            if (!Target)
            {
                Target = new GameObject("MapMakerCursorTarget").transform;
                Target.position = rb.position;
            }
            Camera = new EditorCamera(player);
            Input.LookAround += Camera.OnLook;
            Input.Zoom += Camera.OnZoom;
            Input.VerticalZoom += Camera.OnVerticalZoom;
            Input.OrbitReleased += Camera.OnOrbitReleased;
            Camera.Enable(Target);
        }

        private void CreatePlacement(Quaternion yaw, CursorSettings settings)
        {
            var cam = Camera;
            Picker = new Picker(Scene, () => cam != null && cam.Camera ? cam.Camera : UnityEngine.Camera.main);
            Placement = new PlacementCursor(Session, Scene, Picker, Input, Camera, Target, PieceCatalog.Instance, yaw);
            settings?.ApplyTo(Placement);
        }

        /// <summary>Cursor settings carried across a test drive or a session change.</summary>
        private sealed class CursorSettings
        {
            private string _piece;
            private CursorMode _mode;
            private CursorSpeed _speed;
            private bool _gridOn, _angleOn, _deathPlane;
            private float _gridSize, _angleStep;
            private (Vector3 Scale, string Surface, string Edge, bool ExactRot, string Text, string Color) _held;
            public Quaternion Rotation;
            public Vector3 Pivot;

            /// <summary>Another document is edited now: the held surface may be a preset of the old one.</summary>
            public void ForgetSurface() => _held.Surface = _held.Edge = null;

            public static CursorSettings From(PlacementCursor c) => c == null ? null : new CursorSettings
            {
                _piece = c.CurrentPieceId, _held = c.HeldExtras, _mode = c.Mode, _speed = c.Speed, _gridOn = c.GridOn, _angleOn = c.AngleOn,
                _deathPlane = c.DeathPlaneShown, _gridSize = c.GridSize, _angleStep = c.AngleStep, Rotation = c.Rotation, Pivot = c.Position,
            };

            public void ApplyTo(PlacementCursor c)
            {
                c.Speed = _speed;
                c.GridSize = _gridSize;
                c.AngleStep = _angleStep;
                c.GridOn = _gridOn;
                c.AngleOn = _angleOn;
                c.DeathPlaneShown = _deathPlane;
                if (_piece != null) c.CurrentPieceId = _piece;
                c.HeldExtras = _held; // after the piece, whose setter resets them
                c.BeginRestore();
                // Scale needs a selection, and every restore starts without one (it would only toast a refusal).
                c.Mode = _mode == CursorMode.Scale ? CursorMode.Select : _mode;
                c.PlaceAt(Pivot); // the camera target is the piece centre now, not the pivot the cursor starts from
            }
        }

        // ------------------------------------------------------------ test drive / session change (E5)

        /// <summary>
        /// Leaves Editing for a test drive and keeps the editor state (session, live scene, cursor target): the
        /// cursor is disposed, the camera and input are given back, and the car is released with no motion.
        /// </summary>
        internal void SuspendForTestDrive()
        {
            if (Mode != EditorMode.Editing) throw new InvalidOperationException("not editing");
            SetCarMuted(false);
            _suspended = CursorSettings.From(Placement);
            var placement = Placement;
            Placement = null;
            Step("placement", () => placement?.Dispose());
            ReleaseCameraAndInput();
            Step("car", () =>
            {
                var rb = _parkedBody;
                _parkedBody = null;
                _rbSaved = false;
                if (!rb) return;
                rb.isKinematic = false;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            });
            RestoreCursor();
            SetMode(EditorMode.TestDrive);
        }

        private CursorSettings _suspended;

        /// <summary>Back from a test drive: takes input, car (parked where it is now), cursor and camera again.</summary>
        internal void ResumeEditing()
        {
            if (Mode != EditorMode.TestDrive) return;
            // Before TakeOver saves the cursor and input as the game has them.
            if (UI.EditorCanvas.Instance) UI.EditorCanvas.Instance.ReleaseDrive();
            if (!Player || !Player.controller || !Player.controller.sphereRigidbody || !Player.inputs)
            {
                Exit();
                return;
            }
            try
            {
                TakeOver(Player, keepVelocity: false);
                if (Session == null || Scene == null) OpenSession(Player);
                Session.Selection.Clear(); // back with empty hands, or holding what was held
                CreatePlacement(_suspended?.Rotation ?? Quaternion.identity, _suspended);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] returning to the editor failed: {e}");
                UI.Toast.Show($"Returning to the editor failed: {e.Message}", 5);
                Exit();
                return;
            }
            _suspended = null;
            SetMode(EditorMode.Editing);
            Plugin.Log.LogInfo("[Editor] back to editing");
        }

        /// <summary>
        /// Replaces the edited document (New, Load) while Editing and shows it: <paramref name="build"/> rebuilds the
        /// level in place with a snapshot of it; otherwise the level goes back to stock with the pieces live.
        /// <paramref name="focus"/> (Load) takes the cursor and camera to the map (<see cref="MapFileRules.FocusPoint"/>):
        /// without it they stay where they were, which after New (the host's spawn) can be far from the loaded map.
        /// </summary>
        internal void ReplaceSession(MapDocument doc, string file, bool build, bool focus = false)
        {
            if (Mode != EditorMode.Editing) throw new InvalidOperationException("not editing");
            var settings = CursorSettings.From(Placement);
            settings?.ForgetSurface();
            var placement = Placement;
            Placement = null;
            Step("placement", () => placement?.Dispose());
            Files.Autosave(); // the changes being discarded stay recoverable
            Scene?.Detach();
            if (Scene == null) Scene = new LiveScene(PieceCatalog.Instance);
            Session = new EditSession(doc);
            SessionFile = file;
            Step("replay", () => Drive?.ForgetTrail()); // the replay belongs to the previous map
            try
            {
                if (build)
                {
                    InitLevelPatch.SetEditorMap(MapFileRules.Snapshot(doc));
                    LevelManager.InitLevel(); // the Rebuilt hook attaches the live scene to the new root
                }
                else
                {
                    InitLevelPatch.SetEditorMap(null);
                    if (MapBuilder.LastRoot) LevelManager.InitLevel(); // back to stock
                    else OnLevelRebuilt();
                }
                if (!ReferenceEquals(Scene.Session, Session)) OnLevelRebuilt(); // the hook did not run: attach now
            }
            finally
            {
                CreatePlacement(settings?.Rotation ?? Quaternion.identity, settings);
                var at = focus ? MapFileRules.FocusPoint(doc) : null;
                if (at != null && Placement != null)
                {
                    var p = new Vector3(at[0], at[1], at[2]);
                    Placement.FocusAt(p);
                    Plugin.Log.LogInfo($"[Editor] cursor and camera moved to the loaded map at {p}");
                }
            }
            Plugin.Log.LogInfo($"[Editor] editing '{doc.Id}' ({doc.Pieces.Count} pieces, {(file != null ? file : "new map")})");
        }

        /// <summary>
        /// After every <c>LevelManager.InitLevel</c> (test drive, Load/New, a round restart): re-attaches the live
        /// scene to the current map root, so the editor never edits a destroyed root and nothing is doubled. The
        /// editor's own root (a map not built yet) is destroyed once the build shows the same pieces.
        /// </summary>
        private void OnLevelRebuilt()
        {
            try
            {
                if (Scene == null || Session == null) return;
                var built = MapBuilder.LastRoot;
                var builtRoot = built ? built.transform : null;
                bool sameSession = ReferenceEquals(Scene.Session, Session);
                if (sameSession && Scene.Root && (Scene.Adopted ? Scene.Root == builtRoot : !built)) // unchanged
                {
                    Scene.SyncSurfaces(); // without a build the level start cleared the map's surfaces
                    return;
                }

                // Not the editor's build and nothing to keep (editor closed, no unsaved edits): let the session go; the
                // next open starts from whatever the level has now.
                if (!InitLevelPatch.EditorOverride && !Session.Dirty)
                {
                    if (Mode == EditorMode.Off)
                    {
                        Plugin.Log.LogInfo("[Editor] the level was rebuilt while the editor is closed: dropping the clean editor session");
                        DropSession();
                    }
                    else FollowBuild(builtRoot);
                    return;
                }

                var oldRoot = Scene.Root;
                bool oldOwn = oldRoot && !Scene.Adopted;
                bool ours = built && InitLevelPatch.EditorOverride && InitLevelPatch.BuiltDoc != null &&
                            ReferenceEquals(InitLevelPatch.BuiltDoc, InitLevelPatch.EditorMap);
                if (built && !ours)
                    Plugin.Log.LogWarning($"[Editor] the level was rebuilt with map '{InitLevelPatch.BuiltMapId}', not the editor's; the edited pieces are shown on top");

                // Our own root goes unless it keeps showing this session on a stock level.
                if (oldOwn && oldRoot != builtRoot && (built || !sameSession))
                {
                    Scene.Detach();
                    oldRoot.gameObject.SetActive(false);
                    Destroy(oldRoot.gameObject);
                }
                Scene.Attach(Session, ours ? builtRoot : null);
                Plugin.Log.LogInfo($"[Editor] live scene re-attached after the level rebuild ({(ours ? "built map root" : "own root")}, {Scene.Count} pieces)");
            }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] re-attaching the live scene failed: {e}"); }
        }

        /// <summary>
        /// Reuses the session from the last open while its live root is still the right one (same build, or no
        /// build); otherwise edits a copy of the built map (adopting its root), or a new document.
        /// </summary>
        private void OpenSession(PlayerData player)
        {
            var built = MapBuilder.LastRoot;
            if (Scene != null && Session != null && Scene.Root && (Scene.Adopted ? built && Scene.Root == built.transform : !built))
            {
                Plugin.Log.LogInfo($"[Editor] continuing '{Session.Doc.Id}' ({Session.Doc.Pieces.Count} pieces)");
                return;
            }
            DropSession();
            var builtDoc = InitLevelPatch.BuiltDoc;
            MapDocument doc;
            Transform root = null;
            if (builtDoc != null && built)
            {
                // A copy: the built document stays untouched (InitLevelPatch compares it by reference).
                doc = MapFileRules.Snapshot(builtDoc);
                EnsureStart(doc, player); // an editor build may lack one; set before the session, so not a dirty edit
                root = built.transform;
                // The map's own file, so Save may overwrite it.
                var repo = MapMaker.Discovery.MapRepository.Instance;
                if (repo != null && repo.TryGet(builtDoc.Id, out var entry)) SessionFile = entry.FilePath;
            }
            else doc = NewDoc(player);
            // No build override yet: a bare open changes nothing about which map the level builds. It is armed once the
            // editor rebuilds the level (test drive, Load, New) or the document changes (ArmOverride).
            Session = new EditSession(doc);
            Scene = new LiveScene(PieceCatalog.Instance);
            Scene.Attach(Session, root);
            Plugin.Log.LogInfo($"[Editor] editing '{doc.Id}' ({doc.Pieces.Count} pieces, {(root ? "built map" : "new map")})");
        }

        /// <summary>A new empty document for the current level, its start marker at the car (MapFiles.New).</summary>
        internal MapDocument CreateNewDoc() => NewDoc(Player);

        private static MapDocument NewDoc(PlayerData player)
        {
            var doc = MapFileRules.NewEmpty(InitLevelPatch.HostNameFor(LiveScene.LevelDef()), Application.buildGUID);
            EnsureStart(doc, player);
            return doc;
        }

        /// <summary>Gives a document without a Start marker one at the car's pose (upright, keeping its heading).</summary>
        private static void EnsureStart(MapDocument doc, PlayerData player)
        {
            if (doc.Markers.Start != null) return;
            var rb = player.controller.sphereRigidbody;
            var fwd = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, Vector3.up);
            var rot = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
            var p = rb.position;
            doc.Markers.Start = new Pose { Pos = new[] { p.x, p.y, p.z }, Rot = new[] { rot.x, rot.y, rot.z, rot.w } };
        }

        /// <summary>
        /// Leaves the editor and restores input, car, cursor and camera. Each step runs even if an earlier one
        /// throws. Safe to call when already Off.
        /// </summary>
        public void Exit()
        {
            SetCarMuted(false); // first: every way out of the editor comes through here
            if (Mode == EditorMode.Off && !_entered) return;
            GhostRecords.CancelValidation();
            Step("drag", () => Placement?.FinishDrag()); // commit a sphere drag before the dirty check below
            Files?.Autosave();
            // A clean session gives the level back to the level select (the next rebuild then drops the session);
            // unsaved edits keep the editor's build until saved, discarded or the level reloads.
            if (Session != null && !Session.Dirty && InitLevelPatch.EditorOverride)
            {
                InitLevelPatch.ClearEditorMap();
                Plugin.Log.LogInfo("[Editor] closed with no unsaved changes: the level select decides the next build again");
            }
            var was = Mode;
            var shown = ShownDoc;
            Mode = EditorMode.Off;
            _entered = false;

            var placement = Placement;
            Placement = null;
            Step("placement", () => placement?.Dispose());
            Step("replay", () => Drive?.ForgetTrail()); // the replay must not stay up in a normal race

            _suspended = null;
            ReleaseCameraAndInput();
            Step("car", () =>
            {
                _parkedBody = null;
                if (!_rbSaved) return;
                _rbSaved = false;
                var rb = Player && Player.controller ? Player.controller.sphereRigidbody : null;
                if (!rb) return;
                rb.isKinematic = _prevKinematic;
                if (!_prevKinematic) { rb.velocity = _prevVelocity; rb.angularVelocity = _prevAngularVelocity; }
            });
            RestoreCursor();
            Step("target", () => { if (Target) Destroy(Target.gameObject); });

            Target = null;
            Player = null;
            // The built map stays on the level: give it its traps back (they are already there after a test drive).
            // SpawnAll does nothing off the server or once the root went with its scene.
            if (was == EditorMode.Editing && NetworkActive())
                Step("traps", () => { var root = MapBuilder.LastRoot; if (root) ObstacleSpawner.SpawnAll(shown, root.transform); });
            if (was != EditorMode.Off)
            {
                Plugin.Log.LogInfo($"[Editor] closed (was {was})");
                Step("ModeChanged", () => ModeChanged?.Invoke(EditorMode.Off));
            }
        }

        /// <summary>
        /// The Exit button: closes the editor and returns to the main menu (a second press with unsaved changes, unless
        /// <paramref name="skipConfirm"/>: the caller keeps the document).
        /// </summary>
        public void ExitToMainMenu(bool skipConfirm = false)
        {
            if (!skipConfirm && !Files.ConfirmLeave()) return;
            Exit();
            try { GameManager.ReturnToMainMenuFromPauseMenu(); }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Editor] returning to the main menu failed: {e}");
                UI.Toast.Show("Returning to the main menu failed: use the pause menu (see LogOutput.log)", 6);
            }
        }

        private void ReleaseCameraAndInput()
        {
            var cam = Camera;
            Camera = null;
            Step("camera", () =>
            {
                if (cam == null) return;
                Input.LookAround -= cam.OnLook;
                Input.Zoom -= cam.OnZoom;
                Input.VerticalZoom -= cam.OnVerticalZoom;
                Input.OrbitReleased -= cam.OnOrbitReleased;
                cam.Disable(instant: true);
            });
            Step("input", () => Input.Detach());
        }

        // The parked car's engine and tyres are noise while editing. Unmuting touches only what was muted here.
        private void SetCarMuted(bool muted)
        {
            try
            {
                if (muted)
                {
                    _mutedCar = Player.controller.effects; // first: a partly failed mute is still undone
                    _mutedCar.splitScreenAudioPlayers.Mute(); // no-op on sources already muted
                }
                else
                {
                    var car = _mutedCar;
                    _mutedCar = null;
                    if (!car) return;
                    car.splitScreenAudioPlayers.UnMute();
                    // UnMute restores each source's default volume: silence the continuous ones, the game raises them.
                    car.engineAudioSource.SetVolume(0f);
                    car.drivingSurfaceAudioSource.SetVolume(0f);
                    car.slipAudioSource.SetVolume(0f);
                    car.driftAudioSource.SetVolume(0f);
                    car.sideFrictionAudioSource.SetVolume(0f);
                }
            }
            catch (Exception e)
            {
                if (_loggedMuteError) return;
                _loggedMuteError = true;
                Plugin.Log.LogWarning($"[Editor] {(muted ? "muting" : "unmuting")} the car failed (logged once): {e.Message}");
            }
        }

        private void RestoreCursor()
        {
            Step("cursor", () =>
            {
                if (!_cursorSaved) return;
                _cursorSaved = false;
                Cursor.visible = _prevCursorVisible;
                Cursor.lockState = _prevLock;
            });
        }

        private void SetMode(EditorMode m)
        {
            if (Mode == m) return;
            Mode = m;
            // Editing shows the pickable proxies; a rebuild while editing spawns nothing (ObstacleSpawner).
            if (m == EditorMode.Editing)
                Step("traps", () => { ObstacleSpawner.DespawnAll(); ObstacleSpawner.ShowProxies(true); });
            try { ModeChanged?.Invoke(m); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] ModeChanged handler failed: {e}"); }
        }

        private static void Step(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] restoring {what} failed: {e}"); }
        }

        // ------------------------------------------------------------ checks

        private static PlayerData FindLocalPlayer()
        {
            var locals = GameManager.Players?.Where(p => p && p.IsOwner && p.type == PlayerData.PlayerType.Local).ToList();
            if (locals == null || locals.Count == 0) return null;
            return locals.FirstOrDefault(p => p.LocalIndex == 0) ?? locals[0];
        }

        private static bool NetworkActive()
        {
            var nm = NetworkManager.Singleton;
            return nm != null && nm.IsListening && !nm.ShutdownInProgress;
        }

        private static bool IsOnlineGame()
        {
            try
            {
                var gm = GameManager.instance;
                return gm && gm.networkVariables && gm.networkVariables.gameType.Value == GameManager.GameType.Online;
            }
            catch (Exception e) { LogCheckFailure("gameType", e); return true; } // fail closed: treat as online
        }

        private static bool _loggedCheckFailure;
        private static void LogCheckFailure(string what, Exception e)
        {
            if (_loggedCheckFailure) return;
            _loggedCheckFailure = true;
            Plugin.Log.LogWarning($"[Editor] reading GameManager {what} failed (gameType: treated as online; state: treated as not in placement): {e.Message}");
        }

        private static bool IsPartyPlacementPhase()
        {
            try
            {
                var gm = GameManager.instance;
                if (!gm || !gm.networkVariables) return false;
                var s = gm.networkVariables.state.Value;
                return s == GameManager.GameState.SelectingObstacles || s == GameManager.GameState.PlacingObstacles;
            }
            catch (Exception e) { LogCheckFailure("state", e); return false; }
        }
    }
}
