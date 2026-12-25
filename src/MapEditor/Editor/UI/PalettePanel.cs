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
        private const float CellW = 116, CellH = 150;
        private const float SearchDebounce = 0.2f;

        private readonly RectTransform _panel, _body, _treeContent, _gridContent, _gridViewport;
        private readonly TMP_InputField _search;
        private readonly TextMeshProUGUI _info;
        private readonly RectTransform _collapseArrow;
        private readonly PieceThumbnails _thumbs = new PieceThumbnails();
        private readonly HashSet<PieceTreeNode> _expanded = new HashSet<PieceTreeNode>();
        private readonly List<Card> _cards = new List<Card>();
        private readonly Dictionary<PieceTreeNode, int> _matchCount = new Dictionary<PieceTreeNode, int>();
        private PieceTreeNode _tree, _selectedNode;
        private string _query = "", _pendingQuery;
        private float _pendingAt;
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
            public bool HasThumb, Failed;
        }

        public PalettePanel(RectTransform root)
        {
            var bg = UiKit.Panel(root, "PalettePanel", UiKit.PanelColor);
            _panel = bg.rectTransform;
            _panel.anchorMin = new Vector2(0, 0);
            _panel.anchorMax = new Vector2(0, 1);
            _panel.pivot = new Vector2(0, 1);
            _panel.offsetMin = new Vector2(8, HintsRow.CurrentHeight + 16);
            _panel.offsetMax = new Vector2(8 + Width, -(MapPanel.Height + 16));
            // Explicit anchors, no layout groups (fix round 2: the column layout left a gap under the header and
            // stretched the collapse button into a tall bar). Top to bottom: header, search, tree, info, cards.
            const float Pad = 8, HeaderH = 30, SearchH = 30, TreeH = 250, InfoH = 22, Gap = 6;
            var header = UiKit.Rect(bg.transform, "Header");
            TopStrip(header, Pad, HeaderH, Pad);
            var title = UiKit.Text(header, "PIECES", 20, TextAlignmentOptions.MidlineLeft, UiKit.Accent);
            title.fontStyle = FontStyles.Bold;
            UiKit.Stretch(title.rectTransform, 0, 44, 0, 0);
            var collapse = UiKit.Button(header, "", ToggleCollapsed, 36);
            UiKit.Anchor((RectTransform)collapse.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero, new Vector2(36, HeaderH));
            _collapseArrow = UiKit.Arrow(collapse.transform, 14, UiKit.ArrowDown, UiKit.TextColor);

            _body = UiKit.Rect(bg.transform, "Body");
            UiKit.Stretch(_body, Pad, Pad, Pad + HeaderH + Gap, Pad);

            float y = 0;
            _search = UiKit.Input(_body, "Search label, code, track...", null);
            TopStrip((RectTransform)_search.transform, y, SearchH);
            y += SearchH + Gap;
            _search.onValueChanged.AddListener(q => { _pendingQuery = q; _pendingAt = Time.unscaledTime; }); // debounced in Tick

            _treeContent = UiKit.Scroll(_body, "Tree", out var treeScroll, 40);
            TopStrip((RectTransform)treeScroll.transform, y, TreeH);
            y += TreeH + Gap;
            UiKit.Column(_treeContent.gameObject, 1, 2);

            _info = UiKit.Text(_body, "", 15, TextAlignmentOptions.MidlineLeft, UiKit.DimText);
            TopStrip(_info.rectTransform, y, InfoH);
            y += InfoH + Gap;

            _gridContent = UiKit.Scroll(_body, "Cards", out var gridScroll, 60);
            UiKit.Stretch((RectTransform)gridScroll.transform, 0, 0, y, 0);
            _gridViewport = gridScroll.viewport;
            var grid = _gridContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(CellW, CellH);
            grid.spacing = new Vector2(8, 8);
            grid.padding = new RectOffset(6, 6, 6, 6);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;
        }

        // Full width of the parent, fixed height, <paramref name="top"/> below the parent's top edge.
        private static void TopStrip(RectTransform rt, float top, float height, float side = 0)
        {
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(side, -top - height);
            rt.offsetMax = new Vector2(-side, -top);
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
            _panel.offsetMin = new Vector2(8, _collapsed ? h - 46 : HintsRow.CurrentHeight + 16);
            _panel.offsetMax = new Vector2(8 + (_collapsed ? 170 : Width), h);
            if (_collapseArrow) _collapseArrow.localEulerAngles = new Vector3(0, 0, _collapsed ? UiKit.ArrowRight : UiKit.ArrowDown);
        }

        public void Tick(EditorController ctrl)
        {
            _ctrl = ctrl;
            if (!_collapsed) _panel.offsetMin = new Vector2(8, HintsRow.CurrentHeight + 16); // the hints row grows and shrinks
            if (_tree == null) return;
            if (_pendingQuery != null && Time.unscaledTime - _pendingAt >= SearchDebounce)
            {
                var q = _pendingQuery;
                _pendingQuery = null;
                UiKit.Safe("search", () => SetQuery(q));
            }
            if (_dirtyTree) { _dirtyTree = false; RebuildTree(); }
            if (_dirtyGrid) { _dirtyGrid = false; RebuildGrid(); }
            _thumbs.Tick(); // finishes a pending render even while collapsed
            if (_collapsed) { _thumbs.ClearQueue(); return; }

            var current = ctrl.Placement?.CurrentPieceId;
            bool place = ctrl.Placement?.Mode == CursorMode.Place;
            string shown = place ? current : null;
            if (shown != _shownPiece)
            {
                _shownPiece = shown;
                foreach (var c in _cards) if (c.Highlight) c.Highlight.SetActive(c.Id == shown);
            }
            RequestVisibleThumbnails();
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
            var b = UiKit.Button(_treeContent, $"{n.Name}  <color=#9aa0b8>{Count(n)}</color>", () => OnRow(n), -1, 24, 15);
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.richText = true;
            t.rectTransform.offsetMin = new Vector2(22 + depth * 14, 0);
            if (n.Children.Count > 0)
            {
                var arrow = UiKit.Arrow(b.transform, 11, open ? UiKit.ArrowDown : UiKit.ArrowRight, UiKit.TextColor);
                UiKit.Anchor(arrow, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(12 + depth * 14, 0), new Vector2(11, 11));
            }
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
            foreach (var id in ids.Take(MaxCards)) _cards.Add(MakeCard(id));
            string where = node == _tree ? "All pieces" : node.Name;
            _info.text = total > MaxCards ? $"{where}: first {MaxCards} of {total} (pick a deeper node or search)" : $"{where}: {total} piece{(total == 1 ? "" : "s")}";
            var sr = _gridContent.GetComponentInParent<ScrollRect>();
            if (sr) sr.verticalNormalizedPosition = 1;
        }

        // A compact card in the game's card colours (UiKit.ResolveGameStyle): border, background, square thumbnail,
        // name in the game font and a dim detail line. The cell's Image is the raycast target for the whole card.
        private Card MakeCard(string id)
        {
            PieceCatalog.Instance.TryGet(id, out var t);
            var info = t?.Info;
            var holder = UiKit.Panel(_gridContent, "Card", UiKit.CardBorder);
            var card = new Card { Id = id, Rect = holder.rectTransform };

            var hl = UiKit.Panel(holder.transform, "Highlight", Color.white); // selected: a white ring inside the border
            hl.raycastTarget = false;
            UiKit.Stretch(hl.rectTransform, 2, 2, 2, 2);
            hl.gameObject.SetActive(false);
            card.Highlight = hl.gameObject;

            var bg = UiKit.Panel(holder.transform, "Background", UiKit.CardBackground);
            bg.raycastTarget = false;
            UiKit.Stretch(bg.rectTransform, 4, 4, 4, 4);

            var pv = UiKit.Rect(bg.transform, "Preview");
            float side = CellW - 16;
            UiKit.Anchor(pv, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -4), new Vector2(side, side));
            var raw = pv.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            raw.color = UiKit.CardPreview;
            card.Preview = raw;
            var fam = UiKit.Text(pv, FamilyInitials(info), 30, TextAlignmentOptions.Center, new Color(1, 1, 1, 0.55f));
            fam.fontStyle = FontStyles.Bold;
            UiKit.Stretch(fam.rectTransform);
            card.FamilyIcon = fam;

            float textTop = 4 + side + 2;
            var n = UiKit.Text(bg.transform, Label(info, id), 13, TextAlignmentOptions.Center, UiKit.CardText);
            n.fontStyle = FontStyles.Bold;
            UiKit.Anchor(n.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -textTop), new Vector2(-6, 16));
            string detail = info == null ? id : $"{info.ShapeCode} {info.SourceLevel}";
            var d = UiKit.Text(bg.transform, detail, 10, TextAlignmentOptions.Center, new Color(UiKit.CardText.r, UiKit.CardText.g, UiKit.CardText.b, 0.65f));
            UiKit.Anchor(d.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -(textTop + 16)), new Vector2(-6, 13));

            var b = holder.gameObject.AddComponent<Button>();
            b.targetGraphic = holder;
            b.transition = Selectable.Transition.None;
            UiKit.NoNav(b);
            b.onClick.AddListener(() => UiKit.Safe("card " + id, () => Pick(id)));
            return card;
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
                if (!c.Rect || !c.Preview) continue;
                if (c.HasThumb)
                {
                    // Evicted from the LRU cache (destroyed) or lost: fall back to the icon and ask again.
                    if (c.Preview.texture is RenderTexture rt0 && (!rt0 || !rt0.IsCreated()) || (!c.Preview.texture && !c.Failed))
                    {
                        c.Preview.texture = null;
                        c.Preview.color = UiKit.CardPreview;
                        if (c.FamilyIcon) c.FamilyIcon.gameObject.SetActive(true);
                        c.HasThumb = false;
                    }
                    else continue;
                }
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
                else if (failed) { c.HasThumb = true; c.Failed = true; } // keep the family icon
            }
        }
    }

    /// <summary>
    /// Offscreen thumbnails of catalog prototypes, one piece per frame. A script-free, collider-free clone is posed
    /// far from the level and a disabled camera, enabled for that frame, renders it into one shared MSAA + depth
    /// target (the pipeline renders enabled cameras with a target texture). The next frame the result is blitted
    /// into a small per-piece RenderTexture (no MSAA, no depth, 64 KB) and the clone is destroyed. The cache is an
    /// LRU of <see cref="Capacity"/> entries (about 19 MB); evicted textures are destroyed and re-rendered on demand.
    /// Any failure disables the renderer (logged once); cards then keep their family icon.
    /// </summary>
    public sealed class PieceThumbnails
    {
        public const int Size = 128, Capacity = 300;
        private static readonly Vector3 Stage = new Vector3(0f, 12000f, 0f);

        private readonly Dictionary<string, LinkedListNode<(string id, RenderTexture rt)>> _cache = new Dictionary<string, LinkedListNode<(string, RenderTexture)>>();
        private readonly LinkedList<(string id, RenderTexture rt)> _lru = new LinkedList<(string, RenderTexture)>(); // first = most recent
        private readonly HashSet<string> _failed = new HashSet<string>();
        private readonly List<string> _queue = new List<string>();
        private Camera _cam;
        private RenderTexture _target;
        private GameObject _clone;
        private string _cloneId;
        private int _renderFrame;
        private bool _broken;

        public int CachedCount => _cache.Count;

        /// <summary>The cached texture, or null (queued). <paramref name="failed"/>: no thumbnail will come.</summary>
        public Texture Get(string id, out bool failed)
        {
            failed = _broken || _failed.Contains(id);
            if (_cache.TryGetValue(id, out var node))
            {
                var rt = node.Value.rt;
                if (rt && rt.IsCreated())
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return rt;
                }
                Drop(node); // lost (device reset) or destroyed: render again
            }
            if (!failed && id != _cloneId && !_queue.Contains(id)) _queue.Add(id);
            return null;
        }

        public void ClearQueue() => _queue.Clear();

        public void Tick()
        {
            if (_broken) return;
            try
            {
                if (_clone || _cloneId != null)
                {
                    if (_clone && Time.frameCount <= _renderFrame) return; // not rendered yet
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
                Stop();
            }
        }

        private void Begin(string id)
        {
            if (!PieceCatalog.Instance.TryGet(id, out var t) || t?.Prototype == null || t.Info == null) { _failed.Add(id); return; }
            EnsureCamera();
            _cloneId = id;
            _clone = UObject.Instantiate(t.Prototype); // inactive like the prototype; owned at once, so Stop/Finish clean it up
            var go = _clone;
            go.name = "MapEditorThumbnail";
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            go.transform.SetPositionAndRotation(Stage, t.Info.NativeRotation);
            go.transform.localScale = t.Info.NativeScale;
            go.SetActive(true);
            var b = LiveScene.WorldBounds(go);
            if (!b.HasValue) { DestroyClone(); _failed.Add(id); return; }
            var bounds = b.Value;
            float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
            float dist = radius / Mathf.Sin(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            var dir = new Vector3(-0.75f, 0.65f, -1f).normalized;
            _cam.transform.position = bounds.center + dir * dist;
            _cam.transform.LookAt(bounds.center, Vector3.up);
            _cam.nearClipPlane = Mathf.Max(0.05f, dist - radius * 1.5f);
            _cam.farClipPlane = dist + radius * 1.5f;
            _cam.targetTexture = _target;
            _cam.enabled = true;
            _renderFrame = Time.frameCount;
        }

        private void Finish()
        {
            _cam.enabled = false;
            string id = _cloneId;
            DestroyClone();
            if (id == null) return;
            var small = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32) { name = "MapEditorThumb " + id, antiAliasing = 1 };
            small.Create();
            Graphics.Blit(_target, small); // resolves the MSAA target
            _cache[id] = _lru.AddFirst((id, small));
            while (_cache.Count > Capacity) Drop(_lru.Last);
        }

        private void Drop(LinkedListNode<(string id, RenderTexture rt)> node)
        {
            _lru.Remove(node);
            _cache.Remove(node.Value.id);
            var rt = node.Value.rt;
            if (rt) { rt.Release(); UObject.Destroy(rt); }
        }

        private void DestroyClone()
        {
            if (_clone) UObject.Destroy(_clone);
            _clone = null;
            _cloneId = null;
        }

        private void EnsureCamera()
        {
            if (!_target || !_target.IsCreated())
            {
                if (_target) UObject.Destroy(_target);
                _target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32) { name = "MapEditorThumbTarget", antiAliasing = 4 };
                _target.Create();
            }
            if (_cam) return;
            var go = new GameObject("MapEditorThumbnailCamera");
            UObject.DontDestroyOnLoad(go);
            _cam = go.AddComponent<Camera>();
            _cam.enabled = false;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = UiKit.CardPreview;
            _cam.fieldOfView = 30f;
            _cam.allowHDR = false;
            _cam.allowMSAA = true;
            _cam.depth = -100;
            _cam.cullingMask = ~0; // only the clone is inside the clip range far above the level
            UiKit.LogOnce("thumbsOn", $"[Editor] piece thumbnails: rendering lazily, {Size}x{Size}, LRU of {Capacity}", false);
        }

        /// <summary>Stops a pending render (the editor closed or the panel collapsed); the cache stays.</summary>
        public void Stop()
        {
            try
            {
                DestroyClone();
                if (_cam) { _cam.enabled = false; _cam.targetTexture = null; }
            }
            catch { }
            _queue.Clear();
        }

        public void Dispose()
        {
            Stop();
            while (_lru.Last != null) Drop(_lru.Last);
            if (_target) { _target.Release(); UObject.Destroy(_target); }
            if (_cam) UObject.Destroy(_cam.gameObject);
        }
    }
}
