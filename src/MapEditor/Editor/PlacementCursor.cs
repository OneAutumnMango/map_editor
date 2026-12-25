using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using MapEditor.Format.Catalog;
using MapEditor.Format.Editing;
using Obstacles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Utils.Inputs;
using UObject = UnityEngine.Object;
using Pose = MapEditor.Format.Pose;

namespace MapEditor.Editor
{
    public enum CursorMode { Place, MoveSelected, MarkerStart, MarkerFinish }

    /// <summary>The game's <c>ObstacleSpeedMode</c>: move 1 / 8 / 30 m/s, world-Y turn 5 / 20 / 50 (× 5) °/s.</summary>
    public enum CursorSpeed { Slow, Standard, Fast }

    /// <summary>
    /// The placement cursor (spec "Architecture", spike §8). Reproduces <c>Obstacles.Obstacle</c>'s movement on an
    /// invisible target: camera-relative XZ at speed × 2 and Y at speed × 1, the speed cycle, Shift surface snap
    /// (ray down 11 m from 1 m above), the R quarter turn (0.4 s cubic in-out tween; the game's 0.75 s BackOut overshoots), numpad yaw/pitch and
    /// the game's rotation sphere (hold EnableRotation, drag with Grab; E7). Every rotation turns the piece about its
    /// visual centre (<see cref="CentrePivot"/>), as the game does for obstacles with a centre (Obstacle.RotateY,
    /// Obstacle.cs:636-648). The shown pose follows the target through the game's second-order easing (the centre
    /// is eased; rotation is hard-locked as in <c>Obstacle.OnValidate</c>). Grid/angle snap (ours) and anchor snap
    /// (<see cref="Snap.Anchor"/>) apply on top.
    /// <list type="bullet">
    /// <item><b>Place</b>: a ghost of <see cref="CurrentPieceId"/>; holding place 0.5 s runs <see cref="AddPiece"/>.</item>
    /// <item><b>MoveSelected</b>: the cursor drives the selected piece, committed as merged <see cref="SetPose"/>s.</item>
    /// <item><b>MarkerStart / MarkerFinish</b>: the cursor drives that marker's gizmo; holding place commits <see cref="SetMarkers"/>.</item>
    /// </list>
    /// LMB picks (not over UI), Delete / Ctrl+C / Ctrl+V / Ctrl+D / Ctrl+Z / Ctrl+Y go through the session.
    /// The editor <see cref="EditorController.Target"/> (what the camera orbits) follows the shown position.
    /// </summary>
    public sealed class PlacementCursor
    {
        // ---- game values (Obstacle.cs) ----
        public const float SurfaceRayUp = 1f, SurfaceRayLength = 11f;
        public const int SurfaceMask = 1 << 0; // brief: layer 0
        public const float QuarterTurnSeconds = 0.4f; // ours: the game's 0.75 s BackOut overshoots (user feedback)
        public const float EaseFrequency = 2f, EaseDamping = 1f; // EasedPosition defaults
        public const float MouseRotateScale = 0.035f; // Obstacle.HandleMouseOrbitalInputs (applied in EditorInput)
        public const float MinSphereRadius = 3.5f;    // InputsUtils.GetObstacleBoundingSphere
        public const float DeathPlaneBelowFog = 3.5f; // PlayerNetworking.FixedUpdate
        // ---- ours ----
        public const float AnchorHoldDelay = 0.15f; // Ctrl must be held this long before anchor snap (Ctrl+Z etc.)
        private const float PosEpsilon = 1e-4f, AngleEpsilon = 0.01f;

        private readonly EditSession _s;
        private readonly LiveScene _scene;
        private readonly Picker _picker;
        private readonly EditorInput _in;
        private readonly EditorCamera _cam;
        private readonly Transform _target;
        private readonly IPieceCatalog _cat;
        private readonly List<string> _roadPieces;

        private string _pieceId;
        private CursorMode _mode = CursorMode.Place;
        private Vector3 _rawPos;               // the invisible target
        private Quaternion _rawRot = Quaternion.identity; // map rotation (native rotation excluded)
        private Vector3 _outPos;               // after snaps
        private Quaternion _outRot = Quaternion.identity;
        private readonly Ease3 _ease = new Ease3(EaseFrequency, EaseDamping);
        private Vector3 _shownPos;
        private Quaternion _shownRot = Quaternion.identity;
        private bool _anchored, _shortcutLatch;
        private bool _userMoved; // input changed the target since the last teleport (MoveSelected commits only then)
        private float _anchorHeld;
        // Modifier hold (Ctrl/Shift/LT/LB): snaps alone do not commit while it is down; a shortcut chord during it
        // reverts them on release (fix round 1).
        private bool _modDown, _chordUsed, _movedByInput;
        private Vector3 _preModPos;
        private Quaternion _preModRot;
        private Quaternion _tweenFrom, _tweenTo;
        private float _tweenT = -1f;
        private Vector3 _easedC;    // the centre offset the ease currently carries (ComputeOutput/Ease)
        private Vector3 _angleAdj;  // position change from the angle snap keeping the centre (ComputeOutput)

        // Rotation sphere (E7): Obstacle's _grabSphere, _previousGrabPosition, _startGrabPosition, _isGrabbing.
        private readonly RotationSphere _sphere = new RotationSphere();
        private bool _sphereOn, _wasGrabbing;
        // Grid hold: after a rotation the grid snap waits for the next move, so turning about the centre with Grid on
        // does not re-snap the pivot (which would shift the centre).
        private bool _rotHold;
        // Camera target (E7 polish): eased centre + offset; see Apply.
        private Vector3 _camOffset, _lastCamTarget;
        private bool _camRebase, _restoring;
        private readonly SelectionHighlight _highlight = new SelectionHighlight();
        private InputsUtils.Sphere _grabSphere;
        private Vector3 _grabPrev, _grabStart;

        private int _drivenIndex = -1;          // MoveSelected: piece being driven
        private Vector3 _lastPos;               // ... and its last committed / seen pose
        private Quaternion _lastRot;

