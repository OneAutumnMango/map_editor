using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Levels;
using MapEditor.Catalog;
using MapEditor.Editor;
using MapEditor.Format;
using Obstacles;
using Unity.Netcode;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace MapEditor.Building
{
    /// <summary>
    /// The real obstacles of a built map. The server spawns them on top of the proxies (the game's in-scene obstacle
    /// path, <c>ObstacleDescription.Spawn(..., inScene: true)</c>) and Netcode replicates them; every peer hides the
    /// proxies. While the editor is Editing there are no real obstacles, only proxies. Log lines are prefixed
    /// <c>[Traps]</c>.
    /// </summary>
    public static class ObstacleSpawner
    {
        private const string Tag = "[Traps] ";

        // Keyed by piece index, for the root in _root.
        private static readonly Dictionary<int, Obstacle> Spawned = new Dictionary<int, Obstacle>();
        private static Transform _root;
        private static Coroutine _pending; // server: waiting for the clients to load; client: waiting to report

        private static bool Editing => EditorController.Instance && EditorController.Instance.Mode == EditorMode.Editing;

        /// <summary>
        /// After a successful <c>LevelManager.InitLevel</c> with a built map. The server spawns once every player has
        /// loaded the level: an obstacle spawned earlier would arrive in a remote client's old scene and be destroyed
        /// by its scene load. <paramref name="onSpawned"/> gets the number of failures.
        /// </summary>
        public static void OnLevelReady(MapDocument doc, Transform root, Action<int> onSpawned)
        {
            StopPending();
            if (Editing || doc == null || !root || !doc.Pieces.Any(p => ObstacleCatalog.TryGetDescription(p.Piece, out _))) return;
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            ShowProxies(false);
            if (!nm.IsServer) _pending = Plugin.Instance.StartCoroutine(ClientReport(doc, root));
            else if (RemoteStillLoading(nm)) _pending = Plugin.Instance.StartCoroutine(SpawnWhenLoaded(doc, root, onSpawned));
            else onSpawned?.Invoke(SpawnAll(doc, root));
        }

        /// <summary>
        /// Between rounds: spawns again what the game deleted. Skipped while the first spawn still waits for the
        /// other players.
        /// </summary>
        public static void RespawnMissing(MapDocument doc, GameObject root)
        {
            if (Editing || doc == null || !root || !doc.Pieces.Any(p => ObstacleCatalog.TryGetDescription(p.Piece, out _))) return;
            if (_pending != null)
            {
                Plugin.Log.LogInfo(Tag + "round reset while the spawn is still waiting: nothing to respawn yet");
                return;
            }
            Plugin.Log.LogInfo(Tag + "round reset: respawning missing obstacles");
            SpawnAll(doc, root.transform);
        }

        /// <summary>
        /// Server only. Spawns every obstacle piece of <paramref name="doc"/> that has no live obstacle, at its proxy
        /// under <paramref name="root"/>, and hides the proxy. Returns the number that failed.
        /// </summary>
        public static int SpawnAll(MapDocument doc, Transform root)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || doc == null || !root) return 0;
            if (_root != root)
            {
                DespawnAll();
                _root = root;
            }

            var proxies = Proxies(root).ToDictionary(p => p.index, p => p.go);
            var fresh = new List<(int index, Obstacle obstacle)>();
            int failed = 0, kept = 0, total = 0;
            for (int i = 0; i < doc.Pieces.Count; i++)
            {
                var piece = doc.Pieces[i];
                if (!ObstacleCatalog.TryGetDescription(piece.Piece, out var description)) continue;
                total++;
                proxies.TryGetValue(i, out var proxy);
                if (proxy) proxy.SetActive(false);
                if (Spawned.TryGetValue(i, out var old) && old && old.NetworkObject.IsSpawned) { kept++; continue; }

                var before = new HashSet<Obstacle>(ObstacleManager.AllObstacles);
                try
                {
                    if (!proxy) throw new InvalidOperationException("its proxy is not under the map root");
                    if (GameManager.Players.Count == 0) throw new InvalidOperationException("no player to own it");
                    var t = proxy.transform;
                    var obstacle = description.Spawn(GameManager.Players[0], t.position, t.rotation,
                                                     HostLevelAdapter.ToVec(piece.Scale), inScene: true);
                    Spawned[i] = obstacle;
                    fresh.Add((i, obstacle));
                    Plugin.Log.LogInfo(Tag + $"spawned [{i}] {piece.Piece} pos={HostLevelAdapter.V(obstacle.transform.position)} netId={obstacle.NetworkObjectId}");
                    ApplySurface(obstacle, piece.Surface, i);
                }
                catch (Exception e)
                {
                    failed++;
                    Plugin.Log.LogError(Tag + $"spawning [{i}] {piece.Piece} failed: {e}");
                    DestroyLeftovers(before);
                }
            }
            Plugin.Log.LogInfo(Tag + $"spawn done: {fresh.Count} spawned, {kept} kept, {failed} failed, {total} obstacle pieces");
            if (fresh.Count > 0) Plugin.Instance.StartCoroutine(Verify(fresh));
            return failed;
        }

        /// <summary>Despawns everything this class spawned (server) and cancels a pending spawn.</summary>
        public static void DespawnAll()
        {
            StopPending();
            int count = 0;
            var nm = NetworkManager.Singleton;
            foreach (var obstacle in Spawned.Values)
            {
                // Null once the game removed it (scene unload, ObstacleManager.CleanUp).
                if (!obstacle || nm == null || !nm.IsServer || !obstacle.NetworkObject.IsSpawned) continue;
                try
                {
                    // ObstacleManager files it by position: a moved rigidbody would leave a destroyed entry behind.
                    try { obstacle.ResetToPlacingTransformation(); }
                    catch (Exception e) { Plugin.Log.LogWarning(Tag + $"resetting '{obstacle.name}' before despawn failed: {e.Message}"); }
                    ObstacleManager.Delete(obstacle);
                    count++;
                }
                catch (Exception e) { Plugin.Log.LogError(Tag + $"despawning '{obstacle.name}' failed: {e}"); }
            }
            if (Spawned.Count > 0) Plugin.Log.LogInfo(Tag + $"despawned {count} of {Spawned.Count} obstacles");
            Spawned.Clear();
            _root = null;
        }

        /// <summary>Shows or hides the obstacle proxies of the built map.</summary>
        public static void ShowProxies(bool show)
        {
            var root = MapBuilder.LastRoot;
            if (!root) return;
            int n = 0;
            foreach (var (_, go) in Proxies(root.transform)) { go.SetActive(show); n++; }
            Plugin.Log.LogInfo(Tag + $"{n} proxies {(show ? "shown" : "hidden")}");
        }

        // MapBuilder names the children "{index}:{pieceId}".
        private static IEnumerable<(int index, GameObject go)> Proxies(Transform root)
        {
            foreach (Transform child in root)
            {
                int colon = child.name.IndexOf(':');
                if (colon > 0 && int.TryParse(child.name.Substring(0, colon), out int i) &&
                    ObstacleCatalog.TryGetDescription(child.name.Substring(colon + 1), out _))
                    yield return (i, child.gameObject);
            }
        }

        private static void ApplySurface(Obstacle obstacle, string name, int index)
        {
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                var surface = MapBuilder.FindSurface(name);
                if (!surface || surface.effects?.material == null)
                    Plugin.Log.LogWarning(Tag + $"[{index}]: surface '{name}' not found; keeping the obstacle's own");
                else if (!obstacle.canBeSurfaceSwapped || !obstacle.HasSurfaceInfo)
                    Plugin.Log.LogWarning(Tag + $"[{index}]: surface '{name}' ignored (the obstacle has no swappable surface)");
                else
                    ObstacleManager.SwapSurface(obstacle, surface);
            }
            catch (Exception e) { Plugin.Log.LogError(Tag + $"[{index}]: surface '{name}' failed: {e}"); }
        }

        // A Spawn that threw half way has already registered its instance (OnEnable); the game would keep resetting it.
        private static void DestroyLeftovers(HashSet<Obstacle> before)
        {
            foreach (var o in ObstacleManager.AllObstacles.Where(o => o && !before.Contains(o)).ToList())
            {
                try
                {
                    if (o.NetworkObject && o.NetworkObject.IsSpawned) ObstacleManager.Delete(o);
                    else
                    {
                        ObstacleManager.Unregister(o, currentOnly: false);
                        UObject.Destroy(o.gameObject);
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning(Tag + "removing a half-spawned obstacle failed: " + e.Message); }
            }
        }

        private static bool RemoteStillLoading(NetworkManager nm) =>
            nm.ConnectedClientsIds.Any(id => id != nm.LocalClientId) &&
            GameManager.Players.Any(p => p && !p.loadedMap.Value);

        // The game itself waits for the same flags, with no timeout, before the race can start.
        private static IEnumerator SpawnWhenLoaded(MapDocument doc, Transform root, Action<int> onSpawned)
        {
            float start = Time.realtimeSinceStartup;
            Plugin.Log.LogInfo(Tag + "waiting for the other players to load before spawning");
            while (root && NetworkManager.Singleton != null && RemoteStillLoading(NetworkManager.Singleton))
                yield return null;
            _pending = null;
            if (!root) yield break;
            Plugin.Log.LogInfo(Tag + $"players loaded after {Time.realtimeSinceStartup - start:0.0} s");
            try { onSpawned?.Invoke(SpawnAll(doc, root)); }
            catch (Exception e) { Plugin.Log.LogError(Tag + "delayed spawn failed: " + e); }
        }

        // Placement (and so checkpoint registration) happens in an RPC that may land a frame or more later.
        private static IEnumerator Verify(List<(int index, Obstacle obstacle)> fresh)
        {
            yield return new WaitForSecondsRealtime(1f);
            var def = LevelManager.instance ? LevelManager.instance.levelDefinition : null;
            if (!def) yield break;
            int placed = 0, alive = 0;
            foreach (var (index, obstacle) in fresh)
            {
                if (!obstacle) continue;
                alive++;
                if (obstacle.state == Obstacle.ObstacleState.Placed) placed++;
                else Plugin.Log.LogWarning(Tag + $"[{index}] is not placed (state {obstacle.state})");
                if (!(obstacle is ObstacleCheckpoint cp)) continue;
                int n = def.checkpoints.IndexOf(cp.checkPoint);
                if (n >= 0) Plugin.Log.LogInfo(Tag + $"checkpoint [{index}] registered as n°{n}");
                else Plugin.Log.LogError(Tag + $"checkpoint [{index}] did NOT register");
            }
            Plugin.Log.LogInfo(Tag + $"{placed} of {alive} placed; the level has {def.checkpoints.Count} checkpoint(s), {def.speedCameras.Count} speed camera(s)");
        }

        // A client spawns nothing: report what the host's spawn produced here.
        private static IEnumerator ClientReport(MapDocument doc, Transform root)
        {
            int pieces = 0, checkpoints = 0;
            foreach (var p in doc.Pieces)
            {
                if (!ObstacleCatalog.TryGetDescription(p.Piece, out var d)) continue;
                pieces++;
                if (d.prefab is ObstacleCheckpoint) checkpoints++;
            }
            float until = Time.realtimeSinceStartup + 30f;
            LevelDefinition def = null;
            while (root && Time.realtimeSinceStartup < until)
            {
                yield return new WaitForSecondsRealtime(1f);
                def = LevelManager.instance ? LevelManager.instance.levelDefinition : null;
                if (def && ObstacleManager.AllObstacles.Count(o => o) >= pieces && def.checkpoints.Count >= checkpoints) break;
            }
            _pending = null;
            if (!root || !def) yield break;
            Plugin.Log.LogInfo(Tag + $"client: {ObstacleManager.AllObstacles.Count(o => o)} obstacles present (map has {pieces}), " +
                               $"{def.checkpoints.Count} of {checkpoints} checkpoint(s) registered");
        }

        private static void StopPending()
        {
            if (_pending != null && Plugin.Instance) Plugin.Instance.StopCoroutine(_pending);
            _pending = null;
        }
    }
}
