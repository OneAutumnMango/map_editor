using MapEditor.Format.Sync;
using Unity.Collections;
using Unity.Netcode;

namespace MapEditor.Network
{
    /// <summary>
    /// Netcode side of the sync protocol: named message names and the framing of the pure
    /// <see cref="SyncMessages"/> payloads (an int length, then the bytes).
    ///
    /// API facts for this game's Netcode build (decompiled Unity.Netcode.Runtime): named messages go through
    /// <c>CustomMessagingManager.RegisterNamedMessageHandler(string, HandleNamedMessageDelegate(ulong sender,
    /// FastBufferReader payload))</c> / <c>UnregisterNamedMessageHandler(string)</c> and
    /// <c>SendNamedMessage(string, ulong clientId, FastBufferWriter, NetworkDelivery)</c>. A host sending to its own
    /// client id is invoked locally, so callers never address the local client. Messages over 1296 bytes
    /// (<c>NetworkMessageManager.NonFragmentedMessageMaxSize</c>) need <c>ReliableFragmentedSequenced</c>
    /// (fragmented max is int.MaxValue). The Steam transport (FacepunchTransport) maps every reliable delivery to
    /// Steam's reliable, ordered send.
    /// </summary>
    internal static class MapSyncTransport
    {
        public const string Prefix = "slipskid.mapeditor/";
        public const string Announce = Prefix + "announce";
        public const string Request = Prefix + "request";
        public const string Chunk = Prefix + "chunk";
        public const string Ack = Prefix + "ack";
        public const string Resend = Prefix + "resend";

        public static void Send(NetworkManager nm, string name, ulong clientId, byte[] payload)
        {
            // Always fragmented-reliable: chunks exceed the non-fragmented limit, and one delivery type keeps all
            // sync messages in send order.
            const NetworkDelivery delivery = NetworkDelivery.ReliableFragmentedSequenced;
            using (var writer = new FastBufferWriter(payload.Length + sizeof(int), Allocator.Temp))
            {
                writer.WriteValueSafe(payload.Length, default(FastBufferWriter.ForPrimitives));
                writer.WriteBytesSafe(payload, payload.Length);
                nm.CustomMessagingManager.SendNamedMessage(name, clientId, writer, delivery);
            }
        }

        /// <summary>Reads one framed payload; throws <see cref="SyncProtocolException"/> on a bad length.</summary>
        public static byte[] Read(FastBufferReader reader)
        {
            reader.ReadValueSafe(out int len, default(FastBufferWriter.ForPrimitives));
            int remaining = reader.Length - reader.Position;
            if (len < 0 || len > SyncLimits.MaxMessageBytes || len > remaining)
                throw new SyncProtocolException($"Bad payload length {len} ({remaining} bytes left).");
            var bytes = new byte[len];
            reader.ReadBytesSafe(ref bytes, len);
            return bytes;
        }
    }
}
