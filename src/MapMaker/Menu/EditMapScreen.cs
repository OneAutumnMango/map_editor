using System;
using System.Collections.Generic;
using System.Linq;
using Game.Levels;
using MapMaker.Discovery;
using MapMaker.Editor.UI;
using MapMaker.Format;
using MapMaker.Format.Editing;
using MapMaker.Format.Records;
using Menus;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapMaker.Menu
{
    /// <summary>
    /// The Edit Map screen: a scrollable list of the user's maps on the right (rows copied from the game-mode panel's
    /// Classic button), the selected map's name and details top-left, and its track turning in the centre-left, drawn
    /// like the level select's preview into a RenderTexture by a camera of its own. Submit opens the map in the editor.
    /// </summary>
    public static class EditMapScreen
    {
        private const int PreviewLayer = 31;

        private static GameObject _root;
        private static GameObject _cameraGo;
        private static RenderTexture _texture;
        private static PreviewDrawer _drawer;
        private static TMP_Text _title;
        private static TMP_Text _subtitle;
        private static TMP_Text _noPreview;
        private static TMP_Text _description;
        private static ScrollRect _scroll;
        private static Camera _camera;
        private static bool _hooked;
        private static bool _selectingHovered;

        // Delete, Rename and Duplicate act on the selected map and sit beside its row, so the pointer reaches them without
        // crossing (and so selecting) another row.
        private static MapEntry _target;
        private static CustomButton _targetRow;
        private static CustomButton _delete;
        private static CustomButton _duplicate;
        private static CustomButton _rename;
        private static TMP_InputField _renameField;
        private static int _renameFocusAfter; // focus a frame later: the Enter that pressed Rename would submit at once
        private static bool _renameOver;      // ended next frame, so Escape still finds it open and only cancels
        // 0.5 s minimum: a double click must not delete.
        private static readonly ConfirmGate _confirm = new ConfirmGate(() => Time.unscaledTime, minDelay: 0.5);
        private static float _armedUntil;

        public static bool IsOpen => _root;

        public static void Open() => Open(null, 0);

        // selectFile / selectIndex: the row to select (by file, else by position).
        private static void Open(string selectFile, int selectIndex)
        {
            try
            {
                if (IsOpen) return;
                Teardown(); // leftovers when the canvas went without Close
                var menu = MainMenuEntry.Menu;
                if (!menu || !menu.classicModeButton)
                {
                    Plugin.Log.LogError("[Menu] Edit Map: the main menu or its Classic button is missing");
                    return;
                }
                try { Plugin.Instance.Rescan("Edit Map opened"); MapRepository.Instance.ShowErrors(); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] rescan for Edit Map failed: {e}"); }
                Build(menu, selectFile, selectIndex);
                if (!_hooked) { SceneManager.activeSceneChanged += OnSceneChanged; _hooked = true; }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Menu] opening the Edit Map screen failed: {e}");
                Teardown();
            }
        }

        public static void Close() => Close(!EditorLauncher.Busy);

        private static void Close(bool showPanel)
        {
            try
            {
                bool wasOpen = IsOpen;
                Teardown();
                if (wasOpen && showPanel) MainMenuEntry.ShowPanel(1); // back on Edit Map
            }
            catch (Exception e) { Plugin.Log.LogError($"[Menu] closing the Edit Map screen failed: {e}"); }
        }

        private static void OnSceneChanged(Scene from, Scene to)
        {
            try { Close(false); }
            catch (Exception e) { Plugin.Log.LogError($"[Menu] Edit Map scene change failed: {e}"); }
        }

        private static void Teardown()
        {
            if (_hooked) { SceneManager.activeSceneChanged -= OnSceneChanged; _hooked = false; }
            if (_root) Object.Destroy(_root);
            if (_camera) _camera.targetTexture = null; // before Release: Destroy is deferred
            if (_cameraGo) Object.Destroy(_cameraGo);
            if (_texture) { _texture.Release(); Object.Destroy(_texture); }
            _root = null; _cameraGo = null; _camera = null; _texture = null; _drawer = null;
            _title = null; _subtitle = null; _description = null; _noPreview = null; _scroll = null;
            _target = null; _targetRow = null; _delete = null; _duplicate = null; _rename = null; _renameField = null; _renameOver = false; _armedUntil = 0f;
            _confirm.Reset();
        }

        private static void Build(MainMenu menu, string selectFile, int selectIndex)
        {
            var parent = menu.ui ? menu.ui.transform : menu.gameModesPanel ? menu.gameModesPanel.transform.parent : null;
            if (!parent) throw new InvalidOperationException("no main menu canvas");

            _root = new GameObject("MapMakerEditMapScreen", typeof(RectTransform));
            _root.transform.SetParent(parent, false);
            _root.transform.SetAsLastSibling();
            Stretch((RectTransform)_root.transform, Vector2.zero, Vector2.one);

            // The row prototype: copied while the original is inactive, so nothing in it wakes up before it is stripped.
            var src = menu.classicModeButton.gameObject;
            bool wasActive = src.activeSelf;
            src.SetActive(false);
            GameObject proto;
            try { proto = Object.Instantiate(src, _root.transform); }
            finally { src.SetActive(wasActive); }
            proto.name = "RowPrototype";
            var protoButton = proto.GetComponent<CustomButton>();
            var badge = proto.transform.Find("PlayerCount");
            if (badge) Object.DestroyImmediate(badge.gameObject);
            MainMenuEntry.StripLocalization(protoButton);
            protoButton.onSubmit = new UnityEvent();
            protoButton.onEnter = new UnityEvent();

            var labelStyle = MainMenuEntry.LabelOf(protoButton);
            TMP_Text textStyle = menu.gameModeDescriptionLabel ? menu.gameModeDescriptionLabel : labelStyle;
            float baseSize = labelStyle ? labelStyle.fontSize : 36f;

            // Top-left: the selected map's name and details.
            _title = MakeText("Title", _root.transform, textStyle, baseSize * 1.4f, TextAlignmentOptions.BottomLeft);
            Stretch(_title.rectTransform, new Vector2(0.04f, 0.82f), new Vector2(0.37f, 0.93f));
            _subtitle = MakeText("Subtitle", _root.transform, textStyle, baseSize * 0.8f, TextAlignmentOptions.TopLeft);
            Stretch(_subtitle.rectTransform, new Vector2(0.04f, 0.715f), new Vector2(0.37f, 0.82f));
            ShrinkToFit(_subtitle);

            _description = MakeText("Description", _root.transform, textStyle, baseSize * 0.65f, TextAlignmentOptions.TopLeft);
            Stretch(_description.rectTransform, new Vector2(0.04f, 0.65f), new Vector2(0.37f, 0.71f));
            ShrinkToFit(_description);

            // Centre-left: the turning track, rendered into a square texture.
            // Behind it, a copy of the game-mode panel's description box (dark, rounded), so the turning track reads
            // against the menu scenery like the level select's preview area.
            var holder = menu.gameModeDescriptionLabel ? menu.gameModeDescriptionLabel.transform.parent : null;
            if (holder)
            {
                var backdrop = Object.Instantiate(holder.gameObject, _root.transform, false);
                backdrop.name = "PreviewBackdrop";
                foreach (Transform child in backdrop.transform.Cast<Transform>().ToList()) Object.DestroyImmediate(child.gameObject);
                foreach (var c in backdrop.GetComponents<Component>())
                    if (c is LayoutElement || c is AspectRatioFitter) Object.DestroyImmediate(c);
                Stretch((RectTransform)backdrop.transform, new Vector2(0.04f, 0.08f), new Vector2(0.37f, 0.64f));
                backdrop.SetActive(true);
            }
            var frame = new GameObject("Preview", typeof(RectTransform));
            frame.transform.SetParent(_root.transform, false);
            Stretch((RectTransform)frame.transform, new Vector2(0.04f, 0.08f), new Vector2(0.37f, 0.64f));
            var imageGo = new GameObject("Image", typeof(RectTransform));
            imageGo.transform.SetParent(frame.transform, false);
            Stretch((RectTransform)imageGo.transform, Vector2.zero, Vector2.one);
            var fitter = imageGo.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 1f;
            var image = imageGo.AddComponent<RawImage>();
            image.raycastTarget = false;
            _texture = new RenderTexture(1024, 1024, 24) { name = "MapMakerEditMapPreview" };
            _texture.Create();
            image.texture = _texture;
            _noPreview = MakeText("NoPreview", frame.transform, textStyle, baseSize, TextAlignmentOptions.Center);
            Stretch(_noPreview.rectTransform, Vector2.zero, Vector2.one);
            _noPreview.text = "No preview";

            _cameraGo = new GameObject("MapMakerEditMapCamera");
            var cam = _camera = _cameraGo.AddComponent<Camera>();
            cam.allowHDR = false; // keeps the alpha of the transparent background
            cam.targetTexture = _texture;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = false;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 20f;
            cam.cullingMask = 1 << PreviewLayer;
            PlaceCamera(ViewDirection.magnitude);
            _drawer = _cameraGo.AddComponent<PreviewDrawer>();
            _drawer.Camera = cam;

            // Right, about 40% wide: the scrollable list.
            var scrollGo = new GameObject("List", typeof(RectTransform));
            scrollGo.transform.SetParent(_root.transform, false);
            Stretch((RectTransform)scrollGo.transform, new Vector2(0.58f, 0.18f), new Vector2(0.96f, 0.92f));
            var viewport = new GameObject("Viewport", typeof(RectTransform));
            viewport.transform.SetParent(scrollGo.transform, false);
            Stretch((RectTransform)viewport.transform, Vector2.zero, Vector2.one);
            ((RectTransform)viewport.transform).offsetMax = new Vector2(-ScrollbarWidth - 8f, 0f);
            viewport.AddComponent<RectMask2D>();
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f); // the wheel and drag work over gaps too
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var crt = (RectTransform)content.transform;
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.anchoredPosition = Vector2.zero;
            crt.sizeDelta = Vector2.zero;
            var layout = content.AddComponent<VerticalLayoutGroup>();
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            layout.spacing = 12f;
            layout.padding = new RectOffset(8, 8, 8, 8);
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll = scrollGo.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30f;
            _scroll.viewport = (RectTransform)viewport.transform;
            _scroll.content = crt;
            _scroll.verticalScrollbar = MakeScrollbar(scrollGo.transform);
            _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            var back = MakeBack(menu);

            var maps = (MapRepository.Instance?.Maps ?? (IReadOnlyList<MapEntry>)new List<MapEntry>())
                .Where(m => m?.Doc != null && CustomLevels.StockHost(m.Doc.Host) != null)
                .OrderBy(NameOf, StringComparer.OrdinalIgnoreCase)
                .ToList();
            maps.InsertRange(0, Leftovers()); // first: unsaved work

            if (maps.Count == 0)
            {
                var empty = MakeText("Empty", content.transform, textStyle, baseSize, TextAlignmentOptions.Center);
                empty.rectTransform.sizeDelta = new Vector2(0f, baseSize * 3f);
                empty.text = "No maps yet: choose New Map";
                _title.text = "";
                _subtitle.text = "";
                _description.text = "";
                SetPreview(null);
                Object.Destroy(proto);
                if (back)
                {
                    var bn = back.navigation;
                    bn.mode = Navigation.Mode.Explicit;
                    bn.selectOnUp = bn.selectOnDown = bn.selectOnLeft = bn.selectOnRight = null;
                    back.navigation = bn;
                    if (menu.eventSystem) menu.eventSystem.SetSelectedGameObject(null);
                    MainMenuEntry.Select(back);
                }
                Plugin.Log.LogInfo("[Menu] Edit Map screen opened: no maps");
                return;
            }

            var rows = new List<CustomButton>();
            for (int i = 0; i < maps.Count; i++)
                rows.Add(MakeRow(proto, content.transform, maps[i], i));
            _delete = MakeAction(proto, "Delete", 0.38f, 0.442f, Delete);
            _rename = MakeAction(proto, "Rename", 0.446f, 0.508f, Rename);
            _duplicate = MakeAction(proto, "Duplicate", 0.512f, 0.574f, Duplicate);
            _root.AddComponent<ActionFollower>();
            Object.Destroy(proto);

            // Explicit up/down through the rows and Back, no wrapping.
            var chain = new List<Selectable>(rows);
            if (back) chain.Add(back);
            for (int i = 0; i < chain.Count; i++)
            {
                var n = chain[i].navigation;
                n.mode = Navigation.Mode.Explicit;
                n.selectOnUp = i > 0 ? chain[i - 1] : null;
                n.selectOnDown = i < chain.Count - 1 ? chain[i + 1] : null;
                n.selectOnLeft = i < rows.Count ? _duplicate : null;
                n.selectOnRight = null;
                chain[i].navigation = n;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(crt);
            if (menu.eventSystem) menu.eventSystem.SetSelectedGameObject(null);
            int pick = maps.FindIndex(m => MapFileRules.SamePath(m.FilePath, selectFile));
            if (pick < 0) pick = Mathf.Clamp(selectIndex, 0, rows.Count - 1);
            MainMenuEntry.Select(rows[pick]); // fires onEnter: title, subtitle, preview
            Plugin.Log.LogInfo($"[Menu] Edit Map screen opened: {rows.Count} maps");
        }

        private static IEnumerable<MapEntry> Leftovers()
        {
            try
            {
                var errors = new List<string>();
                var found = Autosaves.List(MapRepository.UserMapsDir, errors);
                foreach (var e in errors) Plugin.Log.LogWarning($"[Menu] unreadable autosave: {e}");
                return found.Where(m => CustomLevels.StockHost(m.Doc.Host) != null).ToList();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Menu] listing the autosaves failed: {e}");
                return Enumerable.Empty<MapEntry>();
            }
        }

        private static CustomButton MakeRow(GameObject proto, Transform parent, MapEntry entry, int index)
        {
            var go = Object.Instantiate(proto, parent); // the prototype is inactive: so is the copy
            go.name = "MapRow" + index;
            var b = go.GetComponent<CustomButton>();
            MainMenuEntry.SetLabel(b, entry.IsAutosave ? NameOf(entry) + " (autosave)" : NameOf(entry));
            var label = MainMenuEntry.LabelOf(b);
            if (label) label.richText = false;
            b.onSubmit = new UnityEvent();
            b.onSubmit.AddListener(() =>
            {
                try { Submit(entry); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] opening map '{entry.Doc?.Id}' failed: {e}"); }
            });
            b.onEnter = new UnityEvent();
            b.onEnter.AddListener(() =>
            {
                try { Selected(b, entry); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] selecting map '{entry.Doc?.Id}' failed: {e}"); }
            });
            go.SetActive(true);
            return b;
        }

        private static void Selected(CustomButton row, MapEntry entry)
        {
            if (!IsOpen || _renameField) return; // a hover must not take the focus from the name being typed
            Target(row, entry);
            var doc = entry.Doc;
            if (_title) _title.text = NameOf(entry);
            if (_subtitle) _subtitle.text = $"{doc.Pieces?.Count ?? 0} pieces · scenery {doc.Host}" + (entry.IsAutosave ? " · autosave" : "") + (entry.Unfinished ? " · unfinished" : "") + MedalTimes(doc);
            if (_description) _description.text = doc.Description ?? "";
            SetPreview(MapPreview.Get(entry));
            if (_selectingHovered) return;

            var es = MainMenuEntry.Menu ? MainMenuEntry.Menu.eventSystem : null;
            if (es && es.currentSelectedGameObject != row.gameObject)
            {
                // A pointer hover (it fires onEnter without selecting): make it the selection, so Submit opens the map
                // shown, but never scroll, or the list would move under the pointer.
                bool sounds = row.useSounds;
                _selectingHovered = true;
                row.useSounds = false;
                try { es.SetSelectedGameObject(row.gameObject); }
                finally { row.useSounds = sounds; _selectingHovered = false; }
                return;
            }
            ScrollIntoView((RectTransform)row.transform); // keyboard or gamepad navigation
        }

        private static void Target(CustomButton row, MapEntry entry)
        {
            if (!ReferenceEquals(_target, entry)) Disarm();
            _target = entry;
            _targetRow = row;
            if (!_delete || !_duplicate || !_rename) return;
            bool own = MapFileRules.CanDelete(entry.FilePath, MapRepository.UserMapsDir); // not a package map
            _delete.gameObject.SetActive(own);
            _duplicate.gameObject.SetActive(true);
            bool named = own && !entry.IsAutosave;
            _rename.gameObject.SetActive(named);
            SetSides(_duplicate, named ? _rename : own ? _delete : null, row);
            SetSides(_rename, _delete, _duplicate);
            SetSides(_delete, null, named ? _rename : _duplicate);
        }

        // Up and down go back to the selected row.
        private static void SetSides(CustomButton button, Selectable left, Selectable right)
        {
            var n = button.navigation;
            n.mode = Navigation.Mode.Explicit;
            n.selectOnLeft = left;
            n.selectOnRight = right;
            n.selectOnUp = n.selectOnDown = _targetRow;
            button.navigation = n;
        }

        private static CustomButton MakeAction(GameObject proto, string name, float xMin, float xMax, Action<MapEntry> action)
        {
            var go = Object.Instantiate(proto, _root.transform);
            go.name = name;
            var rt = (RectTransform)go.transform;
            float height = rt.sizeDelta.y > 1f ? rt.sizeDelta.y : 80f; // the rows' height
            rt.anchorMin = new Vector2(xMin, 0.5f);
            rt.anchorMax = new Vector2(xMax, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = Vector2.zero;
            var b = go.GetComponent<CustomButton>();
            MainMenuEntry.SetLabel(b, name);
            var label = MainMenuEntry.LabelOf(b);
            if (label)
            {
                label.fontSizeMax = label.fontSize;
                label.fontSizeMin = 10f;
                label.enableAutoSizing = true;
            }
            b.onSubmit = new UnityEvent();
            b.onSubmit.AddListener(() =>
            {
                try { if (IsOpen && !EditorLauncher.Busy && _target != null) action(_target); }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"[Menu] {name} of map '{_target?.Doc?.Id}' failed: {e}");
                    Toast.Show($"{name} failed: {e.Message}", 6);
                }
            });
            go.SetActive(true);
            return b;
        }

        private static void Delete(MapEntry entry)
        {
            if (!_confirm.Confirm("delete:" + entry.FilePath))
            {
                _armedUntil = Time.unscaledTime + (float)ConfirmGate.DefaultWindow;
                MainMenuEntry.SetLabel(_delete, "Confirm?");
                Toast.Show($"Press Delete again within 4 s to delete '{NameOf(entry)}'" + (entry.IsAutosave ? " (the autosave only)" : ""), 4);
                return;
            }
            int index = _targetRow ? _targetRow.transform.GetSiblingIndex() : 0;
            string moved = MapFileRules.Delete(entry.FilePath, MapRepository.UserMapsDir, entry.Doc.Id);
            Plugin.Log.LogInfo($"[Menu] deleted {entry.FilePath}: moved to {moved}");
            Toast.Show($"Deleted '{NameOf(entry)}': moved to maps/deleted/{System.IO.Path.GetFileName(moved)}", 5);
            Reload("map deleted", null, index);
        }

        private static void Duplicate(MapEntry entry)
        {
            var repo = MapRepository.Instance;
            // An autosave's author ghost lies next to the map it came from.
            string path = MapFileRules.Duplicate(entry.Doc, entry.OriginPath ?? entry.FilePath, MapRepository.UserMapsDir,
                id => repo != null && repo.TryGet(id, out _));
            Plugin.Log.LogInfo($"[Menu] duplicated {entry.FilePath} to {path}");
            Toast.Show($"Duplicated as '{NameOf(entry)} copy'", 4);
            Reload("map duplicated", path, 0);
        }

        // The name is typed over the title: Enter saves, Escape or a click elsewhere cancels.
        private static void Rename(MapEntry entry)
        {
            if (_renameField) return;
            Disarm();
            float size = _title.fontSize;
            var f = _renameField = UiKit.Input(_root.transform, "Map name", null);
            f.textViewport.offsetMin = new Vector2(12f, 4f);
            f.textViewport.offsetMax = new Vector2(-12f, -4f);
            var rt = (RectTransform)f.transform;
            Stretch(rt, _title.rectTransform.anchorMin, _title.rectTransform.anchorMax);
            f.fontAsset = _title.font;
            f.pointSize = size * 0.8f;
            f.characterLimit = 64;
            f.text = NameOf(entry);
            f.onSubmit.AddListener(name =>
            {
                try { FinishRename(entry, name); }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"[Menu] renaming map '{entry.Doc?.Id}' failed: {e}");
                    Toast.Show($"Rename failed: {e.Message}", 6);
                }
            });
            f.onEndEdit.AddListener(_ => _renameOver = true);
            _title.enabled = false;
            _renameFocusAfter = Time.frameCount + 1;
            Toast.Show("Type the new name, then press Enter (Escape cancels)", 4);
        }

        private static void FinishRename(MapEntry entry, string name)
        {
            MapFileRules.Rename(entry.Doc, entry.FilePath, name, MapRepository.UserMapsDir);
            Plugin.Log.LogInfo($"[Menu] renamed {entry.FilePath} to '{name.Trim()}'");
            Reload("map renamed", entry.FilePath, 0);
        }

        /// <summary>Drops the name field, if one is open. True when there was one.</summary>
        internal static bool CancelRename()
        {
            if (!_renameField) return false;
            // The menu binds Backspace to cancel too; while a name is typed it only deletes a letter.
            if (UnityEngine.InputSystem.Keyboard.current?.backspaceKey.isPressed == true) return true;
            Object.Destroy(_renameField.gameObject);
            _renameField = null;
            _renameOver = false;
            if (_title) _title.enabled = true;
            var es = MainMenuEntry.Menu ? MainMenuEntry.Menu.eventSystem : null;
            if (es && _targetRow) es.SetSelectedGameObject(_targetRow.gameObject);
            return true;
        }

        // Rebuilds the screen from a fresh scan.
        private static void Reload(string why, string selectFile, int selectIndex)
        {
            Plugin.Log.LogInfo($"[Menu] reloading Edit Map ({why})");
            Teardown(); // first: Open's rescan destroys the preview meshes
            var es = MainMenuEntry.Menu ? MainMenuEntry.Menu.eventSystem : null;
            if (es) es.SetSelectedGameObject(null);
            Open(selectFile, selectIndex);
            if (!IsOpen) MainMenuEntry.ShowPanel(1);
        }

        private static void Disarm()
        {
            _confirm.Reset();
            _armedUntil = 0f;
            if (_delete) MainMenuEntry.SetLabel(_delete, "Delete");
        }

        private static void ShrinkToFit(TMP_Text t)
        {
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = 10f;
            t.enableAutoSizing = true;
        }

        private static string MedalTimes(MapDocument doc)
        {
            if (!Medals.HasAuthorTime(doc)) return "";
            var (gold, silver, bronze) = Medals.For(doc.AuthorTimeMs);
            return $"\nAuthor {Medals.Format(doc.AuthorTimeMs)} · Gold {Medals.Format(gold)}\nSilver {Medals.Format(silver)} · Bronze {Medals.Format(bronze)}";
        }

        /// <summary>Scrolls the least needed to show <paramref name="row"/> whole.</summary>
        private static void ScrollIntoView(RectTransform row)
        {
            if (!_scroll || !_scroll.viewport || !_scroll.content) return;
            var viewport = _scroll.viewport;
            var content = _scroll.content;
            var corners = new Vector3[4];
            row.GetWorldCorners(corners);
            float rowBottom = viewport.InverseTransformPoint(corners[0]).y;
            float rowTop = viewport.InverseTransformPoint(corners[1]).y;
            var vp = viewport.rect;
            float delta = 0f;
            if (rowTop > vp.yMax) delta = vp.yMax - rowTop;            // above: move the content down
            else if (rowBottom < vp.yMin) delta = vp.yMin - rowBottom; // below: move it up
            if (delta == 0f) return;
            _scroll.StopMovement();
            var pos = content.anchoredPosition;
            float max = Mathf.Max(0f, content.rect.height - vp.height);
            pos.y = Mathf.Clamp(pos.y + delta, 0f, max);
            content.anchoredPosition = pos;
        }

        private static void Submit(MapEntry entry)
        {
            if (!IsOpen || EditorLauncher.Busy) return;
            string reason;
            try { reason = EditorLauncher.Launch(entry, CustomLevels.StockHost(entry.Doc?.Host)); }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Menu] launching the editor failed: {e}");
                reason = e.Message;
            }
            if (reason == null) Close(false);
            else Toast.Show($"Can't open the map maker: {reason}", 5);
        }

        private static void SetPreview(Level.LevelPreviewMesh[] meshes)
        {
            if (meshes != null && meshes.Length == 0) meshes = null;
            float scale = 1f;
            if (meshes != null)
            {
                // The largest mesh's bounds (as LevelSelect picks them), scaled so the turning footprint (the XZ
                // diagonal) is 1 wide; the camera then backs off until the sphere around the turning track fits the
                // field of view with a 10% margin, at any angle.
                var bounds = default(Bounds);
                foreach (var m in meshes)
                    if (m.mesh && m.mesh.bounds.size.sqrMagnitude > bounds.size.sqrMagnitude) bounds = m.mesh.bounds;
                var size = bounds.size;
                float diagonal = new Vector2(size.x, size.z).magnitude;
                float span = diagonal > 0f ? diagonal : size.y;
                if (span > 0f)
                {
                    scale = 1f / span;
                    float radius = 0.5f * new Vector2(diagonal, size.y).magnitude * scale; // the centre is the origin
                    float fov = _camera ? _camera.fieldOfView : 30f;
                    PlaceCamera(radius * 1.1f / Mathf.Sin(0.5f * fov * Mathf.Deg2Rad));
                }
                else meshes = null;
            }
            if (_drawer) { _drawer.Meshes = meshes; _drawer.Scale = scale; }
            if (_noPreview) _noPreview.gameObject.SetActive(meshes == null);
        }

        // About the level select's view angle (~36 degrees down): the track reads as a layout, not edge-on.
        private static readonly Vector3 ViewDirection = new Vector3(0f, 1.6f, -2.2f);

        /// <summary>The camera on the brief's direction, (0, 0.6, -2.2), at <paramref name="distance"/> from the origin.</summary>
        private static void PlaceCamera(float distance)
        {
            if (!_camera) return;
            var t = _camera.transform;
            t.position = ViewDirection.normalized * distance;
            t.LookAt(Vector3.zero);
            _camera.farClipPlane = distance + 5f;
        }

        private const float ScrollbarWidth = 16f;

        private static Scrollbar MakeScrollbar(Transform parent)
        {
            var go = new GameObject("Scrollbar", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(1f, 0.5f);
            rt.offsetMin = new Vector2(-ScrollbarWidth, 0f);
            rt.offsetMax = Vector2.zero;
            go.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);

            var area = new GameObject("Sliding Area", typeof(RectTransform));
            area.transform.SetParent(go.transform, false);
            Stretch((RectTransform)area.transform, Vector2.zero, Vector2.one);
            var handle = new GameObject("Handle", typeof(RectTransform));
            handle.transform.SetParent(area.transform, false);
            Stretch((RectTransform)handle.transform, Vector2.zero, Vector2.one);
            var handleImage = handle.AddComponent<Image>();
            handleImage.color = new Color(1f, 1f, 1f, 0.6f);

            var bar = go.AddComponent<Scrollbar>();
            bar.handleRect = (RectTransform)handle.transform;
            bar.targetGraphic = handleImage;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.navigation = new Navigation { mode = Navigation.Mode.None }; // keyboard and gamepad stay on the rows
            return bar;
        }

        /// <summary>A copy of the panel's Back (the game's Back, with its localized label) under the list.</summary>
        private static CustomButton MakeBack(MainMenu menu)
        {
            var src = MainMenuEntry.PanelBack;
            if (!src) { Plugin.Log.LogWarning("[Menu] Edit Map: no Back button to copy"); return null; }
            var go = src.gameObject;
            bool wasActive = go.activeSelf;
            go.SetActive(false);
            GameObject copy;
            try { copy = Object.Instantiate(go, _root.transform); }
            finally { go.SetActive(wasActive); }
            copy.name = "Back";
            var size = ((RectTransform)src.transform).rect.size; // the shown original's size, whatever its anchors
            if (size.x < 1f || size.y < 1f) size = new Vector2(320f, 80f);
            var rt = (RectTransform)copy.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.77f, 0.1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = Vector2.zero;
            var b = copy.GetComponent<CustomButton>();
            MainMenuEntry.StripLocalization(b);
            b.onEnter = new UnityEvent();
            b.onSubmit = new UnityEvent();
            b.onSubmit.AddListener(() =>
            {
                try { MainMenuEntry.GoBack(); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] Edit Map Back failed: {e}"); }
            });
            copy.SetActive(true);
            return b;
        }

        private static string NameOf(MapEntry e) =>
            !string.IsNullOrWhiteSpace(e?.Doc?.Name) ? e.Doc.Name : e?.Doc?.Id ?? "";

        private static TMP_Text MakeText(string name, Transform parent, TMP_Text style, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            if (style)
            {
                t.font = style.font;
                t.fontSharedMaterial = style.fontSharedMaterial;
                t.color = style.color;
            }
            t.fontSize = size;
            t.alignment = align;
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            t.richText = false; // names and descriptions come from shared maps
            return t;
        }

        private static void Stretch(RectTransform rt, Vector2 min, Vector2 max)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>Keeps the action buttons level with the selected row, drops an expired confirmation and runs the name field.</summary>
        private sealed class ActionFollower : MonoBehaviour
        {
            private void LateUpdate()
            {
                try
                {
                    if (_armedUntil > 0f && Time.unscaledTime > _armedUntil) Disarm();
                    if (_renameOver) CancelRename();
                    else if (_renameField && _renameFocusAfter > 0 && Time.frameCount > _renameFocusAfter)
                    {
                        _renameFocusAfter = 0;
                        _renameField.ActivateInputField();
                    }
                    if (!_targetRow || !_scroll || !_scroll.viewport) return;
                    var row = (RectTransform)_targetRow.transform;
                    var corners = new Vector3[4];
                    _scroll.viewport.GetWorldCorners(corners); // bottom-left, top-left, ...
                    float y = Mathf.Clamp(row.TransformPoint(row.rect.center).y, corners[0].y, corners[1].y);
                    foreach (var b in new[] { _delete, _rename, _duplicate })
                    {
                        if (!b) continue;
                        var p = b.transform.position;
                        p.y = y;
                        b.transform.position = p;
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"[Menu] placing the map's action buttons failed: {e}");
                    enabled = false;
                }
            }
        }

        /// <summary>Draws the preview meshes for the screen's camera only, turning like the level select's.</summary>
        private sealed class PreviewDrawer : MonoBehaviour
        {
            public Camera Camera;
            public Level.LevelPreviewMesh[] Meshes;
            public float Scale = 1f;

            private void Update()
            {
                try
                {
                    if (Meshes == null || !Camera) return;
                    var matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0f, Time.time * 15f % 360f, 0f), Vector3.one * Scale);
                    foreach (var p in Meshes)
                    {
                        if (!p.mesh || !p.renderer) continue;
                        var materials = p.renderer.sharedMaterials;
                        for (int s = 0; s < p.mesh.subMeshCount && s < materials.Length; s++)
                        {
                            if (!materials[s]) continue;
                            Graphics.RenderMesh(new RenderParams(materials[s]) { camera = Camera, layer = PreviewLayer }, p.mesh, s, matrix);
                        }
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError($"[Menu] drawing the Edit Map preview failed: {e}");
                    Meshes = null;
                }
            }
        }
    }
}
