using Obstacles;
using System;
using System.Collections.Generic;
using Game;
using Game.Levels;
using MapMaker.Format;
using Player;
using UnityEngine;
using Utils.Networking;
using World;
using UObject = UnityEngine.Object;
using Pose = MapMaker.Format.Pose;

namespace MapMaker.Building
{
    /// <summary>
    /// Records and overrides the host level data a custom map replaces (see docs/notes/poc-findings.md,
    /// "host data a custom map must override"), and puts it all back on <see cref="Restore"/>.
    ///
    /// Marker conventions (decided here, from the stock level data):
    /// <list type="bullet">
    /// <item><c>start</c> is the time-trial car spawn pose: position = car sphere centre (stock levels put it
    /// 0.65 m above the road), forward = driving direction. The other spawn points and the start-line gate keep
    /// their offsets from the host's time-trial spawn (Snake: spawns 1 m and 3 m to each side, gate 6 m behind).</item>
    /// <item><c>finish</c> is the finish trigger's centre (stock: an upright 10 x 5 x 10 box, so ~1.5-2.5 m above the road).</item>
    /// <item><c>finish</c>, <c>podium</c> and checkpoints replace the object's position and heading; any non-yaw tilt
    /// of the host object (FBX import rotation) is kept.</item>
    /// </list>
    /// </summary>
    public class HostLevelAdapter
    {
        private const float FogToDeathOffset = 3.5f; // PlayerNetworking.FixedUpdate: dies at fogPlane.y - 3.5

        private readonly LevelDefinition _def;

        private struct PoseRecord
        {
            public Transform T;
            public Vector3 Pos;
            public Quaternion Rot;
            public static PoseRecord Of(Transform t) => new PoseRecord { T = t, Pos = t.position, Rot = t.rotation };
            public void Restore() { if (T) T.SetPositionAndRotation(Pos, Rot); }
        }

        private bool _captured, _tilesHidden, _markersApplied, _finishActive, _finishDisarmed;
        private List<LevelTileObject> _hostTiles;
        private List<(GameObject go, bool active)> _hostTileActive;
        private List<(GameObject go, bool active)> _collisionMeshes;
        private PoseRecord? _start, _finish, _end, _fog, _ttSpawn;
        private List<PoseRecord> _spawns;
        private List<(CheckPoint cp, bool active)> _hostCheckpoints;
        private readonly List<GameObject> _createdCheckpoints = new List<GameObject>();
        private RandomPositionPlayerSpawner _spawner;
        // No-trap boxes that follow the start gate and the finish.
        private readonly List<PoseRecord> _startZones = new List<PoseRecord>();
        private readonly List<PoseRecord> _finishZones = new List<PoseRecord>();

        /// <summary>World-space minimum Y of the spawned pieces; set by the builder before <see cref="ApplyMarkers"/>.
        /// Null means no piece bounds are known (the start marker is used instead).</summary>
        public float? LowestPieceY;

        /// <summary>Non-fatal problems found while applying (copied into the build report).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public HostLevelAdapter(LevelDefinition def)
        {
            _def = def ? def : throw new ArgumentNullException(nameof(def));
        }

        /// <summary>The host's own start height (the death plane's reference without pieces or a start marker).</summary>
        public float? HostStartY => _ttSpawn?.Pos.y ?? _start?.Pos.y;

