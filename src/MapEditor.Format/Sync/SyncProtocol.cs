using System;
using System.IO;
using System.Text;

namespace MapEditor.Format.Sync
{
    /// <summary>Limits and constants of the online map sync protocol (see docs/specs/2026-12-24-online-sync-addendum.md).</summary>
    public static class SyncLimits
    {
        /// <summary>
        /// Bumped when a message layout or what a map can hold changes. A mismatch leaves the client on stock.
        /// 2: obstacle pieces (0.5). 3: map count in the announce.
        /// </summary>
        public const int ProtocolVersion = 3;

        /// <summary>Bytes of map data per <c>chunk</c> message (the last chunk holds the remainder).</summary>
        public const int ChunkSize = 32 * 1024;

        /// <summary>Same cap as the map scanner.</summary>
        public const long MaxMapBytes = MapFileScanner.MaxFileBytes;

        /// <summary>Chunks needed for a map of <see cref="MaxMapBytes"/>.</summary>
        public const int MaxChunks = (int)((MaxMapBytes + ChunkSize - 1) / ChunkSize);

        /// <summary>Host side: transfers that send chunks at the same time; further requests queue.</summary>
        public const int MaxConcurrentTransfers = 4;

        /// <summary>
        /// Host side: total chunk bytes per second across all transfers (shared round-robin). Keeps well under
        /// Steam's ~512 KB reliable send buffer, whose overflow FacepunchTransport drops silently.
        /// </summary>
        public const int HostSendBytesPerSecond = 160 * 1024;

        /// <summary>Host side: most budget that can build up while idle (two chunks).</summary>
        public const int HostSendBurstBytes = 2 * ChunkSize;

        /// <summary>Client side: missing chunks are re-requested after this long without a new chunk.</summary>
        public const float ResendIdleSeconds = 3f;

        /// <summary>Most chunk indexes in one <c>resend</c> message.</summary>
        public const int MaxResendIndexes = 64;

        /// <summary>Received maps kept in <c>received/</c>; older ones are deleted.</summary>
        public const int MaxReceivedFiles = 20;

        /// <summary>Client side: how long InitLevel is held for an unfinished transfer before playing stock.</summary>
        public const float InitLevelHoldSeconds = 10f;

        /// <summary>Client side: a transfer with no new chunk for this long is abandoned.</summary>
        public const float TransferIdleTimeoutSeconds = 30f;

        /// <summary>Longest string field accepted in a message (map id, version, level name, error text).</summary>
        public const int MaxStringBytes = 256;

        /// <summary>Largest encoded message accepted by any decoder (one full chunk plus its header).</summary>
        public const int MaxMessageBytes = ChunkSize + 1024;
    }

    public class SyncProtocolException : Exception
    {
        public SyncProtocolException(string message) : base(message) { }
    }

    /// <summary>host -&gt; client: the map the host will build. An empty <see cref="MapId"/> means stock.</summary>
    public class AnnounceMessage
    {
        public int ProtocolVersion = SyncLimits.ProtocolVersion;
        public string MapId = "";
        public string MapVersion = "";
        public string Sha256 = "";
        public long Length;
        public string HostLevel = "";
        /// <summary>Maps in the host's level select, between its stock levels and Random.</summary>
        public int CustomCount;

        public bool IsStock => string.IsNullOrEmpty(MapId);

        public override string ToString() => IsStock
            ? "stock"
            : $"'{MapId}' v{MapVersion} sha {MapHash.Short(Sha256)} {Length} bytes for '{HostLevel}'";
    }

    /// <summary>client -&gt; host: send me this map.</summary>
    public class RequestMessage
    {
        public string MapId = "";
        public string Sha256 = "";
    }

    /// <summary>host -&gt; client: one piece of the map file.</summary>
    public class ChunkMessage
    {
        public string Sha256 = "";
        public int Index;
        public int Count;
        public byte[] Data = new byte[0];
    }

    /// <summary>client -&gt; host: send these chunks again (they never arrived).</summary>
    public class ResendMessage
    {
        public string Sha256 = "";
        public int[] Indexes = new int[0];
    }

    public enum AckStatus : byte
    {
        Ok = 0,
        Rejected = 1,
        Error = 2,
    }

    /// <summary>client -&gt; host: result of a transfer.</summary>
    public class AckMessage
    {
        public string Sha256 = "";
        public AckStatus Status;
        public string Message = "";
    }

    /// <summary>
    /// Byte encoding of the sync messages. Pure (no Netcode): the plugin wraps these bytes in a length-prefixed
    /// named message. Decoders treat input as untrusted: every length is bounded and malformed input throws
    /// <see cref="SyncProtocolException"/>.
    /// </summary>
    public static class SyncMessages
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static byte[] Encode(AnnounceMessage m) => Write(w =>
        {
            w.Write(m.ProtocolVersion);
            WriteString(w, m.MapId);
            WriteString(w, m.MapVersion);
            WriteString(w, m.Sha256);
            w.Write(m.Length);
            WriteString(w, m.HostLevel);
            w.Write(m.CustomCount);
        });

        /// <summary>
        /// Reads the protocol version first. For another version only <see cref="AnnounceMessage.ProtocolVersion"/>
        /// is filled in (the rest may have a different layout), so the caller can log the mismatch.
        /// </summary>
        public static AnnounceMessage DecodeAnnounce(byte[] bytes) => Read(bytes, r =>
        {
            var m = new AnnounceMessage { ProtocolVersion = r.ReadInt32() };
            if (m.ProtocolVersion != SyncLimits.ProtocolVersion)
            {
                r.BaseStream.Position = r.BaseStream.Length; // unknown layout: not "trailing bytes"
                return m;
            }
            m.MapId = ReadString(r);
            m.MapVersion = ReadString(r);
            m.Sha256 = ReadString(r);
            m.Length = r.ReadInt64();
            m.HostLevel = ReadString(r);
            m.CustomCount = r.ReadInt32();
            return m;
        });

