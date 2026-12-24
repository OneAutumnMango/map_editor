using System;
using System.Collections.Generic;
using System.Linq;

namespace MapEditor.Format.Sync
{
    public enum RequestResult
    {
        /// <summary>A transfer started; chunks come from <see cref="HostTransferScheduler.NextChunks"/>.</summary>
        Started,
        /// <summary>All transfer slots are busy; the client waits in a FIFO queue.</summary>
        Queued,
        /// <summary>This client already has a transfer running or queued (one per client).</summary>
        AlreadyActive,
        /// <summary>The hash is not the host's current map (or the host announces stock): ignored.</summary>
        WrongHash,
    }

    /// <summary>
    /// Host side: decides who gets chunks. Pure (no Netcode, no clock). Limits: only the current map's hash is
    /// served, one transfer per client, at most <see cref="SyncLimits.MaxConcurrentTransfers"/> sending at once,
    /// the rest queued in request order. Chunks are handed out within a byte budget (the caller refills it at
    /// <see cref="SyncLimits.HostSendBytesPerSecond"/>), one chunk per transfer per round-robin turn, re-requested
    /// chunks first.
    /// </summary>
    public class HostTransferScheduler
    {
        private class Transfer
        {
            public ulong Client;
            public int NextIndex;
            public readonly List<int> Resend = new List<int>();
        }

        private readonly List<Transfer> _active = new List<Transfer>();
        private readonly List<ulong> _queue = new List<ulong>();
        private byte[] _bytes;
        private int _turn;

        public string CurrentSha256 { get; private set; }
        public int ActiveCount => _active.Count;
        public int QueuedCount => _queue.Count;

        /// <summary>
        /// Sets the map being served (null bytes = stock). A different hash drops every transfer: those clients
        /// get a new announce and request again.
        /// </summary>
        public void SetCurrent(byte[] bytes, string sha256)
        {
            if (string.Equals(sha256, CurrentSha256, StringComparison.Ordinal) && (bytes == null) == (_bytes == null)) return;
            _bytes = bytes;
            CurrentSha256 = bytes == null ? null : sha256;
            _active.Clear();
            _queue.Clear();
        }

        public RequestResult Request(ulong client, string sha256)
        {
            if (_bytes == null || !string.Equals(sha256, CurrentSha256, StringComparison.Ordinal))
                return RequestResult.WrongHash;
            if (IsBusy(client)) return RequestResult.AlreadyActive;
            if (_active.Count < SyncLimits.MaxConcurrentTransfers)
            {
                _active.Add(new Transfer { Client = client });
                return RequestResult.Started;
            }
            _queue.Add(client);
            return RequestResult.Queued;
        }

        public bool IsBusy(ulong client) => _active.Any(t => t.Client == client) || _queue.Contains(client);

        /// <summary>
        /// Next chunks to send, round-robin over active transfers, until no transfer has a chunk left or the next one
        /// would exceed <paramref name="budgetBytes"/> (counting chunk data bytes). <paramref name="usedBytes"/> is
        /// what the returned chunks cost. A transfer whose chunks were all handed out stays active (awaiting the
        /// client's ack or a resend) until <see cref="Finish"/>.
        /// </summary>
        public List<KeyValuePair<ulong, ChunkMessage>> NextChunks(long budgetBytes, out long usedBytes)
        {
            usedBytes = 0;
            var result = new List<KeyValuePair<ulong, ChunkMessage>>();
            if (_bytes == null || _active.Count == 0) return result;
            int count = ChunkSplitter.ChunkCount(_bytes.Length);
            int idle = 0; // consecutive transfers with nothing to send
            while (idle < _active.Count)
            {
                var t = _active[_turn % _active.Count];
                int index = t.Resend.Count > 0 ? t.Resend[0] : (t.NextIndex < count ? t.NextIndex : -1);
                if (index < 0)
                {
                    idle++;
                    _turn = (_turn + 1) % _active.Count;
                    continue;
                }
                var chunk = ChunkSplitter.Chunk(_bytes, CurrentSha256, index);
                if (usedBytes + chunk.Data.Length > budgetBytes) break; // this transfer keeps its turn
                if (t.Resend.Count > 0) t.Resend.RemoveAt(0); else t.NextIndex++;
                usedBytes += chunk.Data.Length;
                result.Add(new KeyValuePair<ulong, ChunkMessage>(t.Client, chunk));
                idle = 0;
                _turn = (_turn + 1) % _active.Count;
            }
            return result;
        }

        /// <summary>
        /// Queues chunks a client says it is missing. Ignored for another hash or a client without an active
        /// transfer; out-of-range and duplicate indexes are dropped. Returns how many were queued.
        /// </summary>
        public int Resend(ulong client, string sha256, IEnumerable<int> indexes)
        {
            if (_bytes == null || indexes == null || !string.Equals(sha256, CurrentSha256, StringComparison.Ordinal)) return 0;
            var t = _active.FirstOrDefault(x => x.Client == client);
            if (t == null) return 0;
            int count = ChunkSplitter.ChunkCount(_bytes.Length);
            int added = 0;
            foreach (var i in indexes.Take(SyncLimits.MaxResendIndexes))
            {
                // Not handed out yet (i >= NextIndex): it is coming anyway.
                if (i < 0 || i >= count || i >= t.NextIndex || t.Resend.Contains(i)) continue;
                t.Resend.Add(i);
                added++;
            }
            return added;
        }

        /// <summary>True when every chunk of the client's active transfer was handed out and no resend is queued.</summary>
        public bool AllChunksSent(ulong client)
        {
            if (_bytes == null) return false;
            var t = _active.FirstOrDefault(x => x.Client == client);
            return t != null && t.Resend.Count == 0 && t.NextIndex >= ChunkSplitter.ChunkCount(_bytes.Length);
        }

        /// <summary>Ends the client's transfer (ack received, or disconnect) and promotes the next queued client.</summary>
        /// <returns>Clients whose transfer started because a slot freed up.</returns>
        public List<ulong> Finish(ulong client)
        {
            _active.RemoveAll(t => t.Client == client);
            _queue.Remove(client);
            var started = new List<ulong>();
            while (_active.Count < SyncLimits.MaxConcurrentTransfers && _queue.Count > 0)
            {
                var next = _queue[0];
                _queue.RemoveAt(0);
                _active.Add(new Transfer { Client = next });
                started.Add(next);
            }
            return started;
        }
    }
}
