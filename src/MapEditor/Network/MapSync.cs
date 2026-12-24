using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Game;
using Game.Levels;
using MapEditor.Discovery;
using MapEditor.Format;
using MapEditor.Format.Sync;
using MapEditor.Patches;
using Player;
using Unity.Netcode;
using UnityEngine;

namespace MapEditor.Network
{
    /// <summary>
    /// Online map sync (docs/specs/2026-12-24-online-sync-addendum.md). The host's ActiveMap decides the map for
    /// everyone; a client uses a local copy with the same id and SHA-256, or receives the file from the host.
    ///
    /// Lifecycle: <see cref="Update"/> (called by the plugin every frame) subscribes to the current NetworkManager's
    /// start/stop events. Handlers are registered when a server or client starts and unregistered when it stops,
    /// so nothing is registered at the main menu. Every log line starts with "[MapSync]".
    ///
    /// Race timing: <c>SceneManager.LoadLevel</c>'s scene-loaded callback sets each local player's
    /// <c>PlayerData.loadedMap</c> (owner-written NetworkVariable) to true and then calls
    /// <c>LevelManager.InitLevel</c>. The server stays in <c>GameState.WaitingForMapLoaded</c>, polling
    /// <c>GameManager.CheckIfPlayersLoadedMap</c> every FixedUpdate (no timeout), until every player's flag is
    /// true; only then does it spawn players. So a client whose transfer is still running skips the original
    /// InitLevel, sets its flag back to false in the same frame (before Netcode's tick sends it), waits up to
    /// 10 s, runs InitLevel (with the map build) and then sets the flag true: see <see cref="HoldInitLevel"/>.
    /// </summary>
    public static class MapSync
    {
        private const string Tag = "[MapSync] ";
        private const int ChunksPerFramePerTransfer = 2;
        private const float HostAckTimeoutSeconds = 60f;

        private static NetworkManager _subscribedNm;
        private static CustomMessagingManager _registeredOn;

        // Host state.
        private static AnnounceMessage _hostAnnounce = new AnnounceMessage();
        private static readonly HostTransferScheduler Scheduler = new HostTransferScheduler();
        private static readonly Dictionary<ulong, float> AllSentAt = new Dictionary<ulong, float>();

        // Client state.
        private enum ClientState { NoAnnounce, Stock, Resolved, Fetching, Failed }
        private static ClientState _clientState = ClientState.NoAnnounce;
        private static AnnounceMessage _clientAnnounce;
        private static MapDocument _clientDoc;
        private static TransferAssembler _assembler;
        private static float _lastChunkAt;
        private static int _lastLoggedQuarter;
        private static bool _holding;

        /// <summary>True while the named message handlers are registered (a server or client is running).</summary>
        public static bool HandlersRegistered => _registeredOn != null;

        /// <summary>Connected (or connecting) as a client of someone else's host.</summary>
        public static bool IsClientSession
        {
            get
            {
                var nm = NetworkManager.Singleton;
                return nm != null && nm.IsListening && nm.IsClient && !nm.IsServer;
            }
        }

        /// <summary>Running as host / server (solo and local play included: they host on the local transport).</summary>
        public static bool IsHostSession
        {
            get
            {
                var nm = NetworkManager.Singleton;
                return nm != null && nm.IsListening && nm.IsServer;
            }
        }

        /// <summary>Client: the host's map, once a verified local or received copy is ready; otherwise null (stock).</summary>
        public static MapDocument ClientMap => _clientState == ClientState.Resolved ? _clientDoc : null;

        /// <summary>Client: a short description of what the host announced and where it stands, for log lines.</summary>
        public static string ClientStatus
        {
            get
            {
                switch (_clientState)
                {
                    case ClientState.NoAnnounce: return "no announce from the host (host without the mod?)";
                    case ClientState.Stock: return "host plays stock";
                    case ClientState.Resolved: return $"host map {_clientAnnounce} ready";
                    case ClientState.Fetching: return $"host map {_clientAnnounce} still transferring ({_assembler?.ReceivedChunks}/{_assembler?.ChunkCount} chunks)";
                    default: return $"host map {_clientAnnounce} unavailable (transfer or validation failed)";
                }
            }
        }

        // ---------------------------------------------------------------- lifecycle

