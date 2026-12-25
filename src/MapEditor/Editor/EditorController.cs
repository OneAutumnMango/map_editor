using System;
using System.Linq;
using Game;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using MapEditor.Format.Editing;
using MapEditor.Network;
using MapEditor.Patches;
using Player;
using Unity.Netcode;
using UnityEngine;
using UScene = UnityEngine.SceneManagement.Scene;
using Pose = MapEditor.Format.Pose;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapEditor.Editor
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
        /// <summary>The edited document. Kept across F7 while the level stays loaded; null before the first open.</summary>
        public EditSession Session { get; private set; }
        /// <summary>Live objects of <see cref="Session"/>; kept with it.</summary>
        public LiveScene Scene { get; private set; }
        /// <summary>Placement cursor while Editing; null otherwise.</summary>
        public PlacementCursor Placement { get; private set; }
        public Picker Picker { get; private set; }

        private bool _entered; // something was taken over (also during a failed TryEnter)
        private bool _rbSaved, _prevKinematic;
        private Vector3 _prevVelocity, _prevAngularVelocity, _parkPos;
        private Quaternion _parkRot;
        private Rigidbody _parkedBody;
        private bool _cursorSaved, _prevCursorVisible;
        private CursorLockMode _prevLock;
        private bool _loggedUpdateError;

        public static void Init(GameObject host)
        {
            if (Instance) return;
            host.AddComponent<EditorController>();
        }

        private void Awake()
        {
            Instance = this;
            USceneManager.sceneUnloaded += OnSceneUnloaded;
            UI.EditorCanvas.Init(this);
        }

        private void OnDestroy()
        {
            USceneManager.sceneUnloaded -= OnSceneUnloaded;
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
            DropSession();
        }

        private void DropSession()
        {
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
            Picker = null;
        }

        // ------------------------------------------------------------ frame

        private void Update()
        {
            try
            {
                // Not while typing: the toggle key can be rebound to a letter.
                if (MapEditor.Input.Keys.WasPressed(Plugin.EditorToggleKey.Value) && !(Mode != EditorMode.Off && Input.UiHasTextFocus))
                {
                    if (Mode == EditorMode.Off)
                    {
                        if (!TryEnter(out var reason))
                        {
                            Plugin.Log.LogWarning($"[Editor] can't open the editor: {reason}");
                            UI.Toast.Show($"Can't open the editor: {reason}", 4);
                        }
                    }
                    else Exit();
                }
                if (Mode == EditorMode.Off) return;

                if (ShouldLeave(out var why))
                {
                    Plugin.Log.LogInfo($"[Editor] leaving the editor: {why}");
                    Exit();
                    return;
                }
                if (Mode == EditorMode.Editing)
                {
                    Input.Reassert();
                    Placement?.Tick(Time.unscaledDeltaTime);
                    Camera?.Tick(Input);
                }
            }
            catch (Exception e)
            {
                if (!_loggedUpdateError) { _loggedUpdateError = true; Plugin.Log.LogError($"[Editor] editor frame failed, leaving the editor: {e}"); }
                Exit();
            }
        }

        // InGameMenu's InputSystem.onEvent hook calls HideCursor() every 0.1 s outside menus (spike §2): re-show it.
        private void LateUpdate()
        {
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
            if (!cat.IsReady || cat.Count == 0) reason = "the piece catalog is not ready yet (start a race on a stock level first)";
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
            SetMode(EditorMode.Editing);
            Plugin.Log.LogInfo($"[Editor] opened (previous action map '{Input.PreviousMap}', camera {(Camera.IsFallback ? "free fallback" : "obstacle rig")})");
            return true;
        }

        private void Enter(PlayerData player)
        {
            _entered = true;
            Player = player;

            // 1. Input: save the map, switch to ObstaclePlacement, subscribe.
            Input.Attach(player.inputs);

            // 2. Car: save the rigidbody state, park it.
            var rb = player.controller.sphereRigidbody;
            _prevKinematic = rb.isKinematic;
            _prevVelocity = rb.velocity;
            _prevAngularVelocity = rb.angularVelocity;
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

            // 4. Camera on an editor-owned target at the car.
            Target = new GameObject("MapEditorCursorTarget").transform;
            Target.position = rb.position;
            Camera = new EditorCamera(player);
            Input.LookAround += Camera.OnLook;
            Input.Zoom += Camera.OnZoom;
            Input.VerticalZoom += Camera.OnVerticalZoom;
            Input.OrbitReleased += Camera.OnOrbitReleased;
            Camera.Enable(Target);

            // 5. Document, live scene and placement cursor.
            OpenSession(player);
            var cam = Camera;
            Picker = new Picker(Scene, () => cam != null && cam.Camera ? cam.Camera : UnityEngine.Camera.main);
            var fwd = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, Vector3.up);
            var yaw = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
            Placement = new PlacementCursor(Session, Scene, Picker, Input, Camera, Target, PieceCatalog.Instance, yaw);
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
                doc = CloneDoc(builtDoc);
                root = built.transform;
            }
            else doc = NewDoc(player);
            Session = new EditSession(doc);
            Scene = new LiveScene(PieceCatalog.Instance);
            Scene.Attach(Session, root);
            Plugin.Log.LogInfo($"[Editor] editing '{doc.Id}' ({doc.Pieces.Count} pieces, {(root ? "built map" : "new map")})");
        }

        private static MapDocument NewDoc(PlayerData player)
        {
            var rb = player.controller.sphereRigidbody;
            var fwd = Vector3.ProjectOnPlane(rb.rotation * Vector3.forward, Vector3.up);
            var rot = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
            var p = rb.position;
            return new MapDocument
            {
                Id = "untitled",
                Name = "Untitled",
                Author = "",
                Version = "1.0.0",
                Host = InitLevelPatch.HostNameFor(LiveScene.LevelDef()),
                GameBuild = Application.buildGUID,
                Markers = new Markers { Start = new Pose { Pos = new[] { p.x, p.y, p.z }, Rot = new[] { rot.x, rot.y, rot.z, rot.w } } },
            };
        }

        // The built document stays untouched (InitLevelPatch compares it by reference); the editor edits a copy.
        private static MapDocument CloneDoc(MapDocument d)
        {
            float[] A(float[] a) => (float[])a?.Clone();
            Pose P(Pose x) => x == null ? null : new Pose { Pos = A(x.Pos), Rot = A(x.Rot) };
            return new MapDocument
            {
                FormatVersion = d.FormatVersion, Id = d.Id, Name = d.Name, Author = d.Author, Version = d.Version,
                Host = d.Host, GameBuild = d.GameBuild, Difficulty = d.Difficulty, IsReversible = d.IsReversible,
                DeathDepth = d.DeathDepth,
                Pieces = d.Pieces.Select(x => new PieceRef { Piece = x.Piece, Pos = A(x.Pos), Rot = A(x.Rot), Scale = A(x.Scale), Surface = x.Surface }).ToList(),
                Markers = d.Markers == null ? new Markers() : new Markers
                {
                    Start = P(d.Markers.Start), Finish = P(d.Markers.Finish), Podium = P(d.Markers.Podium),
                    Checkpoints = d.Markers.Checkpoints?.Select(P).ToList() ?? new System.Collections.Generic.List<Pose>(),
                },
            };
        }

        /// <summary>
        /// Leaves the editor and restores input, car, cursor and camera. Each step runs even if an earlier one
        /// throws. Safe to call when already Off.
        /// </summary>
        public void Exit()
        {
            if (Mode == EditorMode.Off && !_entered) return;
            var was = Mode;
            Mode = EditorMode.Off;
            _entered = false;

            var placement = Placement;
            Placement = null;
            Step("placement", () => placement?.Dispose());

            var cam = Camera;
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
            Step("cursor", () =>
            {
                if (!_cursorSaved) return;
                _cursorSaved = false;
                Cursor.visible = _prevCursorVisible;
                Cursor.lockState = _prevLock;
            });
            Step("target", () => { if (Target) Destroy(Target.gameObject); });

            Camera = null;
            Target = null;
            Player = null;
            if (was != EditorMode.Off)
            {
                Plugin.Log.LogInfo($"[Editor] closed (was {was})");
                Step("ModeChanged", () => ModeChanged?.Invoke(EditorMode.Off));
            }
        }

        private void SetMode(EditorMode m)
        {
            if (Mode == m) return;
            Mode = m;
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
