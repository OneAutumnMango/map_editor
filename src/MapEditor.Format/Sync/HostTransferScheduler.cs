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
    /// the rest queued in request order.
    /// </summary>
    public class HostTransferScheduler
    {
        private class Transfer
        {
            public ulong Client;
            public int NextIndex;
        }

        private readonly List<Transfer> _active = new List<Transfer>();
        private readonly List<ulong> _queue = new List<ulong>();
        private byte[] _bytes;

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
        /// Up to <paramref name="perTransfer"/> next chunks for every active transfer. A transfer whose last chunk
        /// was handed out stays active (awaiting the client's ack) until <see cref="Finish"/>.
        /// </summary>
        public List<KeyValuePair<ulong, ChunkMessage>> NextChunks(int perTransfer)
        {
            var result = new List<KeyValuePair<ulong, ChunkMessage>>();
            if (_bytes == null) return result;
            int count = ChunkSplitter.ChunkCount(_bytes.Length);
            foreach (var t in _active)
                for (int n = 0; n < perTransfer && t.NextIndex < count; n++)
                    result.Add(new KeyValuePair<ulong, ChunkMessage>(t.Client, ChunkSplitter.Chunk(_bytes, CurrentSha256, t.NextIndex++)));
            return result;
        }

        /// <summary>True when every chunk of the client's active transfer was handed out.</summary>
        public bool AllChunksSent(ulong client)
        {
            if (_bytes == null) return false;
            var t = _active.FirstOrDefault(x => x.Client == client);
            return t != null && t.NextIndex >= ChunkSplitter.ChunkCount(_bytes.Length);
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