        private GameObject _ghost;
        private Renderer[] _ghostRenderers = Array.Empty<Renderer>();
        private bool _ghostInvalid;
        private Material _validMat, _invalidMat;
        private readonly List<Material> _ownedMats = new List<Material>();
        private GameObject _startGizmo, _finishGizmo;
        private readonly Dictionary<int, Bounds?> _boundsCache = new Dictionary<int, Bounds?>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public PlacementCursor(EditSession session, LiveScene scene, Picker picker, EditorInput input, EditorCamera camera,
                               Transform target, IPieceCatalog catalog, Quaternion initialYaw)
        {
            _s = session ?? throw new ArgumentNullException(nameof(session));
            _scene = scene ?? throw new ArgumentNullException(nameof(scene));
            _picker = picker ?? throw new ArgumentNullException(nameof(picker));
            _in = input ?? throw new ArgumentNullException(nameof(input));
            _cam = camera;
            _target = target;
            _cat = catalog ?? PieceCatalog.Instance;

            _roadPieces = _cat.All.Where(p => p.Kind == PieceKind.Tile && p.Usage == PieceUsage.Road).Select(p => p.Id).ToList();
            if (_roadPieces.Count == 0) _roadPieces = _cat.All.Select(p => p.Id).ToList();

            _rawPos = target ? target.position : Vector3.zero;
            _rawRot = initialYaw;
            _outPos = _shownPos = _rawPos;
            _outRot = _shownRot = _rawRot;
            _ease.Reset(_rawPos);
            _lastCamTarget = _rawPos; // the camera stays where it is (first entry: at the car)
            _camRebase = true;

            _scene.Synced += OnSynced;
            CreateMarkerGizmos();
            CurrentPieceId = _roadPieces.Count > 0 ? _roadPieces[0] : null;
            Plugin.Log.LogInfo($"[Editor] cursor ready: {_roadPieces.Count} road pieces, mode {_mode}, speed {Speed}; [ ] grid size");
        }

        // ------------------------------------------------------------ public state

        /// <summary>Piece shown by the ghost and placed in <see cref="CursorMode.Place"/>. Unknown ids show no ghost.</summary>
        public string CurrentPieceId
        {
            get => _pieceId;
            set
            {
                if (_pieceId == value && _ghost) return;
                _pieceId = value;
                RebuildGhost();
                int i = _roadPieces.IndexOf(value);
                Plugin.Log.LogInfo($"[Editor] piece: {value ?? "(none)"}" + (i >= 0 ? $" ({i + 1}/{_roadPieces.Count})" : ""));
            }
        }

