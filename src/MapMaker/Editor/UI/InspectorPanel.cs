using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MapMaker.Building;
using MapMaker.Catalog;
using MapMaker.Format;
using MapMaker.Format.Catalog;
using MapMaker.Format.Editing;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using World;
using Pose = MapMaker.Format.Pose;

namespace MapMaker.Editor.UI
{
    /// <summary>
    /// Right panel for the selected piece: index and id, editable position, rotation (Euler degrees) and scale
    /// (each field commits one <see cref="SetPose"/> or <see cref="SetScale"/>; with several
    /// pieces selected a Scale field stretches them all as one structure), for <c>asset/</c> pieces a colour and (where
    /// they have writing) a text (<see cref="SetStyle"/>, all of them at once), a name field with "Save as blueprint", a surface dropdown with the game's
    /// surfaces (committed as <see cref="SetSurface"/>) and the map's presets (<see cref="PresetEdits.Assign"/>), and
    /// Delete. Below them, always there, the button of the <see cref="PresetPanel"/>. With
    /// only markers selected it shows the last one's position and rotation (yaw), editable when it is
    /// the only thing selected (committed as <see cref="SetMarkers"/>). The title counts everything selected.
    /// While an item is in hand it shows only that item's rotation, which no undo step records. The X, Y, Z labels of
    /// the rotation row are dragged to turn (one undo step per drag).
    /// </summary>
    public sealed class InspectorPanel
    {
        public const float Width = 370;

        private readonly GameObject _body;
        private readonly TextMeshProUGUI _title, _id;
        private readonly GameObject _panel;
        private readonly RectTransform _root, _rect;
        private readonly TMP_InputField[] _pos = new TMP_InputField[3], _rot = new TMP_InputField[3], _scale = new TMP_InputField[3];
        private readonly TMP_Dropdown _surface;
        private readonly TMP_Dropdown _edge; // same list as _surface; only for pieces with Border pieces
        private readonly List<string> _surfaceNames = new List<string>(); // index 0 = default (null)
        private int _firstPreset; // from here _surfaceNames are the map's presets
        private MapDocument _listedDoc;
        private List<SurfacePreset> _listedPresets; // every preset change gives the document a new list
        private int _listedLibrary;
        private EditorController _ctrl;
        private int _shownIndex = -2;
        // The piece a focused field edits, recorded when the field gains focus: a click elsewhere can change the
        // selection before the field's end-edit commits, and the commit must still go to this piece.
        private PieceRef _editPiece;
        private MarkerKind? _editMarker; // the same for a marker
        private PieceRef[] _editPieces; // the pieces a focused Scale field edits (the whole selection at focus)
        private string _shownDefault;
        private GameObject _posRow, _scaleRow, _surfaceLabel, _edgeLabel, _deleteButton, _blueprintSave;
        private TMP_InputField _blueprintName;
        private static readonly string[] Swatches = { "#FFFFFF", "#000000", "#FFCC00", "#FF6A00", "#E03030", "#3ADB5A", "#3A7BFF", "#40E0FF" };
        private GameObject _textLabel, _colorLabel, _colorRow;
        private TMP_InputField _text, _color;
        private string _shownText, _shownColor; // what the fields were last given: leaving one unchanged commits nothing

        // The rotation label drag: the axis (-1: none), what it turns, and the angles as it began. The other two
        // fields stay at those: the document's Euler angles can flip to another form past 90 degrees of pitch.
        private int _scrub = -1;
        private object _scrubKey;
        private EditSession _scrubSession;
        private Vector3 _scrubStart;
        private float _scrubLast;
        private readonly TextMeshProUGUI[] _rotHandles = new TextMeshProUGUI[3];
        // The Euler angles last dragged or typed, per piece (and one entry for the held item): past 90 degrees of
        // pitch the quaternion reads back as other angles, and dragging those would turn the other way.
        private readonly Dictionary<object, Vector3> _eulers = new Dictionary<object, Vector3>();
        private static readonly object HeldKey = new object();