        public void Capture()
        {
            if (_captured) return;
            _hostTiles = new List<LevelTileObject>(_def.tiles ?? new List<LevelTileObject>());
            _hostTileActive = new List<(GameObject, bool)>();
            foreach (var t in _hostTiles) if (t) _hostTileActive.Add((t.gameObject, t.gameObject.activeSelf));

            _collisionMeshes = new List<(GameObject, bool)>();
            foreach (var root in _def.gameObject.scene.GetRootGameObjects())
                if (root.name == "CollisionMesh") _collisionMeshes.Add((root, root.activeSelf));

            if (_def.startLine) _start = PoseRecord.Of(_def.startLine.transform);
            if (_def.finishLine)
            {
                _finish = PoseRecord.Of(_def.finishLine.transform);
                _finishActive = _def.finishLine.gameObject.activeSelf;
            }
            if (_def.endGamePlatform) _end = PoseRecord.Of(_def.endGamePlatform.transform);
            if (_def.fogPlane) _fog = PoseRecord.Of(_def.fogPlane.transform);

            _hostCheckpoints = new List<(CheckPoint, bool)>();
            foreach (var cp in _def.checkpoints) if (cp) _hostCheckpoints.Add((cp, cp.gameObject.activeSelf));

            // Same lookup as GameManager.Spawner (FindObjectOfType), limited to the level's scene.
            _spawner = null;
            foreach (var root in _def.gameObject.scene.GetRootGameObjects())
                if (_spawner == null) _spawner = root.GetComponentInChildren<RandomPositionPlayerSpawner>(true);
            _spawns = new List<PoseRecord>();
            if (_spawner != null)
            {
                for (int i = 0; i < _spawner.SpawnCount; i++)
                {
                    var t = _spawner.GetSpawnPoint(i);
                    if (t) _spawns.Add(PoseRecord.Of(t));
                }
                var tt = _spawner.GetSpawnPointTimeTrial();
                if (tt) _ttSpawn = PoseRecord.Of(tt);
            }

            CaptureZones();

            _captured = true;
            Plugin.Log.LogInfo($"Host '{_def.gameObject.scene.name}' captured: {_hostTiles.Count} tiles, {_collisionMeshes.Count} CollisionMesh, " +
                               $"{_hostCheckpoints.Count} checkpoints, {_spawns.Count} spawn points, timeTrialSpawn={(_ttSpawn.HasValue ? V(_ttSpawn.Value.Pos) : "none")}, " +
                               $"start={(_start.HasValue ? V(_start.Value.Pos) : "none")}, finish={(_finish.HasValue ? V(_finish.Value.Pos) : "none")}, " +
                               $"fogY={(_fog.HasValue ? _fog.Value.Pos.y.ToString("F2") : "none")}");
        }

        // The host's no-trap boxes are level objects of their own, not parts of the start and finish gates: the ones
        // near the host's start or finish are remembered, to be carried along with it.
        private void CaptureZones()
        {
            _startZones.Clear();
            _finishZones.Clear();
            ObstacleLevelDefinition zones = null;
            foreach (var root in _def.gameObject.scene.GetRootGameObjects())
                if (zones == null) zones = root.GetComponentInChildren<ObstacleLevelDefinition>(true);
            if (zones == null || zones.forbiddenObstacleZones == null) return;
            foreach (var box in zones.forbiddenObstacleZones)
            {
                if (!box) continue;
                var t = box.transform;
                var centre = t.TransformPoint(box.center);
                float toFinish = _finish.HasValue ? Vector3.Distance(centre, _finish.Value.Pos) : float.MaxValue;
                float toStart = _start.HasValue ? Vector3.Distance(centre, _start.Value.Pos) : float.MaxValue;
                bool gatePart = (_finish.HasValue && t.IsChildOf(_finish.Value.T)) || (_start.HasValue && t.IsChildOf(_start.Value.T));
                bool atFinish = !gatePart && toFinish < toStart && toFinish < 30f;
                bool atStart = !gatePart && toStart <= toFinish && toStart < 30f;
                if (atStart) _startZones.Add(PoseRecord.Of(t));
                if (atFinish) _finishZones.Add(PoseRecord.Of(t));
                Plugin.Log.LogInfo($"No-trap zone '{t.name}': {toStart:F1} m from start, {toFinish:F1} m from finish" +
                                   (gatePart ? " (part of a gate)" : atStart ? " (follows the start)" : atFinish ? " (follows the finish)" : ""));
            }
        }

        // Same offset and turn from the gate as in the host level.
        private static void MoveZones(List<PoseRecord> zones, PoseRecord? gate)
        {
            if (!gate.HasValue || !gate.Value.T) return;
            var g = gate.Value;
            var turn = g.T.rotation * Quaternion.Inverse(g.Rot);
            foreach (var z in zones)
                if (z.T) z.T.SetPositionAndRotation(g.T.position + turn * (z.Pos - g.Pos), turn * z.Rot);
        }

        public void HideHostTiles()
        {
            RequireCaptured();
            if (_tilesHidden) return;
            _tilesHidden = true;
            foreach (var (go, _) in _hostTileActive) if (go) go.SetActive(false);
            foreach (var (go, _) in _collisionMeshes) if (go) go.SetActive(false);
            _def.ClearTiles();
            Plugin.Log.LogInfo($"Host tiles hidden: {_hostTileActive.Count}; CollisionMesh hidden: {_collisionMeshes.Count}");
        }

