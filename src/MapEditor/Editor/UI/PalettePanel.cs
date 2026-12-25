using System;
using System.Collections.Generic;
using System.Linq;
using MapEditor.Catalog;
using MapEditor.Format.Catalog;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace MapEditor.Editor.UI
{
    /// <summary>
    /// Left panel: the catalog tree (<see cref="IPieceCatalog.Tree"/>: Family &gt; shape &gt; variant &gt; track) as
    /// collapsible rows, a search box (label, code, track, id), and a grid of piece cards for the selected node,
    /// styled as the game's obstacle cards when the prefab is loaded. Card thumbnails are rendered lazily, as cards
    /// scroll into view, by <see cref="PieceThumbnails"/>; a family icon stands in when that is not possible.
    /// Clicking a card sets <see cref="PlacementCursor.CurrentPieceId"/> and Place mode. Tab collapses the panel.
    /// </summary>
    public sealed class PalettePanel
    {
        public const float Width = 410;
        public const int MaxCards = 120, MaxRows = 400;
        private const float CellW = 120, CellH = 168;

        private readonly RectTransform _panel, _body, _treeContent, _gridContent, _gridViewport;
        private readonly Transform _hidden;
        private readonly TMP_InputField _search;
        private readonly TextMeshProUGUI _info, _collapseLabel;
        private readonly PieceThumbnails _thumbs = new PieceThumbnails();
        private readonly HashSet<PieceTreeNode> _expanded = new HashSet<PieceTreeNode>();
        private readonly List<Card> _cards = new List<Card>();
        private readonly Dictionary<PieceTreeNode, int> _matchCount = new Dictionary<PieceTreeNode, int>();
        private PieceTreeNode _tree, _selectedNode;
        private string _query = "";
        private bool _collapsed, _dirtyTree = true, _dirtyGrid = true;
        private EditorController _ctrl;
        private string _shownPiece;

        private sealed class Card
        {
            public string Id;
            public RectTransform Rect;
            public RawImage Preview;
            public GameObject Highlight;
            public TextMeshProUGUI FamilyIcon;
            public bool HasThumb;
        }

        public PalettePanel(RectTransform root, Transform hidden)
        {
            _hidden = hidden;
            var bg = UiKit.Panel(root, "PalettePanel", UiKit.PanelColor);
            _panel = bg.rectTransform;
            _panel.anchorMin = new Vector2(0, 0);
            _panel.anchorMax = new Vector2(0, 1);
            _panel.pivot = new Vector2(0, 1);
            _panel.offsetMin = new Vector2(8, HintsRow.Height + 16);
            _panel.offsetMax = new Vector2(8 + Width, -(MapPanel.Height + 16));
            UiKit.Column(bg.gameObject, 6, 8);

            var header = UiKit.Row(bg.transform, "Header", 30).transform;
            var title = UiKit.Text(header, "PIECES", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            title.fontStyle = FontStyles.Bold;
            UiKit.Size(title.gameObject, 0, -1, 1);
            var collapse = UiKit.Button(header, "\u25C0", ToggleCollapsed, 36);
            _collapseLabel = collapse.GetComponentInChildren<TextMeshProUGUI>();

            _body = UiKit.Rect(bg.transform, "Body");
            var bodyLayout = UiKit.Column(_body.gameObject, 6, 0);
            bodyLayout.childForceExpandHeight = false;
            UiKit.Size(_body.gameObject, -1, -1).flexibleHeight = 1;

            _search = UiKit.Input(_body, "Search label, code, track...", null);
            UiKit.Size(_search.gameObject, -1, 30);
            _search.onValueChanged.AddListener(q => UiKit.Safe("search", () => SetQuery(q)));

            _treeContent = UiKit.Scroll(_body, "Tree", out var treeScroll, 40);
            UiKit.Size(treeScroll.gameObject, -1, 250);
            UiKit.Column(_treeContent.gameObject, 1, 2);

            _info = UiKit.Text(_body, "", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            UiKit.Size(_info.gameObject, -1, 22);

            _gridContent = UiKit.Scroll(_body, "Cards", out var gridScroll, 60);
            UiKit.Size(gridScroll.gameObject, -1, 200).flexibleHeight = 1;
            _gridViewport = gridScroll.viewport;
            var grid = _gridContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(CellW, CellH);
            grid.spacing = new Vector2(8, 8);
            grid.padding = new RectOffset(6, 6, 6, 6);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;
        }

        // ------------------------------------------------------------ lifecycle

        public void OnShow(EditorController ctrl)
        {
            _ctrl = ctrl;
            var tree = PieceCatalog.Instance.Tree;
            if (!ReferenceEquals(tree, _tree))
            {
                _tree = tree;
                _expanded.Clear();
                _expanded.Add(tree);
                _selectedNode = tree.Children.FirstOrDefault() ?? tree;
                if (_selectedNode != tree) _expanded.Add(_selectedNode);
                _dirtyTree = _dirtyGrid = true;
            }
            _shownPiece = null;
        }

        public void OnHide() => _thumbs.Stop();

        public void Dispose() => _thumbs.Dispose();

        public void ToggleCollapsed()
        {
            _collapsed = !_collapsed;
            _body.gameObject.SetActive(!_collapsed);
            var h = _panel.offsetMax.y;
            // Collapsed: only the header strip remains (the panel no longer covers the left of the screen).
            _panel.anchorMin = new Vector2(0, _collapsed ? 1 : 0);
            _panel.offsetMin = new Vector2(8, _collapsed ? h - 46 : HintsRow.Height + 16);
            _panel.offsetMax = new Vector2(8 + (_collapsed ? 170 : Width), h);
            if (_collapseLabel) _collapseLabel.text = _collapsed ? "\u25B6" : "\u25C0";
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            if (_tree == null) return;
            if (_dirtyTree) { _dirtyTree = false; RebuildTree(); }
            if (_dirtyGrid) { _dirtyGrid = false; RebuildGrid(); }
            if (_collapsed) return;

            var current = ctrl.Placement?.CurrentPieceId;
            bool place = ctrl.Placement?.Mode == CursorMode.Place;
            string shown = place ? current : null;
            if (shown != _shownPiece)
            {
                _shownPiece = shown;
                foreach (var c in _cards) if (c.Highlight) c.Highlight.SetActive(c.Id == shown);
            }
            RequestVisibleThumbnails();
            _thumbs.Tick();
        }

        // ------------------------------------------------------------ search

        private void SetQuery(string q)
        {
            q = (q ?? "").Trim().ToLowerInvariant();
            if (q == _query) return;
            _query = q;
            _matchCount.Clear();
            if (_query.Length > 0) CountMatches(_tree);
            _dirtyTree = _dirtyGrid = true;
        }

        private bool Matches(string id)
        {
            if (_query.Length == 0) return true;
            if (id.ToLowerInvariant().Contains(_query)) return true;
            if (!PieceCatalog.Instance.TryGet(id, out var t) || t?.Info == null) return false;
            var i = t.Info;
            return Has(i.DisplayName) || Has(i.ShapeCode) || Has(i.ShapeLabel) || Has(i.SourceLevel) || Has(i.Family) || Has(i.Usage);
            bool Has(string s) => s != null && s.ToLowerInvariant().Contains(_query);
        }

        private int CountMatches(PieceTreeNode n)
        {
            bool nodeHit = n.Name.ToLowerInvariant().Contains(_query);
            int c = nodeHit ? n.PieceIds.Count : n.PieceIds.Count(Matches);
            foreach (var ch in n.Children) c += nodeHit ? CountAll(ch) : CountMatches(ch);
            _matchCount[n] = c;
            return c;
        }

        private int CountAll(PieceTreeNode n)
        {
            _matchCount[n] = n.Count;
            foreach (var ch in n.Children) CountAll(ch);
            return n.Count;
        }

        private int Count(PieceTreeNode n) => _query.Length == 0 ? n.Count : (_matchCount.TryGetValue(n, out var c) ? c : 0);

        // ------------------------------------------------------------ tree

        private void RebuildTree()
        {
            for (int i = _treeContent.childCount - 1; i >= 0; i--) UObject.Destroy(_treeContent.GetChild(i).gameObject);
            int rows = 0;
            bool searching = _query.Length > 0;
            void Add(PieceTreeNode n, int depth)
            {
                if (rows >= MaxRows) return;
                if (Count(n) == 0) return;
                bool open = _expanded.Contains(n) || (searching && depth < 2);
                Row(n, depth, open);
                rows++;
                if (open) foreach (var c in n.Children) Add(c, depth + 1);
            }
            foreach (var c in _tree.Children) Add(c, 0);
            if (rows >= MaxRows) UiKit.Text(_treeContent, "... refine the search to see more", 14, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            if (rows == 0) UiKit.Text(_treeContent, searching ? "No piece matches." : "The catalog is empty.", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
        }

        private void Row(PieceTreeNode n, int depth, bool open)
        {
            string arrow = n.Children.Count == 0 ? "  " : open ? "\u25BE " : "\u25B8 ";
            var b = UiKit.Button(_treeContent, $"{arrow}{n.Name}  <color=#9aa0b8>{Count(n)}</color>", () => OnRow(n), -1, 24, 15);
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.richText = true;
            t.rectTransform.offsetMin = new Vector2(6 + depth * 14, 0);
            bool sel = ReferenceEquals(n, _selectedNode);
            ((Image)b.targetGraphic).color = sel ? new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0.35f) : new Color(1, 1, 1, 0.04f);
        }

        private void OnRow(PieceTreeNode n)
        {
            if (n.Children.Count > 0)
            {
                if (ReferenceEquals(n, _selectedNode) || !_expanded.Contains(n))
                {
                    if (!_expanded.Remove(n)) _expanded.Add(n);
                }
            }
            if (!ReferenceEquals(n, _selectedNode)) { _selectedNode = n; _dirtyGrid = true; }
            _dirtyTree = true;
        }

        // ------------------------------------------------------------ cards

        private IEnumerable<string> PiecesUnder(PieceTreeNode n)
        {
            if (_query.Length > 0 && Count(n) == 0) yield break;
            bool nodeHit = _query.Length > 0 && n.Name.ToLowerInvariant().Contains(_query);
            foreach (var id in n.PieceIds) if (nodeHit || Matches(id)) yield return id;
            foreach (var c in n.Children)
                foreach (var id in nodeHit ? PieceTreeBuilder.Walk(c).SelectMany(x => x.PieceIds) : PiecesUnder(c))
                    yield return id;
        }

        private void RebuildGrid()
        {
            foreach (var c in _cards) if (c.Rect) UObject.Destroy(c.Rect.gameObject);
            _cards.Clear();
            _shownPiece = null;
            var node = _selectedNode ?? _tree;
            var ids = PiecesUnder(node).Distinct().ToList();
            int total = ids.Count;
            var template = UiKit.CardTemplate(_hidden, out var cardSize);
            foreach (var id in ids.Take(MaxCards)) _cards.Add(MakeCard(id, template, cardSize));
            string where = node == _tree ? "All pieces" : node.Name;
            _info.text = total > MaxCards ? $"{where}: first {MaxCards} of {total} (pick a deeper node or search)" : $"{where}: {total} piece{(total == 1 ? "" : "s")}";
            var sr = _gridContent.GetComponentInParent<ScrollRect>();
            if (sr) sr.verticalNormalizedPosition = 1;
        }

        private Card MakeCard(string id, GameObject template, Vector2 cardSize)
        {
            PieceCatalog.Instance.TryGet(id, out var t);
            var info = t?.Info;
            var holder = UiKit.Panel(_gridContent, "Card", new Color(0, 0, 0, 0.001f)); // raycast target for the whole cell
            var card = new Card { Id = id, Rect = holder.rectTransform };

            var hl = UiKit.Panel(holder.transform, "Highlight", UiKit.Accent);
            hl.raycastTarget = false;
            UiKit.Stretch(hl.rectTransform, -4, -4, -4, -4);
            hl.gameObject.SetActive(false);
            card.Highlight = hl.gameObject;

            string name = Label(info, id);
            string desc = info == null ? id : $"{info.ShapeCode}  {info.Usage}\n{info.SourceLevel}";
            bool game = false;
            if (template)
            {
                var go = UiKit.CloneCard(template, holder.transform, out var parts);
                if (go && parts != null)
                {
                    var rt = (RectTransform)go.transform;
                    rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = Vector2.zero;
                    float s = Mathf.Min(CellW / cardSize.x, CellH / cardSize.y);
                    rt.localScale = new Vector3(s, s, 1);
                    if (parts.Name) { parts.Name.text = name; parts.Name.enableAutoSizing = true; parts.Name.fontSizeMin = 8; }
                    if (parts.Description) { parts.Description.text = desc; parts.Description.enableAutoSizing = true; parts.Description.fontSizeMin = 8; }
                    card.Preview = parts.Preview;
                    game = card.Preview;
                    if (!game) UObject.Destroy(go);
                }
            }
            if (!game) PlainCard(holder.transform, card, name, desc);

            if (card.Preview)
            {
                card.Preview.texture = null;
                card.Preview.color = new Color(0.16f, 0.17f, 0.27f, 1f);
                var fam = UiKit.Text(card.Preview.transform, FamilyInitials(info), 34, TextAlignmentOptions.Center, new Color(1, 1, 1, 0.55f));
                fam.fontStyle = FontStyles.Bold;
                UiKit.Stretch(fam.rectTransform);
                card.FamilyIcon = fam;
            }

            var b = holder.gameObject.AddComponent<Button>();
            b.targetGraphic = holder;
            b.transition = Selectable.Transition.None;
            UiKit.NoNav(b);
            b.onClick.AddListener(() => UiKit.Safe("card " + id, () => Pick(id)));
            return card;
        }

        private static void PlainCard(Transform holder, Card card, string name, string desc)
        {
            var bg = UiKit.Panel(holder, "PlainCard", UiKit.SubPanelColor);
            bg.raycastTarget = false;
            UiKit.Stretch(bg.rectTransform);
            var pv = UiKit.Rect(bg.transform, "Preview");
            UiKit.Anchor(pv, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -6), new Vector2(-12, CellW - 12));
            var raw = pv.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            card.Preview = raw;
            var n = UiKit.Text(bg.transform, name, 14, TextAlignmentOptions.Top);
            n.enableWordWrapping = true;
            n.fontStyle = FontStyles.Bold;
            UiKit.Anchor(n.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 22), new Vector2(-8, 34));
            var d = UiKit.Text(bg.transform, desc.Replace('\n', ' '), 11, TextAlignmentOptions.Bottom, UiKit.DimText);
            UiKit.Anchor(d.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 4), new Vector2(-8, 18));
        }

        private static string Label(PieceInfo info, string id)
        {
            if (info == null) return id.Substring(id.LastIndexOf('/') + 1);
            if (!string.IsNullOrEmpty(info.ShapeLabel)) return info.ShapeLabel;
            if (!string.IsNullOrEmpty(info.DisplayName)) return info.DisplayName;
            return id.Substring(id.LastIndexOf('/') + 1);
        }

        private static string FamilyInitials(PieceInfo info)
        {
            string f = info?.Family;
            if (string.IsNullOrEmpty(f)) return "?";
            var words = f.Split(new[] { ' ', '-', '_', '/' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length >= 2 ? $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}" : f.Substring(0, Math.Min(2, f.Length)).ToUpperInvariant();
        }

        private void Pick(string id)
        {
            var c = _ctrl?.Placement;
            if (c == null) return;
            c.CurrentPieceId = id;
            c.Mode = CursorMode.Place;
        }

        // Cards in (or near) the viewport ask for their thumbnail; the renderer makes one per frame.
        private readonly Vector3[] _corners = new Vector3[4];
        private void RequestVisibleThumbnails()
        {
            if (_cards.Count == 0 || !_gridViewport) return;
            _gridViewport.GetWorldCorners(_corners);
            float top = _corners[1].y, bottom = _corners[0].y, margin = (top - bottom) * 0.5f;
            foreach (var c in _cards)
            {
                if (c.HasThumb || !c.Rect || !c.Preview) continue;
                var p = c.Rect.position.y;
                if (p > top + margin || p < bottom - margin) continue;
                var tex = _thumbs.Get(c.Id, out bool failed);
                if (tex)
                {
                    c.Preview.texture = tex;
                    c.Preview.color = Color.white;
                    if (c.FamilyIcon) c.FamilyIcon.gameObject.SetActive(false);
                    c.HasThumb = true;
                }
                else if (failed) c.HasThumb = true; // keep the family icon
            }
        }
    }

    /// <summary>
    /// Offscreen thumbnails of catalog prototypes, cached in memory per piece id. One piece per frame: a script-free,
    /// collider-free clone is posed far from the level, a disabled camera aimed at it renders into the piece's own
    /// RenderTexture on that frame (the pipeline renders enabled cameras with a target texture), and the next frame
    /// the clone is destroyed. Any failure disables the renderer (logged once); cards then keep their family icon.
    /// </summary>
    public sealed class PieceThumbnails
    {
        public const int Size = 128;
        private static readonly Vector3 Stage = new Vector3(0f, 12000f, 0f);

        private readonly Dictionary<string, RenderTexture> _cache = new Dictionary<string, RenderTexture>();
        private readonly HashSet<string> _failed = new HashSet<string>();
        private readonly List<string> _queue = new List<string>();
        private Camera _cam;
        private GameObject _clone;
        private string _cloneId;
        private RenderTexture _cloneRt;
        private int _renderFrame;
        private bool _broken;

        /// <summary>The cached texture, or null (queued). <paramref name="failed"/>: no thumbnail will come.</summary>
        public Texture Get(string id, out bool failed)
        {
            failed = _broken || _failed.Contains(id);
            if (_cache.TryGetValue(id, out var rt) && rt) return rt;
            if (!failed && id != _cloneId && !_queue.Contains(id)) _queue.Add(id);
            return null;
        }

        public void Tick()
        {
            if (_broken) return;
            try
            {
                if (_clone)
                {
                    if (Time.frameCount <= _renderFrame) return; // not rendered yet
                    Finish();
                }
                while (_queue.Count > 0)
                {
                    var id = _queue[0];
                    _queue.RemoveAt(0);
                    if (_cache.ContainsKey(id) || _failed.Contains(id)) continue;
                    Begin(id);
                    break;
                }
            }
            catch (Exception e)
            {
                _broken = true;
                UiKit.LogOnce("thumbs", $"[Editor] piece thumbnails unavailable, cards show family icons (logged once): {e}");
                Cleanup();
            }
        }

        private void Begin(string id)
        {
            if (!PieceCatalog.Instance.TryGet(id, out var t) || t?.Prototype == null || t.Info == null) { _failed.Add(id); return; }
            EnsureCamera();
            var go = UObject.Instantiate(t.Prototype); // inactive like the prototype
            go.name = "MapEditorThumbnail";
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            go.transform.SetPositionAndRotation(Stage, t.Info.NativeRotation);
            go.transform.localScale = t.Info.NativeScale;
            go.SetActive(true);
            var b = LiveScene.WorldBounds(go);
            if (!b.HasValue) { UObject.Destroy(go); _failed.Add(id); return; }
            var bounds = b.Value;
            float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
            float dist = radius / Mathf.Sin(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            var dir = new Vector3(-0.75f, 0.65f, -1f).normalized;
            _cam.transform.position = bounds.center + dir * dist;
            _cam.transform.LookAt(bounds.center, Vector3.up);
            _cam.nearClipPlane = Mathf.Max(0.05f, dist - radius * 1.5f);
            _cam.farClipPlane = dist + radius * 1.5f;
            var rt = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGB32) { name = "MapEditorThumb " + id, antiAliasing = 2 };
            rt.Create();
            _cam.targetTexture = rt;
            _cam.enabled = true;
            _clone = go;
            _cloneId = id;
            _cloneRt = rt;
            _renderFrame = Time.frameCount;
        }

        private void Finish()
        {
            _cam.enabled = false;
            _cam.targetTexture = null;
            _cache[_cloneId] = _cloneRt;
            UObject.Destroy(_clone);
            _clone = null;
            _cloneId = null;
            _cloneRt = null;
        }

        private void EnsureCamera()
        {
            if (_cam) return;
            var go = new GameObject("MapEditorThumbnailCamera");
            UObject.DontDestroyOnLoad(go);
            _cam = go.AddComponent<Camera>();
            _cam.enabled = false;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.16f, 0.17f, 0.27f, 1f);
            _cam.fieldOfView = 30f;
            _cam.allowHDR = false;
            _cam.allowMSAA = true;
            _cam.depth = -100;
            _cam.cullingMask = ~0; // only the clone is inside the clip range far above the level
            UiKit.LogOnce("thumbsOn", "[Editor] piece thumbnails: rendering lazily into 128x128 textures", false);
        }

        /// <summary>Stops a pending render (the editor closed); the cache stays.</summary>
        public void Stop()
        {
            if (_clone)
            {
                UObject.Destroy(_clone);
                if (_cloneRt) { _cloneRt.Release(); UObject.Destroy(_cloneRt); }
            }
            _clone = null;
            _cloneId = null;
            _cloneRt = null;
            if (_cam) { _cam.enabled = false; _cam.targetTexture = null; }
            _queue.Clear();
        }

        private void Cleanup()
        {
            try { Stop(); } catch { }
        }

        public void Dispose()
        {
            Cleanup();
            foreach (var rt in _cache.Values) if (rt) { rt.Release(); UObject.Destroy(rt); }
            _cache.Clear();
            if (_cam) UObject.Destroy(_cam.gameObject);
        }
    }
}