        public static void Update()
        {
            var nm = NetworkManager.Singleton;
            if (!ReferenceEquals(nm, _subscribedNm))
            {
                Unsubscribe();
                if (nm != null) Subscribe(nm);
            }

            // Safety net for an event missed (e.g. a session already running when we subscribed).
            bool listening = nm != null && nm.IsListening && !nm.ShutdownInProgress && nm.CustomMessagingManager != null;
            if (listening && !ReferenceEquals(_registeredOn, nm.CustomMessagingManager)) Register(nm, "session running");
            else if (!listening && _registeredOn != null) Unregister("network stopped");

            if (_registeredOn == null) return;
            if (nm.IsServer) PumpHost(nm);
            else PumpClient(nm);
        }

        private static void Subscribe(NetworkManager nm)
        {
            _subscribedNm = nm;
            nm.OnServerStarted += OnServerStarted;
            nm.OnClientStarted += OnClientStarted;
            nm.OnServerStopped += OnStopped;
            nm.OnClientStopped += OnStopped;
            nm.OnClientConnectedCallback += OnClientConnected;
            nm.OnClientDisconnectCallback += OnClientDisconnected;
            Plugin.Log.LogInfo(Tag + "watching the NetworkManager; handlers register when a session starts");
        }

        private static void Unsubscribe()
        {
            var nm = _subscribedNm;
            _subscribedNm = null;
            if (_registeredOn != null) Unregister("NetworkManager replaced");
            if (ReferenceEquals(nm, null)) return;
            try
            {
                nm.OnServerStarted -= OnServerStarted;
                nm.OnClientStarted -= OnClientStarted;
                nm.OnServerStopped -= OnStopped;
                nm.OnClientStopped -= OnStopped;
                nm.OnClientConnectedCallback -= OnClientConnected;
                nm.OnClientDisconnectCallback -= OnClientDisconnected;
            }
            catch (Exception e) { Plugin.Log.LogDebug(Tag + "unsubscribe failed: " + e.Message); }
        }

        private static void OnServerStarted() => Guard("server start", () => Register(NetworkManager.Singleton, "server started"));
        private static void OnClientStarted() => Guard("client start", () => Register(NetworkManager.Singleton, "client started"));
        private static void OnStopped(bool _) => Guard("stop", () => Unregister("network stopped"));

        private static void Register(NetworkManager nm, string why)
        {
            var cmm = nm != null ? nm.CustomMessagingManager : null;
            if (cmm == null || ReferenceEquals(_registeredOn, cmm)) return;
            if (_registeredOn != null) Unregister("re-registering");
            ResetSessionState();
            cmm.RegisterNamedMessageHandler(MapSyncTransport.Announce, OnAnnounce);
            cmm.RegisterNamedMessageHandler(MapSyncTransport.Request, OnRequest);
            cmm.RegisterNamedMessageHandler(MapSyncTransport.Chunk, OnChunk);
            cmm.RegisterNamedMessageHandler(MapSyncTransport.Ack, OnAck);
            _registeredOn = cmm;
            Plugin.Log.LogInfo(Tag + $"handlers registered ({why}; {(nm.IsServer ? "host" : "client")})");
            if (nm.IsServer) RefreshHostMap(announceIfChanged: false);
        }

        private static void Unregister(string why)
        {
            var cmm = _registeredOn;
            _registeredOn = null;
            if (cmm != null)
            {
                try
                {
                    cmm.UnregisterNamedMessageHandler(MapSyncTransport.Announce);
                    cmm.UnregisterNamedMessageHandler(MapSyncTransport.Request);
                    cmm.UnregisterNamedMessageHandler(MapSyncTransport.Chunk);
                    cmm.UnregisterNamedMessageHandler(MapSyncTransport.Ack);
                }
                catch (Exception e) { Plugin.Log.LogDebug(Tag + "unregister: " + e.Message); }
                Plugin.Log.LogInfo(Tag + $"handlers unregistered ({why})");
            }
            ResetSessionState();
        }

        private static void ResetSessionState()
        {
            Scheduler.SetCurrent(null, null);
            AllSentAt.Clear();
            _hostAnnounce = new AnnounceMessage();
            _clientState = ClientState.NoAnnounce;
            _clientAnnounce = null;
            _clientDoc = null;
            _assembler = null;
        }

        // ---------------------------------------------------------------- host

        /// <summary>The plugin calls this after it re-applied ActiveMap (F8 rescan, config change).</summary>
        public static void OnLocalMapChanged()
        {
            if (_registeredOn != null && IsHostSession) Guard("active map change", () => RefreshHostMap(announceIfChanged: true));
        }