        /// <param name="allowIncomplete">Editor builds: a missing start leaves the host's start and spawns in place;
        /// a missing finish leaves the host finish where it is, but inactive.</param>
        public void ApplyMarkers(Markers m, float deathDepth, bool allowIncomplete = false)
        {
            RequireCaptured();
            if (m == null) throw new ArgumentNullException(nameof(m));
            if (!allowIncomplete && (m.Start == null || m.Finish == null)) throw new ArgumentException("Start and finish markers are required.");
            _markersApplied = true;
            ArmFinish();

            // --- Start: time-trial spawn = marker; spawn points and start gate keep their offset from it ---
            // Without a start marker (incomplete builds) the host's own spawn pose is the reference and nothing moves.
            var startPos = m.Start != null ? ToVec(m.Start.Pos) : _ttSpawn?.Pos ?? _start?.Pos ?? Vector3.zero;
            var startRot = m.Start != null ? ToQuat(m.Start.Rot) : _ttSpawn?.Rot ?? _start?.Rot ?? Quaternion.identity;
            if (m.Start != null)
            {
                if (_ttSpawn.HasValue)
                {
                    var frameInv = Quaternion.Inverse(_ttSpawn.Value.Rot);
                    var framePos = _ttSpawn.Value.Pos;
                    Vector3 MapPos(Vector3 p) => startPos + startRot * (frameInv * (p - framePos));
                    Quaternion MapRot(Quaternion r) => startRot * (frameInv * r);

                    if (_start.HasValue)
                        _start.Value.T.SetPositionAndRotation(MapPos(_start.Value.Pos), MapRot(_start.Value.Rot));
                    // Compute every new pose from the captured originals first: a transform may be listed twice
                    // (time-trial spawn inside the spawn list) or be a parent of another.
                    var targets = new List<(Transform t, Vector3 p, Quaternion r)>();
                    foreach (var s in _spawns) targets.Add((s.T, MapPos(s.Pos), MapRot(s.Rot)));
                    targets.Add((_ttSpawn.Value.T, startPos, startRot));
                    foreach (var (t, p, r) in targets) if (t) t.SetPositionAndRotation(p, r);
                }
                else
                {
                    Warn("Host has no spawn points; players will spawn at the host's original start.");
                    if (_start.HasValue) _start.Value.T.SetPositionAndRotation(startPos, startRot * HeadingFree(_start.Value.Rot));
                }
                MoveZones(_startZones, _start);
            }

            // --- Finish / podium ---
            if (!_finish.HasValue) Warn("Host has no finish line.");
            else if (m.Finish != null)
            {
                _finish.Value.T.SetPositionAndRotation(ToVec(m.Finish.Pos), ToQuat(m.Finish.Rot) * HeadingFree(_finish.Value.Rot));
                MoveZones(_finishZones, _finish);
            }
            else _def.finishLine.gameObject.SetActive(false);
            if (m.Podium != null && _end.HasValue)
                _end.Value.T.SetPositionAndRotation(ToVec(m.Podium.Pos), ToQuat(m.Podium.Rot) * HeadingFree(_end.Value.Rot));

            // --- Checkpoints: remove the host's, clone one of them for each map checkpoint ---
            CheckPoint template = null;
            foreach (var (cp, _) in _hostCheckpoints) if (template == null && cp) template = cp;
            _def.checkpoints.Clear();
            foreach (var (cp, _) in _hostCheckpoints) if (cp) cp.gameObject.SetActive(false);
            var cps = m.Checkpoints ?? new List<Pose>();
            if (cps.Count > 0 && template == null)
                Warn($"Host has no checkpoint to clone; {cps.Count} map checkpoint(s) skipped.");
            else
                for (int i = 0; i < cps.Count; i++)
                {
                    var go = UObject.Instantiate(template.gameObject, template.transform.parent);
                    go.name = "MapMakerCheckpoint_" + i;
                    go.transform.SetPositionAndRotation(ToVec(cps[i].Pos), ToQuat(cps[i].Rot) * HeadingFree(template.transform.rotation));
                    var cp = go.GetComponent<CheckPoint>();
                    cp.index = i;
                    go.SetActive(true);
                    _def.checkpoints.Add(cp);
                    _createdCheckpoints.Add(go);
                }
            ClearOwnerCheckpoints();

            // --- Death plane via fogPlane (PlayerNetworking.FixedUpdate kills below fogPlane.y - 3.5) ---
            if (Mathf.Abs(deathDepth) < DeathPlane.MinDepth)
                Warn($"deathDepth {deathDepth} is shallower than {DeathPlane.MinDepth} m; using {DeathPlane.MinDepth} m.");
            float deathY = DeathPlane.Height(LowestPieceY, startPos.y, deathDepth);
            string fogMsg = "none";
            if (_fog.HasValue)
            {
                var t = _fog.Value.T;
                var p = _fog.Value.Pos;
                t.position = new Vector3(p.x, deathY + FogToDeathOffset, p.z);
                fogMsg = $"{p.y:F2} -> {t.position.y:F2}";
            }
            else Warn("Host has no fogPlane; death plane not moved.");

            Plugin.Log.LogInfo($"Markers applied: start={V(startPos)} fwd={V(startRot * Vector3.forward)} " +
                               $"startLine={(_start.HasValue && _start.Value.T ? V(_start.Value.T.position) : "none")} " +
                               $"finish={(_finish.HasValue && _finish.Value.T ? V(_finish.Value.T.position) : "none")} " +
                               $"podium={(m.Podium != null && _end.HasValue && _end.Value.T ? V(_end.Value.T.position) : "unchanged")} " +
                               $"checkpoints={_def.checkpoints.Count} [{string.Join(", ", _def.checkpoints.ConvertAll(c => V(c.transform.position)))}] " +
                               $"spawns={_spawns.Count} [{string.Join(", ", _spawns.ConvertAll(s => s.T ? V(s.T.position) : "?"))}] " +
                               $"timeTrialSpawn={(_ttSpawn.HasValue && _ttSpawn.Value.T ? V(_ttSpawn.Value.T.position) : "none")}");
            Plugin.Log.LogInfo($"Death plane: lowest piece y={(LowestPieceY.HasValue ? LowestPieceY.Value.ToString("F2") : "n/a (start used)")}, " +
                               $"depth={Mathf.Max(Mathf.Abs(deathDepth), DeathPlane.MinDepth):F1}, death y={deathY:F2}, fogPlane y {fogMsg}");
            if (allowIncomplete)
                Plugin.Log.LogInfo($"Markers applied (incomplete: start {(m.Start == null ? "kept" : "set")}, finish {(m.Finish == null ? "hidden" : "set")})");
        }

