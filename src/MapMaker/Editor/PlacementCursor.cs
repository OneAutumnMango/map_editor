using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Building;
using MapMaker.Catalog;
using MapMaker.Format;
using MapMaker.Format.Catalog;
using MapMaker.Format.Editing;
using Obstacles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Utils.Inputs;
using UObject = UnityEngine.Object;
using Pose = MapMaker.Format.Pose;

namespace MapMaker.Editor
{
    /// <summary>Place and Marker*: an item is in hand. Select: empty hands. Scale: the gizmo on the selected piece.</summary>
    public enum CursorMode { Place, Select, Scale, MarkerStart, MarkerFinish, MarkerPodium }

    /// <summary>The game's <c>ObstacleSpeedMode</c>: move 1 / 8 / 30 m/s, world-Y turn 5 / 20 / 50 (× 5) °/s. Faster is the editor's own: 60 m/s, turns as Fast.</summary>
    public enum CursorSpeed { Slow, Standard, Fast, Faster }

    /// <summary>
    /// The placement cursor (spec "Architecture", spike §8). Reproduces <c>Obstacles.Obstacle</c>'s movement on an
    /// invisible target: camera-relative XZ at speed × 2 and Y at speed × 1, the speed cycle, Shift surface snap
    /// (ray down 11 m from 1 m above), the R quarter turn (0.4 s cubic in-out tween; the game's 0.75 s BackOut overshoots), numpad yaw/pitch and
    /// the game's rotation sphere (hold EnableRotation, drag with Grab; E7). Every rotation turns the piece about its
    /// visual centre (<see cref="CentrePivot"/>), as the game does for obstacles with a centre (Obstacle.RotateY,
    /// Obstacle.cs:636-648). The shown pose follows the target through the game's second-order easing (the centre
    /// is eased; rotation is hard-locked as in <c>Obstacle.OnValidate</c>). Grid/angle snap (ours) and anchor snap
    /// (<see cref="FaceSnap"/>) apply on top.
    /// The user never picks a mode: taking a piece or marker puts it in hand, <see cref="Drop"/> empties the hands.
    /// <list type="bullet">
    /// <item><b>Place</b> (holding a piece): a ghost of <see cref="CurrentPieceId"/>; a press of place (Enter) runs <see cref="AddPiece"/>. LMB on a piece or marker drops the ghost and selects it.</item>
    /// <item><b>Select</b> (empty hands, the initial state): LMB selects a piece (Ctrl+LMB toggles one, a re-click deselects it, empty space clears);
    /// a drag from empty space box-selects what has its centre inside (Ctrl adds); Ctrl+A selects all. The cursor drives the selection: one piece as merged <see cref="SetPose"/>s, several as
    /// merged <see cref="Batch"/>es of them, about the pivot at the centre of their world bounds.</item>
    /// <item><b>Scale</b> (B, E8): as Select (pieces only), plus the <see cref="ScaleGizmo"/> handles; dragging one scales the
    /// piece along that local axis about its centre (one <see cref="SetTransform"/> per drag).</item>
    /// <item><b>MarkerStart / MarkerFinish / MarkerPodium</b> (holding a marker): the cursor drives that marker's gizmo; a press of place commits <see cref="SetMarkers"/>.</item>
    /// </list>
    /// R / Shift+R / Alt+R: 90° yaw / pitch / roll. H / J / K: mirror X / Y / Z (the held piece, one selected piece in
    /// its local axes, or several across a world plane through their centre). G (hold): anchor snap, X: its next joint, V: without turning. Delete / Ctrl+C / Ctrl+V / Ctrl+D / Ctrl+R (repeat step) / Ctrl+Z / Ctrl+Y go through the session. P: eyedropper.
    /// The editor <see cref="EditorController.Target"/> (what the camera orbits) follows the shown position.
    /// </summary>
    public sealed class PlacementCursor
    {
        // ---- game values (Obstacle.cs) ----
        public const float SurfaceRayUp = 1f;
        public const float DefaultSnapRange = 10f;
        /// <summary>Metres between the joined ends (anchor snap) or down to the surface (surface snap), config [Editor] SnapRange; beyond it the piece doesn't snap.</summary>
        public static float SnapRange => Plugin.SnapRange != null ? Mathf.Clamp(Plugin.SnapRange.Value, 1f, 100f) : DefaultSnapRange;
        public const int SurfaceMask = 1 << 0; // brief: layer 0
        public const float QuarterTurnSeconds = 0.4f; // ours: the game's 0.75 s BackOut overshoots (user feedback)
        public const float EaseFrequency = 2f, EaseDamping = 1f; // EasedPosition defaults
        public const float MouseRotateScale = 0.035f; // Obstacle.HandleMouseOrbitalInputs (applied in EditorInput)
        public const float MinSphereRadius = 3.5f;    // InputsUtils.GetObstacleBoundingSphere
        public const float DeathPlaneBelowFog = 3.5f; // PlayerNetworking.FixedUpdate
        // ---- ours ----
        public const float AnchorHoldDelay = 0.15f; // G must be held this long before anchor snap
        private const float PosEpsilon = 1e-4f, AngleEpsilon = 0.01f;
        // Smallest sphere drag step taken as a turn: above float noise in the grab point, below a one-pixel drag.
        private const float SphereEpsilon = 0.005f;

        private readonly EditSession _s;
        private readonly LiveScene _scene;
        private readonly Picker _picker;
        private readonly EditorInput _in;
        private readonly EditorCamera _cam;
        private readonly Transform _target;
        private readonly IPieceCatalog _cat;
        private readonly List<string> _roadPieces;

        private string _pieceId;
        private Vector3 _heldScale = Vector3.one; // Place: the map scale the next place uses (H/J/K mirror it); reset per piece
        private string _heldSurface;           // Place: the surface the eyedropper took; reset per piece
        private string _heldEdge;              // and its edge surface
        private string _heldText, _heldColor;  // and, of an asset, its text and colour
        private CursorMode _mode = CursorMode.Select;
        private Vector3 _rawPos;               // the invisible target
        private Quaternion _rawRot = Quaternion.identity; // map rotation (native rotation excluded)
        private Vector3 _outPos;               // after snaps
        private Quaternion _outRot = Quaternion.identity;
        private readonly Ease3 _ease = new Ease3(EaseFrequency, EaseDamping);
        private Vector3 _shownPos;
        private Quaternion _shownRot = Quaternion.identity;
        private bool _anchored, _shortcutLatch;
        private bool _userMoved; // input changed the target since the last teleport (Select commits only then)
        // A selection was just seeded: until input moves it, no grid or angle snap, so the piece shows its document
        // pose exactly (user report: selecting moved and raised it until deselected).
        private bool _seedHold;
        private bool SeedHeld => _seedHold && !_userMoved;
        // Set on a new selection: movement keys / surface snap already held then are ignored until released once.
        private bool _moveLatch, _snapLatch;
        // Grid-step taps (W, A, S, D, E, Q): with the grid on a press moves one grid step; held past
        // GridStep.TapSeconds the key moves continuously.
        private readonly KeyTap[] _taps = { new KeyTap(), new KeyTap(), new KeyTap(), new KeyTap(), new KeyTap(), new KeyTap() };
        private float _anchorHeld;
        private int _nextJoints; // X presses not applied yet
        private bool _noTurn; // V was used during this G hold: snap without turning until G is released
        // Modifier hold (Ctrl/Shift/G/LT/LB): snaps alone do not commit while it is down; a shortcut chord during it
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
        private int _lockAxis = -1; // world axis (0, 1, 2) the sphere drag is locked to; -1: free
        // Locked drag with angle snap: the rotation shown when the grab began and the angle dragged since.
        private Quaternion? _lockStart;
        private float _lockTotal;
        // The rotation came from a locked drag: no Euler angle snap (it would leave the axis) until a new rotation.
        private bool _exactRot;
        // Grid hold: after a rotation the grid snap waits for the next move, so turning about the centre with Grid on
        // does not re-snap the pivot (which would shift the centre).
        private bool _rotHold;
        // Camera target (E7 polish): eased centre + offset; see Apply.
        private Vector3 _camOffset, _lastCamTarget;
        private bool _camRebase, _restoring;
        private readonly SelectionHighlight _highlight = new SelectionHighlight();
        private InputsUtils.Sphere _grabSphere;
        private Vector3 _grabPrev, _grabStart;

        // Anchor snap (E8): while G is held the output shows the flush fit (the target stays free underneath, so
        // moving slides between faces); releasing G keeps the fit.
        private bool _anchorLive;
        private Vector3 _anchorPos;
        private Quaternion _anchorRot;
        private GameObject _anchorPreview;
        private bool _surfaceSuppressed; // Shift+R used this Shift hold: no surface snap until Shift is released

        // Scale tool (E8).
        private readonly ScaleGizmo _gizmo = new ScaleGizmo();
        private int _scaleHandle = ScaleGizmo.None, _hoverHandle = ScaleGizmo.None;
        private Vector3 _scaleDir, _scaleOrigin, _scale0;
        private Vector3 _scalePos0;
        private Quaternion _scaleRot0;
        private float _scaleT0, _scaleExtent0;
        private ScaleMember[] _scaleMembers = Array.Empty<ScaleMember>(); // the pieces the drag scales (none while held)
        private struct ScaleMember { public int Index; public Vector3 Pos0, Pos, Scale0, Scale; public Quaternion Rot; }
        private Vector2 _scaleMouse0;
        public const float ScaleSnapStep = 0.25f;

        private bool _heldGizmo;                // Place: B shows the scale handles on the held piece
        private int _drivenIndex = -1;          // Select / Scale: the primary piece; the cursor drives its pose
        private Vector3 _lastPos;               // ... and its last committed / seen pose
        private Quaternion _lastRot;
        // The driven selection (ascending indexes, the primary included). With several pieces the cursor still drives
        // the primary's pose, but its "centre" is the group pivot (_groupCentre, in the primary's frame), so turns go
        // about the pivot; every other member follows by GroupEdits.Follow from its pose at the seed.
        private int[] _drivenSet = Array.Empty<int>();
        private Vector3[] _memberStartPos = Array.Empty<Vector3>(), _memberLastPos = Array.Empty<Vector3>();
        private Quaternion[] _memberStartRot = Array.Empty<Quaternion>(), _memberLastRot = Array.Empty<Quaternion>();
        private Vector3[] _memberScale = Array.Empty<Vector3>(); // at the seed (group pivot follows scale changes)
        private int _primaryK;                  // the primary's position in _drivenSet
        private Vector3 _pos0;                  // the primary's pose at the seed
        private Quaternion _rot0;
        private Vector3 _groupCentre;           // group pivot relative to the primary's pivot, primary frame
        private bool _liveValid;                // the live objects show _liveShownPos/_liveShownRot (group only)
        private Vector3 _liveShownPos;
        private Quaternion _liveShownRot;
        private readonly List<GameObject> _highlightObjects = new List<GameObject>();
        // Selected markers driven with the selection (index = (int)MarkerKind). They follow the primary
        // as the other members do (yaw only, committed by SetMarkers); with no piece selected the last selected
        // marker is the primary (_primaryMarker) and _drivenIndex is -1.
        private const int MarkerCount = 3;
        private readonly bool[] _markerDriven = new bool[MarkerCount];
        private readonly Vector3[] _markerStartPos = new Vector3[MarkerCount], _markerLastPos = new Vector3[MarkerCount];
        private readonly Quaternion[] _markerStartRot = new Quaternion[MarkerCount], _markerLastRot = new Quaternion[MarkerCount];
        private int _primaryMarker = -1;
        private int DrivenMarkerCount => _markerDriven.Count(d => d);
        private bool Group => _drivenSet.Length + DrivenMarkerCount > 1;