        public static byte[] Encode(RequestMessage m) => Write(w =>
        {
            WriteString(w, m.MapId);
            WriteString(w, m.Sha256);
        });

        public static RequestMessage DecodeRequest(byte[] bytes) => Read(bytes, r => new RequestMessage
        {
            MapId = ReadString(r),
            Sha256 = ReadString(r),
        });

        public static byte[] Encode(ChunkMessage m) => Write(w =>
        {
            WriteString(w, m.Sha256);
            w.Write(m.Index);
            w.Write(m.Count);
            var data = m.Data ?? new byte[0];
            if (data.Length > SyncLimits.ChunkSize)
                throw new SyncProtocolException($"Chunk data is {data.Length} bytes; the limit is {SyncLimits.ChunkSize}.");
            w.Write(data.Length);
            w.Write(data);
        });

        public static ChunkMessage DecodeChunk(byte[] bytes) => Read(bytes, r =>
        {
            var m = new ChunkMessage { Sha256 = ReadString(r), Index = r.ReadInt32(), Count = r.ReadInt32() };
            int len = r.ReadInt32();
            if (len < 0 || len > SyncLimits.ChunkSize)
                throw new SyncProtocolException($"Chunk data length {len} is out of range (0..{SyncLimits.ChunkSize}).");
            m.Data = ReadExactly(r, len);
            return m;
        });

        public static byte[] Encode(ResendMessage m) => Write(w =>
        {
            WriteString(w, m.Sha256);
            var idx = m.Indexes ?? new int[0];
            if (idx.Length > SyncLimits.MaxResendIndexes)
                throw new SyncProtocolException($"Resend lists {idx.Length} chunks; the limit is {SyncLimits.MaxResendIndexes}.");
            w.Write((ushort)idx.Length);
            foreach (var i in idx) w.Write(i);
        });

        public static ResendMessage DecodeResend(byte[] bytes) => Read(bytes, r =>
        {
            var m = new ResendMessage { Sha256 = ReadString(r) };
            int n = r.ReadUInt16();
            if (n > SyncLimits.MaxResendIndexes)
                throw new SyncProtocolException($"Resend lists {n} chunks; the limit is {SyncLimits.MaxResendIndexes}.");
            m.Indexes = new int[n];
            for (int i = 0; i < n; i++) m.Indexes[i] = r.ReadInt32();
            return m;
        });

        public static byte[] Encode(AckMessage m) => Write(w =>
        {
            WriteString(w, m.Sha256);
            w.Write((byte)m.Status);
            WriteString(w, Truncate(m.Message));
        });

        public static AckMessage DecodeAck(byte[] bytes) => Read(bytes, r =>
        {
            var m = new AckMessage { Sha256 = ReadString(r) };
            byte s = r.ReadByte();
            if (s > (byte)AckStatus.Error) throw new SyncProtocolException($"Unknown ack status {s}.");
            m.Status = (AckStatus)s;
            m.Message = ReadString(r);
            return m;
        });

        /// <summary>Cuts free text (error messages) so it always fits <see cref="SyncLimits.MaxStringBytes"/>.</summary>
        public static string Truncate(string s)
        {
            const int maxChars = SyncLimits.MaxStringBytes / 3; // a UTF-16 char is at most 3 UTF-8 bytes
            s = s ?? "";
            if (s.Length <= maxChars) return s;
            int cut = maxChars;
            if (char.IsHighSurrogate(s[cut - 1])) cut--; // never split a surrogate pair
            return s.Substring(0, cut);
        }

        private static byte[] Write(Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, Utf8, true)) body(w);
                return ms.ToArray();
            }
        }

        private static T Read<T>(byte[] bytes, Func<BinaryReader, T> body)
        {
            if (bytes == null) throw new SyncProtocolException("Message is empty.");
            if (bytes.Length > SyncLimits.MaxMessageBytes)
                throw new SyncProtocolException($"Message is {bytes.Length} bytes; the limit is {SyncLimits.MaxMessageBytes}.");
            try
            {
                using (var r = new BinaryReader(new MemoryStream(bytes, false), Utf8))
                {
                    var result = body(r);
                    if (r.BaseStream.Position != r.BaseStream.Length)
                        throw new SyncProtocolException("Message has trailing bytes.");
                    return result;
                }
            }
            catch (EndOfStreamException) { throw new SyncProtocolException("Message is truncated."); }
            catch (DecoderFallbackException) { throw new SyncProtocolException("Message has invalid UTF-8 text."); }
        }

        private static void WriteString(BinaryWriter w, string s)
        {
            var b = Utf8.GetBytes(s ?? "");
            if (b.Length > SyncLimits.MaxStringBytes)
                throw new SyncProtocolException($"Text field is {b.Length} bytes; the limit is {SyncLimits.MaxStringBytes}.");
            w.Write((ushort)b.Length);
            w.Write(b);
        }

        private static string ReadString(BinaryReader r)
        {
            int len = r.ReadUInt16();
            if (len > SyncLimits.MaxStringBytes)
                throw new SyncProtocolException($"Text field is {len} bytes; the limit is {SyncLimits.MaxStringBytes}.");
            return Utf8.GetString(ReadExactly(r, len));
        }

        private static byte[] ReadExactly(BinaryReader r, int len)
        {
            var b = r.ReadBytes(len);
            if (b.Length != len) throw new EndOfStreamException();
            return b;
        }
    }
}