        /// <summary>
        /// Editor preview: moves only the start-line gate to where <see cref="ApplyMarkers"/> would put it for a start
        /// marker at <paramref name="pos"/> / <paramref name="rot"/> (spawn points wait for the next build).
        /// </summary>
        public void PreviewStart(Vector3 pos, Quaternion rot)
        {
            if (!_captured || !_start.HasValue || !_start.Value.T) return;
            Vector3 p; Quaternion r;
            if (_ttSpawn.HasValue)
            {
                var frameInv = Quaternion.Inverse(_ttSpawn.Value.Rot);
                p = pos + rot * (frameInv * (_start.Value.Pos - _ttSpawn.Value.Pos));
                r = rot * (frameInv * _start.Value.Rot);
            }
            else { p = pos; r = rot * HeadingFree(_start.Value.Rot); }
            var t = _start.Value.T;
            if ((t.position - p).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, r) > 0.01f) { t.SetPositionAndRotation(p, r); _markersApplied = true; }
            MoveZones(_startZones, _start);
        }

        /// <summary>Editor preview: the finish structure at a finish marker at <paramref name="pos"/> / <paramref name="rot"/>, shown.</summary>
        public void PreviewFinish(Vector3 pos, Quaternion rot)
        {
            if (!_captured || !_finish.HasValue || !_finish.Value.T) return;
            var t = _finish.Value.T;
            var r = rot * HeadingFree(_finish.Value.Rot);
            if ((t.position - pos).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, r) > 0.01f) { t.SetPositionAndRotation(pos, r); _markersApplied = true; }
            if (!t.gameObject.activeSelf) { t.gameObject.SetActive(true); _markersApplied = true; }
            MoveZones(_finishZones, _finish);
            // Disarmed while previewed, so dragging it over the parked car can't finish a race; armed again by the
            // next ApplyMarkers or Restore.
            if (_def.finishLine && _def.finishLine.enabled) { _def.finishLine.enabled = false; _finishDisarmed = true; }
        }

        /// <summary>Editor preview: the end-game platform at a podium marker.</summary>
        public void PreviewPodium(Vector3 pos, Quaternion rot)
        {
            if (!_captured || !_end.HasValue || !_end.Value.T) return;
            var t = _end.Value.T;
            var r = rot * HeadingFree(_end.Value.Rot);
            if ((t.position - pos).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, r) > 0.01f) { t.SetPositionAndRotation(pos, r); _markersApplied = true; }
        }

        /// <summary>Takes back <see cref="PreviewFinish"/> for a map without a finish marker: hidden at the host's pose, as built.</summary>
        public void UnpreviewFinish()
        {
            if (!_captured || !_finish.HasValue || !_finish.Value.T) return;
            var t = _finish.Value.T;
            if (!t.gameObject.activeSelf && !_finishDisarmed) return;
            _finish.Value.Restore();
            foreach (var z in _finishZones) z.Restore();
            t.gameObject.SetActive(false);
            ArmFinish();
            _markersApplied = true;
        }

        /// <summary>Takes back <see cref="PreviewPodium"/> for a map without a podium marker.</summary>
        public void UnpreviewPodium()
        {
            if (_captured) _end?.Restore();
        }

        private void ArmFinish()
        {
            if (_finishDisarmed && _def && _def.finishLine) _def.finishLine.enabled = true;
            _finishDisarmed = false;
        }

        /// <summary>Undoes <see cref="HideHostTiles"/> and <see cref="ApplyMarkers"/>. Safe to call more than once
        /// and after the level scene started unloading (destroyed objects are skipped).</summary>
        public void Restore()
        {
            if (!_captured) return;
            ArmFinish();
            if (_markersApplied)
            {
                _markersApplied = false;
                foreach (var go in _createdCheckpoints) if (go) { go.SetActive(false); UObject.Destroy(go); }
                _createdCheckpoints.Clear();
                if (_def)
                {
                    _def.checkpoints.Clear();
                    foreach (var (cp, active) in _hostCheckpoints)
                        if (cp) { cp.gameObject.SetActive(active); _def.checkpoints.Add(cp); }
                }
                _start?.Restore();
                _finish?.Restore();
                foreach (var z in _startZones) z.Restore();
                foreach (var z in _finishZones) z.Restore();
                if (_finish.HasValue && _finish.Value.T) _finish.Value.T.gameObject.SetActive(_finishActive);
                _end?.Restore();
                _fog?.Restore();
                foreach (var s in _spawns) s.Restore();
                _ttSpawn?.Restore();
                ClearOwnerCheckpoints();
            }
            if (_tilesHidden)
            {
                _tilesHidden = false;
                foreach (var (go, active) in _hostTileActive) if (go) go.SetActive(active);
                foreach (var (go, active) in _collisionMeshes) if (go) go.SetActive(active);
                if (_def)
                {
                    _def.ClearTiles();
                    foreach (var t in _hostTiles) if (t) _def.AddTile(t);
                }
            }
            Plugin.Log.LogInfo("Host level restored to stock");
        }

        private void RequireCaptured()
        {
            if (!_captured) throw new InvalidOperationException("HostLevelAdapter.Capture() must be called first.");
        }

        private void Warn(string msg)
        {
            Warnings.Add(msg);
            Plugin.Log.LogWarning(msg);
        }

        // Mirrors LevelDefinition.RegisterCheckPoint: owners resize their passed-checkpoint list.
        private static void ClearOwnerCheckpoints()
        {
            var players = GameManager.Players;
            if (players == null) return;
            foreach (PlayerData p in players)
                if (p && p.IsOwner) p.ClearCheckpoints();
        }

        /// <summary>The part of <paramref name="r"/> left after removing its heading (yaw of its horizontal forward).</summary>
        private static Quaternion HeadingFree(Quaternion r)
        {
            var f = r * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-6f) return r; // forward is vertical: no heading to remove
            return Quaternion.Inverse(Quaternion.LookRotation(f.normalized, Vector3.up)) * r;
        }

        internal static Vector3 ToVec(float[] a) => new Vector3(a[0], a[1], a[2]);

        internal static Quaternion ToQuat(float[] a)
        {
            var q = new Quaternion(a[0], a[1], a[2], a[3]);
            float n = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return n < 1e-6f ? Quaternion.identity : new Quaternion(q.x / n, q.y / n, q.z / n, q.w / n);
        }

        internal static string V(Vector3 v) => $"({v.x:F2}, {v.y:F2}, {v.z:F2})";
    }
}