        /// <summary>
        /// Host: snapshots the bytes of the map in <see cref="InitLevelPatch.PendingMap"/>. The host then builds from
        /// a document parsed from exactly these bytes, so every machine builds identical maps.
        /// </summary>
        private static void RefreshHostMap(bool announceIfChanged)
        {
            var a = new AnnounceMessage();
            byte[] bytes = null;
            var doc = InitLevelPatch.PendingMap;
            if (doc != null)
            {
                if (MapRepository.Instance != null && MapRepository.Instance.TryGet(doc.Id, out var entry))
                {
                    try
                    {
                        long len = new FileInfo(entry.FilePath).Length;
                        if (len <= 0 || len > SyncLimits.MaxMapBytes) throw new IOException($"file is {len} bytes (limit {SyncLimits.MaxMapBytes})");
                        var b = File.ReadAllBytes(entry.FilePath);
                        var candidate = new AnnounceMessage
                        {
                            MapId = doc.Id, MapVersion = doc.Version ?? "", Sha256 = MapHash.Sha256Hex(b), Length = b.LongLength,
                            HostLevel = doc.Host ?? "",
                        };
                        var parsed = MapResolver.ParseAndValidate(b, candidate, HostExists, out var error);
                        if (parsed == null) throw new IOException(error);
                        InitLevelPatch.PendingMap = parsed;
                        a = candidate;
                        bytes = b;
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogError(Tag + $"cannot share map '{doc.Id}' ({entry.FilePath}): {e.Message}; announcing stock");
                        InitLevelPatch.PendingMap = null;
                    }
                }
                else
                {
                    Plugin.Log.LogError(Tag + $"map '{doc.Id}' has no file in the repository; announcing stock");
                    InitLevelPatch.PendingMap = null;
                }
            }

            bool changed = a.MapId != _hostAnnounce.MapId || a.Sha256 != _hostAnnounce.Sha256;
            _hostAnnounce = a;
            Scheduler.SetCurrent(bytes, a.Sha256);
            if (changed) AllSentAt.Clear();
            Plugin.Log.LogInfo(Tag + $"host map: {a}");
            if (changed && announceIfChanged) AnnounceToAll("active map changed");
        }

        /// <summary>Host, from the InitLevel prefix: re-announces right before the build.</summary>
        public static void AnnounceBeforeBuild()
        {
            if (_registeredOn != null && IsHostSession) Guard("announce", () => AnnounceToAll("level init"));
        }

        private static void AnnounceToAll(string why)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;
            var ids = new List<ulong>(nm.ConnectedClientsIds);
            int sent = 0;
            foreach (var id in ids)
                if (id != nm.LocalClientId) { AnnounceTo(nm, id); sent++; }
            if (sent > 0) Plugin.Log.LogInfo(Tag + $"announce sent to {sent} client(s) ({why}): {_hostAnnounce}");
        }

        private static void AnnounceTo(NetworkManager nm, ulong clientId)
        {
            if (clientId == nm.LocalClientId) return; // never to ourselves
            MapSyncTransport.Send(nm, MapSyncTransport.Announce, clientId, SyncMessages.Encode(_hostAnnounce));
        }

        private static void OnClientConnected(ulong clientId) => Guard("client connected", () =>
        {
            var nm = NetworkManager.Singleton;
            if (_registeredOn == null || nm == null || !nm.IsServer || clientId == nm.LocalClientId) return;
            AnnounceTo(nm, clientId);
            Plugin.Log.LogInfo(Tag + $"announce sent to client {clientId} (connected): {_hostAnnounce}");
            var built = InitLevelPatch.BuiltMapId;
            if (built != null)
                Plugin.Log.LogWarning(Tag + $"client {clientId} joined while map '{built}' is built: they get the map from the next round");
        });

