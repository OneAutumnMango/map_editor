using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MapEditor.Building;
using MapEditor.Catalog;
using MapEditor.Format;
using MapEditor.Format.Editing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using World;
using Pose = MapEditor.Format.Pose;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// Right panel for the selected piece: index and id, editable position, rotation (Euler degrees) and scale
    /// (each field commits one <see cref="SetPose"/> or <see cref="SetScale"/>), a surface dropdown with the game's
    /// surfaces (<c>SurfaceManager.instance.surfaces</c>, committed as <see cref="SetSurface"/>), and Delete.
    /// </summary>
    public sealed class InspectorPanel
    {
        public const float Width = 330;

        private readonly GameObject _body;
        private readonly TextMeshProUGUI _title, _id, _none;
        private readonly TMP_InputField[] _pos = new TMP_InputField[3], _rot = new TMP_InputField[3], _scale = new TMP_InputField[3];
        private readonly TMP_Dropdown _surface;
        private readonly List<string> _surfaceNames = new List<string>(); // index 0 = default (null)
        private EditorController _ctrl;
        private int _shownIndex = -2;
        // The piece a focused field edits, recorded when the field gains focus: a click elsewhere can change the
        // selection before the field's end-edit commits, and the commit must still go to this piece.
        private PieceRef _editPiece;
        private string _shownDefault;

        public InspectorPanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "InspectorPanel", UiKit.PanelColor);
            UiKit.Anchor(bg.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1),
                         new Vector2(-8, -(MapPanel.Height + 16)), new Vector2(Width, 0));
            UiKit.Column(bg.gameObject, 6, 10);
            bg.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _title = UiKit.Text(bg.transform, "SELECTION", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            _title.fontStyle = FontStyles.Bold;
            UiKit.Size(_title.gameObject, -1, 26);
            _none = UiKit.Text(bg.transform, "Nothing selected. Click a placed piece.", 16, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            _none.enableWordWrapping = true;
            UiKit.Size(_none.gameObject, -1, 44);

            _body = UiKit.Rect(bg.transform, "Body").gameObject;
            UiKit.Column(_body, 6, 0);
            _id = UiKit.Text(_body.transform, "", 15, TextAlignmentOptions.TopLeft, UiKit.DimText);
            _id.enableWordWrapping = true;
            _id.overflowMode = TextOverflowModes.Ellipsis;
            UiKit.Size(_id.gameObject, -1, 40);

            Vector3Row("Position", _pos, CommitPose);
            Vector3Row("Rotation", _rot, CommitPose);
            Vector3Row("Scale", _scale, CommitScale);

            var sl = UiKit.Text(_body.transform, "Surface", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(sl.gameObject, -1, 20);
            _surface = UiKit.Dropdown(_body.transform, "Surface", OnSurface, -1, 36); // the whole row is the target

            var del = UiKit.Button(_body.transform, "Delete piece", DeleteSelected, -1, 32);
            ((Image)del.targetGraphic).color = UiKit.Danger;
            _body.SetActive(false);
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

        private void Vector3Row(string label, TMP_InputField[] fields, Action commit)
        {
            var row = UiKit.Row(_body.transform, label, 30, 4).transform;
            var l = UiKit.Text(row, label, 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            l.overflowMode = TextOverflowModes.Overflow;
            UiKit.Size(l.gameObject, LabelColumn(l), -1);
            string[] axes = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
                fields[i] = UiKit.Input(row, axes[i], _ => commit(), -1, 30, TMP_InputField.ContentType.DecimalNumber);
        }

        // ------------------------------------------------------------ lifecycle

        public void OnShow(EditorController ctrl)
        {
            _ctrl = ctrl;
            _shownIndex = -2;
            LoadSurfaces();
            Tick(ctrl);
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            var s = ctrl.Session;
            bool focused = AnyFieldFocused();
            if (!focused) _editPiece = null;
            else if (_editPiece == null && s != null && s.Selection.Primary is int fs && fs >= 0 && fs < s.Doc.Pieces.Count)
                _editPiece = s.Doc.Pieces[fs];
            int sel = Target(s);
            bool has = s != null && sel >= 0 && sel < s.Doc.Pieces.Count;
            if (_body.activeSelf != has) _body.SetActive(has);
            if (_none.gameObject.activeSelf == has) _none.gameObject.SetActive(!has);
            if (!has) { _shownIndex = -1; if (_title.text != "SELECTION") _title.text = "SELECTION"; return; }

            var p = s.Doc.Pieces[sel];
            int count = s.Selection.Count;
            string title = count > 1 ? $"{count} pieces selected" : "SELECTION";
            if (_title.text != title) _title.text = title;
            // Scale is per piece: with several selected the fields show the primary's and are read-only.
            bool scaleEditable = count <= 1;
            foreach (var f in _scale) if (f && f.interactable != scaleEditable) f.interactable = scaleEditable;
            _id.text = $"[{sel}] {p.Piece}";
            var pos = HostLevelAdapter.ToVec(p.Pos);
            var e = HostLevelAdapter.ToQuat(p.Rot).eulerAngles;
            for (int i = 0; i < 3; i++)
            {
                UiKit.SetField(_pos[i], F(pos[i]));
                UiKit.SetField(_rot[i], F(Norm(e[i])));
                UiKit.SetField(_scale[i], F(p.Scale != null && p.Scale.Length == 3 ? p.Scale[i] : 1f));
            }
            if (_surface && !_surface.IsExpanded)
            {
                string def = DefaultSurface(p.Piece);
                if (sel != _shownIndex || def != _shownDefault) SetDefaultLabel(def);
                int idx = string.IsNullOrEmpty(p.Surface) ? 0 : _surfaceNames.FindIndex(n => string.Equals(n, p.Surface, StringComparison.OrdinalIgnoreCase) ||
                                                                                             string.Equals(n, p.Surface + "Surface", StringComparison.OrdinalIgnoreCase));
                if (idx < 0) idx = 0; // unknown name: shown as default
                if (_surface.value != idx) _surface.SetValueWithoutNotify(idx);
            }
            _shownIndex = sel;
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
            if (s == null) return -1;
            if (_editPiece != null) return s.Doc.Pieces.IndexOf(_editPiece);
            return s.Selection.Primary ?? -1;
        }

        private bool AnyFieldFocused()
        {
            foreach (var arr in new[] { _pos, _rot, _scale })
                foreach (var f in arr)
                    if (f && f.isFocused) return true;
            return false;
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
            if (!Selected(out var s, out int sel)) return;
            var p = s.Doc.Pieces[sel];
            if (!TryRead(_pos, out var pos) || !TryRead(_rot, out var euler)) { _shownIndex = -2; ForceRefresh(); return; }
            var oldPos = HostLevelAdapter.ToVec(p.Pos);
            var oldRot = HostLevelAdapter.ToQuat(p.Rot);
            // Only what the user changed: the fields show values rounded to 0.001, so an axis within that of the
            // document keeps its exact value (an untouched rotation stays bit-exact; Euler round trips drift).
            const float Tol = 0.0011f;
            var oldE = oldRot.eulerAngles;
            bool rotChanged = false, posChanged = false;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(Norm(oldE[i]), euler[i])) > Tol) rotChanged = true;
                else euler[i] = oldE[i];
                if (Mathf.Abs(pos[i] - oldPos[i]) > Tol) posChanged = true;
                else pos[i] = oldPos[i];
            }
            if (!rotChanged && !posChanged) return;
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

        private void CommitScale()
        {
            if (!Selected(out var s, out int sel)) return;
            if (s.Selection.Count > 1) { ForceRefresh(); return; } // scale works on one piece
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

        private void ForceRefresh()
        {
            if (!Selected(out var s, out int sel)) return;
            var p = s.Doc.Pieces[sel];
            var pos = HostLevelAdapter.ToVec(p.Pos);
            var e = HostLevelAdapter.ToQuat(p.Rot).eulerAngles;
            for (int i = 0; i < 3; i++)
            {
                _pos[i].SetTextWithoutNotify(F(pos[i]));
                _rot[i].SetTextWithoutNotify(F(Norm(e[i])));
                _scale[i].SetTextWithoutNotify(F(p.Scale != null && p.Scale.Length == 3 ? p.Scale[i] : 1f));
            }
        }

        private void OnSurface(int i)
        {
            if (!Selected(out var s, out int sel) || i < 0 || i >= _surfaceNames.Count) return;
            var before = s.Doc.Pieces[sel].Surface;
            var after = i == 0 ? null : _surfaceNames[i];
            if (s.Selection.Count > 1)
            {
                // Every selected piece, one undo step.
                var all = GroupEdits.SetSurfaces(s.Doc, s.Selection.Indexes, after);
                if (all != null) s.Execute(all);
                return;
            }
            if (string.Equals(before ?? "", after ?? "", StringComparison.Ordinal)) return;
            s.Execute(new SetSurface(sel, before, after));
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

        private void LoadSurfaces()
        {
            if (!_surface) return;
            _surfaceNames.Clear();
            _surfaceNames.Add(null);
            try
            {
                var sm = SurfaceManager.instance;
                if (sm && sm.surfaces != null)
                    foreach (var sf in sm.surfaces)
                        if (sf && !_surfaceNames.Contains(sf.name)) _surfaceNames.Add(sf.name);
                if (_surfaceNames.Count == 1) UiKit.LogOnce("surfaces", "[Editor] SurfaceManager has no surfaces here: the surface list only offers the default");
            }
            catch (Exception e) { UiKit.LogOnce("surfacesErr", $"[Editor] the game's surfaces are unavailable (logged once): {e.Message}"); }
            _surface.ClearOptions();
            _surface.AddOptions(_surfaceNames.Select(n => n ?? "(default)").ToList());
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
}