        public InspectorPanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "InspectorPanel", UiKit.PanelColor);
            _root = root;
            _rect = bg.rectTransform;
            UiKit.Anchor(_rect, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), Home, new Vector2(Width, 0));
            Place(Home + new Vector2(Plugin.InspectorX.Value, Plugin.InspectorY.Value));
            _panel = bg.gameObject;
            UiKit.Column(bg.gameObject, 6, 10);
            bg.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _title = UiKit.Text(bg.transform, "SELECTION", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            _title.fontStyle = FontStyles.Bold;
            UiKit.Size(_title.gameObject, -1, 26);
            _title.raycastTarget = true; // the panel is dragged by it
            var drag = _title.gameObject.AddComponent<PanelDrag>();
            drag.Moved = delta => Place(_rect.anchoredPosition + delta);
            drag.Dropped = () =>
            {
                var moved = _rect.anchoredPosition - Home;
                Plugin.InspectorX.Value = moved.x;
                Plugin.InspectorY.Value = moved.y;
            };
            _body = UiKit.Rect(bg.transform, "Body").gameObject;
            UiKit.Column(_body, 6, 0);
            _id = UiKit.Text(_body.transform, "", 15, TextAlignmentOptions.TopLeft, UiKit.DimText);
            _id.enableWordWrapping = true;
            _id.overflowMode = TextOverflowModes.Ellipsis;
            UiKit.Size(_id.gameObject, -1, 40);

            _posRow = Vector3Row("Position", _pos, CommitPose);
            Vector3Row("Rotation", _rot, CommitPose, scrub: true);
            UiKit.Button(_body.transform, "Reset angles", ResetAngles, -1, 28, 15);
            _scaleRow = Vector3Row("Scale", _scale, CommitScale);
            StyleRows();

            var sl = UiKit.Text(_body.transform, "Surface", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(sl.gameObject, -1, 20);
            _surfaceLabel = sl.gameObject;
            _surface = UiKit.Dropdown(_body.transform, "Surface", i => OnSurface(i, edges: false), -1, 36); // the whole row is the target

            var el = UiKit.Text(_body.transform, "Edges", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(el.gameObject, -1, 20);
            _edgeLabel = el.gameObject;
            _edge = UiKit.Dropdown(_body.transform, "Edges", i => OnSurface(i, edges: true), -1, 36);

            _blueprintName = UiKit.Input(_body.transform, "Blueprint name", null, -1, 30);
            _blueprintSave = UiKit.Button(_body.transform, "Save as blueprint", SaveBlueprint, -1, 30).gameObject;

            var del = UiKit.Button(_body.transform, "Delete piece", DeleteSelected, -1, 32);
            ((Image)del.targetGraphic).color = UiKit.Danger;
            _deleteButton = del.gameObject;
            _body.SetActive(false);
            _panel.SetActive(false); // only up while there is something to show
        }

        private static Vector2 Home => new Vector2(-8, -(MapPanel.Height + 16));

        // Anchored top right. The title must stay on screen, also after a change of window size.
        private void Place(Vector2 at)
        {
            var screen = _root.rect.size;
            if (screen.x > Width && screen.y > 40)
                at = new Vector2(Mathf.Clamp(at.x, Width - screen.x, 0), Mathf.Clamp(at.y, 40 - screen.y, 0));
            _rect.anchoredPosition = at;
        }

        // One width for every label column: the widest of the labels in the UI font.
        private float _labelColumn;
        private float LabelColumn(TextMeshProUGUI probe)
        {
            if (_labelColumn <= 0)
                foreach (var s in new[] { "Position", "Rotation", "Scale" })
                    _labelColumn = Mathf.Max(_labelColumn, UiKit.LabelWidth(probe, s));
            return _labelColumn;
        }

        private GameObject Vector3Row(string label, TMP_InputField[] fields, Action commit, bool scrub = false)
        {
            var row = UiKit.Row(_body.transform, label, 30, scrub ? 2 : 4).transform;
            var l = UiKit.Text(row, label, 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            l.overflowMode = TextOverflowModes.Overflow;
            UiKit.Size(l.gameObject, LabelColumn(l), -1);
            string[] axes = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
            {
                if (scrub) Handle(row, axes[i], i);
                fields[i] = UiKit.Input(row, axes[i], _ => commit(), -1, 30, TMP_InputField.ContentType.DecimalNumber);
                if (scrub) UiKit.Stretch(fields[i].textViewport, 4, 4, 2, 2); // the labels take width: less padding
            }
            return row.gameObject;
        }

        // Text and colour of "Signs & Decor" pieces.
        private void StyleRows()
        {
            var tl = UiKit.Text(_body.transform, "Text", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(tl.gameObject, -1, 20);
            _textLabel = tl.gameObject;
            _text = UiKit.Input(_body.transform, "Type the text here", _ => CommitText(), -1, 30);
            _text.characterLimit = MapValidator.MaxPieceTextLength;

            var cl = UiKit.Text(_body.transform, "Colour", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(cl.gameObject, -1, 20);
            _colorLabel = cl.gameObject;
            var row = UiKit.Row(_body.transform, "Colour", 30, 4).transform;
            _colorRow = row.gameObject;
            _color = UiKit.Input(row, "#RRGGBB", _ => CommitColor(), 86, 30);
            _color.characterLimit = 7;
            foreach (var hex in Swatches)
            {
                var b = UiKit.Button(row, "", () => SetColor(hex), 28, 30);
                ((Image)b.targetGraphic).color = AssetMeshes.Parse(hex);
            }
        }

        private void Handle(Transform row, string label, int axis)
        {
            var t = UiKit.Text(row, label, 15, TextAlignmentOptions.Center, UiKit.Accent);
            t.raycastTarget = true; // dragged; and the pointer over it is over UI
            t.overflowMode = TextOverflowModes.Overflow;
            UiKit.Size(t.gameObject, 28, -1); // wide enough to grab
            _rotHandles[axis] = t;
            var h = t.gameObject.AddComponent<ScrubHandle>();
            h.Began = () => BeginScrub(axis);
            h.Dragged = Scrub;
            h.Ended = EndScrub;
        }

        // ------------------------------------------------------------ lifecycle

        public void OnShow(EditorController ctrl)
        {
            _ctrl = ctrl;
            _shownIndex = -2;
            _listedDoc = null;
            _surfaceNames.Clear();
            Place(_rect.anchoredPosition); // the canvas has its size by now
            Tick(ctrl);
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            var s = ctrl.Session;
            if (s != null && (!ReferenceEquals(s.Doc, _listedDoc) || !ReferenceEquals(s.Doc.Surfaces, _listedPresets) ||
                              _listedLibrary != SurfaceStore.Version)) LoadSurfaces(s.Doc);
            if (_scrub >= 0 && !Equals(ScrubKey(), _scrubKey)) EndScrub(); // selection, hand or map changed
            bool focused = AnyFieldFocused();
            if (!focused) { _editPiece = null; _editMarker = null; _editPieces = null; }
            else if (_editPiece == null && _editMarker == null && s != null && Held() == null)
            {
                if (s.Selection.Primary is int fs && fs >= 0 && fs < s.Doc.Pieces.Count)
                {
                    _editPiece = s.Doc.Pieces[fs];
                    _editPieces = s.Selection.Indexes.Select(i => s.Doc.Pieces[i]).ToArray();
                }
                else _editMarker = SelectedMarker(s);
            }
            var held = Held();
            int sel = Target(s);
            bool has = s != null && sel >= 0 && sel < s.Doc.Pieces.Count;
            var marker = has ? null : MarkerTarget(s);
            bool show = held != null || has || marker.HasValue;
            if (_panel.activeSelf != show) _panel.SetActive(show);
            if (_body.activeSelf != show) _body.SetActive(show);
            if (!show) { _shownIndex = -1; return; }

            if (held != null) { ShowHeld(held); return; }
            if (!_posRow.activeSelf) _posRow.SetActive(true);
            int count = s.Selection.Total; // pieces and markers
            string title = count > 1 ? $"{count} selected" : "SELECTION";
            if (_title.text != title) _title.text = title;
            if (marker.HasValue) { ShowMarker(s, marker.Value, count <= 1 || _editMarker.HasValue); return; }
            ShowPieceRows(true);

            var p = s.Doc.Pieces[sel];
            _id.text = $"[{sel}] {p.Piece}";
            var pos = HostLevelAdapter.ToVec(p.Pos);
            var e = ShownEuler(p, HostLevelAdapter.ToQuat(p.Rot));
            for (int i = 0; i < 3; i++)
            {
                UiKit.SetField(_pos[i], F(pos[i]));
                ShowRot(i, e[i]);
                UiKit.SetField(_scale[i], F(ScaleAt(p, i)));
            }
            if (_surface && !_surface.IsExpanded)
            {
                string def = DefaultSurface(p.Piece);
                if (sel != _shownIndex || def != _shownDefault) SetDefaultLabel(def);
                Show(_surface, p.Surface);
            }
            bool edged = HasEdges(p.Piece);
            if (_edgeLabel.activeSelf != edged) _edgeLabel.SetActive(edged);
            if (_edge)
            {
                if (_edge.gameObject.activeSelf != edged) _edge.gameObject.SetActive(edged);
                if (edged && !_edge.IsExpanded) Show(_edge, p.EdgeSurface);
            }
            _shownIndex = sel;
            ShowStyle(s, p);
        }

        // The pieces the Text and Colour rows belong to: those recorded while a field is focused, else the selected ones.
        private IEnumerable<PieceRef> StylePieces(EditSession s, PieceRef primary) =>
            _editPieces ?? (s.Selection.Count > 1 ? s.Selection.Indexes.Select(i => s.Doc.Pieces[i]) : new[] { primary });

        private static bool IsAsset(PieceRef p) => AssetIds.TryGet(p.Piece, out _);
        private static bool HasText(PieceRef p) => AssetIds.TryGet(p.Piece, out var a) && a.HasText;

        private void ShowStyle(EditSession s, PieceRef primary)
        {
            // The shown values are the primary's, else the first piece's that has the property.
            var texted = HasText(primary) ? primary : StylePieces(s, primary).FirstOrDefault(HasText);
            var asset = IsAsset(primary) ? primary : StylePieces(s, primary).FirstOrDefault(IsAsset);
            ShowStyleRows(texted != null, asset != null);
            if (texted != null && !_text.isFocused) UiKit.SetField(_text, _shownText = texted.Text ?? "");
            if (asset != null && !_color.isFocused && AssetIds.TryGet(asset.Piece, out var info))
                UiKit.SetField(_color, _shownColor = AssetIds.IsColor(asset.Color) ? asset.Color : info.DefaultColor);
        }

        private void ShowStyleRows(bool text, bool color)
        {
            if (_textLabel.activeSelf != text) _textLabel.SetActive(text);
            if (_text.gameObject.activeSelf != text) _text.gameObject.SetActive(text);
            if (_colorLabel.activeSelf != color) _colorLabel.SetActive(color);
            if (_colorRow.activeSelf != color) _colorRow.SetActive(color);
        }

        private void Show(TMP_Dropdown list, string name)
        {
            int idx = string.IsNullOrEmpty(name) ? 0 : _surfaceNames.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = _surfaceNames.FindIndex(n => string.Equals(n, name + "Surface", StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0; // unknown name: shown as default
            if (list.value != idx) list.SetValueWithoutNotify(idx);
        }

        private static bool HasEdges(string pieceId) =>
            PieceCatalog.Instance.TryGet(pieceId, out var t) && t?.Info != null && t.Info.NestedTileCount > 0;

        private void ShowRot(int i, float degrees)
        {
            if (_scrub < 0) UiKit.SetField(_rot[i], F(Norm(degrees))); // a drag writes the fields itself
        }

        // The remembered angles while they still give this rotation, else the quaternion's own.
        private Vector3 ShownEuler(object key, Quaternion rot) =>
            _eulers.TryGetValue(key, out var e) && Same(Quaternion.Euler(e), rot) ? e : rot.eulerAngles;

        private static bool Same(Quaternion a, Quaternion b) =>
            Quat.PreciseAngle(new Quat(a.x, a.y, a.z, a.w), new Quat(b.x, b.y, b.z, b.w)) < 0.01f;

        private Vector3 HeldShown(PlacementCursor c) =>
            c.HoldingMarker ? c.HeldEuler : ShownEuler(HeldKey, c.Rotation);

        // The cursor with an item in hand, unless a field still belongs to a piece or marker.
        private PlacementCursor Held() =>
            _editPiece == null && !_editMarker.HasValue && _ctrl?.Placement is PlacementCursor c && c.Holding ? c : null;

        private void ShowHeld(PlacementCursor c)
        {
            if (_title.text != "HOLDING") _title.text = "HOLDING";
            // Not off and on again each frame: that would take the focus from a Scale field being typed in.
            bool scalable = !c.HoldingMarker && !Blueprints.IsId(c.CurrentPieceId);
            ShowPieceRows(false, scale: scalable);
            if (_posRow.activeSelf) _posRow.SetActive(false);
            SetInteractable(true, !c.HoldingMarker);
            if (scalable)
            {
                var scale = c.HeldExtras.Scale;
                for (int i = 0; i < 3; i++)
                {
                    UiKit.SetField(_scale[i], F(scale[i]));
                }
            }
            _id.text = Blueprints.NameOf(c.HeldName);
            var e = HeldShown(c);
            for (int i = 0; i < 3; i++) ShowRot(i, e[i]);
            _shownIndex = -4;
        }

        // ------------------------------------------------------------ rotation drag and reset

        // What a drag turns: the held item, else the selected piece or marker.
        private object ScrubKey()
        {
            var s = _ctrl?.Session;
            if (s == null) return null;
            if (Held() is PlacementCursor c) return (s, c.Mode, c.HeldName);
            int sel = Target(s);
            if (sel >= 0 && sel < s.Doc.Pieces.Count) return s.Doc.Pieces[sel];
            return MarkerTarget(s) is MarkerKind m ? (object)(s, m) : null;
        }

        private void BeginScrub(int axis)
        {
            EndScrub();
            // A focused field commits now, to its own piece; the fields then follow the selection again.
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            _editPiece = null;
            _editMarker = null;
            var key = ScrubKey();
            if (key == null || !_rot[axis].interactable) return;
            var s = _ctrl.Session;
            int sel = Target(s);
            var e = Held() is PlacementCursor c ? HeldShown(c)
                  : sel >= 0 && sel < s.Doc.Pieces.Count ? ShownEuler(s.Doc.Pieces[sel], HostLevelAdapter.ToQuat(s.Doc.Pieces[sel].Rot))
                  : HostLevelAdapter.ToQuat(GroupEdits.MarkerPose(s.Doc.Markers, MarkerTarget(s).Value).Rot).eulerAngles;
            for (int i = 0; i < 3; i++) _scrubStart[i] = Norm(e[i]);
            _scrub = axis;
            _scrubKey = key;
            _scrubLast = _scrubStart[axis];
            _scrubSession = s;
            s.BeginGesture();
        }

        private void Scrub(float pixels)
        {
            if (_scrub < 0) return;
            try
            {
                if (!Equals(ScrubKey(), _scrubKey) || !_rot[_scrub].interactable) { EndScrub(); return; }
                var cursor = _ctrl.Placement;
                float v = RotationInput.Scrub(_scrubStart[_scrub], pixels, cursor != null && cursor.AngleOn ? cursor.AngleStep : 0f);
                // No command without a change: it would end the merge and split the drag's undo step.
                if (v == _scrubLast) return;
                _scrubLast = v;
                if (Held() == null) ForceRefresh(); // the position as the last move left it, not as last shown
                for (int i = 0; i < 3; i++) _rot[i].SetTextWithoutNotify(F(i == _scrub ? v : _scrubStart[i]));
                CommitPose();
            }
            catch
            {
                EndScrub();
                throw;
            }
        }

        private void EndScrub()
        {
            if (_scrub < 0) return;
            _scrub = -1;
            _scrubKey = null;
            _scrubSession.EndGesture();
            _scrubSession = null;
        }

        private void ResetAngles() => _ctrl?.Placement?.ResetRotation();

        // Markers (and a held item) have no scale, surface or Delete; their rotation is a yaw (Y) only.
        private void ShowPieceRows(bool piece, bool scale = false)
        {
            if (_scaleRow.activeSelf != (piece || scale)) _scaleRow.SetActive(piece || scale);
            if (_surfaceLabel.activeSelf != piece) _surfaceLabel.SetActive(piece);
            if (_surface && _surface.gameObject.activeSelf != piece) _surface.gameObject.SetActive(piece);
            if (!piece) // Tick shows the edge row for the pieces that have edges
            {
                if (_edgeLabel.activeSelf) _edgeLabel.SetActive(false);
                if (_edge && _edge.gameObject.activeSelf) _edge.gameObject.SetActive(false);
            }
            if (_deleteButton.activeSelf != piece) _deleteButton.SetActive(piece);
            if (_blueprintSave.activeSelf != piece) _blueprintSave.SetActive(piece);
            if (_blueprintName && _blueprintName.transform.parent && _blueprintName.gameObject.activeSelf != piece) _blueprintName.gameObject.SetActive(piece);
            if (piece) SetInteractable(true, true);
            else ShowStyleRows(false, false); // Tick shows them for asset pieces
        }

        private void SetInteractable(bool pos, bool rotXZ, bool rotY = true)
        {
            foreach (var f in _pos) if (f && f.interactable != pos) f.interactable = pos;
            for (int i = 0; i < 3; i++)
            {
                bool want = i == 1 ? rotY : rotXZ;
                if (_rot[i] && _rot[i].interactable != want) _rot[i].interactable = want;
                var color = want ? UiKit.Accent : new Color(UiKit.DimText.r, UiKit.DimText.g, UiKit.DimText.b, 0.35f);
                if (_rotHandles[i] && _rotHandles[i].color != color) _rotHandles[i].color = color;
            }
        }

        private void ShowMarker(EditSession s, MarkerKind kind, bool editable)
        {
            ShowPieceRows(false);
            SetInteractable(editable, false, editable);
            var pose = GroupEdits.MarkerPose(s.Doc.Markers, kind);
            _id.text = $"{kind} marker";
            var pos = HostLevelAdapter.ToVec(pose.Pos);
            var e = HostLevelAdapter.ToQuat(pose.Rot).eulerAngles;
            for (int i = 0; i < 3; i++)
            {
                UiKit.SetField(_pos[i], F(pos[i]));
                ShowRot(i, e[i]);
            }
            _shownIndex = -3;
        }

        // Only markers selected: the last one selected (that the map has).
        private static MarkerKind? SelectedMarker(EditSession s)
        {
            if (s == null || s.Selection.Primary != null || !(s.Selection.LastMarker is MarkerKind m)) return null;
            return GroupEdits.MarkerPose(s.Doc.Markers, m) != null ? m : (MarkerKind?)null;
        }

        // The marker the fields belong to: the recorded one while a field is being edited, else the selection's.
        private MarkerKind? MarkerTarget(EditSession s)
        {
            if (s == null) return null;
            if (_editMarker is MarkerKind m) return GroupEdits.MarkerPose(s.Doc.Markers, m) != null ? m : (MarkerKind?)null;
            return _editPiece == null ? SelectedMarker(s) : null;
        }

        private void CommitMarker(EditSession s, MarkerKind kind)
        {
            var markers = s.Doc.Markers;
            var p = GroupEdits.MarkerPose(markers, kind);
            if (p == null) return;
            var oldPos = HostLevelAdapter.ToVec(p.Pos);
            var oldYaw = HostLevelAdapter.ToQuat(p.Rot).eulerAngles.y;
            if (!TryRead(_pos, out var pos) || !TryRead(_rot, out var euler))
            {
                var e = HostLevelAdapter.ToQuat(p.Rot).eulerAngles;
                for (int i = 0; i < 3; i++) { _pos[i].SetTextWithoutNotify(F(oldPos[i])); _rot[i].SetTextWithoutNotify(F(Norm(e[i]))); }
                return;
            }
            const float Tol = 0.0011f; // as CommitPose: an untouched axis keeps its exact value
            bool posChanged = false;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(pos[i] - oldPos[i]) > Tol) posChanged = true;
                else pos[i] = oldPos[i];
            }
            bool rotChanged = Mathf.Abs(Mathf.DeltaAngle(Norm(oldYaw), euler.y)) > Tol;
            if (!posChanged && !rotChanged) return;
            var rot = Quaternion.Euler(0f, euler.y, 0f);
            var after = new Pose
            {
                Pos = posChanged ? new[] { pos.x, pos.y, pos.z } : p.Pos,
                Rot = rotChanged ? new[] { rot.x, rot.y, rot.z, rot.w } : p.Rot,
            };
            s.Execute(new SetMarkers(markers, GroupEdits.WithMarker(markers, kind, after))); // copies
            if (_scrub < 0) Plugin.Log.LogInfo($"[Editor] {kind.ToString().ToLowerInvariant()} marker set from the inspector");
        }

        private static float Norm(float a) => a > 180f ? a - 360f : a;
        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static bool TryRead(TMP_InputField[] f, out Vector3 v)
        {
            v = default;
            for (int i = 0; i < 3; i++)
            {
                if (!float.TryParse(f[i].text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || float.IsNaN(x) || float.IsInfinity(x))
                    return false;
                v[i] = x;
            }
            return true;
        }

        // The piece the fields belong to: the recorded edit target while a field is being edited (by reference, so
        // index shifts are followed; -1 when it was removed), else the selection.
        private int Target(EditSession s)
        {
            if (s == null || _editMarker.HasValue) return -1;
            if (_editPiece != null) return s.Doc.Pieces.IndexOf(_editPiece);
            return s.Selection.Primary ?? -1;
        }

        private bool AnyFieldFocused()
        {
            foreach (var arr in new[] { _pos, _rot, _scale })
                foreach (var f in arr)
                    if (f && f.isFocused) return true;
            return (_text && _text.isFocused) || (_color && _color.isFocused);
        }

        private bool Selected(out EditSession s, out int sel)
        {
            s = _ctrl?.Session;
            sel = Target(s);
            bool ok = s != null && sel >= 0 && sel < s.Doc.Pieces.Count;
            if (!ok && _editPiece != null)
                Plugin.Log.LogInfo("[Editor] inspector edit dropped: the edited piece no longer exists");
            return ok;
        }

        // ------------------------------------------------------------ commits

        private void CommitPose()
        {
            if (Held() is PlacementCursor held) { CommitHeld(held); return; }
            if (MarkerTarget(_ctrl?.Session) is MarkerKind mk && Target(_ctrl.Session) < 0)
            {
                if (_ctrl.Session.Selection.Total <= 1 || _editMarker.HasValue) CommitMarker(_ctrl.Session, mk);
                return;
            }
            if (!Selected(out var s, out int sel)) return;
            var p = s.Doc.Pieces[sel];
            if (!TryRead(_pos, out var pos) || !TryRead(_rot, out var euler)) { _shownIndex = -2; ForceRefresh(); return; }
            var oldPos = HostLevelAdapter.ToVec(p.Pos);
            var oldRot = HostLevelAdapter.ToQuat(p.Rot);
            // Only what the user changed: the fields show values rounded to 0.001, so an axis within that of the
            // document keeps its exact value (an untouched rotation stays bit-exact; Euler round trips drift).
            const float Tol = 0.0011f;
            var oldE = ShownEuler(p, oldRot);
            bool rotChanged = false, posChanged = false;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(Norm(oldE[i]), euler[i])) > Tol) rotChanged = true;
                else euler[i] = oldE[i];
                if (Mathf.Abs(pos[i] - oldPos[i]) > Tol) posChanged = true;
                else pos[i] = oldPos[i];
            }
            if (!rotChanged && !posChanged) return;
            if (rotChanged) _eulers[p] = euler;
            var rot = Quaternion.Euler(euler);
            // A rotation-only edit turns the piece about its visual centre (E7), so it does not swing round its
            // pivot corner; a typed position is kept as typed.
            if (rotChanged && !posChanged)
            {
                var c = CentrePivot.LocalCentre(PieceCatalog.Instance, p.Piece, HostLevelAdapter.ToVec(p.Scale));
                var moved = CentrePivot.WithRotation(oldPos, oldRot, c, rot);
                if ((moved - oldPos).sqrMagnitude > 1e-12f) { pos = moved; posChanged = true; }
            }
            var after = new Pose
            {
                Pos = posChanged ? new[] { pos.x, pos.y, pos.z } : p.Pos,
                Rot = rotChanged ? new[] { rot.x, rot.y, rot.z, rot.w } : p.Rot,
            };
            s.Execute(new SetPose(sel, new Pose { Pos = p.Pos, Rot = p.Rot }, after));
        }

        // No undo step: nothing is in the document yet.
        private void CommitHeld(PlacementCursor c)
        {
            if (!TryRead(_rot, out var euler)) return; // Tick shows the held rotation again
            var old = HeldShown(c);
            for (int i = 0; i < 3; i++)
                if (Mathf.Abs(Mathf.DeltaAngle(old[i], euler[i])) > 0.0011f)
                {
                    _eulers[HeldKey] = euler;
                    c.SetHeldEuler(euler);
                    return;
                }
        }

        private void CommitScale()
        {
            if (Held() is PlacementCursor held)
            {
                if (TryRead(_scale, out var h) && h.x != 0f && h.y != 0f && h.z != 0f) held.SetHeldScale(h);
                else Toast.Show("Scale must be a non-zero number on each axis");
                return;
            }
            if (!Selected(out var s, out int sel)) return;
            var targets = ScaleTargets(s, sel);
            if (targets.Length > 1) { CommitScales(s, targets, sel); return; }
            var p = s.Doc.Pieces[sel];
            if (!TryRead(_scale, out var v) || v.x == 0f || v.y == 0f || v.z == 0f)
            {
                Toast.Show("Scale must be a non-zero number on each axis");
                ForceRefresh();
                return;
            }
            var before = p.Scale != null && p.Scale.Length == 3 ? p.Scale : new[] { 1f, 1f, 1f };
            bool changed = false;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(v[i] - before[i]) > 0.0011f) changed = true;
                else v[i] = before[i]; // rounded display of an untouched axis
            }
            if (!changed) return;
            s.Execute(new SetScale(sel, before, new[] { v.x, v.y, v.z }));
        }

        private void CommitText()
        {
            if (_text.text == _shownText) return;
            _shownText = _text.text;
            var text = AssetIds.CleanText(_text.text);
            SetStyle(HasText, _ => text, null);
        }

        private void CommitColor()
        {
            var typed = _color.text.Trim();
            if (string.Equals(typed, _shownColor, StringComparison.OrdinalIgnoreCase)) return;
            if (typed.Length > 0 && !AssetIds.IsColor(typed))
            {
                _color.SetTextWithoutNotify(_shownColor);
                Toast.Show("Colour must look like #FF8800");
                return;
            }
            SetColor(typed.Length == 0 ? null : typed.ToUpperInvariant()); // empty: each item's own
        }

        private void SetColor(string color)
        {
            _shownColor = color;
            SetStyle(IsAsset, null, _ => color);
        }

        // One undo step over every selected piece that the property applies to.
        private void SetStyle(Func<PieceRef, bool> applies, Func<PieceRef, string> text, Func<PieceRef, string> color)
        {
            if (!Selected(out var s, out int sel)) return;
            var pieces = new HashSet<PieceRef>(StylePieces(s, s.Doc.Pieces[sel]).Where(applies));
            var indexes = Enumerable.Range(0, s.Doc.Pieces.Count).Where(i => pieces.Contains(s.Doc.Pieces[i])).ToList();
            if (indexes.Count > 0) s.Execute(new SetStyle(indexes, text, color));
        }

        // Several pieces stretch as one structure: each field's change on the shown piece is a factor for all of them.
        private void CommitScales(EditSession s, int[] targets, int sel)
        {
            if (!TryRead(_scale, out var v) || v.x == 0f || v.y == 0f || v.z == 0f)
            {
                Toast.Show("Scale must be a non-zero number on each axis");
                return; // Tick shows the piece's scale again
            }
            if (!(_ctrl.Placement is PlacementCursor c)) return;
            for (int i = 0; i < 3; i++) c.ScalePieces(targets, sel, i, v[i]);
        }

        // The pieces the Scale fields belong to: those recorded while a field is focused, else the selected ones.
        private int[] ScaleTargets(EditSession s, int sel)
        {
            var list = _editPieces != null ? _editPieces.Select(p => s.Doc.Pieces.IndexOf(p)).Where(i => i >= 0).ToArray()
                     : s.Selection.Count > 1 ? s.Selection.Indexes.ToArray() : Array.Empty<int>();
            return list.Length > 1 ? list : new[] { sel };
        }

        private static float ScaleAt(PieceRef p, int i) => p.Scale != null && p.Scale.Length == 3 ? p.Scale[i] : 1f;

        private void ForceRefresh()
        {
            if (!Selected(out var s, out int sel)) return;
            var p = s.Doc.Pieces[sel];
            var pos = HostLevelAdapter.ToVec(p.Pos);
            var e = ShownEuler(p, HostLevelAdapter.ToQuat(p.Rot));
            for (int i = 0; i < 3; i++)
            {
                _pos[i].SetTextWithoutNotify(F(pos[i]));
                _rot[i].SetTextWithoutNotify(F(Norm(e[i])));
                _scale[i].SetTextWithoutNotify(F(p.Scale != null && p.Scale.Length == 3 ? p.Scale[i] : 1f));
            }
        }

        private void OnSurface(int i, bool edges)
        {
            if (!Selected(out var s, out int sel) || i < 0 || i >= _surfaceNames.Count) return;
            var after = i == 0 ? null : _surfaceNames[i];
            // Every selected piece, one undo step. Edges only go on pieces that have them.
            var targets = (s.Selection.Count > 1 ? s.Selection.Indexes : new[] { sel })
                .Where(n => !edges || HasEdges(s.Doc.Pieces[n].Piece)).ToList();
            if (i >= _firstPreset)
            {
                var assign = PresetEdits.Assign(s.Doc, targets, after, edges, SurfaceStore.All);
                if (assign != null) s.Execute(assign);
                else if (s.Doc.FindSurface(after) == null) // from the library or built in, not in the map yet
                    Toast.Show($"Can't add {after}: a map can have at most {SurfacePreset.MaxPerMap} surfaces");
                return;
            }
            var set = GroupEdits.SetSurfaces(s.Doc, targets, after, edges);
            if (set != null) s.Execute(set);
        }

        private void SaveBlueprint()
        {
            if (!(_ctrl?.Placement is PlacementCursor c)) return;
            var used = c.SaveBlueprint(_blueprintName.text);
            if (used == null) return;
            _blueprintName.text = "";
            Toast.Show($"Saved blueprint '{used}' (Blueprints in the piece list)", 3);
        }

        private void DeleteSelected()
        {
            if (!Selected(out var s, out int sel)) return;
            if (s.Selection.Count > 1)
            {
                int n = s.Selection.Count;
                s.Execute(GroupEdits.RemoveAll(s.Selection.Indexes)); // one undo step
                Plugin.Log.LogInfo($"[Editor] deleted {n} pieces (inspector)");
                return;
            }
            string id = s.Doc.Pieces[sel].Piece;
            s.Execute(new RemovePiece(sel));
            Plugin.Log.LogInfo($"[Editor] deleted [{sel}] {id} (inspector)");
        }

        // ------------------------------------------------------------ surfaces

        // The game's surfaces, then the map's presets, the library's, and the built-ins that neither has.
        private void LoadSurfaces(MapDocument doc)
        {
            _listedDoc = doc;
            _listedPresets = doc.Surfaces;
            if (!_surface) return;
            var names = new List<string> { null };
            void Add(string name)
            {
                if (!names.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) names.Add(name);
            }
            try
            {
                foreach (var sf in SurfaceRegistry.GameSurfaces())
                    if (sf) Add(sf.name);
                if (names.Count == 1) UiKit.LogOnce("surfaces", "[Editor] SurfaceManager has no surfaces here: the surface list only offers the default");
            }
            catch (Exception e) { UiKit.LogOnce("surfacesErr", $"[Editor] the game's surfaces are unavailable (logged once): {e.Message}"); }
            int firstPreset = names.Count;
            if (doc.Surfaces != null)
                foreach (var preset in doc.Surfaces) Add(preset.Name);
            _listedLibrary = SurfaceStore.Version;
            foreach (var preset in SurfaceStore.All) Add(preset.Name);
            foreach (var builtIn in SurfacePreset.BuiltIns()) Add(builtIn.Name);
            if (firstPreset == _firstPreset && names.SequenceEqual(_surfaceNames)) return; // only values changed
            _firstPreset = firstPreset;
            _surfaceNames.Clear();
            _surfaceNames.AddRange(names);
            if (_surface.IsExpanded) _surface.Hide();
            _surface.ClearOptions();
            _surface.AddOptions(_surfaceNames.Select(n => n ?? "(default)").ToList());
            if (_edge)
            {
                if (_edge.IsExpanded) _edge.Hide();
                _edge.ClearOptions();
                _edge.AddOptions(_surfaceNames.Select(n => n ?? "(same as road)").ToList());
            }
            _shownDefault = null;
        }

        private void SetDefaultLabel(string def)
        {
            _shownDefault = def;
            if (_surface.options.Count == 0) return;
            _surface.options[0].text = string.IsNullOrEmpty(def) ? "(default)" : $"(default: {def})";
            _surface.RefreshShownValue();
        }

        private static string DefaultSurface(string pieceId) =>
            PieceCatalog.Instance.TryGet(pieceId, out var t) && t?.Info != null ? t.Info.DefaultSurface : null;
    }

    /// <summary>Reports drags on this element, in canvas units.</summary>
    public sealed class PanelDrag : MonoBehaviour, IDragHandler, IEndDragHandler
    {
        public Action<Vector2> Moved;
        public Action Dropped;

        public void OnDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            var canvas = GetComponentInParent<Canvas>();
            float scale = canvas && canvas.scaleFactor > 0 ? canvas.scaleFactor : 1;
            UiKit.Safe("panel drag", () => Moved?.Invoke(e.delta / scale));
        }

        public void OnEndDrag(PointerEventData e) => UiKit.Safe("panel drop", () => Dropped?.Invoke());
    }
}