        private static void OnClientDisconnected(ulong clientId) => Guard("client disconnected", () =>
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;
            if (Scheduler.IsBusy(clientId)) Plugin.Log.LogInfo(Tag + $"client {clientId} disconnected; transfer dropped");
            FinishTransfer(nm, clientId);
        });

        private static void OnRequest(ulong sender, FastBufferReader reader) => Guard("request", () =>
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || sender == nm.LocalClientId) return;
            var req = SyncMessages.DecodeRequest(MapSyncTransport.Read(reader));
            Plugin.Log.LogInfo(Tag + $"request from client {sender} for '{req.MapId}' sha {MapHash.Short(req.Sha256)}");
            switch (Scheduler.Request(sender, req.Sha256))
            {
                case RequestResult.Started:
                    Plugin.Log.LogInfo(Tag + $"sending '{_hostAnnounce.MapId}' to client {sender}: {ChunkSplitter.ChunkCount(_hostAnnounce.Length)} chunks, {_hostAnnounce.Length} bytes");
                    break;
                case RequestResult.Queued:
                    Plugin.Log.LogInfo(Tag + $"client {sender} queued ({Scheduler.ActiveCount} transfers running, max {SyncLimits.MaxConcurrentTransfers})");
                    break;
                case RequestResult.AlreadyActive:
                    Plugin.Log.LogInfo(Tag + $"client {sender} already has a transfer; request ignored");
                    break;
                default:
                    Plugin.Log.LogWarning(Tag + $"request from client {sender} ignored: not the current map ({_hostAnnounce}); re-announcing");
                    AnnounceTo(nm, sender);
                    break;
            }
        });

        private static void OnAck(ulong sender, FastBufferReader reader) => Guard("ack", () =>
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || sender == nm.LocalClientId) return;
            var ack = SyncMessages.DecodeAck(MapSyncTransport.Read(reader));
            var text = $"client {sender} ack for sha {MapHash.Short(ack.Sha256)}: {ack.Status}{(string.IsNullOrEmpty(ack.Message) ? "" : " (" + ack.Message + ")")}";
            if (ack.Status == AckStatus.Ok) Plugin.Log.LogInfo(Tag + text);
            else Plugin.Log.LogWarning(Tag + text + "; that client plays stock");
            if (ack.Sha256 == Scheduler.CurrentSha256) FinishTransfer(nm, sender);
        });

        private static void FinishTransfer(NetworkManager nm, ulong clientId)
        {
            AllSentAt.Remove(clientId);
            foreach (var next in Scheduler.Finish(clientId))
                Plugin.Log.LogInfo(Tag + $"slot free: sending '{_hostAnnounce.MapId}' to queued client {next}");
        }

        private static void PumpHost(NetworkManager nm)
        {
            if (Scheduler.ActiveCount == 0) return;
            int total = ChunkSplitter.ChunkCount(_hostAnnounce.Length);
            foreach (var kv in Scheduler.NextChunks(ChunksPerFramePerTransfer))
            {
                if (!nm.ConnectedClientsIds.Contains(kv.Key)) continue;
                MapSyncTransport.Send(nm, MapSyncTransport.Chunk, kv.Key, SyncMessages.Encode(kv.Value));
                int i = kv.Value.Index + 1;
                if (i == 1 || i == total || i * 4 / total != (i - 1) * 4 / total)
                    Plugin.Log.LogInfo(Tag + $"chunk {i}/{total} sent to client {kv.Key}");
            }

            float now = Time.realtimeSinceStartup;
            foreach (var id in new List<ulong>(nm.ConnectedClientsIds))
                if (Scheduler.AllChunksSent(id) && !AllSentAt.ContainsKey(id)) AllSentAt[id] = now;
            foreach (var kv in new List<KeyValuePair<ulong, float>>(AllSentAt))
            {
                if (!nm.ConnectedClientsIds.Contains(kv.Key))
                    FinishTransfer(nm, kv.Key);
                else if (now - kv.Value > HostAckTimeoutSeconds)
                {
                    Plugin.Log.LogWarning(Tag + $"no ack from client {kv.Key} within {HostAckTimeoutSeconds} s; transfer closed");
                    FinishTransfer(nm, kv.Key);
                }
            }
        }

        // ---------------------------------------------------------------- client

        private static void OnAnnounce(ulong sender, FastBufferReader reader) => Guard("announce", () =>
        {
            var nm = NetworkManager.Singleton;
            // The host is also a local client: it never handles its own announce, so it never requests from itself.
            if (nm == null || nm.IsServer || sender != NetworkManager.ServerClientId) return;
            HandleAnnounce(nm, SyncMessages.DecodeAnnounce(MapSyncTransport.Read(reader)));
        });

        private static void HandleAnnounce(NetworkManager nm, AnnounceMessage a)
        {
            var error = MapResolver.CheckAnnounce(a);
            if (error != null)
            {
                Plugin.Log.LogError(Tag + $"announce received but rejected: {error}; playing stock");
                CancelTransfer(null);
                _clientAnnounce = a;
                _clientState = ClientState.Failed;
                return;
            }
            if (a.IsStock)
            {
                CancelTransfer(null);
                if (_clientState != ClientState.Stock) Plugin.Log.LogInfo(Tag + "announce received: host plays stock");
                _clientAnnounce = a;
                _clientState = ClientState.Stock;
                return;
            }
            if (_clientAnnounce != null && _clientAnnounce.MapId == a.MapId && _clientAnnounce.Sha256 == a.Sha256
                && (_clientState == ClientState.Resolved || _clientState == ClientState.Fetching))
            {
                Plugin.Log.LogDebug(Tag + $"announce received again for {a}: {_clientState}");
                return;
            }

            Plugin.Log.LogInfo(Tag + $"announce received: {a}");
            CancelTransfer(null);
            _clientAnnounce = a;
            _clientDoc = null;

            var notes = new List<string>();
            var found = MapResolver.FindLocal(a, MapRepository.UserMapsDir, Paths.PluginPath, HostExists, notes);
            foreach (var n in notes) Plugin.Log.LogWarning(Tag + n);
            if (found != null)
            {
                _clientDoc = found.Doc;
                _clientState = ClientState.Resolved;
                Plugin.Log.LogInfo(Tag + $"local hit ({found.Source}): {found.FilePath}; no transfer needed");
                return;
            }

            _assembler = new TransferAssembler(a.Sha256, a.Length);
            _lastChunkAt = Time.realtimeSinceStartup;
            _lastLoggedQuarter = 0;
            _clientState = ClientState.Fetching;
            Plugin.Log.LogInfo(Tag + $"no local copy of '{a.MapId}' sha {MapHash.Short(a.Sha256)}: requesting it from the host ({_assembler.ChunkCount} chunks)");
            MapSyncTransport.Send(nm, MapSyncTransport.Request, NetworkManager.ServerClientId,
                SyncMessages.Encode(new RequestMessage { MapId = a.MapId, Sha256 = a.Sha256 }));
        }

        private static void OnChunk(ulong sender, FastBufferReader reader) => Guard("chunk", () =>
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.IsServer || sender != NetworkManager.ServerClientId) return;
            var chunk = SyncMessages.DecodeChunk(MapSyncTransport.Read(reader));
            if (_clientState != ClientState.Fetching || _assembler == null || chunk.Sha256 != _assembler.Sha256)
            {
                Plugin.Log.LogDebug(Tag + $"chunk {chunk.Index} for sha {MapHash.Short(chunk.Sha256)} ignored (not the transfer in progress)");
                return;
            }
            _lastChunkAt = Time.realtimeSinceStartup;
            var state = _assembler.Accept(chunk);
            int got = _assembler.ReceivedChunks, total = _assembler.ChunkCount;
            int quarter = total == 0 ? 4 : got * 4 / total;
            if (got == 1 || quarter != _lastLoggedQuarter)
            {
                _lastLoggedQuarter = quarter;
                Plugin.Log.LogInfo(Tag + $"chunk progress {got}/{total}");
            }
            if (state == AssemblyState.Failed) { FailTransfer(nm, AckStatus.Rejected, _assembler.Error); return; }
            if (state != AssemblyState.Complete) return;

            var a = _clientAnnounce;
            var bytes = _assembler.Bytes;
            Plugin.Log.LogInfo(Tag + $"transfer complete: {bytes.Length} bytes, SHA-256 verified ({MapHash.Short(a.Sha256)})");
            var doc = MapResolver.ParseAndValidate(bytes, a, HostExists, out var error);
            if (doc == null) { FailTransfer(nm, AckStatus.Rejected, error); return; }

            try
            {
                var path = MapResolver.SaveReceived(MapRepository.UserMapsDir, a, bytes);
                Plugin.Log.LogInfo(Tag + $"saved received map to {path}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + $"could not save the received map ({e.Message}); using it from memory this session");
            }
            _assembler = null;
            _clientDoc = doc;
            _clientState = ClientState.Resolved;
            Plugin.Log.LogInfo(Tag + $"map '{doc.Id}' ({doc.Name}) ready for host level '{doc.Host}'");
            SendAck(nm, a.Sha256, AckStatus.Ok, "");
        });

        private static void FailTransfer(NetworkManager nm, AckStatus status, string error)
        {
            var sha = _assembler?.Sha256 ?? _clientAnnounce?.Sha256 ?? "";
            Plugin.Log.LogError(Tag + $"map transfer failed: {error}; playing stock");
            _assembler = null;
            _clientDoc = null;
            _clientState = ClientState.Failed;
            if (nm != null) SendAck(nm, sha, status, error);
        }

        private static void CancelTransfer(string why)
        {
            if (_assembler == null) return;
            if (why != null) Plugin.Log.LogInfo(Tag + $"transfer cancelled: {why}");
            _assembler = null;
        }

        private static void SendAck(NetworkManager nm, string sha, AckStatus status, string message)
        {
            try
            {
                MapSyncTransport.Send(nm, MapSyncTransport.Ack, NetworkManager.ServerClientId,
                    SyncMessages.Encode(new AckMessage { Sha256 = sha, Status = status, Message = SyncMessages.Truncate(message) }));
            }
            catch (Exception e) { Plugin.Log.LogWarning(Tag + "ack not sent: " + e.Message); }
        }

        private static void PumpClient(NetworkManager nm)
        {
            if (_clientState == ClientState.Fetching && Time.realtimeSinceStartup - _lastChunkAt > SyncLimits.TransferIdleTimeoutSeconds)
                FailTransfer(nm, AckStatus.Error, $"no chunk for {SyncLimits.TransferIdleTimeoutSeconds} s (timed out)");
        }

        // ---------------------------------------------------------------- InitLevel hold (client)

        /// <summary>
        /// Client, from the InitLevel prefix: true when the host's map for this level is still transferring, so
        /// InitLevel must wait for it.
        /// </summary>
        public static bool ShouldHoldInitLevel(LevelDefinition def) =>
            !_holding && IsClientSession && _clientState == ClientState.Fetching && _clientAnnounce != null
            && InitLevelPatch.IsHostLevel(_clientAnnounce.HostLevel, def);

        /// <summary>
        /// Skips this InitLevel call (the prefix returns false), withdraws the local players' map-loaded flag that
        /// <c>SceneManager.LoadLevel</c> set just before, and resumes InitLevel when the transfer ends or after
        /// <see cref="SyncLimits.InitLevelHoldSeconds"/>.
        /// </summary>
        public static void HoldInitLevel(LevelDefinition def)
        {
            _holding = true;
            SetLocalLoadedMap(false);
            Plugin.Log.LogWarning(Tag + $"InitLevel reached while the map transfer is incomplete ({_assembler?.ReceivedChunks}/{_assembler?.ChunkCount} chunks): holding level-ready up to {SyncLimits.InitLevelHoldSeconds} s");
            Plugin.Instance.StartCoroutine(HoldRoutine(def));
        }

        private static IEnumerator HoldRoutine(LevelDefinition def)
        {
            float start = Time.realtimeSinceStartup;
            while (_clientState == ClientState.Fetching && def && Time.realtimeSinceStartup - start < SyncLimits.InitLevelHoldSeconds)
                yield return null;
            _holding = false;
            float waited = Time.realtimeSinceStartup - start;
            if (!def)
            {
                Plugin.Log.LogWarning(Tag + "the level unloaded while InitLevel was held; not resuming it");
                yield break;
            }
            if (_clientState == ClientState.Resolved)
                Plugin.Log.LogInfo(Tag + $"map ready after {waited:0.0} s; resuming InitLevel");
            else
                Plugin.Log.LogWarning(Tag + $"map not ready after {waited:0.0} s ({ClientStatus}): playing stock this round; a finished transfer is used from the next round");
            try { InitLevelPatch.ResumeInitLevel(); }
            catch (Exception e) { Plugin.Log.LogError(Tag + "resumed InitLevel failed: " + e); }
            SetLocalLoadedMap(true);
        }

        private static void SetLocalLoadedMap(bool value)
        {
            var pm = PlayerManager.instance;
            if (pm == null || pm.players == null) return;
            foreach (var p in pm.players)
            {
                try
                {
                    if (p != null && p.type == PlayerData.PlayerType.Local && p.IsOwner) p.loadedMap.Value = value;
                }
                catch (Exception e) { Plugin.Log.LogWarning(Tag + "could not set loadedMap: " + e.Message); }
            }
        }

        // ---------------------------------------------------------------- helpers

        private static bool HostExists(string name)
        {
            var levels = LevelManager.instance != null ? LevelManager.instance.levels : null;
            if (levels == null || levels.Length == 0) return true;
            foreach (var l in levels)
                if (l != null && l.name == name) return true;
            return false;
        }

        private static void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Plugin.Log.LogError(Tag + $"{what} failed: {e}"); }
        }
    }
}
