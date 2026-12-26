using System;
using System.Collections.Generic;
using System.Linq;
using Game.Levels;
using MapEditor.Discovery;
using MapEditor.Editor.UI;
using MapEditor.Format;
using Menus;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapEditor.Menu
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
        private static ScrollRect _scroll;
        private static bool _hooked;

        public static bool IsOpen => _root;

        public static void Open()
        {
            try
            {
                if (IsOpen) return;
                var menu = MainMenuEntry.Menu;
                if (!menu || !menu.classicModeButton)
                {
                    Plugin.Log.LogError("[Menu] Edit Map: the main menu or its Classic button is missing");
                    return;
                }
                Build(menu);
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
                if (wasOpen && showPanel) MainMenuEntry.ShowPanel();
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
            if (_cameraGo) Object.Destroy(_cameraGo);
            if (_texture) { _texture.Release(); Object.Destroy(_texture); }
            _root = null; _cameraGo = null; _texture = null; _drawer = null;
            _title = null; _subtitle = null; _noPreview = null; _scroll = null;
        }

        private static void Build(MainMenu menu)
        {
            var parent = menu.ui ? menu.ui.transform : menu.gameModesPanel ? menu.gameModesPanel.transform.parent : null;
            if (!parent) throw new InvalidOperationException("no main menu canvas");

            _root = new GameObject("MapEditorEditMapScreen", typeof(RectTransform));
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
            Stretch(_title.rectTransform, new Vector2(0.04f, 0.82f), new Vector2(0.55f, 0.93f));
            _subtitle = MakeText("Subtitle", _root.transform, textStyle, baseSize * 0.8f, TextAlignmentOptions.TopLeft);
            Stretch(_subtitle.rectTransform, new Vector2(0.04f, 0.75f), new Vector2(0.55f, 0.82f));

            // Centre-left: the turning track, rendered into a square texture.
            var frame = new GameObject("Preview", typeof(RectTransform));
            frame.transform.SetParent(_root.transform, false);
            Stretch((RectTransform)frame.transform, new Vector2(0.04f, 0.08f), new Vector2(0.55f, 0.73f));
            var imageGo = new GameObject("Image", typeof(RectTransform));
            imageGo.transform.SetParent(frame.transform, false);
            Stretch((RectTransform)imageGo.transform, Vector2.zero, Vector2.one);
            var fitter = imageGo.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 1f;
            var image = imageGo.AddComponent<RawImage>();
            image.raycastTarget = false;
            _texture = new RenderTexture(1024, 1024, 24) { name = "MapEditorEditMapPreview" };
            _texture.Create();
            image.texture = _texture;
            _noPreview = MakeText("NoPreview", frame.transform, textStyle, baseSize, TextAlignmentOptions.Center);
            Stretch(_noPreview.rectTransform, Vector2.zero, Vector2.one);
            _noPreview.text = "No preview";

            _cameraGo = new GameObject("MapEditorEditMapCamera");
            var cam = _cameraGo.AddComponent<Camera>();
            cam.targetTexture = _texture;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = false;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 20f;
            cam.cullingMask = 1 << PreviewLayer;
            _cameraGo.transform.position = new Vector3(0f, 0.6f, -2.2f);
            _cameraGo.transform.LookAt(Vector3.zero);
            _drawer = _cameraGo.AddComponent<PreviewDrawer>();
            _drawer.Camera = cam;

            // Right, about 40% wide: the scrollable list.
            var scrollGo = new GameObject("List", typeof(RectTransform));
            scrollGo.transform.SetParent(_root.transform, false);
            Stretch((RectTransform)scrollGo.transform, new Vector2(0.58f, 0.08f), new Vector2(0.96f, 0.92f));
            var viewport = new GameObject("Viewport", typeof(RectTransform));
            viewport.transform.SetParent(scrollGo.transform, false);
            Stretch((RectTransform)viewport.transform, Vector2.zero, Vector2.one);
            viewport.AddComponent<RectMask2D>();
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

            var maps = (MapRepository.Instance?.Maps ?? (IReadOnlyList<MapEntry>)new List<MapEntry>())
                .Where(m => m?.Doc != null && CustomLevels.StockHost(m.Doc.Host) != null)
                .OrderBy(NameOf, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (maps.Count == 0)
            {
                var empty = MakeText("Empty", content.transform, textStyle, baseSize, TextAlignmentOptions.Center);
                empty.rectTransform.sizeDelta = new Vector2(0f, baseSize * 3f);
                empty.text = "No maps yet: choose New Map";
                _title.text = "";
                _subtitle.text = "";
                SetPreview(null);
                Object.Destroy(proto);
                Plugin.Log.LogInfo("[Menu] Edit Map screen opened: no maps");
                return;
            }

            var rows = new List<CustomButton>();
            for (int i = 0; i < maps.Count; i++)
                rows.Add(MakeRow(proto, content.transform, maps[i], i, maps.Count));
            Object.Destroy(proto);

            // Explicit up/down, no wrapping.
            for (int i = 0; i < rows.Count; i++)
            {
                var n = rows[i].navigation;
                n.mode = Navigation.Mode.Explicit;
                n.selectOnUp = i > 0 ? rows[i - 1] : null;
                n.selectOnDown = i < rows.Count - 1 ? rows[i + 1] : null;
                n.selectOnLeft = null;
                n.selectOnRight = null;
                rows[i].navigation = n;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(crt);
            if (menu.eventSystem) menu.eventSystem.SetSelectedGameObject(null);
            MainMenuEntry.Select(rows[0]); // fires onEnter: title, subtitle, preview
            Plugin.Log.LogInfo($"[Menu] Edit Map screen opened: {rows.Count} maps");
        }

        private static CustomButton MakeRow(GameObject proto, Transform parent, MapEntry entry, int index, int count)
        {
            var go = Object.Instantiate(proto, parent); // the prototype is inactive: so is the copy
            go.name = "MapRow" + index;
            var b = go.GetComponent<CustomButton>();
            MainMenuEntry.SetLabel(b, NameOf(entry));
            b.onSubmit = new UnityEvent();
            b.onSubmit.AddListener(() =>
            {
                try { Submit(entry); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] opening map '{entry.Doc?.Id}' failed: {e}"); }
            });
            b.onEnter = new UnityEvent();
            b.onEnter.AddListener(() =>
            {
                try { Selected(entry, index, count); }
                catch (Exception e) { Plugin.Log.LogError($"[Menu] selecting map '{entry.Doc?.Id}' failed: {e}"); }
            });
            go.SetActive(true);
            return b;
        }

        private static void Selected(MapEntry entry, int index, int count)
        {
            if (!IsOpen) return;
            var doc = entry.Doc;
            if (_title) _title.text = NameOf(entry);
            if (_subtitle) _subtitle.text = $"{doc.Pieces?.Count ?? 0} pieces · scenery {doc.Host}";
            SetPreview(MapPreview.Get(entry));
            if (_scroll) _scroll.verticalNormalizedPosition = count > 1 ? 1f - (float)index / (count - 1) : 1f;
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
            else Toast.Show($"Can't open the map editor: {reason}", 5);
        }

        private static void SetPreview(Level.LevelPreviewMesh[] meshes)
        {
            if (meshes != null && meshes.Length == 0) meshes = null;
            float scale = 1f;
            if (meshes != null)
            {
                // Like LevelSelect: the largest mesh's bounds, scaled so its longest axis is 1.
                var bounds = default(Bounds);
                foreach (var m in meshes)
                    if (m.mesh && m.mesh.bounds.size.sqrMagnitude > bounds.size.sqrMagnitude) bounds = m.mesh.bounds;
                var size = bounds.size;
                float largest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                if (largest > 0f) scale = 1f / largest;
                else meshes = null;
            }
            if (_drawer) { _drawer.Meshes = meshes; _drawer.Scale = scale; }
            if (_noPreview) _noPreview.gameObject.SetActive(meshes == null);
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
            return t;
        }

        private static void Stretch(RectTransform rt, Vector2 min, Vector2 max)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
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