        public CursorMode Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                EndSphere();
                ReleaseDriven();
                _mode = value;
                _drivenIndex = -1;
                _anchored = false;
                if (value == CursorMode.MarkerStart || value == CursorMode.MarkerFinish)
                {
                    var p = value == CursorMode.MarkerStart ? _s.Doc.Markers?.Start : _s.Doc.Markers?.Finish;
                    // Only a switch by the user takes the camera to the marker; a restore (test drive, session change) keeps it.
                    if (p != null) Teleport(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), keepCamera: _restoring);
                }
                RefreshMarkerGizmos();
                Plugin.Log.LogInfo($"[Editor] mode: {value}" + (value == CursorMode.MoveSelected && _s.Selected == null ? " (click a piece to select it)" : ""));
            }
        }

        public CursorSpeed Speed { get; set; } = CursorSpeed.Standard;
        /// <summary>Grid snap of the position (step <see cref="GridSize"/>).</summary>
        public bool GridOn { get; set; }
        public float GridSize { get; set; } = 1f;
        /// <summary>Angle snap of each Euler angle (step <see cref="AngleStep"/>), independent of the grid.</summary>
        public bool AngleOn { get; set; }
        /// <summary>Degrees; applied while <see cref="AngleOn"/>. 0 or less: no angle snap.</summary>
        public float AngleStep { get; set; } = 15f;
        /// <summary>Grid sizes cycled by <c>[</c> / <c>]</c> and the map panel.</summary>
        public static readonly float[] GridSizes = { 0.25f, 0.5f, 1f, 2f, 5f, 10f };
        /// <summary>Angle steps offered by the map panel.</summary>
        public static readonly float[] AngleSteps = { 5f, 15f, 30f, 45f, 90f };
        /// <summary>Raised when a setting the UI shows changes from the keyboard (grid size).</summary>
        public event Action SettingsChanged;

        /// <summary>Next (or previous, <paramref name="step"/> &lt; 0) entry of <see cref="GridSizes"/>, clamped.</summary>
        public void StepGridSize(int step)
        {
            int i = Array.IndexOf(GridSizes, GridSize);
            if (i < 0) i = Array.IndexOf(GridSizes, 1f);
            i = Mathf.Clamp(i + step, 0, GridSizes.Length - 1);
            GridSize = GridSizes[i];
            Plugin.Log.LogInfo($"[Editor] grid size: {GridSize} m{(GridOn ? "" : " (grid snap is off)")}");
            SettingsChanged?.Invoke();
        }

        /// <summary>0..1 fill while place is held (Place and marker modes), 0 otherwise.</summary>
        public float PlaceHoldProgress => _mode == CursorMode.MoveSelected ? 0f : _in.PlaceHoldProgress;
        /// <summary>True when the cursor pose is below the death plane (placing is refused, the ghost shows red).</summary>
        public bool IsInvalid { get; private set; }
        /// <summary>Snapped target pose (what Place commits); <see cref="ShownPosition"/> is the eased one.</summary>
        public Vector3 Position => _outPos;
        public Quaternion Rotation => _outRot;
        public Vector3 ShownPosition => _shownPos;

        // ------------------------------------------------------------ frame

        public void Tick(float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.1f);
            if (_in.GridSmaller) StepGridSize(-1);
            if (_in.GridBigger) StepGridSize(1);
            Shortcuts();
            if (_in.SpeedCyclePressed)
            {
                Speed = Speed == CursorSpeed.Slow ? CursorSpeed.Standard : Speed == CursorSpeed.Standard ? CursorSpeed.Fast : CursorSpeed.Slow;
                Plugin.Log.LogInfo($"[Editor] speed: {Speed} ({MoveSpeed} m/s)");
            }
            if (_in.ClickPressed && !_in.RotateHeld) // while rotating, LMB is the sphere's Grab
            {
                if (!Picker.PointerOverUi()) Pick();
                else Plugin.Log.LogInfo("[Editor] click ignored: the pointer is over UI");
            }

            if (_mode == CursorMode.MoveSelected) FollowSelection();

            Move(dt);
            ComputeOutput(dt);
            Ease(dt);
            Apply();

            if (_in.PlaceCompleted) Place();
            UpdateHighlight();
        }

        private void UpdateHighlight()
        {
            int sel = _s.Selected ?? -1;
            _highlight.Set(sel >= 0 && sel < _scene.Count ? _scene.Get(sel) : null);
        }

        /// <summary>Settings are being restored (until <see cref="PlaceAt"/>): a mode switch keeps the camera.</summary>
        public void BeginRestore() => _restoring = true;

        /// <summary>Puts the Place cursor's pivot at <paramref name="pivot"/> (settings restored after a test drive or a session change); the camera stays.</summary>
        public void PlaceAt(Vector3 pivot)
        {
            _restoring = false;
            if (_mode == CursorMode.Place) Teleport(pivot, _rawRot, keepCamera: true);
        }

        private float MoveSpeed => Speed == CursorSpeed.Slow ? 1f : Speed == CursorSpeed.Fast ? 30f : 8f;
        private float TurnSpeed => (Speed == CursorSpeed.Slow ? 5f : Speed == CursorSpeed.Fast ? 50f : 20f) * 5f;

        private void Shortcuts()
        {
            if (_in.Undo) { if (_s.Undo()) Plugin.Log.LogInfo("[Editor] undo"); return; }
            if (_in.Redo) { if (_s.Redo()) Plugin.Log.LogInfo("[Editor] redo"); return; }
            if (_in.Copy) { if (_s.Copy()) Plugin.Log.LogInfo($"[Editor] copied [{_s.Selected}]"); return; }
            if (_in.Paste) { PasteAt(_outPos); return; }
            if (_in.Duplicate) { Duplicate(); return; }
            if (_in.Delete && _s.Selected is int sel)
            {
                string id = _s.Doc.Pieces[sel].Piece;
                _s.Execute(new RemovePiece(sel));
                Plugin.Log.LogInfo($"[Editor] deleted [{sel}] {id}");
            }
        }

        private void PasteAt(Vector3 at)
        {
            var clip = _s.Clipboard;
            if (clip.Count == 0) { Plugin.Log.LogInfo("[Editor] paste: the clipboard is empty (Ctrl+C a selected piece)"); return; }
            var p0 = HostLevelAdapter.ToVec(clip[0].Pos);
            var off = at - p0;
            int before = _s.Doc.Pieces.Count;
            _s.Execute(new Paste(clip, new Vec3(off.x, off.y, off.z)));
            AfterAdd(before, "pasted");
        }

        private void Duplicate()
        {
            if (!(_s.Selected is int sel)) { Plugin.Log.LogInfo("[Editor] duplicate: nothing selected"); return; }
            var piece = _s.Doc.Pieces[sel];
            var b = PieceBounds(piece.Piece, HostLevelAdapter.ToVec(piece.Pos), HostLevelAdapter.ToQuat(piece.Rot), HostLevelAdapter.ToVec(piece.Scale));
            float step = Mathf.Max(2f, b.HasValue ? Mathf.Max(b.Value.size.x, b.Value.size.z) : 2f);
            var right = _cam != null ? _cam.Right : Vector3.right;
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;
            var off = right * step;
            int before = _s.Doc.Pieces.Count;
            _s.Execute(new Paste(new[] { piece }, new Vec3(off.x, off.y, off.z)));
            AfterAdd(before, "duplicated");
        }

        private void AfterAdd(int before, string what)
        {
            int after = _s.Doc.Pieces.Count;
            if (after == before) { Plugin.Log.LogWarning($"[Editor] {what}: nothing added (piece limit {MapSerializer.MaxPieces})"); return; }
            _s.Selected = after - 1;
            Plugin.Log.LogInfo($"[Editor] {what} {after - before} piece(s), selected [{after - 1}]");
        }

        private void Pick()
        {
            int i = _picker.PickPieceIndex();
            _s.Selected = i >= 0 ? i : (int?)null;
            Plugin.Log.LogInfo(i >= 0 ? $"[Editor] selected [{i}] {_s.Doc.Pieces[i].Piece}" : "[Editor] selection cleared");
        }

        // MoveSelected: drive the selected piece; re-seed when the selection changes or the document moved it
        // (undo, redo, another tool).
        private void FollowSelection()
        {
            int sel = _s.Selected ?? -1;
            if (sel != _drivenIndex) ReleaseDriven();
            if (sel < 0) { _drivenIndex = -1; return; }
            var piece = _s.Doc.Pieces[sel];
            var pos = HostLevelAdapter.ToVec(piece.Pos);
            var rot = HostLevelAdapter.ToQuat(piece.Rot);
            if (sel != _drivenIndex || !Same(pos, rot, _lastPos, _lastRot))
            {
                _drivenIndex = sel;
                _lastPos = pos;
                _lastRot = rot;
                Teleport(pos, rot, keepCamera: true); // selection change, switch to Move, undo/redo: the camera stays
            }
        }

        private void Move(float dt)
        {
            var kb = Keyboard.current;
            bool ctrl = kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
            bool shift = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
            bool letterHeld = kb != null && (kb.zKey.isPressed || kb.yKey.isPressed || kb.cKey.isPressed || kb.vKey.isPressed ||
                                             kb.dKey.isPressed || kb.sKey.isPressed);
            bool letterPressed = kb != null && (kb.zKey.wasPressedThisFrame || kb.yKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame ||
                                                kb.vKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame);
            // Ctrl+Z/Y/C/V/D/S: S and D are also movement and Ctrl is anchor snap. Latch only when the letter goes
            // down while Ctrl is already held (D then Ctrl is movement + anchor snap), release when both are up.
            if (ctrl && letterPressed) _shortcutLatch = true;
            else if (!ctrl && !letterHeld) _shortcutLatch = false;

            bool modDown = ctrl || shift || _in.AnchorSnapHeld || _in.SurfaceSnapHeld;
            if (modDown && !_modDown) { _preModPos = _rawPos; _preModRot = _rawRot; _chordUsed = false; }
            if (_shortcutLatch) _chordUsed = true;
            if (!modDown && _modDown && _chordUsed) RevertChordSnaps();
            _modDown = modDown;
            _movedByInput = false;

            Vector2 move = _shortcutLatch ? Vector2.zero : _in.Move;
            float vertical = _shortcutLatch ? 0f : _in.Vertical;
            _anchorHeld = _in.AnchorSnapHeld && !_shortcutLatch ? _anchorHeld + dt : 0f;

            var right = _cam != null ? _cam.Right : Vector3.right;
            var fwd = _cam != null ? _cam.Forward : Vector3.forward;
            var camRight = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            // Rotation sphere for pieces (the game's Free rotation type); markers keep the plain yaw (VerticalOnly).
            bool sphere = _in.RotateHeld && SphereAvailable;
            if (sphere && !_sphereOn) BeginSphere();
            else if (!sphere && _sphereOn) EndSphere();

            if (_in.RotateHeld)
            {
                // Rotate-while-held: movement input becomes rotation (Obstacle.MoveHorizontalWithInput ignores it).
                if (_sphereOn) SphereDrag(dt);
                else
                {
                    var v = _in.RotateAxis; // mouse delta already scaled as the game (EditorInput)
                    if (Mathf.Abs(v.x) > 0f) Turn(Quaternion.AngleAxis(TurnSpeed * dt * v.x, Vector3.up)); // Obstacle.cs:715-718
                }
            }
            else
            {
                var projected = Vector3.ProjectOnPlane(right * move.x + fwd * move.y, Vector3.up);
                var delta = new Vector3(projected.x * MoveSpeed * 2f, vertical * MoveSpeed * 1f, projected.z * MoveSpeed * 2f) * dt;
                if (delta.sqrMagnitude > 0f) { _rawPos += delta; _anchored = false; _rotHold = false; _userMoved = true; _movedByInput = true; }
            }
            if (_in.YawAxis != 0f) Turn(Quaternion.AngleAxis(TurnSpeed * dt * _in.YawAxis, Vector3.up));
            if (_in.PitchAxis != 0f) Turn(Quaternion.AngleAxis(TurnSpeed * dt * _in.PitchAxis, camRight));

            if (_in.QuarterTurnPressed && _anchorHeld <= 0f) // the game ignores R in anchor mode
            {
                if (_tweenT >= 0f) _rawRot = _tweenTo;
                // From the rotation shown now (mid-turn too, already angle-snapped): a second R restarts smoothly.
                _tweenFrom = _tweenT >= 0f ? _shownRot : (AngleOn && AngleStep > 0f ? SnapAngles(_rawRot) : _rawRot);
                _tweenTo = Quaternion.Euler(0f, 90f, 0f) * _rawRot;
                HoldGrid();
                _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), _tweenTo); // about the centre
                _rawRot = _tweenTo;
                _tweenT = 0f;
                _userMoved = true;
                _movedByInput = true;
            }

            // Real movement during a modifier hold: a later chord revert only undoes snaps made after it.
            if (_modDown && _movedByInput) { _preModPos = _rawPos; _preModRot = _rawRot; }

            if (_in.SurfaceSnapHeld && !_shortcutLatch && !ctrl) SurfaceSnap();
        }

        // A shortcut chord was used during this modifier hold: undo whatever the snaps did to the target. In
        // MoveSelected go back to the document pose (only input moves were committed), else to the pre-hold pose.
        private void RevertChordSnaps()
        {
            bool driving = _mode == CursorMode.MoveSelected && _drivenIndex >= 0;
            if (driving && _sphereOn) CommitDragNow(); // the drag is input, not a snap: keep it
            var pos = driving ? _lastPos : _preModPos;
            var rot = driving ? _lastRot : _preModRot;
            if (Same(pos, rot, _rawPos, _rawRot)) return;
            _rawPos = pos;
            _rawRot = rot;
            _anchored = false;
        }

        // A world rotation about the piece's centre (the game's RotateX/RotateY with a centre, Obstacle.cs:621-648).
        private void Turn(Quaternion q)
        {
            HoldGrid();
            _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), q * _rawRot);
            _rawRot = q * _rawRot;
            _userMoved = true;
            _movedByInput = true;
            if (_tweenT >= 0f) { _tweenFrom = q * _tweenFrom; _tweenTo = q * _tweenTo; }
        }

        // Obstacle.LateUpdate: ray down from 1 m above the target, 11 m long; the moving piece itself is skipped.
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private void SurfaceSnap()
        {
            int n = Physics.RaycastNonAlloc(_rawPos + Vector3.up * SurfaceRayUp, Vector3.down, _hits, SurfaceRayLength, SurfaceMask, QueryTriggerInteraction.Ignore);
            int skip = _mode == CursorMode.MoveSelected ? _drivenIndex : -1;
            float best = float.MaxValue;
            Vector3? point = null;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.distance >= best || !h.collider) continue;
                if (skip >= 0 && _scene.IndexOf(h.collider.gameObject) == skip) continue;
                if (Picker.IsGhostCar(h.collider)) continue; // the replay's ghost car is not a surface
                best = h.distance;
                point = h.point;
            }
            if (point.HasValue && point.Value != _rawPos) { _rawPos = point.Value; _anchored = false; _userMoved = true; }
        }

        private void ComputeOutput(float dt)
        {
            OutputPose(out _outPos, out _outRot, out _angleAdj);

            if (_anchorHeld >= AnchorHoldDelay) AnchorSnap();

            IsInvalid = BelowDeathPlane();
        }

        /// <summary>The target pose after angle and grid snap (anchor snap excluded).</summary>
        private void OutputPose(out Vector3 pos, out Quaternion rot, out Vector3 angleAdj)
        {
            bool angle = AngleOn && AngleStep > 0f;
            rot = angle ? SnapAngles(_rawRot) : _rawRot;
            // The angle snap turns about the centre too, so a snapped piece does not jump sideways.
            var p = angle ? CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), rot) : _rawPos;
            angleAdj = p - _rawPos;
            pos = GridOn && !_anchored && !_rotHold && GridSize > 0f ? ToV(Snap.Grid(ToVec3(p), GridSize)) : p;
        }

        // First rotation since the last move with Grid on: start from the snapped pose the piece shows, then hold the grid.
        private void HoldGrid()
        {
            if (GridOn && GridSize > 0f && !_anchored && !_rotHold && !_movedByInput) _rawPos = _outPos - _angleAdj;
            _rotHold = true;
        }

        private Quaternion SnapAngles(Quaternion q)
        {
            var e = q.eulerAngles;
            return Quaternion.Euler(Snap.Angle(e.x, AngleStep), Snap.Angle(e.y, AngleStep), Snap.Angle(e.z, AngleStep));
        }

        private void AnchorSnap()
        {
            var moving = MovingBounds(_outPos, _outRot);
            if (!moving.HasValue) return;
            var reach = moving.Value;
            reach.Expand(2f * Snap.AnchorDistance + 0.1f);
            var neighbours = new List<Bounds3>();
            int skip = _mode == CursorMode.MoveSelected ? _drivenIndex : -1;
            for (int i = 0; i < _scene.Count; i++)
            {
                if (i == skip) continue; // never snap a piece to itself
                var b = CachedBounds(i);
                if (b.HasValue && reach.Intersects(b.Value)) neighbours.Add(ToBounds3(b.Value));
            }
            if (neighbours.Count == 0) return;
            var off = Snap.Anchor(new[] { ToBounds3(moving.Value) }, neighbours);
            if (!off.HasValue) return;
            var o = ToV(off.Value);
            if (o.sqrMagnitude < 1e-10f) { _anchored = true; return; }
            _outPos += o;
            _rawPos = _outPos - _angleAdj; // stays joined after Ctrl is released
            _anchored = true;
            _userMoved = true;
        }

        private Bounds? MovingBounds(Vector3 pos, Quaternion rot)
        {
            switch (_mode)
            {
                case CursorMode.Place:
                    return PieceBounds(_pieceId, pos, rot, Vector3.one);
                case CursorMode.MoveSelected when _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count:
                    var p = _s.Doc.Pieces[_drivenIndex];
                    return PieceBounds(p.Piece, pos, rot, HostLevelAdapter.ToVec(p.Scale));
                default:
                    return null;
            }
        }

        /// <summary>
        /// World AABB of a piece at a map pose, from the catalog bounds (relative to the pivot, native rotation and
        /// scale applied). Map scale is applied in the native frame (exact for axis-aligned scaling).
        /// </summary>
        private Bounds? PieceBounds(string pieceId, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            if (pieceId == null || !_cat.TryGet(pieceId, out var t) || t?.Info == null) return null;
            var info = t.Info;
            var nb = info.Bounds;
            var inv = Quaternion.Inverse(info.NativeRotation);
            bool scaled = scale != Vector3.one;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            for (int c = 0; c < 8; c++)
            {
                var corner = new Vector3((c & 1) == 0 ? nb.min.x : nb.max.x, (c & 2) == 0 ? nb.min.y : nb.max.y, (c & 4) == 0 ? nb.min.z : nb.max.z);
                if (scaled) corner = info.NativeRotation * Vector3.Scale(scale, inv * corner);
                var w = pos + rot * corner;
                min = Vector3.Min(min, w);
                max = Vector3.Max(max, w);
            }
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private Bounds? CachedBounds(int i)
        {
            if (_boundsCache.TryGetValue(i, out var b)) return b;
            b = LiveScene.WorldBounds(_scene.Get(i));
            _boundsCache[i] = b;
            return b;
        }

        private void OnSynced(EditChange c)
        {
            if (c.Kind == EditChangeKind.Updated) foreach (int i in c.Indexes) _boundsCache.Remove(i);
            else if (c.Kind == EditChangeKind.MarkersChanged)
            {
                // Undo/redo (or our own commit) of the marker being edited: the cursor goes to the document marker.
                var p = _mode == CursorMode.MarkerStart ? _s.Doc.Markers?.Start : _mode == CursorMode.MarkerFinish ? _s.Doc.Markers?.Finish : null;
                if (p != null) Teleport(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), keepCamera: true);
                RefreshMarkerGizmos();
            }
            else if (c.Kind != EditChangeKind.MetaChanged) _boundsCache.Clear();
        }

        private bool BelowDeathPlane()
        {
            float? deathY = DeathPlaneY();
            if (!deathY.HasValue) return false;
            var b = MovingBounds(_outPos, _outRot);
            float lowest = b.HasValue ? b.Value.min.y : _outPos.y;
            return lowest < deathY.Value;
        }

        private static float? DeathPlaneY()
        {
            try
            {
                var def = LiveScene.LevelDef();
                if (def && def.fogPlane) return def.fogPlane.transform.position.y - DeathPlaneBelowFog;
            }
            catch (Exception e) { LogOnce("fog", $"[Editor] death plane unavailable (logged once): {e.Message}"); }
            return null;
        }

        // The centre is eased (not the pivot), so a rotation, the quarter-turn tween included, turns the shown piece
        // about its centre. A change of centre (another piece) shifts the ease so the shown pivot does not jump.
        private void Ease(float dt)
        {
            var c = LocalCentre();
            if (c != _easedC) { _ease.Shift(_shownRot * (c - _easedC)); _easedC = c; _camRebase = true; }
            var targetC = _outPos + _outRot * c;
            var easedC = _ease.Update(dt, targetC);
            if ((easedC - targetC).sqrMagnitude < 1e-6f) { easedC = targetC; _ease.Reset(targetC); }
            if (_tweenT >= 0f)
            {
                _tweenT += dt / QuarterTurnSeconds;
                if (_tweenT >= 1f) _tweenT = -1f;
            }
            var rot = _outRot;
            if (_tweenT >= 0f)
            {
                var snapped = AngleOn && AngleStep > 0f;
                var to = snapped ? SnapAngles(_tweenTo) : _tweenTo;
                var from = _tweenFrom; // already the shown (snapped) rotation
                rot = Quaternion.Slerp(from, to, CubicInOut(_tweenT));
            }
            _shownRot = rot;
            _shownPos = easedC - rot * c;
        }

        // Symmetric accelerate / decelerate, no overshoot.
        private static float CubicInOut(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
        }

        /// <summary>
        /// Jumps the cursor. <paramref name="keepCamera"/>: the camera target keeps its world position (the jump is
        /// absorbed into an offset; from then on only movement moves the camera); else it follows the jump.
        /// </summary>
        private void Teleport(Vector3 pos, Quaternion rot, bool keepCamera)
        {
            if (keepCamera) _camRebase = true;
            else { _camOffset = Vector3.zero; _camRebase = false; }
            _rawPos = _outPos = _shownPos = pos;
            _rawRot = _outRot = _shownRot = rot;
            _preModPos = pos; // a chord revert must not jump back to a pose from before the teleport
            _preModRot = rot;
            _tweenT = -1f;
            _userMoved = false;
            _rotHold = false;
            _easedC = LocalCentre();
            _ease.Reset(pos + rot * _easedC);
        }

        private void Apply()
        {
            // The camera orbits the piece's visual centre (eased), so rotations (centre fixed) never move it; jumps that
            // are not movement (selection, undo/redo, another piece) are absorbed into _camOffset.
            var desired = _shownPos + _shownRot * _easedC;
            if (_camRebase) { _camOffset = _lastCamTarget - desired; _camRebase = false; }
            _lastCamTarget = desired + _camOffset;
            if (_target) _target.position = _lastCamTarget;

            bool place = _mode == CursorMode.Place;
            if (_ghost)
            {
                if (_ghost.activeSelf != place) _ghost.SetActive(place);
                if (place && _cat.TryGet(_pieceId, out var t))
                {
                    _ghost.transform.SetPositionAndRotation(_shownPos, _shownRot * t.Info.NativeRotation);
                    _ghost.transform.localScale = t.Info.NativeScale;
                    SetGhostInvalid(IsInvalid);
                }
            }

            bool driving = _mode == CursorMode.MoveSelected && _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count;
            // The document gets the target pose; snaps alone wait while a modifier is down (released without a
            // shortcut chord they commit, with one they are reverted).
            // A sphere drag commits once, on release (one undo step).
            if (driving && _userMoved && !_sphereOn && (!_modDown || _movedByInput) && !Same(_outPos, _outRot, _lastPos, _lastRot))
                CommitDriven(_outPos, _outRot);
            if (driving) PoseLive(_drivenIndex, _shownPos, _shownRot); // only the visual eases

            if (_mode == CursorMode.MarkerStart || _mode == CursorMode.MarkerFinish)
            {
                var g = _mode == CursorMode.MarkerStart ? _startGizmo : _finishGizmo;
                if (g)
                {
                    if (!g.activeSelf) g.SetActive(true);
                    g.transform.SetPositionAndRotation(_shownPos, Yaw(_shownRot));
                }
            }
        }

        private void CommitDriven(Vector3 pos, Quaternion rot)
        {
            var piece = _s.Doc.Pieces[_drivenIndex];
            var before = new Pose { Pos = piece.Pos, Rot = piece.Rot }; // SetPose copies
            var after = new Pose { Pos = ToArr(pos), Rot = ToArr(rot) };
            _lastPos = pos;
            _lastRot = rot;
            _s.Execute(new SetPose(_drivenIndex, before, after)); // consecutive moves merge (EditSession.MergeWindow)
        }

        // MoveSelected: the sphere drag so far goes to the document now, as one SetPose.
        private void CommitDragNow()
        {
            bool driving = _mode == CursorMode.MoveSelected && _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count;
            if (!driving || !_userMoved) return;
            OutputPose(out var pos, out var rot, out _);
            if (!Same(pos, rot, _lastPos, _lastRot)) CommitDriven(pos, rot);
        }

        /// <summary>Ends a sphere drag now, committing it (before a test drive or closing the editor).</summary>
        public void FinishDrag() => EndSphere();

        private void Place()
        {
            if (_mode == CursorMode.MoveSelected) return;
            if (_mode == CursorMode.Place)
            {
                if (string.IsNullOrEmpty(_pieceId) || !_cat.TryGet(_pieceId, out _)) { Plugin.Log.LogWarning("[Editor] place: no current piece"); return; }
                if (IsInvalid) { Plugin.Log.LogWarning("[Editor] place refused: below the death plane"); return; }
                int before = _s.Doc.Pieces.Count;
                _s.Execute(new AddPiece(new PieceRef
                {
                    Piece = _pieceId,
                    Pos = ToArr(_outPos),
                    Rot = ToArr(_outRot),
                    Scale = new[] { 1f, 1f, 1f },
                }, null));
                AfterAdd(before, $"placed {_pieceId} at {HostLevelAdapter.V(_outPos)}:");
                return;
            }
            if (IsInvalid) { Plugin.Log.LogWarning("[Editor] marker refused: below the death plane"); return; }
            var m = _s.Doc.Markers ?? new Markers();
            var pose = new Pose { Pos = ToArr(_outPos), Rot = ToArr(Yaw(_outRot)) };
            var after = new Markers
            {
                Start = _mode == CursorMode.MarkerStart ? pose : m.Start,
                Finish = _mode == CursorMode.MarkerFinish ? pose : m.Finish,
                Podium = m.Podium,
                Checkpoints = m.Checkpoints ?? new List<Pose>(),
            };
            _s.Execute(new SetMarkers(m, after)); // copies both
            Plugin.Log.LogInfo($"[Editor] {(_mode == CursorMode.MarkerStart ? "start" : "finish")} marker set at {HostLevelAdapter.V(_outPos)}");
        }

        // ------------------------------------------------------------ centre pivot and rotation sphere

        /// <summary>The moving piece's centre relative to its pivot, in the pose frame (zero for markers).</summary>
        private Vector3 LocalCentre()
        {
            switch (_mode)
            {
                case CursorMode.Place:
                    return CentrePivot.LocalCentre(_cat, _pieceId, Vector3.one);
                case CursorMode.MoveSelected when _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count:
                    var p = _s.Doc.Pieces[_drivenIndex];
                    return CentrePivot.LocalCentre(_cat, p.Piece, HostLevelAdapter.ToVec(p.Scale));
                default:
                    return Vector3.zero;
            }
        }

        private Vector3 RawCentre() => _rawPos + _rawRot * LocalCentre();

        private bool SphereAvailable =>
            (_mode == CursorMode.Place && _pieceId != null && _cat.TryGet(_pieceId, out _)) ||
            (_mode == CursorMode.MoveSelected && _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count);

        private float SphereRotateSpeed => Speed == CursorSpeed.Slow ? 0.25f : Speed == CursorSpeed.Fast ? 2f : 1f; // Obstacle.GetRotateSpeed

        private Camera ViewCamera => _cam != null && _cam.Camera ? _cam.Camera : Camera.main;

        // Obstacle.EnableRotation (Obstacle.cs:1090-1123): the sphere around the bounds (radius at least 3.5 m,
        // InputsUtils.GetObstacleBoundingSphere), the grab point where the camera looks at it from.
        private void BeginSphere()
        {
            _sphereOn = true;
            HoldGrid(); // the sphere sits on the snapped pose the piece shows
            var b = MovingBounds(_rawPos, _rawRot);
            float radius = Mathf.Max(MinSphereRadius, b.HasValue ? b.Value.extents.magnitude : 0f);
            _grabSphere = new InputsUtils.Sphere(RawCentre(), radius);
            var cam = ViewCamera;
            var from = cam ? cam.transform.position : _grabSphere.center + Vector3.up * radius;
            _grabPrev = _grabStart = _grabSphere.ClosestPoint(from);
            _wasGrabbing = _in.GrabHeld;
            _tweenT = -1f; // a running quarter-turn tween would fight the drag
            _sphere.Show(_grabSphere, _grabStart, _grabPrev, _wasGrabbing, cam, GhostMaterial(false));
            Plugin.Log.LogInfo($"[Editor] rotation sphere on (radius {radius:0.0} m): hold Grab and move to rotate");
        }

        /// <summary>Obstacle.DisableRotation (Obstacle.cs:1178-1191). In MoveSelected the drag commits right away (one undo step).</summary>
        private void EndSphere()
        {
            if (!_sphereOn) return;
            CommitDragNow();
            _sphereOn = false;
            _wasGrabbing = false;
            _sphere.Hide();
        }

        // Obstacle.Update, Free rotation type (Obstacle.cs:715-746): the grab point slides over the sphere with the
        // rotate input along the camera's up and right; while Grab is held the piece turns by the arc from the previous
        // grab point to the new one (InputsUtils.Sphere.GetGrabRotation), about the sphere centre (= the piece centre).
        private void SphereDrag(float dt)
        {
            _grabSphere.center = RawCentre(); // follows a surface snap, as the game re-reads it (Obstacle.cs:738-741)
            var cam = ViewCamera;
            var up = cam ? cam.transform.up : Vector3.up;
            var right = cam ? cam.transform.right : (_cam != null ? _cam.Right : Vector3.right);
            var v = Vector2.ClampMagnitude(_in.RotateAxis, 1f);
            var step = (up * v.y + right * v.x) * (SphereRotateSpeed * 5f * dt * 4f);
            var p = _grabSphere.ClosestPoint(_grabPrev + step);
            p = _grabSphere.ClampNorthHemisphere(p);
            bool grabbing = _in.GrabHeld;
            if (grabbing && !_wasGrabbing) _grabStart = _grabPrev; // Obstacle.Grab (Obstacle.cs:1274-1277)
            if (grabbing)
            {
                var q = _grabSphere.GetGrabRotation(_grabPrev, p);
                if (Quaternion.Angle(q, Quaternion.identity) > 1e-4f) Turn(q);
            }
            _grabPrev = p;
            _wasGrabbing = grabbing;
            _sphere.Update(_grabSphere, _grabStart, _grabPrev, grabbing);
        }

        // ------------------------------------------------------------ ghost

        private void RebuildGhost()
        {
            if (_ghost) UObject.Destroy(_ghost);
            _ghost = null;
            _ghostRenderers = Array.Empty<Renderer>();
            if (string.IsNullOrEmpty(_pieceId) || !_cat.TryGet(_pieceId, out var t) || t?.Prototype == null) return;
            try
            {
                var go = UObject.Instantiate(t.Prototype); // inactive like the prototype: configure before activating
                go.name = "MapEditorGhost";
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false; // no game logic (tile Start, culling)
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                foreach (var tr in go.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer = 2; // Ignore Raycast
                _ghostRenderers = go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in _ghostRenderers) r.shadowCastingMode = ShadowCastingMode.Off;
                _ghost = go;
                _ghostInvalid = !IsInvalid; // force the material write
                SetGhostInvalid(IsInvalid);
                go.SetActive(_mode == CursorMode.Place);
            }
            catch (Exception e)
            {
                LogOnce("ghost", $"[Editor] building the ghost failed (logged once): {e}");
                if (_ghost) UObject.Destroy(_ghost);
                _ghost = null;
            }
        }

        private void SetGhostInvalid(bool invalid)
        {
            if (!_ghost || invalid == _ghostInvalid) return;
            _ghostInvalid = invalid;
            var mat = GhostMaterial(invalid);
            if (mat == null) return;
            foreach (var r in _ghostRenderers)
            {
                if (!r) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        // The game's overlay materials (ObstacleManager); a tinted copy of a piece material if they are missing.
        private Material GhostMaterial(bool invalid)
        {
            if (invalid ? _invalidMat : _validMat) return invalid ? _invalidMat : _validMat;
            Material m = null;
            try
            {
                var om = ObstacleManager.instance;
                if (om)
                    m = invalid ? (om.invalidPlacementMaterial ? om.invalidPlacementMaterial : om.surfaceSwapPreviewMaterialInvalid)
                                : (om.surfaceSwapPreviewMaterialValid ? om.surfaceSwapPreviewMaterialValid : om.animatedObstaclePreviewMaterial);
            }
            catch (Exception e) { LogOnce("om", $"[Editor] ObstacleManager preview materials unavailable (logged once): {e.Message}"); }
            if (!m)
            {
                LogOnce("ghostmat", "[Editor] no ObstacleManager preview material in this level; the ghost uses a tinted material");
                var src = _ghostRenderers.FirstOrDefault(r => r && r.sharedMaterial)?.sharedMaterial;
                if (src)
                {
                    m = new Material(src) { name = invalid ? "MapEditorGhostInvalid" : "MapEditorGhostValid" };
                    var col = invalid ? new Color(1f, 0.15f, 0.15f, 0.5f) : new Color(0.3f, 0.8f, 1f, 0.5f);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", col);
                    _ownedMats.Add(m);
                }
            }
            if (invalid) _invalidMat = m; else _validMat = m;
            return m;
        }

        // ------------------------------------------------------------ markers

        private void CreateMarkerGizmos()
        {
            try
            {
                _startGizmo = MarkerGizmo("MapEditorStartMarker", new Color(0.2f, 0.9f, 0.3f));
                _finishGizmo = MarkerGizmo("MapEditorFinishMarker", new Color(0.95f, 0.2f, 0.2f));
            }
            catch (Exception e) { LogOnce("gizmo", $"[Editor] marker gizmos unavailable (logged once): {e}"); }
            RefreshMarkerGizmos();
        }

        /// <summary>A post (2 m) with an arrow along +Z at its top. Layer 2, no colliders.</summary>
        private GameObject MarkerGizmo(string name, Color color)
        {
            var root = new GameObject(name);
            var mat = GizmoMaterial(color);
            void Part(PrimitiveType type, Vector3 pos, Vector3 scale)
            {
                var p = GameObject.CreatePrimitive(type);
                foreach (var c in p.GetComponents<Collider>()) UObject.Destroy(c);
                p.layer = 2;
                p.transform.SetParent(root.transform, false);
                p.transform.localPosition = pos;
                p.transform.localScale = scale;
                var r = p.GetComponent<Renderer>();
                if (r) { r.shadowCastingMode = ShadowCastingMode.Off; if (mat) r.sharedMaterial = mat; }
            }
            Part(PrimitiveType.Cylinder, new Vector3(0f, 1f, 0f), new Vector3(0.3f, 1f, 0.3f)); // post
            Part(PrimitiveType.Cube, new Vector3(0f, 2f, 0.9f), new Vector3(0.25f, 0.25f, 1.8f)); // arrow shaft
            Part(PrimitiveType.Cube, new Vector3(0f, 2f, 1.9f), new Vector3(0.7f, 0.25f, 0.25f)); // arrow head
            root.layer = 2;
            root.SetActive(false);
            return root;
        }

        private Material GizmoMaterial(Color color)
        {
            foreach (var name in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
            {
                var sh = Shader.Find(name);
                if (sh == null || !sh.isSupported) continue;
                var m = new Material(sh) { name = "MapEditorGizmo" };
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                if (m.HasProperty("_Color")) m.SetColor("_Color", color);
                _ownedMats.Add(m);
                LogOnce("gizmoshader", $"[Editor] marker gizmos use shader '{name}'");
                return m;
            }
            LogOnce("gizmoshader", "[Editor] no unlit shader found; marker gizmos keep the primitive material");
            return null;
        }

        private void RefreshMarkerGizmos()
        {
            var m = _s.Doc.Markers;
            Show(_startGizmo, _mode == CursorMode.MarkerStart ? null : m?.Start, _mode == CursorMode.MarkerStart);
            Show(_finishGizmo, _mode == CursorMode.MarkerFinish ? null : m?.Finish, _mode == CursorMode.MarkerFinish);

            void Show(GameObject g, Pose p, bool editing)
            {
                if (!g || editing) return; // the edited one follows the cursor in Apply
                g.SetActive(p != null);
                if (p != null) g.transform.SetPositionAndRotation(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot));
            }
        }

        // ------------------------------------------------------------ teardown

        /// <summary>Destroys the ghost, the marker gizmos and owned materials. The live scene stays.</summary>
        public void Dispose()
        {
            try { EndSphere(); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] committing the sphere drag on dispose failed: {e}"); _sphereOn = false; }
            ReleaseDriven();
            _scene.Synced -= OnSynced;
            _sphere.Dispose();
            _highlight.Dispose();
            if (_ghost) UObject.Destroy(_ghost);
            if (_startGizmo) UObject.Destroy(_startGizmo);
            if (_finishGizmo) UObject.Destroy(_finishGizmo);
            foreach (var m in _ownedMats) if (m) UObject.Destroy(m);
            _ownedMats.Clear();
            _ghost = _startGizmo = _finishGizmo = null;
        }

        // ------------------------------------------------------------ helpers

        // The driven piece's live object shows the eased pose; when it stops being driven it goes back to the
        // document pose (any snap still waiting on a modifier is dropped).
        private void ReleaseDriven()
        {
            int i = _drivenIndex;
            if (i < 0 || i >= _s.Doc.Pieces.Count) return;
            var p = _s.Doc.Pieces[i];
            PoseLive(i, HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot));
        }

        private void PoseLive(int index, Vector3 pos, Quaternion rot)
        {
            var go = _scene.Get(index);
            if (!go || !_cat.TryGet(_s.Doc.Pieces[index].Piece, out var t) || t?.Info == null) return;
            go.transform.localPosition = pos;
            go.transform.localRotation = rot * t.Info.NativeRotation;
        }

        private static Quaternion Yaw(Quaternion q)
        {
            var f = q * Vector3.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        private static bool Same(Vector3 p, Quaternion r, Vector3 p2, Quaternion r2) =>
            (p - p2).sqrMagnitude <= PosEpsilon * PosEpsilon && Quaternion.Angle(r, r2) <= AngleEpsilon;

        private static float[] ToArr(Vector3 v) => new[] { v.x, v.y, v.z };
        private static float[] ToArr(Quaternion q) => new[] { q.x, q.y, q.z, q.w };
        private static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Vector3 ToV(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        private static Bounds3 ToBounds3(Bounds b) => new Bounds3(ToVec3(b.min), ToVec3(b.max));

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(msg);
        }

        /// <summary>Port of the game's <c>SecondOrderEulerSystemValue</c> (initialization factor 0) on three axes.</summary>
        private sealed class Ease3
        {
            private readonly float _w, _z, _wd, _k1, _k2;
            private Vector3 _value, _delta;

            public Ease3(float frequencyHz, float damping)
            {
                _w = Mathf.PI * 2f * frequencyHz;
                _z = damping;
                _wd = _w * Mathf.Sqrt(Mathf.Abs(damping * damping - 1f));
                _k1 = damping / (Mathf.PI * frequencyHz);
                _k2 = 1f / (_w * _w);
            }

            public void Reset(Vector3 v) { _value = v; _delta = Vector3.zero; }

            /// <summary>Moves the value (not the target) by <paramref name="d"/>, keeping the velocity.</summary>
            public void Shift(Vector3 d) => _value += d;

            public Vector3 Update(float dt, Vector3 target)
            {
                if (dt <= 0f) return _value;
                float k1, k2;
                if (_w * dt < _z)
                {
                    k1 = _k1;
                    k2 = Mathf.Max(_k2, Mathf.Max(dt * dt / 2f + dt * _k1 / 2f, dt * _k1));
                }
                else
                {
                    float e = Mathf.Exp(-_z * _w * dt);
                    float b = 2f * e * (_z <= 1f ? Mathf.Cos(dt * _wd) : (float)Math.Cosh(dt * _wd));
                    float a = e * e;
                    float t = dt / (1f + a - b);
                    k1 = (1f - a) * t;
                    k2 = dt * t;
                }
                _value += dt * _delta;
                _delta += dt * (target - _value - k1 * _delta) / k2;
                return _value;
            }
        }
    }
}