        private GameObject _ghost;
        private MapDocument _blueprint; // the held blueprint (CurrentPieceId is its "blueprint:" id), else null
        private Renderer[] _ghostRenderers = Array.Empty<Renderer>();
        private bool _ghostInvalid;
        private Material _validMat, _invalidMat;
        private readonly List<Material> _ownedMats = new List<Material>();
        private GameObject _startGizmo, _finishGizmo, _podiumGizmo;
        private static bool IsMarkerMode(CursorMode m) => m >= CursorMode.MarkerStart;
        private static MarkerKind KindOf(CursorMode m) => (MarkerKind)(m - CursorMode.MarkerStart);
        private static string NameOf(int m) => ((MarkerKind)m).ToString().ToLowerInvariant();
        private GameObject Gizmo(int m) => m == 0 ? _startGizmo : m == 1 ? _finishGizmo : _podiumGizmo;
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
                if (_pieceId != value) { _heldScale = Vector3.one; _heldSurface = _heldEdge = _heldText = _heldColor = null; _lockAxis = -1; } // a mirror is per piece (its scale is in that piece's native frame)
                _pieceId = value;
                _blueprint = Blueprints.IsId(value) ? BlueprintStore.Load(value) : null;
                RebuildGhost();
                int i = _roadPieces.IndexOf(value);
                Plugin.Log.LogInfo($"[Editor] piece: {value ?? "(none)"}" + (i >= 0 ? $" ({i + 1}/{_roadPieces.Count})" : ""));
            }
        }

        /// <summary>The cursor drives the selection (Select with something selected, and Scale).</summary>
        private bool Drives => (_mode == CursorMode.Select && _s.Selection.Total > 0) || _mode == CursorMode.Scale;
        private bool DrivingPiece => Drives && _drivenIndex >= 0 && _drivenIndex < _s.Doc.Pieces.Count;
        /// <summary>Select with only markers selected: the cursor drives the primary marker.</summary>
        private bool DrivingMarker => Drives && _drivenIndex < 0 && _primaryMarker >= 0 && MarkerAt(_primaryMarker) != null;
        private bool DrivingAny => DrivingPiece || DrivingMarker;
        private bool SelectTool => _mode == CursorMode.Select || _mode == CursorMode.Scale;

        /// <summary>A piece or a marker is in hand (Enter places it).</summary>
        public bool Holding => _mode == CursorMode.Place || IsMarkerMode(_mode);

        /// <summary>The name of what is in hand.</summary>
        public string HeldName => IsMarkerMode(_mode) ? $"{KindOf(_mode)} marker" : _pieceId;

        /// <summary>A marker is in hand: it turns about Y only.</summary>
        public bool HoldingMarker => IsMarkerMode(_mode);

        /// <summary>The rotation the held item would be placed with (a marker: yaw only).</summary>
        public Vector3 HeldEuler => IsMarkerMode(_mode) ? new Vector3(0f, Yaw(_outRot).eulerAngles.y, 0f) : _outRot.eulerAngles;

        /// <summary>Gives the held item exactly this rotation (no angle snap), about its centre; a marker takes <c>euler.y</c> only.</summary>
        public void SetHeldEuler(Vector3 euler)
        {
            if (!Holding) return;
            var to = IsMarkerMode(_mode) ? Quaternion.Euler(0f, euler.y, 0f) : Quaternion.Euler(euler);
            HoldGrid();
            _anchored = false;
            _tweenT = -1f;
            _lockStart = null;
            _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), to);
            _rawRot = to;
            _exactRot = true;
            _userMoved = true;
            _recentre = true;
            OutputPose(out _outPos, out _outRot, out _angleAdj); // HeldEuler reads it before the next Tick
        }

        /// <summary>What the held item carries besides its piece and rotation; setting <see cref="CurrentPieceId"/> resets it.</summary>
        public (Vector3 Scale, string Surface, string Edge, bool ExactRot, string Text, string Color) HeldExtras
        {
            get => (_heldScale, _heldSurface, _heldEdge, _exactRot, _heldText, _heldColor);
            set => (_heldScale, _heldSurface, _heldEdge, _exactRot, _heldText, _heldColor) = value;
        }

        /// <summary>Nothing held or selected: the cursor is just the camera's focus point, moved at constant speed.</summary>
        public bool EmptyHands => _mode == CursorMode.Select && _s.Selection.Total == 0;
        private bool _wasEmpty = true; // the constructor already has the cursor on the camera target

        /// <summary>Empties the hands: nothing held, nothing selected.</summary>
        public void Drop()
        {
            Mode = CursorMode.Select;
            _s.Selection.Clear();
        }

        public CursorMode Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                if (value == CursorMode.Scale && !(_s.Selection.Primary is int sc && sc >= 0 && sc < _s.Doc.Pieces.Count))
                {
                    UI.Toast.Show(Holding ? "Scale: select a piece first (Esc, then click it)" : "Scale: select a piece first (click it)", 2);
                    Plugin.Log.LogInfo("[Editor] scale mode refused: nothing selected");
                    return;
                }
                CancelScaleDrag();
                CancelBox();
                EndSphere();
                _lockAxis = -1;
                ReleaseDriven();
                bool keepDriven = Drives && (value == CursorMode.Select || value == CursorMode.Scale);
                _mode = value;
                if (Holding) _s.Selection.Clear(); // an item in hand: nothing stays selected for Delete, copy or the inspector
                if (!keepDriven) ForgetDriven(); // Select <-> Scale keeps driving the same piece (no camera jump)
                _anchored = false;
                _anchorLive = false;
                if (value != CursorMode.Scale) _gizmo.Hide();
                _heldGizmo = false;
                _snapDirty = true; // other pieces are snap targets now
                if (IsMarkerMode(value))
                {
                    var p = MarkerAt((int)KindOf(value));
                    // Only a switch by the user takes the camera to the marker; a restore (test drive, session change) keeps it.
                    if (p != null) Teleport(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), keepCamera: _restoring);
                }
                RefreshMarkerGizmos();
                Plugin.Log.LogInfo($"[Editor] mode: {value}" + (value == CursorMode.Select && _s.Selection.Primary == null ? " (empty hands)" : ""));
            }
        }

        public CursorSpeed Speed { get; set; } = CursorSpeed.Standard;
        /// <summary>Grid snap of the position (step <see cref="GridSize"/>). On by default (E8).</summary>
        public bool GridOn { get; set; } = true;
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
            UpdateDeathPlane(dt);
            if (_in.SpeedCyclePressed)
            {
                Speed = Speed == CursorSpeed.Faster ? CursorSpeed.Slow : Speed + 1;
                Plugin.Log.LogInfo($"[Editor] speed: {Speed} ({MoveSpeed} m/s)");
            }
            // B with a piece in hand puts the handles on it; otherwise it is the scale tool for the selection.
            if (_in.ScaleTogglePressed)
            {
                if (_mode == CursorMode.Place) { CancelScaleDrag(); _heldGizmo = !_heldGizmo; if (!_heldGizmo) _gizmo.Hide(); }
                else Mode = _mode == CursorMode.Scale ? CursorMode.Select : CursorMode.Scale;
            }
            if (_in.MiddleClicked() && !Picker.PointerOverUi() && _scaleHandle == ScaleGizmo.None) { EndDrags(); Eyedrop(); }
            if (_in.EscapePressed)
            {
                if (_boxing) CancelBox(); // the selection stays
                else if (_scaleHandle != ScaleGizmo.None) CancelScaleDrag();
                else if (Holding) Drop();
                else Deselect();
            }
            if (_in.ClickPressed && !_in.RotateHeld) // while rotating, LMB is the sphere's Grab
            {
                if (Picker.PointerOverUi()) Plugin.Log.LogInfo("[Editor] click ignored: the pointer is over UI");
                else if ((_mode == CursorMode.Scale || (_mode == CursorMode.Place && _heldGizmo)) &&
                         _gizmo.HitTest(_in.MousePos, ViewCamera) is int h && h != ScaleGizmo.None) BeginScaleDrag(h);
                else if (Holding) PickFromHand(); // only Enter places
                else Pick();
            }

            if (_boxing) BoxDrag();

            if (SelectTool) FollowSelection();
            SyncEmptyHands();

            _dt = dt;
            if (_scaleHandle != ScaleGizmo.None && _mode == CursorMode.Place)
            {
                ScaleDrag();
                ComputeOutput(dt);
                Ease(dt);
                Apply();
                UpdateGizmo();
                return;
            }
            if (_scaleHandle != ScaleGizmo.None)
            {
                ScaleDrag(); // the piece is frozen in place while a handle is dragged
                _recentre = true;
                ApplyCamera(_shownPos + _shownRot * _easedC);
                UpdateGizmo();
                UpdateHighlight();
                return;
            }

            Move(dt);
            if (_movedByInput) _recentre = true; // move, turn, quarter turn, sphere: the camera re-centres on the piece
            ComputeOutput(dt);
            if (_anchorLive) _recentre = true;
            Ease(dt);
            Apply();
            UpdateGizmo();
            UpdateAnchorPreview();

            if (_in.PlaceCompleted) Place();
            UpdateHighlight();
            PreviewHostMarkers();
        }

        private MapMaker.Building.HostLevelAdapter _previewed; // the build whose objects were last moved

        // The level's start gate, finish structure and podium follow the marker gizmos while editing (not only after a
        // rebuild). The next build applies the document markers properly (spawns, checkpoints, death plane).
        private void PreviewHostMarkers()
        {
            try
            {
                var a = MapMaker.Building.MapBuilder.LastAdapter;
                if (a == null) return;
                _previewed = a;
                if (_startGizmo && _startGizmo.activeSelf) a.PreviewStart(_startGizmo.transform.position, _startGizmo.transform.rotation);
                if (_finishGizmo && _finishGizmo.activeSelf) a.PreviewFinish(_finishGizmo.transform.position, _finishGizmo.transform.rotation);
                else if (_finishGizmo) a.UnpreviewFinish();
                if (_podiumGizmo && _podiumGizmo.activeSelf) a.PreviewPodium(_podiumGizmo.transform.position, _podiumGizmo.transform.rotation);
                else if (_podiumGizmo) a.UnpreviewPodium();
            }
            catch (Exception e) { UI.UiKit.LogOnce("previewMarkers", $"[Editor] moving the start gate / finish with the markers failed (logged once): {e}"); }
        }

        // Closing (test drive, exit, another session) with a marker that was previewed but never placed.
        private void Unpreview()
        {
            try
            {
                if (_previewed == null || _previewed != MapMaker.Building.MapBuilder.LastAdapter) return;
                if (MarkerAt((int)MarkerKind.Finish) == null) _previewed.UnpreviewFinish();
                if (MarkerAt((int)MarkerKind.Podium) == null) _previewed.UnpreviewPodium();
            }
            catch (Exception e) { UI.UiKit.LogOnce("unpreviewMarkers", $"[Editor] putting the finish / podium back failed (logged once): {e}"); }
        }

        private void UpdateHighlight()
        {
            _highlightObjects.Clear();
            if (_s.Selection.Count > 0)
                foreach (int i in _s.Selection.Indexes)
                    if (i < _scene.Count) _highlightObjects.Add(_scene.Get(i));
            foreach (var m in _s.Selection.Markers)
            {
                var g = Gizmo((int)m);
                if (g && g.activeSelf) _highlightObjects.Add(g);
            }
            _highlight.Set(_highlightObjects);
        }

        /// <summary>Settings are being restored (until <see cref="PlaceAt"/>): a mode switch keeps the camera.</summary>
        public void BeginRestore() => _restoring = true;

        /// <summary>Puts the Place cursor's pivot at <paramref name="pivot"/> (settings restored after a test drive or a session change); the camera stays.</summary>
        public void PlaceAt(Vector3 pivot)
        {
            _restoring = false;
            _wasEmpty = EmptyHands; // this call positions the cursor itself: SyncEmptyHands must not
            if (_mode == CursorMode.Place || (IsMarkerMode(_mode) && MarkerAt((int)KindOf(_mode)) == null))
                Teleport(pivot, _rawRot, keepCamera: true);
        }

        /// <summary>Moves the cursor's pivot AND the camera to <paramref name="pivot"/> (a loaded map, which may be far away).</summary>
        public void FocusAt(Vector3 pivot)
        {
            _restoring = false;
            _wasEmpty = EmptyHands; // this call positions the cursor itself: SyncEmptyHands must not
            Teleport(pivot, _rawRot, keepCamera: false);
        }

        private float MoveSpeed => Speed == CursorSpeed.Slow ? 1f : Speed == CursorSpeed.Fast ? 30f : Speed == CursorSpeed.Faster ? 60f : 8f;
        private float TurnSpeed => (Speed == CursorSpeed.Slow ? 5f : Speed >= CursorSpeed.Fast ? 50f : 20f) * 5f;

        private void Shortcuts()
        {
            // A document shortcut first ends any drag: a scale drag is dropped, a sphere drag is committed (so the
            // document, the live scene and undo stay in step).
            if (_in.Undo) { EndDrags(); if (_s.Undo()) Plugin.Log.LogInfo("[Editor] undo"); return; }
            if (_in.Redo) { EndDrags(); if (_s.Redo()) Plugin.Log.LogInfo("[Editor] redo"); return; }
            if (_in.Copy) { EndDrags(); if (_s.Copy()) Plugin.Log.LogInfo($"[Editor] copied {_s.Clipboard.Count} piece(s): [{string.Join(", ", _s.Selection.Indexes)}]"); return; }
            if (_in.Paste) { EndDrags(); PasteAt(EmptyHands ? GridSnapped(_outPos) : _outPos); return; }
            if (_in.Duplicate) { EndDrags(); Duplicate(); return; }
            if (_in.Repeat) { EndDrags(); Repeat(); return; }
            if (_in.Eyedropper) { EndDrags(); Eyedrop(); return; }
            if (_in.SelectAll)
            {
                EndDrags();
                Mode = CursorMode.Select;
                _s.Selection.SelectAll();
                int markers = _s.Selection.Total - _s.Selection.Count;
                Plugin.Log.LogInfo($"[Editor] selected all ({_s.Selection.Count} pieces" + (markers > 0 ? $" and {markers} marker(s))" : ")"));
                return;
            }
            if (_in.MirrorAxis is int axis && axis >= 0) { EndDrags(); Mirror(axis); return; }
            if (_in.Delete && _s.Selection.Count > 0)
            {
                var idx = _s.Selection.Indexes;
                string what = idx.Count == 1 ? $"[{idx[0]}] {_s.Doc.Pieces[idx[0]].Piece}" : $"{idx.Count} pieces";
                EndDrags();
                ReleaseDriven();
                ForgetDriven();
                _s.Execute(GroupEdits.RemoveAll(idx)); // one undo step
                Plugin.Log.LogInfo($"[Editor] deleted {what}");
                if (_mode == CursorMode.Scale) Mode = CursorMode.Select;
            }
        }

        public static string MirrorToast(int axis) => "Mirrored across " + "XYZ"[axis];
        public const string MarkersNoMirrorToast = "Markers can't be mirrored";

        // H / J / K (spec section 6). Place: the held piece's scale (the next place uses it). One selected piece: one
        // SetTransform in its local axes, visual centre fixed. Several: one Batch of SetTransforms reflecting the layout across the world plane
        // through the group centre. Map scale is indexed in the native frame, so the axis goes through NativeRotation.
        private void Mirror(int axis)
        {
            if (_mode == CursorMode.Place)
            {
                if (_blueprint != null) { UI.Toast.Show("Blueprints can't be mirrored while held", 2); return; }
                if (string.IsNullOrEmpty(_pieceId) || !_cat.TryGet(_pieceId, out _)) return;
                // The held piece's visual centre stays put: the target pivot moves, and the eased centre is kept as is.
                var (hp, hs) = PoseOps.MirrorInPlace(ToVec3(_rawPos), ToQ(_rawRot), ToArr(_heldScale),
                    ToVec3(CentrePivot.NativeCentre(_cat, _pieceId)), ToQ(NativeRotation(_pieceId)), axis);
                _rawPos = ToV(hp);
                _heldScale = HostLevelAdapter.ToVec(hs);
                _easedC = LocalCentre();
                Plugin.Log.LogInfo($"[Editor] held piece mirrored across {"XYZ"[axis]}: scale {HostLevelAdapter.V(_heldScale)}");
                UI.Toast.Show(MirrorToast(axis), 2);
                return;
            }
            if (!SelectTool) return;
            if (_s.Selection.Count == 0)
            {
                UI.Toast.Show(_s.Selection.Total > 0 ? MarkersNoMirrorToast : "Select a piece to mirror", 2);
                return;
            }
            // Selected markers stay where they are: only the pieces are mirrored.
            var idx = _s.Selection.Indexes;
            foreach (int i in idx) if (i < 0 || i >= _s.Doc.Pieces.Count) return;
            if (idx.Count == 1)
            {
                var p = _s.Doc.Pieces[idx[0]];
                var before = ScaleArr(p);
                // The visual centre stays put, as with the scale tool: one SetTransform.
                var (np, ns) = PoseOps.MirrorInPlace(ToVec3(HostLevelAdapter.ToVec(p.Pos)), ToQ(HostLevelAdapter.ToQuat(p.Rot)), before,
                    ToVec3(CentrePivot.NativeCentre(_cat, p.Piece)), ToQ(NativeRotation(p.Piece)), axis);
                _s.Execute(new SetTransform(idx[0], new Pose { Pos = p.Pos, Rot = p.Rot }, before,
                                            new Pose { Pos = ToArr(ToV(np)), Rot = p.Rot }, ns));
                Plugin.Log.LogInfo($"[Editor] mirrored [{idx[0]}] {p.Piece} across local {"XYZ"[axis]}: scale {HostLevelAdapter.V(HostLevelAdapter.ToVec(ns))}");
                UI.Toast.Show(MirrorToast(axis), 2);
                return;
            }
            ReleaseDriven(); // the live objects at their document poses, for the bounds
            Bounds? all = null;
            foreach (int i in idx)
            {
                var p = _s.Doc.Pieces[i];
                var b = LiveScene.WorldBounds(_scene.Get(i)) ??
                        PieceBounds(p.Piece, HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), ScaleOf(p));
                if (b.HasValue) { if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; } else all = b; }
            }
            var centre = all.HasValue ? all.Value.center : HostLevelAdapter.ToVec(_s.Doc.Pieces[idx[idx.Count - 1]].Pos);
            var cmds = new List<IEditCommand>(idx.Count);
            foreach (int i in idx)
            {
                var p = _s.Doc.Pieces[i];
                var n = ToQ(NativeRotation(p.Piece));
                var scale = ScaleArr(p);
                var r = PoseOps.MirrorAbout(ToVec3(HostLevelAdapter.ToVec(p.Pos)), ToQ(HostLevelAdapter.ToQuat(p.Rot)) * n, scale, axis, ToVec3(centre));
                var rot = ToQuat(r.rot * n.Inverse()).normalized;
                cmds.Add(new SetTransform(i, new Pose { Pos = p.Pos, Rot = p.Rot }, scale,
                                          new Pose { Pos = ToArr(ToV(r.pos)), Rot = ToArr(rot) }, r.scale));
            }
            _s.Execute(new Batch(cmds)); // one undo step; FollowSelection re-seeds from the new poses
            Plugin.Log.LogInfo($"[Editor] mirrored {idx.Count} pieces across world {"XYZ"[axis]} about {HostLevelAdapter.V(centre)}");
            UI.Toast.Show(MirrorToast(axis), 2);
        }

        private static float[] ScaleArr(PieceRef p) => p.Scale != null && p.Scale.Length == 3 ? (float[])p.Scale.Clone() : new[] { 1f, 1f, 1f };

        private void EndDrags()
        {
            CancelScaleDrag();
            EndSphere();
        }

        private void PasteAt(Vector3 at)
        {
            var clip = _s.Clipboard;
            if (clip.Count == 0) { Plugin.Log.LogInfo("[Editor] paste: the clipboard is empty (Ctrl+C a selected piece)"); return; }
            var p0 = HostLevelAdapter.ToVec(clip[0].Pos);
            var off = at - p0;
            Mode = CursorMode.Select; // drops a held item; the pasted pieces are selected
            int before = _s.Doc.Pieces.Count;
            AddWithKnownSurfaces(clip, off);
            AfterAdd(before, "pasted");
        }

        /// <summary>Adds held or copied pieces; a surface this map no longer has is dropped with a toast. False when one was.</summary>
        private bool AddWithKnownSurfaces(IEnumerable<PieceRef> pieces, Vector3 off)
        {
            _s.Execute(PresetEdits.Paste(_s.Doc, pieces, new Vec3(off.x, off.y, off.z), SurfaceRegistry.IsGameSurfaceName, out var missing));
            if (missing.Count == 0) return true;
            UI.Toast.Show($"Placed without its surface: this map has no {string.Join(", ", missing.Select(n => $"'{n}'"))}", 4);
            return false;
        }

        // Every selected piece, keeping their layout, one step to the camera's right (at least the selection's width).
        private void Duplicate()
        {
            if (_s.Selection.Count == 0) { Plugin.Log.LogInfo("[Editor] duplicate: nothing selected"); return; }
            var pieces = new List<PieceRef>();
            Bounds? all = null;
            foreach (int i in _s.Selection.Indexes)
            {
                var piece = _s.Doc.Pieces[i];
                pieces.Add(piece);
                var b = PieceBounds(piece.Piece, HostLevelAdapter.ToVec(piece.Pos), HostLevelAdapter.ToQuat(piece.Rot), HostLevelAdapter.ToVec(piece.Scale));
                if (!b.HasValue) continue;
                if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; }
                else all = b;
            }
            float step = Mathf.Max(2f, all.HasValue ? Mathf.Max(all.Value.size.x, all.Value.size.z) : 2f);
            var right = _cam != null ? _cam.Right : Vector3.right;
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;
            var off = right * step;
            Mode = CursorMode.Select;
            int before = _s.Doc.Pieces.Count;
            _s.Execute(new Paste(pieces, new Vec3(off.x, off.y, off.z)));
            // A single duplicate pairs with its source for Ctrl+R.
            if (pieces.Count == 1 && _s.Doc.Pieces.Count > before) _s.Repeats.Add(_s.Doc.Pieces[before], _s.Doc.Pieces, pieces[0]);
            AfterAdd(before, "duplicated");
        }

        public const string NoRepeatToast = "Place two of the same piece first";

        // Ctrl+R: one more copy, the same step on from the last one; scale and surface are the last one's.
        private void Repeat()
        {
            if (_s.Selection.Count > 1 || !_s.Repeats.TryStep(_s.Doc.Pieces, out var previous, out var last))
            {
                UI.Toast.Show(NoRepeatToast, 2);
                return;
            }
            var next = RepeatStep.Next(new Pose { Pos = previous.Pos, Rot = previous.Rot }, new Pose { Pos = last.Pos, Rot = last.Rot });
            var pos = HostLevelAdapter.ToVec(next.Pos);
            var bounds = PieceBounds(last.Piece, pos, HostLevelAdapter.ToQuat(next.Rot), ScaleOf(last));
            if (DeathPlaneY() is float deathY && (bounds.HasValue ? bounds.Value.min.y : pos.y) < deathY)
            {
                Plugin.Log.LogWarning("[Editor] repeat refused: below the death plane");
                return;
            }
            int before = _s.Doc.Pieces.Count;
            _s.Execute(new AddPiece(new PieceRef { Piece = last.Piece, Pos = next.Pos, Rot = next.Rot, Scale = last.Scale, Surface = last.Surface, EdgeSurface = last.EdgeSurface, Text = last.Text, Color = last.Color }, null));
            if (_s.Doc.Pieces.Count > before) _s.Repeats.Add(_s.Doc.Pieces[before], _s.Doc.Pieces, last);
            AfterAdd(before, $"repeated {last.Piece} at {HostLevelAdapter.V(pos)}:", select: SelectTool);
        }

        // P: the piece under the mouse becomes the held one (id, rotation, scale, surface, text, colour), in hand.
        private void Eyedrop()
        {
            int i = _picker.PickPieceIndex();
            if (i < 0 || i >= _s.Doc.Pieces.Count) return;
            var p = _s.Doc.Pieces[i];
            if (!_cat.TryGet(p.Piece, out _)) return;
            Mode = CursorMode.Place;
            CurrentPieceId = p.Piece;
            Plugin.PaletteRecent.Value = PieceShortlists.PushRecent(Plugin.PaletteRecent.Value, p.Piece);
            _heldScale = ScaleOf(p);
            _heldSurface = p.Surface;
            _heldEdge = p.EdgeSurface;
            _heldText = p.Text;
            _heldColor = p.Color;
            _rawRot = HostLevelAdapter.ToQuat(p.Rot);
            _exactRot = false;
            _tweenT = -1f;
            _anchored = false;
            _camRebase = true; // the camera stays
            Plugin.Log.LogInfo($"[Editor] eyedropper: [{i}] {p.Piece}");
        }

        // The added pieces become the selection (the last one is the primary).
        private void AfterAdd(int before, string what, bool select = true)
        {
            int after = _s.Doc.Pieces.Count;
            if (after == before) { Plugin.Log.LogWarning($"[Editor] {what}: nothing added (piece limit {MapSerializer.MaxPieces})"); return; }
            if (!select)
            {
                // Place never selects (spec section 7): the selection is cleared, nothing glows.
                _s.Selection.Clear();
                Plugin.Log.LogInfo($"[Editor] {what} [{after - 1}]");
                return;
            }
            _s.Selection.Set(before);
            for (int i = before + 1; i < after; i++) _s.Selection.Toggle(i);
            Plugin.Log.LogInfo($"[Editor] {what} {after - before} piece(s), selected [{before}{(after - before > 1 ? $"..{after - 1}" : "")}]");
        }

        // Select: a click selects that piece alone, a click on a selected piece deselects it, Ctrl+click toggles one
        // and keeps the rest, a click on empty space clears (Ctrl+click on empty space does nothing). Scale: a click
        // selects that piece alone, Ctrl+click toggles one (a handle under the mouse wins). While holding, PickFromHand drops first. A click on a
        // Start / Finish marker selects it as Select does a piece (in Scale it switches to Select first).
        // The camera never moves on a selection (FollowSelection keeps it).
        private void Pick()
        {
            for (int m = 0; m < MarkerCount; m++) _markerVisuals[m] = Gizmo(m);
            int i = _picker.PickPieceOrMarker(_markerVisuals, out int mk);
            bool ctrl = _in.CtrlHeld;
            if (mk >= 0)
            {
                var kind = (MarkerKind)mk;
                if (_mode == CursorMode.Scale) Mode = CursorMode.Select;
                if (ctrl || _s.Selection.Contains(kind)) _s.Selection.Toggle(kind);
                else _s.Selection.Set(kind);
                Plugin.Log.LogInfo($"[Editor] {(_s.Selection.Contains(kind) ? "selected" : "deselected")} the {NameOf(mk)} marker" +
                                   (_s.Selection.Total > 1 ? $" ({_s.Selection.Total} selected)" : ""));
                return;
            }
            if (i < 0)
            {
                if (_mode == CursorMode.Scale) { if (!ctrl) Deselect(); return; }
                // Select: a drag from empty space is a box; the click (deselect) waits for the release.
                _boxing = true;
                _boxStart = _in.MousePos;
                return;
            }
            if (ctrl || (_mode == CursorMode.Select && _s.Selection.Contains(i))) _s.Selection.Toggle(i);
            else _s.Selection.Set(i);
            bool now = _s.Selection.Contains(i);
            Plugin.Log.LogInfo($"[Editor] {(now ? "selected" : "deselected")} [{i}] {_s.Doc.Pieces[i].Piece}" +
                               (_s.Selection.Count > 1 ? $" ({_s.Selection.Count} pieces selected)" : ""));
        }

        // A click while holding selects what is under the mouse, dropping the held item; on nothing it does nothing.
        private void PickFromHand()
        {
            int held = IsMarkerMode(_mode) ? (int)KindOf(_mode) : -1; // its own visual follows the cursor: not a target
            for (int m = 0; m < MarkerCount; m++) _markerVisuals[m] = m == held ? null : Gizmo(m);
            if (_picker.PickPieceOrMarker(_markerVisuals, out int mk) < 0 && mk < 0) return;
            Drop();
            Pick();
        }

        private bool _boxing;
        private Vector2 _boxStart;

        // While LMB is held the rectangle is drawn; on release it selects, or (under 6 px) it was a click on empty space.
        private void BoxDrag()
        {
            if (_in.RotateHeld) { CancelBox(); return; } // LMB is now the rotation sphere's Grab
            var a = _boxStart;
            var b = _in.MousePos;
            bool drag = BoxSelect.IsDrag(a.x, a.y, b.x, b.y);
            var ui = UI.EditorCanvas.Instance;
            if (_in.ClickHeld)
            {
                if (ui) { if (drag) ui.ShowSelectBox(a, b); else ui.HideSelectBox(); }
                return;
            }
            CancelBox();
            if (drag) SelectBox(a, b);
            else if (!_in.CtrlHeld) Deselect();
        }

        private void CancelBox()
        {
            if (!_boxing) return;
            _boxing = false;
            var ui = UI.EditorCanvas.Instance;
            if (ui) ui.HideSelectBox();
        }

        // Every piece and marker whose centre is inside the screen rectangle; points behind the camera are left out.
        private void SelectBox(Vector2 a, Vector2 b)
        {
            var cam = ViewCamera;
            if (!cam) return;
            bool Inside(Vector3 world)
            {
                var p = cam.WorldToScreenPoint(world);
                return p.z > 0f && BoxSelect.Contains(a.x, a.y, b.x, b.y, p.x, p.y);
            }
            var pieces = new List<int>();
            for (int i = 0; i < _s.Doc.Pieces.Count; i++)
            {
                var piece = _s.Doc.Pieces[i];
                var bounds = LiveScene.WorldBounds(_scene.Get(i));
                if (Inside(bounds.HasValue ? bounds.Value.center : HostLevelAdapter.ToVec(piece.Pos))) pieces.Add(i);
            }
            var markers = new List<MarkerKind>(MarkerCount);
            for (int m = 0; m < MarkerCount; m++)
            {
                var kind = (MarkerKind)m;
                var g = Gizmo(m);
                if (!g || !g.activeSelf) continue;
                var bounds = LiveScene.WorldBounds(g);
                if (Inside(bounds.HasValue ? bounds.Value.center : g.transform.position)) markers.Add(kind);
            }
            _s.Selection.SetMany(pieces, markers, _in.CtrlHeld);
            Plugin.Log.LogInfo($"[Editor] box select: {pieces.Count} piece(s) and {markers.Count} marker(s) inside, {_s.Selection.Total} selected");
        }

        // Escape and clicks on empty space: the tool stays (Scale, which needs a piece, goes to Select).
        private void Deselect()
        {
            bool had = _s.Selection.Count > 0;
            _s.Selection.Clear();
            if (had) Plugin.Log.LogInfo("[Editor] selection cleared");
            if (_mode == CursorMode.Scale) Mode = CursorMode.Select;
        }

        // Select / Scale: drive the selection; re-seed when it changes or the document moved one of its pieces or
        // markers (undo, redo, another tool).
        private void FollowSelection()
        {
            if (_mode == CursorMode.Scale && _s.Selection.Primary == null) Mode = CursorMode.Select; // undo, inspector Delete
            int sel = _s.Selection.Primary ?? -1;
            var idx = sel >= 0 ? _s.Selection.Indexes : Array.Empty<int>();
            var want = new bool[MarkerCount];
            if (_mode == CursorMode.Select)
                foreach (var m in _s.Selection.Markers) want[(int)m] = MarkerAt((int)m) != null;
            // With no piece: the marker selected last drives (else the first selected one).
            int pm = sel >= 0 ? -1 : _s.Selection.LastMarker is MarkerKind lm && want[(int)lm] ? (int)lm : Array.IndexOf(want, true);
            bool changed = sel != _drivenIndex || pm != _primaryMarker || !SameSet(idx, _drivenSet) || !want.SequenceEqual(_markerDriven);
            if (changed) { ReleaseDriven(); _lockAxis = -1; _snapDirty = true; }
            if (sel < 0 && pm < 0) { ForgetDriven(); return; }
            if (changed || DocMovedDriven()) Seed(sel, idx, want, pm); // selection change, switch to Select, undo/redo: the camera stays
            if (changed) _moveLatch = _snapLatch = true;
        }

        // The camera never moves here. Into empty hands: the cursor jumps to the camera target. Out of them with
        // something new in hand: it starts on the grid at once, so the grid snap does not drag the camera along.
        // (A selection, or an existing marker, teleports by itself: Seed, the Mode setter.)
        private void SyncEmptyHands()
        {
            bool empty = EmptyHands;
            if (empty == _wasEmpty) return;
            _wasEmpty = empty;
            if (empty)
            {
                _anchored = _anchorLive = false;
                Teleport(_lastCamTarget, _rawRot, keepCamera: false);
            }
            else if (_mode == CursorMode.Place || (IsMarkerMode(_mode) && MarkerAt((int)KindOf(_mode)) == null))
            {
                // Start on the pose the snaps will give (angle snap about the centre, then grid), so nothing moves after.
                _anchored = _rotHold = _seedHold = false;
                OutputPose(out var pos, out var rot, out _);
                Teleport(pos, rot, keepCamera: true);
            }
        }

        private Vector3 GridSnapped(Vector3 p) => ToV(GridStep.Output(ToVec3(p), GridOn, GridSize, hold: false));

        private readonly GameObject[] _markerVisuals = new GameObject[MarkerCount];

        /// <summary>The document pose of marker <paramref name="m"/> (a <see cref="MarkerKind"/>), or null.</summary>
        private Pose MarkerAt(int m) => GroupEdits.MarkerPose(_s.Doc.Markers, (MarkerKind)m);

        private static Vector3 ScaleOf(PieceRef p) => p.Scale != null && p.Scale.Length == 3 ? HostLevelAdapter.ToVec(p.Scale) : Vector3.one;

        private static bool SameSet(IReadOnlyList<int> a, int[] b)
        {
            if (a.Count != b.Length) return false;
            for (int k = 0; k < b.Length; k++) if (a[k] != b[k]) return false;
            return true;
        }

        private bool DocMovedDriven()
        {
            for (int k = 0; k < _drivenSet.Length; k++)
            {
                int i = _drivenSet[k];
                if (i < 0 || i >= _s.Doc.Pieces.Count) return true;
                var p = _s.Doc.Pieces[i];
                if (!Same(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), _memberLastPos[k], _memberLastRot[k])) return true;
                if (Group && ScaleOf(p) != _memberScale[k]) return true; // the pivot (bounds) changed
            }
            for (int m = 0; m < MarkerCount; m++)
            {
                if (!_markerDriven[m]) continue;
                var p = MarkerAt(m);
                if (p == null || !Same(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), _markerLastPos[m], _markerLastRot[m])) return true;
            }
            return false;
        }

        // Starts driving the selection from the document poses. One piece: its own centre (as before). One marker: its
        // pivot. Several: the pivot is the centre of the combined world renderer bounds of their live objects (and the
        // selected markers' positions).
        private void Seed(int primary, IReadOnlyList<int> idx, bool[] markers, int primaryMarker)
        {
            ReleaseDriven(); // the live objects at their document poses, for the bounds
            int n = idx.Count;
            markers.CopyTo(_markerDriven, 0);
            bool group = n + DrivenMarkerCount > 1;
            _primaryMarker = primary >= 0 ? -1 : primaryMarker;
            _drivenIndex = primary;
            _drivenSet = new int[n];
            _memberStartPos = new Vector3[n];
            _memberLastPos = new Vector3[n];
            _memberStartRot = new Quaternion[n];
            _memberLastRot = new Quaternion[n];
            _memberScale = new Vector3[n];
            Bounds? all = null;
            for (int k = 0; k < n; k++)
            {
                int i = idx[k];
                _drivenSet[k] = i;
                var p = _s.Doc.Pieces[i];
                _memberStartPos[k] = _memberLastPos[k] = HostLevelAdapter.ToVec(p.Pos);
                _memberStartRot[k] = _memberLastRot[k] = HostLevelAdapter.ToQuat(p.Rot);
                _memberScale[k] = ScaleOf(p);
                if (i == primary) _primaryK = k;
                if (group)
                {
                    var b = LiveScene.WorldBounds(_scene.Get(i)) ??
                            PieceBounds(p.Piece, _memberStartPos[k], _memberStartRot[k], HostLevelAdapter.ToVec(p.Scale));
                    if (b.HasValue) { if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; } else all = b; }
                }
            }
            for (int m = 0; m < MarkerCount; m++)
            {
                if (!_markerDriven[m]) continue;
                var p = MarkerAt(m);
                _markerStartPos[m] = _markerLastPos[m] = HostLevelAdapter.ToVec(p.Pos);
                _markerStartRot[m] = _markerLastRot[m] = HostLevelAdapter.ToQuat(p.Rot);
                if (group)
                {
                    var b = new Bounds(_markerStartPos[m], Vector3.zero);
                    if (all.HasValue) { var x = all.Value; x.Encapsulate(b); all = x; } else all = b;
                }
            }
            if (primary >= 0)
            {
                _pos0 = _lastPos = _memberStartPos[_primaryK];
                _rot0 = _lastRot = _memberStartRot[_primaryK];
            }
            else
            {
                _primaryK = -1;
                _pos0 = _lastPos = _markerStartPos[_primaryMarker];
                _rot0 = _lastRot = _markerStartRot[_primaryMarker];
            }
            var pivot = all.HasValue ? all.Value.center : _pos0;
            _groupCentre = Quaternion.Inverse(_rot0) * (pivot - _pos0);
            _liveValid = false;
            if (group && !_s.InGesture) Plugin.Log.LogInfo($"[Editor] driving {n} piece(s) and {DrivenMarkerCount} marker(s) about {HostLevelAdapter.V(pivot)} " +
                                          (primary >= 0 ? $"(primary [{primary}])" : $"(primary the {NameOf(_primaryMarker)} marker)"));
            Teleport(_pos0, _rot0, keepCamera: true);
            _seedHold = true; // shown exactly at the document pose until the first input
        }

        private void ForgetDriven()
        {
            _drivenIndex = -1;
            _drivenSet = Array.Empty<int>();
            _primaryMarker = -1;
            Array.Clear(_markerDriven, 0, MarkerCount);
            _liveValid = false;
        }

        private bool IsDriven(int i) => Drives && i >= 0 && Array.BinarySearch(_drivenSet, i) >= 0; // _drivenSet is ascending

        /// <summary>Group member <paramref name="k"/>'s pose when the primary is at (<paramref name="pos"/>, <paramref name="rot"/>).</summary>
        private void MemberPose(int k, Vector3 pos, Quaternion rot, out Vector3 mPos, out Quaternion mRot)
        {
            if (k == _primaryK) { mPos = pos; mRot = rot; return; }
            var turn = rot * Quaternion.Inverse(_rot0);
            var pivot0 = _pos0 + _rot0 * _groupCentre;
            var pivot = pos + rot * _groupCentre;
            var (p, r) = GroupEdits.Follow(ToVec3(_memberStartPos[k]), ToQ(_memberStartRot[k]), ToVec3(pivot0), ToVec3(pivot), ToQ(turn));
            mPos = ToV(p);
            mRot = ToQuat(r).normalized;
        }

        /// <summary>Driven marker <paramref name="m"/>'s pose (yaw only) when the primary is at (<paramref name="pos"/>, <paramref name="rot"/>).</summary>
        private void MarkerMemberPose(int m, Vector3 pos, Quaternion rot, out Vector3 mPos, out Quaternion mRot)
        {
            if (m == _primaryMarker && _drivenIndex < 0) { mPos = pos; mRot = Yaw(rot); return; }
            var turn = rot * Quaternion.Inverse(_rot0);
            var pivot0 = _pos0 + _rot0 * _groupCentre;
            var pivot = pos + rot * _groupCentre;
            var (p, r) = GroupEdits.Follow(ToVec3(_markerStartPos[m]), ToQ(_markerStartRot[m]), ToVec3(pivot0), ToVec3(pivot), ToQ(turn));
            mPos = ToV(p);
            mRot = Yaw(ToQuat(r).normalized);
        }

        private void Move(float dt)
        {
            var kb = Keyboard.current;
            bool ctrl = kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
            bool shift = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
            bool letterHeld = kb != null && (kb.zKey.isPressed || kb.yKey.isPressed || kb.cKey.isPressed || kb.vKey.isPressed ||
                                             kb.dKey.isPressed || kb.sKey.isPressed || kb.aKey.isPressed || kb.rKey.isPressed);
            bool letterPressed = kb != null && (kb.zKey.wasPressedThisFrame || kb.yKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame ||
                                                kb.vKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame ||
                                                kb.aKey.wasPressedThisFrame || kb.rKey.wasPressedThisFrame);
            // Ctrl+Z/Y/C/V/D/S/A/R: S, D and A are also movement. Latch only when the letter goes down while Ctrl is
            // already held (D then Ctrl is movement), release when both are up. With Ctrl held nothing snaps.
            if (ctrl && letterPressed) _shortcutLatch = true;
            else if (!ctrl && !letterHeld) _shortcutLatch = false;

            if (!shift && !_in.SurfaceSnapHeld) _surfaceSuppressed = false;
            bool modDown = ctrl || shift || _in.AnchorSnapHeld || _in.SurfaceSnapHeld;
            if (modDown && !_modDown) { _preModPos = _rawPos; _preModRot = _rawRot; _chordUsed = false; }
            if (_shortcutLatch) _chordUsed = true;
            if (!modDown && _modDown && _chordUsed) RevertChordSnaps();
            _modDown = modDown;
            _movedByInput = false;

            Vector2 move = _shortcutLatch ? Vector2.zero : _in.Move;
            float vertical = _shortcutLatch ? 0f : _in.Vertical;
            _anchorHeld = _in.AnchorSnapHeld && !_shortcutLatch ? _anchorHeld + dt : 0f;
            _moveLatch &= DrivingAny && (_in.Move != Vector2.zero || _in.Vertical != 0f);
            _snapLatch &= DrivingAny && _in.SurfaceSnapHeld;
            if (_moveLatch) { move = Vector2.zero; vertical = 0f; }

            var right = _cam != null ? _cam.Right : Vector3.right;
            var fwd = _cam != null ? _cam.Forward : Vector3.forward;
            var camRight = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            // R with a modifier (E8): Shift+R pitch, Alt+R roll. Read before the sphere: Alt+R ends the Alt hold's sphere.
            bool modR = _in.ShiftHeld || _in.AltHeld;
            // With empty hands nothing turns: rotate-hold, the yaw / pitch axes and R would silently turn the next piece.
            bool empty = EmptyHands;
            bool rotating = _in.RotateHeld && !empty;
            bool rPressed = (_in.QuarterTurnPressed || (modR && _in.RawRPressed)) && _anchorHeld <= 0f && !empty; // the game ignores R in anchor mode
            if (rPressed && modR && !SphereAvailable) rPressed = false; // pitch / roll only for pieces, never markers
            bool rollR = rPressed && _in.AltHeld;
            bool pitchR = rPressed && !rollR && _in.ShiftHeld;
            if (rollR) _in.SuppressRotateHold(); // Alt held alone = sphere; Alt+R = roll, the sphere stays off for this hold

            // Rotation sphere for pieces (the game's Free rotation type); markers keep the plain yaw (VerticalOnly).
            bool sphere = rotating && SphereAvailable;
            if (sphere && !_sphereOn) BeginSphere();
            else if (!sphere && _sphereOn) EndSphere();
            if (!_in.RotateHeld) _lockAxis = -1; // the lock lasts until rotate is released, over sphere restarts
            if (_sphereOn && _in.LockAxisPressed is int lockAxis && lockAxis >= 0)
            {
                _lockAxis = _lockAxis == lockAxis ? -1 : lockAxis;
                _lockStart = null;
                UI.Toast.Show(_lockAxis < 0 ? "Rotation unlocked" : "Rotation locked to " + "XYZ"[_lockAxis], 2);
            }

            var gridStep = GridTaps(dt, !EmptyHands && !_moveLatch && !_shortcutLatch && !_in.RotateHeld, right, fwd, ref move, ref vertical);
            if (gridStep != Vector3.zero)
            {
                // From the snapped pose (what the piece shows once moved) exactly one grid step on.
                AngleSnapped(out _, out var adj);
                var from = ToV(Snap.Grid(ToVec3(_rawPos + adj), GridSize));
                _rawPos = from + gridStep - adj;
                _anchored = false; _rotHold = false; _userMoved = true; _movedByInput = true;
            }

            if (rotating)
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
            if (!empty && _in.YawAxis != 0f) Turn(Quaternion.AngleAxis(TurnSpeed * dt * _in.YawAxis, Vector3.up));
            if (!empty && _in.PitchAxis != 0f) Turn(Quaternion.AngleAxis(TurnSpeed * dt * _in.PitchAxis, camRight));

            if (rPressed)
            {
                if (pitchR)
                {
                    // Shift is also the surface snap: undo what it did during this hold and keep it off until released.
                    if (!_surfaceSuppressed && !Same(_rawPos, _rawRot, _preModPos, _preModRot)) { _rawPos = _preModPos; _rawRot = _preModRot; }
                    _surfaceSuppressed = true;
                    _chordUsed = true; // a later Shift release reverts nothing new (only input moves are kept)
                }
                QuarterTurn(rollR ? Quaternion.AngleAxis(90f, NearestHorizontal(fwd)) :
                            pitchR ? Quaternion.AngleAxis(90f, NearestHorizontal(camRight)) :
                            Quaternion.Euler(0f, 90f, 0f));
                Plugin.Log.LogInfo($"[Editor] quarter turn: {(rollR ? "roll" : pitchR ? "pitch" : "yaw")} 90°");
            }

            if (_in.ResetRotationPressed && _anchorHeld <= 0f) ResetRotation(); // ignored in anchor mode, as R is

            // Real movement during a modifier hold: a later chord revert only undoes snaps made after it.
            if (_modDown && _movedByInput) { _preModPos = _rawPos; _preModRot = _rawRot; }

            if (!EmptyHands && !_snapLatch && _in.SurfaceSnapHeld && !_shortcutLatch && !ctrl && !_surfaceSuppressed) SurfaceSnap();
        }

        // Grid-step taps. Tracks W, A, S, D, E, Q; with the grid on, a key press (when steps is true) returns one grid
        // step (W/S/A/D camera-relative along the nearest grid axis, E/Q vertical), and while any of these keys is
        // held the keyboard's continuous movement comes only from keys held past GridStep.TapSeconds. Grid off, or
        // no such key held (a gamepad stick), the action values are used as before.
        private Vector3 GridTaps(float dt, bool steps, Vector3 right, Vector3 fwd, ref Vector2 move, ref float vertical)
        {
            var kb = Keyboard.current;
            bool live = kb != null && _in.MoveKeysLive;
            bool w = Track(0, live && kb.wKey.isPressed, out bool wp), a = Track(1, live && kb.aKey.isPressed, out bool ap);
            bool s = Track(2, live && kb.sKey.isPressed, out bool sp), d = Track(3, live && kb.dKey.isPressed, out bool dp);
            bool e = Track(4, live && kb.eKey.isPressed, out bool ep), q = Track(5, live && kb.qKey.isPressed, out bool qp);
            if (!GridOn || GridSize <= 0f || !steps) return Vector3.zero; // a Ctrl chord or the rotate hold: no steps

            if (w || a || s || d)
            {
                var m = new Vector2(Rep(3) - Rep(1), Rep(0) - Rep(2));
                move = m.sqrMagnitude > 1f ? m.normalized : m;
            }
            if (e || q) vertical = Rep(4) - Rep(5);

            var step = Vector3.zero;
            void Horizontal(Vector3 dir) => step += ToV(GridStep.Horizontal(ToVec3(Vector3.ProjectOnPlane(dir, Vector3.up)), GridSize));
            if (wp) Horizontal(fwd);
            if (sp) Horizontal(-fwd);
            if (dp) Horizontal(right);
            if (ap) Horizontal(-right);
            if (ep) step.y += GridSize;
            if (qp) step.y -= GridSize;
            return step;

            bool Track(int k, bool down, out bool pressed) { pressed = _taps[k].Update(down, dt); return down; }
            float Rep(int k) => _taps[k].Repeating ? 1f : 0f;
        }

        // A 90° world rotation about the centre, tweened 0.4 s cubic in-out (no overshoot). Pressed again mid-turn it
        // restarts from the rotation shown now, so it stays smooth.
        private void QuarterTurn(Quaternion q)
        {
            if (_tweenT >= 0f) _rawRot = _tweenTo;
            TweenTo(q * _rawRot);
        }

        private void TweenTo(Quaternion to)
        {
            _tweenFrom = _tweenT >= 0f || SeedHeld ? _shownRot : (AngleOn && AngleStep > 0f && !_exactRot ? SnapAngles(_rawRot) : _rawRot);
            _tweenTo = to;
            _exactRot = false;
            _lockStart = null;
            HoldGrid();
            _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), _tweenTo); // about the centre
            _rawRot = _tweenTo;
            _tweenT = 0f;
            _anchored = false;
            _userMoved = true;
            _movedByInput = true;
        }

        /// <summary>
        /// Turns the held or primary rotation to identity about the centre (a group keeps its relative rotations). A
        /// selection commits at once as its own undo step; while the sphere is on, it commits with the drag instead.
        /// </summary>
        public void ResetRotation()
        {
            // In a gesture (a label drag): its next move would overwrite the reset.
            if (_s.InGesture || EmptyHands || _scaleHandle != ScaleGizmo.None || !(Holding || DrivingAny)) return;
            TweenTo(Quaternion.identity);
            _recentre = true;
            if (Holding || _sphereOn) return;
            OutputPose(out var pos, out var rot, out _);
            if (Same(pos, rot, _lastPos, _lastRot)) return;
            _s.BeginGesture(); // never merged with the move before it, nor the next one into it
            CommitDriven(pos, rot);
            _s.EndGesture();
        }

        /// <summary>The world axis among ±X, ±Z nearest to <paramref name="v"/> (horizontal part), so 90° turns stay axis-aligned.</summary>
        private static Vector3 NearestHorizontal(Vector3 v)
        {
            v.y = 0f;
            if (v.sqrMagnitude < 1e-8f) return Vector3.right;
            return Mathf.Abs(v.x) >= Mathf.Abs(v.z) ? new Vector3(Mathf.Sign(v.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));
        }

        // A shortcut chord was used during this modifier hold: undo whatever the snaps did to the target. In
        // Select go back to the document pose (only input moves were committed), else to the pre-hold pose.
        private void RevertChordSnaps()
        {
            bool driving = DrivingAny;
            _anchorLive = false; // a chord (Ctrl+Z ...) during the hold: the anchor fit is dropped, not kept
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
            _anchored = false;
            _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), q * _rawRot);
            _rawRot = q * _rawRot;
            _exactRot = false;
            _lockStart = null;
            _userMoved = true;
            _movedByInput = true;
            if (_tweenT >= 0f) { _tweenFrom = q * _tweenFrom; _tweenTo = q * _tweenTo; }
        }

        // Obstacle.LateUpdate: ray down from 1 m above the target, as far as the snap range (game: 10 m); the moving piece itself is skipped.
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private void SurfaceSnap()
        {
            int n = Physics.RaycastNonAlloc(_rawPos + Vector3.up * SurfaceRayUp, Vector3.down, _hits, SurfaceRayUp + SnapRange, SurfaceMask | Picker.LandMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3? point = null;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.distance >= best || !h.collider) continue;
                if (Drives && IsDriven(_scene.IndexOf(h.collider.gameObject))) continue; // the moving pieces are not a surface
                if (Picker.IsGhostCar(h.collider) || Picker.IsRoadCopy(h.collider)) continue; // not surfaces
                best = h.distance;
                point = h.point;
            }
            if (point.HasValue && point.Value != _rawPos) { _rawPos = point.Value; _anchored = false; _userMoved = true; _recentre = true; }
        }

        private void ComputeOutput(float dt)
        {
            // G released after a live anchor fit: the fit is kept (the target joins it). A chord drops it instead
            // (RevertChordSnaps clears _anchorLive).
            if (_anchorLive && !_in.AnchorSnapHeld)
            {
                _rawPos = _anchorPos;
                _rawRot = _anchorRot;
                _exactRot = false;
                _anchored = true;
                _userMoved = true;
                _tweenT = -1f;
                Plugin.Log.LogInfo($"[Editor] anchor snap kept at {HostLevelAdapter.V(_anchorPos)}");
            }
            _anchorLive = false;

            OutputPose(out _outPos, out _outRot, out _angleAdj);

            // X counts from the moment G goes down; AnchorSnap applies it once the joints are ranked.
            if (_anchorHeld <= 0f || _sphereOn) _nextJoints = 0;
            else if (_in.NextJointPressed) _nextJoints++;

            // Latched until G is released, so letting go of V first doesn't bring the turned pose back.
            if (_anchorHeld <= 0f) _noTurn = false;
            else if (!_noTurn && _in.NoTurnHeld)
            {
                _noTurn = _snapDirty = true;
                _anchorLogKey = NoLogKey;
            }

            if (_anchorHeld >= AnchorHoldDelay && !_sphereOn) AnchorSnap();
            else { _anchorLogKey = NoLogKey; _snapDirty = true; }

            IsInvalid = BelowDeathPlane();
        }

        /// <summary>The target pose after angle and grid snap (anchor snap excluded).</summary>
        private void OutputPose(out Vector3 pos, out Quaternion rot, out Vector3 angleAdj)
        {
            // A freshly seeded selection shows its document pose exactly: no snap until input moves it.
            bool seed = SeedHeld;
            if (seed) { rot = _rawRot; angleAdj = Vector3.zero; }
            else AngleSnapped(out rot, out angleAdj);
            var p = _rawPos + angleAdj;
            pos = ToV(GridStep.Output(ToVec3(p), GridOn, GridSize, hold: seed || _anchored || _rotHold || EmptyHands));
        }

        // The angle snap (an anchor fit keeps the target's rotation); it turns about the centre too, so a snapped
        // piece does not jump sideways: angleAdj is that position change.
        private void AngleSnapped(out Quaternion rot, out Vector3 angleAdj)
        {
            bool angle = AngleOn && AngleStep > 0f && !_anchored && !_exactRot;
            rot = angle ? SnapAngles(_rawRot) : _rawRot;
            angleAdj = angle ? CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), rot) - _rawPos : Vector3.zero;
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

        // E8 anchor snap by faces (FaceSnap.Rank): the planar faces of the moving piece and of its neighbours (FaceProbe:
        // from readable meshes, else ray-cast from the piece's own colliders, else its box). Every face pair in reach is
        // placed (normals turned exactly opposite, the least twist lining the edges up, lowest corners together) and
        // ranked by distance plus a turn cost; the best one turning 45° or less shows, X steps through the others
        // (SnapCycle). Pairs over the 100° turn cap never snap, nor ones with a gap over SnapRange.
        // Neighbours come from the document poses; the mesh boxes only pick which pieces are near. The list is rebuilt
        // only when the pose, the piece or the document changed.
        private void AnchorSnap()
        {
            string movingId;
            Vector3 movingScale;
            if (_mode == CursorMode.Place) { movingId = _pieceId; movingScale = _heldScale; }
            else if (DrivingPiece) { var mp = _s.Doc.Pieces[_drivenIndex]; movingId = mp.Piece; movingScale = HostLevelAdapter.ToVec(mp.Scale); }
            else return;
            bool dbg = Plugin.DebugSnapLog != null && Plugin.DebugSnapLog.Value;
            // _outPos / _outRot are still the unsnapped pose here.
            if (_snapDirty || movingId != _snapId || !movingScale.Equals(_snapScale) || !_outPos.Equals(_snapPos) || !_outRot.Equals(_snapRot))
            {
                _snapDirty = false;
                _snapId = movingId;
                _snapScale = movingScale;
                _snapPos = _outPos;
                _snapRot = _outRot;
                RankJoints(movingId, movingScale, dbg);
            }
            for (; _nextJoints > 0; _nextJoints--) _cycle.Next();
            if (_snapTargets.Count == 0) return;
            var shown = _cycle.Current;

            // The log key is built from ints only; text is formatted only when it changes.
            long key;
            if (shown.HasValue)
            {
                var f = shown.Value.Fit;
                var n = f.FaceNormal;
                key = Mix(Mix(Mix(Mix(Mix(17, _snapTargetDoc[f.Target]), Mathf.RoundToInt(n.X * 100)), Mathf.RoundToInt(n.Y * 100)), Mathf.RoundToInt(n.Z * 100)), _cycle.Index);
            }
            else
            {
                key = Mix(NoneKey, _cycle.Choices.Count > 0 ? 1 : 0);
                for (int k = 0; k < _snapInfo.Targets.Length; k++)
                {
                    var st = _snapInfo.Targets[k];
                    if (dbg) key = Mix(Mix(Mix(Mix(Mix(key, _snapTargetDoc[k]), st.Behind), st.Beyond), st.OverCap), st.Ok);
                    else key = Mix(Mix(key, st.Ok > 0 ? 1 : 0), st.OverCap > 0 ? 1 : 0); // which message applies
                }
            }
            if (key != _anchorLogKey)
            {
                _anchorLogKey = key;
                LogAnchorOutcome(movingId, shown, dbg);
            }
            if (!shown.HasValue) return; // no preview; releasing G moves nothing
            var fit = shown.Value.Fit;
            _outPos = ToV(fit.Pos);
            _outRot = ToQuat(fit.Rot);
            _anchorPos = _outPos;
            _anchorRot = _outRot;
            _anchorLive = true;
            _anchorFace = (ToV(fit.FaceCentre), ToV(fit.FaceNormal), ToV(fit.FaceU), ToV(fit.FaceV));
        }

        // Collects the near pieces and ranks the joints into _cycle. _snapTargets is left empty when there is nothing to
        // rank against.
        private void RankJoints(string movingId, Vector3 movingScale, bool dbg)
        {
            var targets = _snapTargets;
            var targetDoc = _snapTargetDoc;
            targets.Clear();
            targetDoc.Clear();
            _cycle.Reset(null);
            var mb = CentrePivot.LocalBox(_cat, movingId, movingScale);
            if (!mb.HasValue) return;
            var movingFaces = FaceProbe.Get(_cat, movingId, movingScale);
            if (movingFaces.Count == 0) return;
            _snapMovingFaces = movingFaces.Count;
            var mc = _outPos + _outRot * mb.Value.center;
            float mr = mb.Value.extents.magnitude;

            for (int i = 0; i < _s.Doc.Pieces.Count; i++)
            {
                if (IsDriven(i)) continue; // never snap a piece to itself, or to the rest of its group
                var p = _s.Doc.Pieces[i];
                var tb = TargetBox(i, p);
                if (!tb.HasValue) continue;
                var pos = HostLevelAdapter.ToVec(p.Pos);
                var rot = HostLevelAdapter.ToQuat(p.Rot);
                var c = pos + rot * tb.Value.center;
                float te = tb.Value.extents.magnitude;
                // Face reach grows with the faces (FaceSnap.Reach: 1.2 x the larger diagonal, at most 2 x extents each).
                float reach = mr + te + Mathf.Max(FaceSnap.MaxDistance, 2.4f * Mathf.Max(mr, te)) + 0.5f;
                if ((c - mc).sqrMagnitude > reach * reach) continue;
                var sc = p.Scale != null && p.Scale.Length == 3 ? HostLevelAdapter.ToVec(p.Scale) : Vector3.one;
                var tf = FaceProbe.Get(_cat, p.Piece, sc);
                if (tf.Count > 0) { targets.Add(new FacedPiece(ToVec3(pos), ToQ(rot), tf)); targetDoc.Add(i); }
            }
            if (targets.Count == 0)
            {
                if (_anchorLogKey != NoneKey) { _anchorLogKey = NoneKey; if (dbg) Plugin.Log.LogInfo($"[Editor] anchor snap: no pieces near '{movingId}'"); }
                return;
            }
            _cycle.Reset(FaceSnap.Rank(ToVec3(_outPos), ToQ(_outRot), movingFaces, targets, FaceSnap.MaxDistance, SnapRange, out _snapInfo, turn: !_noTurn));
        }

        private readonly List<FacedPiece> _snapTargets = new List<FacedPiece>();
        private readonly List<int> _snapTargetDoc = new List<int>();
        private readonly SnapCycle _cycle = new SnapCycle();
        // What _cycle was built from; _snapDirty forces a rebuild.
        private bool _snapDirty = true;
        private string _snapId;
        private Vector3 _snapScale, _snapPos;
        private Quaternion _snapRot;
        private JoinInfo _snapInfo;
        private int _snapMovingFaces;
        private const long NoLogKey = long.MinValue, NoneKey = -1;
        private long _anchorLogKey = NoLogKey;

        private static long Mix(long h, int v) => unchecked(h * 1000003L ^ v);

        // One line when the shown joint changes; with [Editor] DebugSnapLog, its number, distance and turn and one line
        // per near piece (why its pairs were or weren't usable).
        private void LogAnchorOutcome(string movingId, SnapChoice? shown, bool dbg)
        {
            string Id(int k) => k >= 0 && k < _snapTargetDoc.Count && _snapTargetDoc[k] < _s.Doc.Pieces.Count
                ? $"#{_snapTargetDoc[k]} {_s.Doc.Pieces[_snapTargetDoc[k]].Piece}" : "?";
            bool ok = false, overCap = false;
            foreach (var st in _snapInfo.Targets) { ok |= st.Ok > 0; overCap |= st.OverCap > 0; }
            var sb = new System.Text.StringBuilder("[Editor] anchor snap: ");
            if (shown.HasValue)
            {
                var c = shown.Value;
                var n = c.Fit.FaceNormal;
                sb.Append($"'{movingId}' joins a face (normal {n.X:0.00},{n.Y:0.00},{n.Z:0.00}) of '{Id(c.Fit.Target)}'");
                if (dbg) sb.Append($" ({c.Fit.Target + 1}/{_snapTargets.Count} near): choice {_cycle.Index + 1}/{_cycle.Choices.Count}, distance {c.Distance:0.0} m, turn {c.RotationDeg:0}°");
            }
            else if (_cycle.Choices.Count > 0) sb.Append($"only joints needing over {FaceSnap.AutoTurn:0}° (press X)");
            else if (_noTurn && (ok || overCap)) sb.Append($"no joint within the {SnapRange:0.#} m snap range lines up without turning");
            else if (ok) sb.Append($"joints are beyond the {SnapRange:0.#} m snap range"); // usable, but Rank left them all out
            else if (!dbg) sb.Append($"nothing to join for '{movingId}'");
            else sb.Append(overCap ? $"no aligned face pair (all in reach need more than {FaceSnap.MaxRotation:0}° of turn)"
                                   : $"no face pair in reach ({_snapMovingFaces} moving faces, {_snapTargets.Count} piece(s) near)");
            if (dbg)
                for (int k = 0; k < _snapInfo.Targets.Length; k++) sb.Append($"\n    '{Id(k)}': {_snapInfo.Targets[k]}");
            Plugin.Log.LogInfo(sb.ToString());
        }

        private (Vector3 c, Vector3 n, Vector3 u, Vector3 v) _anchorFace;
        // Per document index; OnSynced drops updated indexes and clears on adds, removes and resets.
        private readonly Dictionary<int, Bounds?> _boxCache = new Dictionary<int, Bounds?>();

        private Bounds? TargetBox(int index, PieceRef p)
        {
            if (_boxCache.TryGetValue(index, out var b)) return b;
            var sc = p.Scale;
            b = CentrePivot.LocalBox(_cat, p.Piece, sc != null && sc.Length == 3 ? HostLevelAdapter.ToVec(sc) : Vector3.one);
            _boxCache[index] = b;
            return b;
        }

        // A translucent slab on the target face while the anchor fit is live (E8 preview).
        private void UpdateAnchorPreview()
        {
            bool show = _anchorLive;
            if (!show) { if (_anchorPreview && _anchorPreview.activeSelf) _anchorPreview.SetActive(false); return; }
            if (!_anchorPreview)
            {
                try
                {
                    _anchorPreview = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    _anchorPreview.name = "MapMakerAnchorFace";
                    foreach (var c in _anchorPreview.GetComponents<Collider>()) UObject.Destroy(c);
                    _anchorPreview.layer = 2;
                    var r = _anchorPreview.GetComponent<Renderer>();
                    if (r)
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        var m = OverlayMaterial(new Color(1f, 0.76f, 0.18f, 0.45f));
                        if (m) r.sharedMaterial = m;
                    }
                }
                catch (Exception e) { LogOnce("anchorPreview", $"[Editor] anchor face preview unavailable (logged once): {e.Message}"); return; }
            }
            var (fc, n, u, v) = _anchorFace;
            if (n.sqrMagnitude < 1e-6f || u.sqrMagnitude < 1e-8f || v.sqrMagnitude < 1e-8f) return;
            _anchorPreview.transform.SetPositionAndRotation(fc, Quaternion.LookRotation(n, v.normalized));
            _anchorPreview.transform.localScale = new Vector3(u.magnitude * 2f + 0.1f, v.magnitude * 2f + 0.1f, 0.08f);
            if (!_anchorPreview.activeSelf) _anchorPreview.SetActive(true);
        }

        private Bounds? MovingBounds(Vector3 pos, Quaternion rot)
        {
            switch (_mode)
            {
                case CursorMode.Place:
                    if (_blueprint != null) return BlueprintBounds(pos, rot);
                    return PieceBounds(_pieceId, pos, rot, _heldScale);
                default:
                    if (!DrivingAny) return null;
                    if (!Group)
                    {
                        if (!DrivingPiece) return null; // one marker: its pivot
                        var p = _s.Doc.Pieces[_drivenIndex];
                        return PieceBounds(p.Piece, pos, rot, HostLevelAdapter.ToVec(p.Scale));
                    }
                    Bounds? all = null;
                    for (int m = 0; m < MarkerCount; m++)
                    {
                        if (!_markerDriven[m]) continue;
                        MarkerMemberPose(m, pos, rot, out var mp, out _);
                        var b = new Bounds(mp, Vector3.zero);
                        if (all.HasValue) { var x = all.Value; x.Encapsulate(b); all = x; }
                        else all = b;
                    }
                    for (int k = 0; k < _drivenSet.Length; k++)
                    {
                        int i = _drivenSet[k];
                        if (i < 0 || i >= _s.Doc.Pieces.Count) continue;
                        var m = _s.Doc.Pieces[i];
                        MemberPose(k, pos, rot, out var mp, out var mr);
                        var b = PieceBounds(m.Piece, mp, mr, HostLevelAdapter.ToVec(m.Scale));
                        if (!b.HasValue) continue;
                        if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; }
                        else all = b;
                    }
                    return all;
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

        private void OnSynced(EditChange c)
        {
            _liveValid = false; // the scene may have put a driven object back at its document pose
            _snapDirty = true;
            if (c.Kind == EditChangeKind.Updated) foreach (int i in c.Indexes) _boxCache.Remove(i);
            else if (c.Kind != EditChangeKind.MarkersChanged && c.Kind != EditChangeKind.MetaChanged) _boxCache.Clear();
            if (c.Kind == EditChangeKind.MarkersChanged)
            {
                // Undo/redo (or our own commit) of the marker being edited: the cursor goes to the document marker.
                var p = IsMarkerMode(_mode) ? MarkerAt((int)KindOf(_mode)) : null;
                if (p != null) Teleport(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), keepCamera: true);
                RefreshMarkerGizmos();
            }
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
            if (EmptyHands) // no easing: the camera moves at the cursor's speed from the first frame
            {
                _tweenT = -1f;
                _easedC = Vector3.zero;
                _shownPos = _outPos;
                _shownRot = _outRot;
                _ease.Reset(_outPos);
                return;
            }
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
                var snapped = AngleOn && AngleStep > 0f && !_exactRot;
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
            if (keepCamera) { _camRebase = true; _recentre = false; } // a selection or undo never moves the camera
            else { _camOffset = Vector3.zero; _camRebase = false; }
            if (Quaternion.Angle(rot, _rawRot) > AngleEpsilon) _exactRot = false; // another rotation (the same one keeps it, e.g. undo of a move)
            _rawPos = _outPos = _shownPos = pos;
            _rawRot = _outRot = _shownRot = rot;
            _preModPos = pos; // a chord revert must not jump back to a pose from before the teleport
            _preModRot = rot;
            _tweenT = -1f;
            _userMoved = false;
            _seedHold = false;
            _rotHold = false;
            _angleAdj = Vector3.zero;
            _easedC = LocalCentre();
            _ease.Reset(pos + rot * _easedC);
        }

        /// <summary>Seconds the camera takes to re-centre on the piece once you act on it (E8 feedback).</summary>
        public const float RecentreSeconds = 0.4f;
        private bool _recentre;
        private float _dt;

        // The camera target is the piece's eased centre plus _camOffset. Jumps that are not editing (a selection, undo,
        // another piece) go into the offset, so the camera stays. The first real action on the piece (move, turn, snap,
        // scale) eases the offset to zero (~RecentreSeconds), and from then on the camera orbits and follows the
        // piece's centre, keeping it centred on screen.
        private void ApplyCamera(Vector3 desired)
        {
            if (_camRebase) { _camOffset = _lastCamTarget - desired; _camRebase = false; }
            else if (_recentre)
            {
                // Exponential ease (~95% after RecentreSeconds), no overshoot.
                _camOffset *= Mathf.Exp(-3f * _dt / RecentreSeconds);
                if (_camOffset.sqrMagnitude < 1e-6f) { _camOffset = Vector3.zero; _recentre = false; }
            }
            _lastCamTarget = desired + _camOffset;
            if (_target) _target.position = _lastCamTarget;
        }

        private void Apply()
        {
            // The camera orbits the piece's visual centre (eased), so rotations (centre fixed) never move it; jumps that
            // are not movement (selection, undo/redo, another piece) are absorbed into _camOffset.
            ApplyCamera(_shownPos + _shownRot * _easedC);

            bool place = _mode == CursorMode.Place;
            if (_ghost)
            {
                if (_ghost.activeSelf != place) _ghost.SetActive(place);
                if (place && _blueprint != null)
                {
                    _ghost.transform.SetPositionAndRotation(_shownPos, _shownRot);
                    SetGhostInvalid(IsInvalid);
                }
                else if (place && _cat.TryGet(_pieceId, out var t))
                {
                    _ghost.transform.SetPositionAndRotation(_shownPos, _shownRot * t.Info.NativeRotation);
                    _ghost.transform.localScale = Vector3.Scale(_heldScale, t.Info.NativeScale);
                    SetGhostInvalid(IsInvalid);
                }
            }

            bool driving = DrivingAny;
            // The document gets the target pose; snaps alone wait while a modifier is down (released without a
            // shortcut chord they commit, with one they are reverted).
            // A sphere drag commits once, on release (one undo step).
            if (driving && _userMoved && !_sphereOn && (!_modDown || _movedByInput) && !Same(_outPos, _outRot, _lastPos, _lastRot))
                CommitDriven(_outPos, _outRot);
            if (driving) PoseDrivenLive(); // only the visual eases

            if (IsMarkerMode(_mode))
            {
                var g = Gizmo((int)KindOf(_mode));
                if (g)
                {
                    if (!g.activeSelf) g.SetActive(true);
                    g.transform.SetPositionAndRotation(_shownPos, Yaw(_shownRot));
                }
            }
        }

        // One piece: a SetPose. Several: one Batch of SetPoses (every member follows the primary about the pivot).
        // Markers alone: a SetMarkers; pieces and markers: one Batch of the SetPoses plus one SetMarkers.
        // Consecutive commits of the same shape merge (EditSession.MergeWindow).
        private void CommitDriven(Vector3 pos, Quaternion rot)
        {
            // Called outside Tick too (FinishDrag, Dispose): an index the document no longer has is a no-op.
            if (_drivenIndex >= _s.Doc.Pieces.Count || (_drivenIndex < 0 && _primaryMarker < 0)) return;
            foreach (int i in _drivenSet) if (i < 0 || i >= _s.Doc.Pieces.Count) return;
            for (int m = 0; m < MarkerCount; m++) if (_markerDriven[m] && MarkerAt(m) == null) return;
            if (!Group && _drivenIndex >= 0)
            {
                var piece = _s.Doc.Pieces[_drivenIndex];
                var before = new Pose { Pos = piece.Pos, Rot = piece.Rot }; // SetPose copies
                var after = new Pose { Pos = ToArr(pos), Rot = ToArr(rot) };
                _lastPos = pos;
                _lastRot = rot;
                if (_memberLastPos.Length == 1) { _memberLastPos[0] = pos; _memberLastRot[0] = rot; }
                _s.Execute(new SetPose(_drivenIndex, before, after));
                return;
            }
            int n = _drivenSet.Length;
            var befores = new Pose[n];
            var afters = new Pose[n];
            for (int k = 0; k < n; k++)
            {
                var piece = _s.Doc.Pieces[_drivenSet[k]];
                MemberPose(k, pos, rot, out var mp, out var mr);
                befores[k] = new Pose { Pos = piece.Pos, Rot = piece.Rot };
                afters[k] = new Pose { Pos = ToArr(mp), Rot = ToArr(mr) };
                _memberLastPos[k] = mp;
                _memberLastRot[k] = mr;
            }
            Markers markersBefore = null, markersAfter = null;
            if (DrivenMarkerCount > 0)
            {
                markersBefore = _s.Doc.Markers ?? new Markers();
                markersAfter = markersBefore;
                for (int m = 0; m < MarkerCount; m++)
                {
                    if (!_markerDriven[m]) continue;
                    MarkerMemberPose(m, pos, rot, out var mp, out var mr);
                    markersAfter = GroupEdits.WithMarker(markersAfter, (MarkerKind)m,
                                                         new Pose { Pos = ToArr(mp), Rot = ToArr(mr) });
                    _markerLastPos[m] = mp;
                    _markerLastRot[m] = mr;
                }
            }
            _lastPos = pos;
            _lastRot = rot;
            var cmd = GroupEdits.Move(_drivenSet, befores, afters, markersBefore, markersAfter); // copies
            if (cmd != null) _s.Execute(cmd);
        }

        // The driven live objects show the eased pose (the group: each member placed from the primary's shown pose).
        private void PoseDrivenLive()
        {
            if (!Group && _drivenIndex >= 0) { PoseLive(_drivenIndex, _shownPos, _shownRot); return; }
            if (_liveValid && Same(_shownPos, _shownRot, _liveShownPos, _liveShownRot)) return;
            for (int k = 0; k < _drivenSet.Length; k++)
            {
                int i = _drivenSet[k];
                if (i < 0 || i >= _s.Doc.Pieces.Count) continue;
                MemberPose(k, _shownPos, _shownRot, out var mp, out var mr);
                PoseLive(i, mp, mr);
            }
            for (int m = 0; m < MarkerCount; m++)
            {
                if (!_markerDriven[m]) continue;
                var g = Gizmo(m);
                if (!g) continue;
                MarkerMemberPose(m, _shownPos, _shownRot, out var mp, out var mr);
                if (!g.activeSelf) g.SetActive(true);
                g.transform.SetPositionAndRotation(mp, mr);
            }
            _liveShownPos = _shownPos;
            _liveShownRot = _shownRot;
            _liveValid = true;
        }

        // Select: the sphere drag so far goes to the document now, as one commit.
        private void CommitDragNow()
        {
            bool driving = DrivingAny;
            if (!driving || !_userMoved) return;
            OutputPose(out var pos, out var rot, out _);
            if (!Same(pos, rot, _lastPos, _lastRot)) CommitDriven(pos, rot);
        }

        /// <summary>Ends a sphere or scale-handle drag now, committing it (before a test drive or closing the editor).</summary>
        public void FinishDrag()
        {
            CancelBox();
            if (_scaleHandle != ScaleGizmo.None) CommitScaleDrag();
            EndSphere();
        }

        private void Place()
        {
            if (SelectTool) return;
            if (_mode == CursorMode.Place && _blueprint != null) { PlaceBlueprint(); return; }
            if (_mode == CursorMode.Place)
            {
                if (string.IsNullOrEmpty(_pieceId) || !_cat.TryGet(_pieceId, out _)) { Plugin.Log.LogWarning("[Editor] place: no current piece"); return; }
                if (IsInvalid) { Plugin.Log.LogWarning("[Editor] place refused: below the death plane"); return; }
                int before = _s.Doc.Pieces.Count;
                var piece = new PieceRef
                {
                    Piece = _pieceId,
                    Pos = ToArr(_outPos),
                    Rot = ToArr(_outRot),
                    Scale = ToArr(_heldScale),
                    Surface = _heldSurface,
                    EdgeSurface = _heldEdge,
                    Text = _heldText,
                    Color = _heldColor,
                };
                if (!AddWithKnownSurfaces(new[] { piece }, Vector3.zero)) _heldSurface = _heldEdge = null; // one toast, not one per piece
                if (_s.Doc.Pieces.Count > before) _s.Repeats.Add(_s.Doc.Pieces[before], _s.Doc.Pieces);
                AfterAdd(before, $"placed {_pieceId} at {HostLevelAdapter.V(_outPos)}:", select: false);
                return;
            }
            if (IsInvalid) { Plugin.Log.LogWarning("[Editor] marker refused: below the death plane"); return; }
            var m = _s.Doc.Markers ?? new Markers();
            var pose = new Pose { Pos = ToArr(_outPos), Rot = ToArr(Yaw(_outRot)) };
            _s.Execute(new SetMarkers(m, GroupEdits.WithMarker(m, KindOf(_mode), pose))); // copies both
            Plugin.Log.LogInfo($"[Editor] {NameOf((int)KindOf(_mode))} marker set at {HostLevelAdapter.V(_outPos)}");
        }

        // ------------------------------------------------------------ centre pivot and rotation sphere

        /// <summary>The moving piece's centre relative to its pivot, in the pose frame (zero for markers).</summary>
        private Vector3 LocalCentre()
        {
            switch (_mode)
            {
                case CursorMode.Place:
                    return CentrePivot.LocalCentre(_cat, _pieceId, _heldScale);
                default:
                    if (!DrivingAny) return Vector3.zero;
                    if (Group) return _groupCentre; // the group pivot: turns go about it
                    if (!DrivingPiece) return Vector3.zero; // one marker: its pivot
                    var p = _s.Doc.Pieces[_drivenIndex];
                    return CentrePivot.LocalCentre(_cat, p.Piece, HostLevelAdapter.ToVec(p.Scale));
            }
        }

        private Vector3 RawCentre() => _rawPos + _rawRot * LocalCentre();

        private bool SphereAvailable =>
            (_mode == CursorMode.Place && (_blueprint != null || (_pieceId != null && _cat.TryGet(_pieceId, out _)))) ||
            DrivingPiece;

        private float SphereRotateSpeed => Speed == CursorSpeed.Slow ? 0.25f : Speed >= CursorSpeed.Fast ? 2f : 1f; // Obstacle.GetRotateSpeed

        private Camera ViewCamera => _cam != null && _cam.Camera ? _cam.Camera : Camera.main;

        /// <summary>What the line of sight through the screen centre hits, its road surface (null when it has none), and the way the camera looks.</summary>
        public bool SightHit(out Vector3 point, out Vector3 normal, out Vector3 forward, out World.Surface surface)
        {
            point = normal = forward = default;
            surface = null;
            Collider collider = null;
            var cam = ViewCamera;
            if (!cam) return false;
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            float nearest = float.MaxValue;
            foreach (var h in Physics.RaycastAll(ray, Picker.MaxDistance, Picker.LandMask, QueryTriggerInteraction.Ignore))
                if (h.distance < nearest && !Picker.IsGhostCar(h.collider) && !Picker.IsRoadCopy(h.collider)) { nearest = h.distance; point = h.point; normal = h.normal; collider = h.collider; }
            forward = cam.transform.forward;
            if (collider && collider.TryGetComponent<World.SurfaceInfo>(out var info)) surface = info.surface;
            return nearest < float.MaxValue;
        }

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

        /// <summary>Obstacle.DisableRotation (Obstacle.cs:1178-1191). In Select the drag commits right away (one undo step).</summary>
        private void EndSphere()
        {
            if (!_sphereOn) return;
            CommitDragNow();
            _sphereOn = false;
            _wasGrabbing = false;
            _lockStart = null;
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
                if (_lockAxis >= 0 && AngleOn && AngleStep > 0f) LockedTurn(q);
                else
                {
                    if (_lockAxis >= 0) q = ToQuat(RotationInput.TwistAbout(ToQ(q), ToVec3(Axis(_lockAxis))));
                    if (Quat.PreciseAngle(Quat.Identity, ToQ(q)) > SphereEpsilon) Turn(q);
                }
            }
            else _lockStart = null;
            _grabPrev = p;
            _wasGrabbing = grabbing;
            _sphere.Update(_grabSphere, _grabStart, _grabPrev, grabbing);
        }

        // Locked drag with angle snap: the angle dragged since the grab began is snapped, not the Euler angles.
        private void LockedTurn(Quaternion drag)
        {
            var axis = ToVec3(Axis(_lockAxis));
            if (_lockStart == null)
            {
                var shown = _rawRot;
                if (!SeedHeld) AngleSnapped(out shown, out _);
                _lockStart = shown;
                _lockTotal = 0f;
            }
            _lockTotal += RotationInput.TwistDegrees(ToQ(drag), axis);
            var to = ToQuat(RotationInput.LockedRotation(ToQ(_lockStart.Value), axis, _lockTotal, AngleStep)).normalized;
            if (Quaternion.Angle(to, _rawRot) <= AngleEpsilon) return;
            HoldGrid();
            _anchored = false;
            _tweenT = -1f;
            _rawPos = CentrePivot.WithRotation(_rawPos, _rawRot, LocalCentre(), to); // about the centre
            _rawRot = to;
            _exactRot = true;
            _userMoved = true;
            _movedByInput = true;
        }

        // ------------------------------------------------------------ scale tool (E8)

        /// <summary>The driven piece's object axes in the world (rot * NativeRotation * e_k) and which pose axis each is closest to (its colour).</summary>
        private bool GizmoAxes(out Vector3[] axes, out int[] colorAxis, out Vector3 centre)
        {
            axes = null; colorAxis = null; centre = default;
            string id = _mode == CursorMode.Place ? _pieceId : DrivingPiece ? _s.Doc.Pieces[_drivenIndex].Piece : null;
            if (string.IsNullOrEmpty(id) || !_cat.TryGet(id, out var t) || t?.Info == null) return false;
            axes = new Vector3[3];
            colorAxis = new int[3];
            for (int k = 0; k < 3; k++)
            {
                var local = t.Info.NativeRotation * Axis(k); // pose frame
                axes[k] = _shownRot * local;
                float ax = Mathf.Abs(local.x), ay = Mathf.Abs(local.y), az = Mathf.Abs(local.z);
                colorAxis[k] = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
            }
            centre = _shownPos + _shownRot * LocalCentre();
            return true;
        }

        private static Vector3 Axis(int k) => k == 0 ? Vector3.right : k == 1 ? Vector3.up : Vector3.forward;

        private void UpdateGizmo()
        {
            bool shown = _mode == CursorMode.Scale || (_mode == CursorMode.Place && _heldGizmo);
            if (!shown || !GizmoAxes(out var axes, out var colors, out var centre)) { _gizmo.Hide(); return; }
            if (_scaleHandle != ScaleGizmo.None) centre = _scaleOrigin; // the centre stays put while scaling
            var cam = ViewCamera;
            _hoverHandle = _scaleHandle != ScaleGizmo.None ? _scaleHandle
                         : (!_in.RotateHeld && !Picker.PointerOverUi() ? _gizmo.HitTest(_in.MousePos, cam) : ScaleGizmo.None);
            _gizmo.Show(centre, axes, colors, cam, _hoverHandle);
        }

        private void BeginScaleDrag(int handle)
        {
            bool held = _mode == CursorMode.Place;
            if (!held && !DrivingPiece) return;
            EndSphere();
            if (!held)
            {
                CommitDragNow(); // any pending move goes to the document first
                if (_userMoved && !Same(_outPos, _outRot, _lastPos, _lastRot)) CommitDriven(_outPos, _outRot);
            }
            var piece = held ? null : _s.Doc.Pieces[_drivenIndex];
            string id = held ? _pieceId : piece.Piece;
            if (!_cat.TryGet(id, out var t) || t?.Info == null) return;
            _scalePos0 = held ? _rawPos : HostLevelAdapter.ToVec(piece.Pos);
            _scaleRot0 = held ? _rawRot : HostLevelAdapter.ToQuat(piece.Rot);
            _scale0 = held ? _heldScale : HostLevelAdapter.ToVec(piece.Scale);
            // Several pieces: the handles sit at the group pivot and the whole structure scales about it.
            _scaleOrigin = (held ? _shownPos : _scalePos0) +
                           _scaleRot0 * (!held && Group ? _groupCentre : CentrePivot.LocalCentre(_cat, id, _scale0));
            _scaleMembers = held ? Array.Empty<ScaleMember>() : _drivenSet.Select(i =>
            {
                var p = _s.Doc.Pieces[i];
                return new ScaleMember
                {
                    Index = i, Pos0 = HostLevelAdapter.ToVec(p.Pos), Pos = HostLevelAdapter.ToVec(p.Pos),
                    Rot = HostLevelAdapter.ToQuat(p.Rot), Scale0 = ScaleOf(p), Scale = ScaleOf(p),
                };
            }).ToArray();
            _scaleMouse0 = _in.MousePos;
            _scaleHandle = handle;
            if (handle != ScaleGizmo.Uniform)
            {
                _scaleDir = (_scaleRot0 * (t.Info.NativeRotation * Axis(handle))).normalized; // world
                var ob = t.Prototype ? CentrePivot.ObjectLocalBounds(t.Prototype) : new Bounds(Vector3.zero, Vector3.one);
                float size = handle == 0 ? ob.size.x : handle == 1 ? ob.size.y : ob.size.z;
                float lossy = Mathf.Abs((handle == 0 ? t.Info.NativeScale.x : handle == 1 ? t.Info.NativeScale.y : t.Info.NativeScale.z) *
                                        (handle == 0 ? _scale0.x : handle == 1 ? _scale0.y : _scale0.z));
                _scaleExtent0 = Mathf.Max(0.25f, 0.5f * size * lossy);
                var cam = ViewCamera;
                var param = cam ? ScaleGizmo.AxisParam(cam.ScreenPointToRay(_scaleMouse0), _scaleOrigin, _scaleDir) : null;
                _scaleT0 = param ?? 0f;
            }
            Plugin.Log.LogInfo($"[Editor] scale drag: {(handle == ScaleGizmo.Uniform ? "uniform" : "axis " + "XYZ"[handle])} from {HostLevelAdapter.V(_scale0)} (Shift snaps to {ScaleSnapStep})");
        }

        // Mouse ray projected on the handle's axis line: the extent grows by the distance dragged along the axis.
        private void ScaleDrag()
        {
            bool held = _mode == CursorMode.Place;
            if (!held && (!DrivingPiece || !ScaleSetIsDriven())) { CancelScaleDrag(); return; }
            if (!_in.ClickHeld) { CommitScaleDrag(); return; }
            bool snap = _in.ShiftHeld;
            // One factor for every piece: on the dragged handle's axis (each piece's own), or on all three.
            int axis = _scaleHandle == ScaleGizmo.Uniform ? -1 : _scaleHandle;
            float f, step = 0f;
            if (axis < 0)
            {
                var d = _in.MousePos - _scaleMouse0;
                f = Mathf.Exp((d.x + d.y) / 250f);
                if (snap) f = Mathf.Max(ScaleSnapStep, Mathf.Round(f / ScaleSnapStep) * ScaleSnapStep);
            }
            else
            {
                var cam = ViewCamera;
                var param = cam ? ScaleGizmo.AxisParam(cam.ScreenPointToRay(_in.MousePos), _scaleOrigin, _scaleDir) : null;
                if (!param.HasValue) return; // as last frame
                f = Mathf.Max(0.01f, (_scaleExtent0 + (param.Value - _scaleT0)) / _scaleExtent0);
                if (snap) step = ScaleSnapStep;
            }
            // The dragged (primary) piece's scale snaps; every piece takes the factor that gives it that.
            var first = held ? _scale0 : _scaleMembers.First(x => x.Index == _drivenIndex).Scale0;
            if (step > 0f)
            {
                float was = axis == 0 ? first.x : axis == 1 ? first.y : first.z;
                if (was != 0f) f = PoseMath.SnapScale(was * f, step) / was;
            }
            var limited = held ? new[] { first } : _scaleMembers.Select(x => x.Scale0).ToArray();
            f = PoseMath.LimitFactor(f, limited.SelectMany(v => axis < 0 ? new[] { v.x, v.y, v.z } : new[] { axis == 0 ? v.x : axis == 1 ? v.y : v.z }));
            if (held)
            {
                var s = first * f;
                if (axis >= 0) for (int k = 0; k < 3; k++) if (k != axis) s[k] = first[k];
                _rawPos = ScaledAbout(_pieceId, _scalePos0, _scaleRot0, _scale0, s);
                _heldScale = s;
                _easedC = LocalCentre();
                return;
            }
            for (int k = 0; k < _scaleMembers.Length; k++)
            {
                var m = _scaleMembers[k];
                (m.Pos, m.Scale) = ScaledInGroup(m.Index, m.Pos0, m.Rot, m.Scale0, _scaleOrigin, axis < 0 ? (Vector3?)null : _scaleDir, f);
                _scaleMembers[k] = m;
                ScaleLive(m.Index, m.Pos, m.Rot, m.Scale);
            }
        }

        private (Vector3 pos, Vector3 scale) ScaledInGroup(int index, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 pivot, Vector3? direction, float factor)
        {
            string id = _s.Doc.Pieces[index].Piece;
            var r = PoseMath.ScaleInGroup(ToVec3(pos), ToQ(rot), ToVec3(CentrePivot.NativeCentre(_cat, id)), ToQ(NativeRotation(id)),
                ToVec3(scale), ToVec3(pivot), direction is Vector3 d ? ToVec3(d) : (Vec3?)null, factor);
            return (ToV(r.pos), ToV(r.scale));
        }

        /// <summary>
        /// The inspector's scale for several pieces: object axis <paramref name="axis"/> of <paramref name="primary"/>
        /// becomes <paramref name="value"/> and the whole structure stretches with it, about its centre.
        /// </summary>
        public void ScalePieces(IReadOnlyList<int> indexes, int primary, int axis, float value)
        {
            var p = _s.Doc.Pieces[primary];
            float was = ScaleOf(p)[axis];
            if (was == 0f || Mathf.Abs(value - was) <= 0.0011f) return;
            EndDrags();
            var direction = (HostLevelAdapter.ToQuat(p.Rot) * NativeRotation(p.Piece) * Axis(axis)).normalized;
            var pivot = CentreOf(indexes);
            var cmds = new List<IEditCommand>(indexes.Count);
            foreach (int i in indexes)
            {
                var m = _s.Doc.Pieces[i];
                var scale = ScaleOf(m);
                var (pos, to) = ScaledInGroup(i, HostLevelAdapter.ToVec(m.Pos), HostLevelAdapter.ToQuat(m.Rot), scale, pivot, direction, value / was);
                cmds.Add(new SetTransform(i, new Pose { Pos = m.Pos, Rot = m.Rot }, ToArr(scale), new Pose { Pos = ToArr(pos), Rot = m.Rot }, ToArr(to)));
            }
            _s.Execute(new Batch(cmds)); // one undo step
        }

        // The centre of the pieces' combined world bounds, as the group pivot is.
        private Vector3 CentreOf(IReadOnlyList<int> indexes)
        {
            Bounds? all = null;
            foreach (int i in indexes)
            {
                var p = _s.Doc.Pieces[i];
                var b = LiveScene.WorldBounds(_scene.Get(i)) ??
                        PieceBounds(p.Piece, HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), ScaleOf(p));
                if (b.HasValue) { if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; } else all = b; }
            }
            return all.HasValue ? all.Value.center : HostLevelAdapter.ToVec(_s.Doc.Pieces[indexes[0]].Pos);
        }

        private bool ScaleSetIsDriven() => SameSet(_scaleMembers.Select(m => m.Index).ToArray(), _drivenSet);

        private void CommitScaleDrag()
        {
            _scaleHandle = ScaleGizmo.None;
            if (_mode == CursorMode.Place) return; // nothing in the document yet
            if (!ScaleSetIsDriven() || _scaleMembers.Any(m => m.Index >= _s.Doc.Pieces.Count)) return;
            var cmds = new List<IEditCommand>(_scaleMembers.Length);
            foreach (var m in _scaleMembers)
            {
                if (m.Scale == m.Scale0) { ScaleLive(m.Index, m.Pos0, m.Rot, m.Scale0); continue; }
                var rotArr = ToArr(m.Rot);
                cmds.Add(new SetTransform(m.Index,
                    new Pose { Pos = ToArr(m.Pos0), Rot = rotArr }, ToArr(m.Scale0),
                    new Pose { Pos = ToArr(m.Pos), Rot = rotArr }, ToArr(m.Scale)));
            }
            if (cmds.Count == 0) return;
            _s.Execute(cmds.Count == 1 ? cmds[0] : new Batch(cmds)); // one undo step
            Plugin.Log.LogInfo($"[Editor] scaled {cmds.Count} piece(s): [{string.Join(", ", _scaleMembers.Select(m => m.Index))}]");
            // FollowSelection re-seeds the cursor from the new document pose (camera kept).
        }

        /// <summary>Drops a scale drag in progress: the piece goes back to its document pose and scale.</summary>
        private void CancelScaleDrag()
        {
            if (_scaleHandle == ScaleGizmo.None) return;
            _scaleHandle = ScaleGizmo.None;
            if (_mode == CursorMode.Place)
            {
                _heldScale = _scale0;
                _rawPos = _scalePos0;
                _easedC = LocalCentre();
                return;
            }
            foreach (var m in _scaleMembers) // back to whatever the document holds at that index (it may have changed under the drag)
            {
                if (m.Index >= _s.Doc.Pieces.Count) continue;
                var p = _s.Doc.Pieces[m.Index];
                ScaleLive(m.Index, HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot), ScaleOf(p));
            }
            Plugin.Log.LogInfo("[Editor] scale drag cancelled");
        }

        private Vector3 ScaledAbout(string id, Vector3 pos, Quaternion rot, Vector3 from, Vector3 to) =>
            ToV(PoseMath.ScaleAbout(ToVec3(pos), ToQ(rot), ToVec3(CentrePivot.NativeCentre(_cat, id)),
                ToQ(NativeRotation(id)), ToVec3(from), ToVec3(to)));

        /// <summary>The inspector's scale of the held piece; its visual centre stays put, as with the handles.</summary>
        public void SetHeldScale(Vector3 scale)
        {
            if (_mode != CursorMode.Place || string.IsNullOrEmpty(_pieceId) || scale == _heldScale) return;
            CancelScaleDrag();
            _rawPos = ScaledAbout(_pieceId, _rawPos, _rawRot, _heldScale, scale);
            _heldScale = scale;
            _easedC = LocalCentre();
        }

        private Quaternion NativeRotation(string pieceId) =>
            _cat.TryGet(pieceId, out var t) && t?.Info != null ? t.Info.NativeRotation : Quaternion.identity;

        private void ScaleLive(int index, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = _scene.Get(index);
            if (!go || !_cat.TryGet(_s.Doc.Pieces[index].Piece, out var t) || t?.Info == null) return;
            go.transform.localPosition = pos;
            go.transform.localRotation = rot * t.Info.NativeRotation;
            go.transform.localScale = Vector3.Scale(scale, t.Info.NativeScale);
        }

        // ------------------------------------------------------------ ghost

        private void RebuildGhost()
        {
            if (_ghost) UObject.Destroy(_ghost);
            _ghost = null;
            _ghostRenderers = Array.Empty<Renderer>();
            PieceTemplate t = null;
            if (_blueprint == null && (string.IsNullOrEmpty(_pieceId) || !_cat.TryGet(_pieceId, out t) || t?.Prototype == null)) return;
            try
            {
                var go = _blueprint != null ? BlueprintGhost() : UObject.Instantiate(t.Prototype); // inactive: configure before activating
                go.name = "MapMakerGhost";
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(mb is TMPro.TMP_Text)) mb.enabled = false; // no game logic (tile Start, culling); text must draw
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

        // One inactive parent at the blueprint's origin, a prototype clone per piece under it.
        private GameObject BlueprintGhost()
        {
            var root = new GameObject();
            root.SetActive(false);
            foreach (var p in _blueprint.Pieces)
            {
                if (!_cat.TryGet(p.Piece, out var t) || t?.Info == null || t.Prototype == null) continue;
                var child = UObject.Instantiate(t.Prototype, root.transform);
                child.transform.localPosition = HostLevelAdapter.ToVec(p.Pos);
                child.transform.localRotation = HostLevelAdapter.ToQuat(p.Rot) * t.Info.NativeRotation;
                child.transform.localScale = Vector3.Scale(ScaleOf(p), t.Info.NativeScale);
                child.SetActive(true);
            }
            return root;
        }

        private Bounds? BlueprintBounds(Vector3 pos, Quaternion rot)
        {
            Bounds? all = null;
            foreach (var p in _blueprint.Pieces)
            {
                var b = PieceBounds(p.Piece, pos + rot * HostLevelAdapter.ToVec(p.Pos), rot * HostLevelAdapter.ToQuat(p.Rot), ScaleOf(p));
                if (b.HasValue) { if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; } else all = b; }
            }
            return all;
        }

        private void PlaceBlueprint()
        {
            if (IsInvalid) { Plugin.Log.LogWarning("[Editor] place refused: below the death plane"); return; }
            if (_blueprint.Pieces.Any(p => !_cat.TryGet(p.Piece, out _)))
            {
                UI.Toast.Show("This blueprint has pieces this game version doesn't have", 4);
                return;
            }
            int before = _s.Doc.Pieces.Count;
            var cmd = Blueprints.Place(_s.Doc, _blueprint, ToVec3(_outPos), ToQ(_outRot), SurfaceRegistry.IsGameSurfaceName, out var missing);
            if (cmd != null) _s.Execute(cmd); // one undo step
            if (missing.Count > 0) UI.Toast.Show($"Placed without a surface: this map has no room for {string.Join(", ", missing)}", 4);
            AfterAdd(before, $"placed {_pieceId} at {HostLevelAdapter.V(_outPos)}:", select: false);
        }

        /// <summary>Saves the selected pieces as a blueprint. Returns the name used, or null with nothing selected.</summary>
        public string SaveBlueprint(string name)
        {
            var idx = _s.Selection.Indexes.ToArray();
            if (idx.Length == 0) return null;
            ReleaseDriven(); // the live objects at their document poses, for the bounds
            return BlueprintStore.Save(name, Blueprints.Create(_s.Doc, idx, ToVec3(CentreOf(idx))));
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
                    m = new Material(src) { name = invalid ? "MapMakerGhostInvalid" : "MapMakerGhostValid" };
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
                _startGizmo = MarkerGizmo("MapMakerStartMarker", new Color(0.2f, 0.9f, 0.3f));
                _finishGizmo = MarkerGizmo("MapMakerFinishMarker", new Color(0.95f, 0.2f, 0.2f));
                _podiumGizmo = MarkerGizmo("MapMakerPodiumMarker", new Color(1f, 0.76f, 0.18f));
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

        // Transparent and drawn after the level, as the selection highlight (Sprites/Default, which renders in URP).
        private Material OverlayMaterial(Color color)
        {
            var sh = Shader.Find("Sprites/Default");
            if (sh == null || !sh.isSupported) return GizmoMaterial(color);
            var m = new Material(sh) { name = "MapMakerAnchorFace", renderQueue = 3100 };
            m.SetColor("_Color", color);
            _ownedMats.Add(m);
            LogOnce("anchorshader", "[Editor] anchor face preview uses 'Sprites/Default' (transparent)");
            return m;
        }

        private Material GizmoMaterial(Color color)
        {
            foreach (var name in new[] { "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
            {
                var sh = Shader.Find(name);
                if (sh == null || !sh.isSupported) continue;
                var m = new Material(sh) { name = "MapMakerGizmo" };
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
            for (int m = 0; m < MarkerCount; m++)
            {
                var g = Gizmo(m);
                if (!g || (IsMarkerMode(_mode) && (int)KindOf(_mode) == m)) continue; // the edited one follows the cursor in Apply
                var p = MarkerAt(m);
                g.SetActive(p != null);
                if (p != null) g.transform.SetPositionAndRotation(HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot));
            }
        }

        // ------------------------------------------------------------ death plane view

        /// <summary>Draws a translucent red plane at the height the map would kill at if built now.</summary>
        public bool DeathPlaneShown { get; set; }
        private GameObject _deathPlane;
        private float _deathPlaneWait;

        private void UpdateDeathPlane(float dt)
        {
            if (!DeathPlaneShown)
            {
                if (_deathPlane) _deathPlane.SetActive(false);
                _deathPlaneWait = 0f;
                return;
            }
            // The bounds walk covers every piece: four times a second, not every frame.
            _deathPlaneWait -= dt;
            if (_deathPlaneWait > 0f) return;
            _deathPlaneWait = 0.25f;
            try
            {
                Bounds? all = null;
                for (int i = 0; i < _s.Doc.Pieces.Count && i < _scene.Count; i++)
                {
                    var go = _scene.Get(i);
                    var b = go ? MapBuilder.WorldBounds(go) : null; // the builder's bounds, so the same lowest point
                    if (!b.HasValue) continue;
                    if (all.HasValue) { var x = all.Value; x.Encapsulate(b.Value); all = x; }
                    else all = b;
                }
                var start = _s.Doc.Markers?.Start;
                float? startY = start != null ? start.Pos[1] : MapBuilder.LastAdapter?.HostStartY;
                if (!all.HasValue && !startY.HasValue) { if (_deathPlane) _deathPlane.SetActive(false); return; }
                float y = DeathPlane.Height(all?.min.y, startY ?? 0f, _s.Doc.DeathDepth);
                var centre = all?.center ?? (start != null ? HostLevelAdapter.ToVec(start.Pos) : _rawPos);
                if (!_deathPlane) _deathPlane = CreateDeathPlane();
                float side = 200f + (all.HasValue ? Mathf.Max(all.Value.size.x, all.Value.size.z) : 0f);
                _deathPlane.transform.position = new Vector3(centre.x, y, centre.z);
                _deathPlane.transform.localScale = new Vector3(side, 0.02f, side);
                _deathPlane.SetActive(true);
            }
            catch (Exception e) { LogOnce("deathPlaneView", $"[Editor] the death plane view failed (logged once): {e}"); }
        }

        private GameObject CreateDeathPlane()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "MapMakerDeathPlane";
            foreach (var c in go.GetComponents<Collider>()) { c.enabled = false; UObject.Destroy(c); }
            go.layer = 2;
            var r = go.GetComponent<Renderer>();
            if (r)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                var m = OverlayMaterial(new Color(1f, 0.1f, 0.1f, 0.25f));
                if (m) r.sharedMaterial = m;
            }
            return go;
        }

        // ------------------------------------------------------------ teardown

        /// <summary>Destroys the ghost, the marker gizmos and owned materials. The live scene stays.</summary>
        public void Dispose()
        {
            FaceProbe.Clear();
            try { EndSphere(); }
            catch (Exception e) { Plugin.Log.LogError($"[Editor] committing the sphere drag on dispose failed: {e}"); _sphereOn = false; }
            ReleaseDriven();
            Unpreview();
            _scene.Synced -= OnSynced;
            CancelScaleDrag();
            CancelBox();
            _sphere.Dispose();
            _highlight.Dispose();
            _gizmo.Dispose();
            if (_anchorPreview) UObject.Destroy(_anchorPreview);
            _anchorPreview = null;
            if (_ghost) UObject.Destroy(_ghost);
            if (_startGizmo) UObject.Destroy(_startGizmo);
            if (_finishGizmo) UObject.Destroy(_finishGizmo);
            if (_podiumGizmo) UObject.Destroy(_podiumGizmo);
            if (_deathPlane) UObject.Destroy(_deathPlane);
            _deathPlane = null;
            foreach (var m in _ownedMats) if (m) UObject.Destroy(m);
            _ownedMats.Clear();
            _ghost = _startGizmo = _finishGizmo = _podiumGizmo = null;
        }

        // ------------------------------------------------------------ helpers

        // The driven pieces' live objects show the eased pose; when they stop being driven they go back to their
        // document poses (any snap still waiting on a modifier is dropped).
        private void ReleaseDriven()
        {
            _liveValid = false;
            foreach (int i in _drivenSet) Restore(i); // Seed sets _drivenSet with _drivenIndex
            if (DrivenMarkerCount > 0) RefreshMarkerGizmos(); // back to the document markers

            void Restore(int i)
            {
                if (i < 0 || i >= _s.Doc.Pieces.Count) return;
                var p = _s.Doc.Pieces[i];
                PoseLive(i, HostLevelAdapter.ToVec(p.Pos), HostLevelAdapter.ToQuat(p.Rot));
            }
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
            (p - p2).sqrMagnitude <= PosEpsilon * PosEpsilon && Quat.PreciseAngle(ToQ(r), ToQ(r2)) <= AngleEpsilon;

        private static float[] ToArr(Vector3 v) => new[] { v.x, v.y, v.z };
        private static float[] ToArr(Quaternion q) => new[] { q.x, q.y, q.z, q.w };
        private static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Vector3 ToV(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        private static Quat ToQ(Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
        private static Quaternion ToQuat(Quat q) => new Quaternion(q.X, q.Y, q.Z, q.W);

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
