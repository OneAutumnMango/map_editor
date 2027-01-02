using System;
using System.Collections.Generic;
using Game.Levels;
using MapMaker.Building;
using MapMaker.Catalog;
using MapMaker.Format;
using MapMaker.Format.Editing;
using UnityEngine;
using World;
using UObject = UnityEngine.Object;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace MapMaker.Editor
{
    /// <summary>
    /// Live objects for the edited document (spec "Architecture"): one child of <see cref="Root"/> per piece, named
    /// <c>"{index}:{pieceId}"</c>, kept in sync with <see cref="EditSession.Changed"/>. On attach it adopts the built
    /// map root's children (the map is already built) or creates its own root. New pieces are instantiated from the
    /// catalog prototype posed as <see cref="MapBuilder"/> does (rot = map rot × native rotation, scale = map scale ×
    /// native scale), active, without tile registration (that happens at the next rebuild). A piece whose prototype
    /// is missing has a null slot, so indexes always match the document.
    /// </summary>
    public sealed class LiveScene
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly Dictionary<GameObject, string> _surfaces = new Dictionary<GameObject, string>(); // last applied
        // Where each live piece last was, and the places that changed since the flat items were draped.
        private readonly Dictionary<GameObject, Bounds> _bounds = new Dictionary<GameObject, Bounds>();
        private readonly List<Bounds> _changed = new List<Bounds>();
        private EditSession _session;
        private string _surfaceError; // the failure last shown; null after a sync that worked
        private IPieceCatalog _catalog;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Parent of the live pieces; null before <see cref="Attach"/> or once the scene unloaded.</summary>
        public Transform Root { get; private set; }
        /// <summary>True when <see cref="Root"/> is the built map root (<see cref="MapBuilder.LastRoot"/>).</summary>
        public bool Adopted { get; private set; }
        public EditSession Session => _session;
        public int Count => _objects.Count;

        /// <summary>Raised after the live objects were updated for a change (markers and meta changes included).</summary>
        public event Action<EditChange> Synced;

        public LiveScene(IPieceCatalog catalog = null) { _catalog = catalog ?? PieceCatalog.Instance; }

        /// <summary>Live object of piece <paramref name="index"/>, or null (missing prototype, out of range).</summary>
        public GameObject Get(int index) => index >= 0 && index < _objects.Count ? _objects[index] : null;

        /// <summary>Index of the piece <paramref name="go"/> belongs to (it or one of its parents is a live piece), or -1.</summary>
        public int IndexOf(GameObject go)
        {
            if (!go || !Root) return -1;
            var t = go.transform;
            while (t && t.parent != Root) t = t.parent;
            return t ? _objects.IndexOf(t.gameObject) : -1;
        }

        public void Attach(EditSession s, Transform builtRootOrNull)
        {
            Detach();
            _session = s ?? throw new ArgumentNullException(nameof(s));
            var doc = s.Doc;
            _objects.Clear();
            _surfaces.Clear(); // a re-attach after a rebuild: the old objects are gone
            _bounds.Clear();
            _changed.Clear();
            for (int i = 0; i < doc.Pieces.Count; i++) _objects.Add(null);

            if (builtRootOrNull)
            {
                Root = builtRootOrNull;
                Adopted = true;
                foreach (Transform child in Root)
                {
                    int colon = child.name.IndexOf(':');
                    if (colon > 0 && int.TryParse(child.name.Substring(0, colon), out int i) && i >= 0 && i < _objects.Count && !_objects[i])
                        _objects[i] = child.gameObject;
                }
            }
            else
            {
                var go = new GameObject("MapMakerLive");
                var def = LevelDef();
                if (def) USceneManager.MoveGameObjectToScene(go, def.gameObject.scene); // unloads with the level
                Root = go.transform;
                Adopted = false;
            }

            SyncSurfaces();

            int spawned = 0, adopted = 0;
            for (int i = 0; i < _objects.Count; i++)
            {
                if (_objects[i]) { adopted++; continue; }
                _objects[i] = Spawn(i);
                if (_objects[i]) spawned++;
            }
            foreach (var go in _objects) Touch(go);
            DrapeChanged();
            _session.Changed += OnChanged;
            Plugin.Log.LogInfo($"[Editor] live scene: {(Adopted ? "adopted the built map root" : "new root")}, {adopted} adopted, {spawned} spawned, {_objects.Count} pieces");
        }

        /// <summary>Stops following the session. The live objects stay (they are the visible map).</summary>
        public void Detach()
        {
            if (_session != null) _session.Changed -= OnChanged;
            _session = null;
        }

        /// <summary>World AABB of the live object's renderers, or null.</summary>
        public static Bounds? WorldBounds(GameObject go)
        {
            if (!go) return null;
            Bounds? b = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r.gameObject.name == SelectionHighlight.OverlayName) continue; // not the selection overlay
                if (b.HasValue) { var x = b.Value; x.Encapsulate(r.bounds); b = x; }
                else b = r.bounds;
            }
            return b;
        }

        // ------------------------------------------------------------ sync

        /// <summary>
        /// Brings the game's surface list in line with the document's presets and gives them to the pieces that use
        /// them. Also needed when a level rebuild that left the live objects alone has cleared the list.
        /// </summary>
        /// <param name="always">False: only when a copy was created, replaced or removed. New values reach the
        /// pieces by themselves, and a slider drag changes them many times a second.</param>
        internal void SyncSurfaces(bool always = true)
        {
            if (_session == null || !Root) return;
            if (!Adopted && MapBuilder.LastRoot) return; // another map is built and being driven: the list is that map's
            try
            {
                var doc = _session.Doc;
                bool apply = SurfaceRegistry.Sync(doc.Surfaces) || always;
                if (apply && doc.Surfaces != null && doc.Surfaces.Count > 0)
                    for (int i = 0; i < _objects.Count && i < doc.Pieces.Count; i++)
                    {
                        bool Preset(string name) => !string.IsNullOrEmpty(name) && SurfaceRegistry.IsCopy(MapBuilder.FindSurface(name));
                        if (_objects[i] && (Preset(doc.Pieces[i].Surface) || Preset(doc.Pieces[i].EdgeSurface)))
                            ApplySurface(_objects[i], doc.Pieces[i], _catalog.TryGet(doc.Pieces[i].Piece, out var t) ? t : null);
                    }
                _surfaceError = null;
            }
            catch (Exception e)
            {
                LogOnce("presets:" + e.Message, $"[Editor] surface presets not applied (logged once): {e.Message}");
                if (e.Message == _surfaceError) return; // a slider drag would repeat it many times a second
                _surfaceError = e.Message;
                UI.Toast.Show($"Surface presets not applied: {e.Message}", 6);
            }
        }

        private void OnChanged(EditChange c)
        {
            try
            {
                if (!Root) return; // level unloaded
                var doc = _session.Doc;
                switch (c.Kind)
                {
                    case EditChangeKind.Added: // ascending final positions
                        foreach (int i in c.Indexes)
                        {
                            var added = Spawn(i);
                            _objects.Insert(Mathf.Clamp(i, 0, _objects.Count), added);
                            Touch(added);
                        }
                        RenameFrom(Min(c.Indexes));
                        break;
                    case EditChangeKind.Removed: // ascending pre-removal positions
                        for (int n = c.Indexes.Count - 1; n >= 0; n--)
                        {
                            int i = c.Indexes[n];
                            if (i < 0 || i >= _objects.Count) continue;
                            DestroyPiece(_objects[i]);
                            _objects.RemoveAt(i);
                        }
                        RenameFrom(Min(c.Indexes));
                        break;
                    case EditChangeKind.Updated:
                        foreach (int i in c.Indexes)
                            if (i >= 0 && i < _objects.Count && i < doc.Pieces.Count)
                            {
                                ApplyPose(_objects[i], doc.Pieces[i], i, surface: true);
                                Drape.Sync(_objects[i]);
                                Touch(_objects[i]);
                            }
                        break;
                    case EditChangeKind.Reset:
                        Respawn();
                        break;
                    case EditChangeKind.PresetsChanged:
                        SyncSurfaces(always: false);
                        break;
                }
                // Never expected; resync rather than drift. Not on a preset change: when a paste also adds a preset, that
                // comes first and the document already has the pieces whose own change is still to come.
                if (c.Kind != EditChangeKind.PresetsChanged && _objects.Count != doc.Pieces.Count)
                {
                    LogOnce("count", $"[Editor] live scene out of sync ({_objects.Count} objects, {doc.Pieces.Count} pieces): respawning");
                    Respawn();
                }
                DrapeChanged();
            }
            catch (Exception e) { LogOnce("sync", $"[Editor] live scene update failed (logged once): {e}"); }
            try { Synced?.Invoke(c); }
            catch (Exception e) { LogOnce("synced", $"[Editor] live scene Synced handler failed (logged once): {e}"); }
        }

        private static int Min(IReadOnlyList<int> xs) => xs.Count == 0 ? 0 : xs[0];

        private void Respawn()
        {
            foreach (var go in _objects) DestroyPiece(go);
            _objects.Clear();
            for (int i = 0; i < _session.Doc.Pieces.Count; i++)
            {
                _objects.Add(Spawn(i));
                Touch(_objects[i]);
            }
        }

        // Notes where a new or changed piece was and is now.
        private void Touch(GameObject go)
        {
            if (!go) return;
            if (_bounds.TryGetValue(go, out var was)) _changed.Add(was);
            var b = WorldBounds(go);
            if (!b.HasValue) return;
            _changed.Add(b.Value);
            _bounds[go] = b.Value;
        }

        // Only the flat items near a change: a drag changes the document every frame.
        private void DrapeChanged()
        {
            if (_changed.Count == 0) return;
            foreach (var go in _objects)
            {
                if (!Drape.Drapes(go) || !_bounds.TryGetValue(go, out var near)) continue;
                near.Expand(8f); // 4 m each way: more than the drape rays reach
                foreach (var b in _changed)
                    if (near.Intersects(b)) { Drape.Apply(go); break; }
            }
            _changed.Clear();
        }

        private void RenameFrom(int start)
        {
            var doc = _session.Doc;
            for (int i = Mathf.Max(0, start); i < _objects.Count; i++)
                if (_objects[i] && i < doc.Pieces.Count) _objects[i].name = $"{i}:{doc.Pieces[i].Piece}";
        }

        private GameObject Spawn(int i)
        {
            var piece = _session.Doc.Pieces[i];
            if (!_catalog.TryGet(piece.Piece, out var template) || template?.Prototype == null)
            {
                LogOnce("missing:" + piece.Piece, $"[Editor] piece '{piece.Piece}' is not in the catalog; no live object");
                return null;
            }
            try
            {
                var go = UObject.Instantiate(template.Prototype, Root, false); // inactive like the prototype
                go.name = $"{i}:{piece.Piece}";
                ApplyPose(go, piece, i, surface: false);
                go.SetActive(true);
                AssetStyle.Apply(go, piece);
                ApplySurface(go, piece, template);
                _surfaces[go] = SurfaceKey(piece, template);
                return go;
            }
            catch (Exception e)
            {
                LogOnce("spawn:" + piece.Piece, $"[Editor] spawning '{piece.Piece}' failed (logged once per piece): {e}");
                return null;
            }
        }

        private void ApplyPose(GameObject go, PieceRef piece, int i, bool surface)
        {
            if (!go) return;
            if (!_catalog.TryGet(piece.Piece, out var template) || template == null) return;
            var info = template.Info;
            var t = go.transform;
            t.localPosition = HostLevelAdapter.ToVec(piece.Pos);
            t.localRotation = HostLevelAdapter.ToQuat(piece.Rot) * info.NativeRotation;
            t.localScale = Vector3.Scale(HostLevelAdapter.ToVec(piece.Scale), info.NativeScale);
            if (go.activeSelf) AssetStyle.Apply(go, piece); // a new piece: by Spawn, once active
            if (surface)
            {
                // Updated covers moves too: swap materials only when the surface actually changed.
                string s = SurfaceKey(piece, template);
                _surfaces.TryGetValue(go, out var last);
                if (!string.Equals(s, last, StringComparison.Ordinal)) ApplySurface(go, piece, template);
                _surfaces[go] = s;
            }
        }

        // What the piece was last given: a chosen surface also covers the borders, the default of the same name not.
        private static string SurfaceKey(PieceRef piece, PieceTemplate template) =>
            (piece.Surface ?? "") + "|" + (piece.EdgeSurface ?? "") + "|" + (template?.Info?.DefaultSurface ?? "");

        // MapBuilder.ApplySurface without the tile bookkeeping. The surface is set as well as the material: a built
        // piece can still be driven on, and must not keep a preset's copy that has been destroyed.
        private static void ApplySurface(GameObject go, PieceRef piece, PieceTemplate template)
        {
            try
            {
                var tile = go ? go.GetComponent<LevelTileObject>() : null;
                var from = template?.Prototype ? template.Prototype.GetComponent<LevelTileObject>() : null;
                if (tile == null || from == null) return;
                bool chosen = !string.IsNullOrEmpty(piece.Surface);
                var surface = MapBuilder.FindSurface(chosen ? piece.Surface : template.Info.DefaultSurface);
                if (surface && surface.effects?.material == null) surface = null;
                var edge = string.IsNullOrEmpty(piece.EdgeSurface) ? null : MapBuilder.FindSurface(piece.EdgeSurface);
                if (edge && edge.effects?.material == null) edge = null;

                var tiles = tile.GetComponentsInChildren<LevelTileObject>(true);
                var originals = from.GetComponentsInChildren<LevelTileObject>(true);
                for (int i = 0; i < tiles.Length && i < originals.Length; i++)
                {
                    bool root = tiles[i] == tile;
                    if (!root && edge) Paint(tiles[i], edge);
                    else if (surface && (root || chosen)) Paint(tiles[i], surface);
                    else Restore(tiles[i], originals[i]); // back to what the piece came with
                }
            }
            catch (Exception e) { LogOnce("surface", $"[Editor] live surface swap failed (logged once): {e.Message}"); }
        }

        private static void Paint(LevelTileObject tile, Surface surface)
        {
            var material = surface.effects.material; // shared: no instance to free
            foreach (var info in tile.GetComponents<SurfaceInfo>())
            {
                info.surface = surface;
                foreach (var mr in info.GetComponents<MeshRenderer>())
                {
                    var mats = mr.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        if (mats[m] != null && SurfaceManager.IsSwappableMaterial(mats[m])) mats[m] = material;
                    mr.sharedMaterials = mats;
                }
            }
            MapBuilder.SetRoadCombinedSurface(tile, surface);
        }

        private static void Restore(LevelTileObject tile, LevelTileObject original)
        {
            var infos = tile.GetComponents<SurfaceInfo>();
            var were = original.GetComponents<SurfaceInfo>();
            for (int i = 0; i < infos.Length && i < were.Length; i++)
            {
                infos[i].surface = were[i].surface;
                var renderers = infos[i].GetComponents<MeshRenderer>();
                var old = were[i].GetComponents<MeshRenderer>();
                for (int r = 0; r < renderers.Length && r < old.Length; r++) renderers[r].sharedMaterials = old[r].sharedMaterials;
            }
            if (infos.Length > 0 && infos[0].surface) MapBuilder.SetRoadCombinedSurface(tile, infos[0].surface);
        }

        private void DestroyPiece(GameObject go)
        {
            if (!go) return;
            _surfaces.Remove(go);
            if (_bounds.TryGetValue(go, out var was)) { _changed.Add(was); _bounds.Remove(go); }
            try
            {
                // Adopted built pieces are registered in LevelDefinition.tiles: unregister before destroying.
                var def = LevelDef();
                if (def)
                    foreach (var tile in go.GetComponentsInChildren<LevelTileObject>(true)) def.RemoveTile(tile);
            }
            catch (Exception e) { LogOnce("untile", $"[Editor] unregistering tiles failed (logged once): {e.Message}"); }
            go.SetActive(false);
            UObject.Destroy(go);
        }

        internal static LevelDefinition LevelDef()
        {
            try
            {
                var lm = LevelManager.instance;
                if (lm != null && lm.levelDefinition) return lm.levelDefinition;
            }
            catch (Exception e) { LogOnce("lm", $"[Editor] LevelManager.levelDefinition unavailable (logged once): {e.Message}"); }
            return UObject.FindObjectOfType<LevelDefinition>();
        }

        private static void LogOnce(string key, string msg)
        {
            if (Logged.Add(key)) Plugin.Log.LogWarning(msg);
        }
    }
}
