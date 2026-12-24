using System;
using System.Collections.Generic;

namespace MapEditor.Format.Sync
{
    /// <summary>Splits map bytes into <see cref="ChunkMessage"/>s of <see cref="SyncLimits.ChunkSize"/>.</summary>
    public static class ChunkSplitter
    {
        /// <summary>Chunks needed for <paramref name="length"/> bytes; an empty file still takes one (empty) chunk.</summary>
        public static int ChunkCount(long length) =>
            length <= 0 ? 1 : (int)((length + SyncLimits.ChunkSize - 1) / SyncLimits.ChunkSize);

        public static ChunkMessage Chunk(byte[] bytes, string sha256, int index)
        {
            int count = ChunkCount(bytes.Length);
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(nameof(index));
            int offset = index * SyncLimits.ChunkSize;
            int len = Math.Min(SyncLimits.ChunkSize, bytes.Length - offset);
            var data = new byte[Math.Max(0, len)];
            if (len > 0) Buffer.BlockCopy(bytes, offset, data, 0, len);
            return new ChunkMessage { Sha256 = sha256, Index = index, Count = count, Data = data };
        }

        public static IEnumerable<ChunkMessage> Split(byte[] bytes, string sha256)
        {
            int count = ChunkCount(bytes.Length);
            for (int i = 0; i < count; i++) yield return Chunk(bytes, sha256, i);
        }
    }

    public enum AssemblyState
    {
        InProgress,
        Complete,
        Failed,
    }

    /// <summary>
    /// Client side: collects the chunks of one announced map and verifies the result. Chunks may arrive in any
    /// order; an identical duplicate is ignored. Anything inconsistent with the announce (other hash, wrong count,
    /// index out of range, wrong chunk size, conflicting duplicate, final SHA-256 mismatch) fails the transfer.
    /// Once <see cref="State"/> leaves InProgress it never changes again.
    /// </summary>
    public class TransferAssembler
    {
        public string Sha256 { get; }
        public long ExpectedLength { get; }
        public int ChunkCount { get; }
        public AssemblyState State { get; private set; } = AssemblyState.InProgress;
        public string Error { get; private set; }
        public int ReceivedChunks { get; private set; }
        /// <summary>The verified file bytes once <see cref="State"/> is Complete.</summary>
        public byte[] Bytes { get; private set; }

        private readonly byte[][] _chunks;

        public TransferAssembler(string sha256, long expectedLength)
        {
            Sha256 = sha256;
            ExpectedLength = expectedLength;
            if (!MapHash.IsSha256Hex(sha256))
            {
                Fail("announced hash is not a SHA-256 hex string");
                ChunkCount = 0;
                return;
            }
            if (expectedLength <= 0 || expectedLength > SyncLimits.MaxMapBytes)
            {
                Fail($"announced length {expectedLength} is out of range (1..{SyncLimits.MaxMapBytes} bytes)");
                ChunkCount = 0;
                return;
            }
            ChunkCount = ChunkSplitter.ChunkCount(expectedLength);
            _chunks = new byte[ChunkCount][];
        }

        public AssemblyState Accept(ChunkMessage chunk)
        {
            if (State != AssemblyState.InProgress) return State;
            if (chunk == null) return Fail("null chunk");
            if (!string.Equals(chunk.Sha256, Sha256, StringComparison.Ordinal))
                return Fail($"chunk for another map (sha {MapHash.Short(chunk.Sha256)})");
            if (chunk.Count != ChunkCount)
                return Fail($"chunk count {chunk.Count} does not match the announced length (expected {ChunkCount})");
            if (chunk.Index < 0 || chunk.Index >= ChunkCount)
                return Fail($"chunk index {chunk.Index} out of range (0..{ChunkCount - 1})");

            var data = chunk.Data ?? new byte[0];
            long expectedSize = chunk.Index < ChunkCount - 1
                ? SyncLimits.ChunkSize
                : ExpectedLength - (long)(ChunkCount - 1) * SyncLimits.ChunkSize;
            if (data.Length != expectedSize)
                return Fail($"chunk {chunk.Index} is {data.Length} bytes, expected {expectedSize}");

            var existing = _chunks[chunk.Index];
            if (existing != null)
            {
                if (!SameBytes(existing, data)) return Fail($"chunk {chunk.Index} was sent twice with different data");
                return State; // identical duplicate
            }

            _chunks[chunk.Index] = data;
            ReceivedChunks++;
            if (ReceivedChunks < ChunkCount) return State;

            var all = new byte[ExpectedLength];
            for (int i = 0; i < ChunkCount; i++)
                Buffer.BlockCopy(_chunks[i], 0, all, i * SyncLimits.ChunkSize, _chunks[i].Length);
            var actual = MapHash.Sha256Hex(all);
            if (!string.Equals(actual, Sha256, StringComparison.Ordinal))
                return Fail($"SHA-256 mismatch: got {MapHash.Short(actual)}, announced {MapHash.Short(Sha256)}");

            Bytes = all;
            State = AssemblyState.Complete;
            for (int i = 0; i < ChunkCount; i++) _chunks[i] = null;
            return State;
        }

        /// <summary>True once the last chunk index has been received (it is sent last, so earlier gaps are losses).</summary>
        public bool LastChunkReceived => State == AssemblyState.Complete || (_chunks != null && _chunks.Length > 0 && _chunks[_chunks.Length - 1] != null);

        /// <summary>Indexes not received yet, ascending, at most <paramref name="max"/>; empty when finished.</summary>
        public int[] MissingIndexes(int max)
        {
            var result = new List<int>();
            if (State != AssemblyState.InProgress || _chunks == null) return result.ToArray();
            for (int i = 0; i < _chunks.Length && result.Count < max; i++)
                if (_chunks[i] == null) result.Add(i);
            return result.ToArray();
        }

        /// <summary>Marks the transfer failed (timeout, cancel); no effect once it is finished.</summary>
        public AssemblyState Fail(string error)
        {
            if (State != AssemblyState.InProgress) return State;
            State = AssemblyState.Failed;
            Error = error;
            return State;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}

namespace MapEditor.Format.Sync
{
    /// <summary>
    /// Client side: decides when to ask the host for missing chunks. Pure; the caller passes the clock.
    /// A resend is due right after the last chunk index first arrives with gaps before it (Steam delivers
    /// reliable messages in order, so a gap means the host's send was dropped), or after
    /// <see cref="SyncLimits.ResendIdleSeconds"/> without a new chunk while chunks are missing. Each resend lists
    /// at most <see cref="SyncLimits.MaxResendIndexes"/> indexes and restarts the idle timer.
    /// </summary>
    public class ResendPolicy
    {
        private float _lastActivity;
        private bool _tailPending;
        private bool _tailSeen;

        public ResendPolicy(float now) { _lastActivity = now; }

        /// <summary>Call after the assembler accepted a chunk.</summary>
        public void OnChunk(TransferAssembler asm, float now)
        {
            _lastActivity = now;
            if (!_tailSeen && asm.LastChunkReceived)
            {
                _tailSeen = true;
                _tailPending = true;
            }
        }

        /// <summary>The indexes to request now, or null when no resend is due.</summary>
        public int[] Poll(TransferAssembler asm, float now)
        {
            if (asm == null || asm.State != AssemblyState.InProgress) return null;
            bool due = _tailPending || now - _lastActivity >= SyncLimits.ResendIdleSeconds;
            if (!due) return null;
            var missing = asm.MissingIndexes(SyncLimits.MaxResendIndexes);
            if (missing.Length == 0) return null;
            _tailPending = false;
            _lastActivity = now;
            return missing;
        }
    }
}
