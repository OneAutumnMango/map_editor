using System;
using System.Security.Cryptography;
using System.Text;

namespace MapEditor.Format
{
    /// <summary>
    /// Deterministic road-tile ids (RFC 4122 UUIDv5) so every client derives identical ids for a map.
    /// </summary>
    public static class TileIdHasher
    {
        // Namespace 6f1e2a3b-0c4d-4e5f-8a9b-1c2d3e4f5a6b in RFC 4122 (big-endian) byte order.
        private static readonly byte[] Namespace =
        {
            0x6f, 0x1e, 0x2a, 0x3b, 0x0c, 0x4d, 0x4e, 0x5f,
            0x8a, 0x9b, 0x1c, 0x2d, 0x3e, 0x4f, 0x5a, 0x6b,
        };

        public static Guid For(string mapId, string mapVersion, int pieceIndex)
        {
            if (mapId == null) throw new ArgumentNullException(nameof(mapId));
            if (mapVersion == null) throw new ArgumentNullException(nameof(mapVersion));
            if (pieceIndex < 0) throw new ArgumentOutOfRangeException(nameof(pieceIndex));

            byte[] name = Encoding.UTF8.GetBytes($"{mapId}|{mapVersion}|{pieceIndex}");
            byte[] input = new byte[Namespace.Length + name.Length];
            Buffer.BlockCopy(Namespace, 0, input, 0, Namespace.Length);
            Buffer.BlockCopy(name, 0, input, Namespace.Length, name.Length);

            byte[] hash;
            using (var sha1 = SHA1.Create())
                hash = sha1.ComputeHash(input);

            byte[] b = new byte[16];
            Buffer.BlockCopy(hash, 0, b, 0, 16);
            b[6] = (byte)((b[6] & 0x0F) | 0x50); // version 5
            b[8] = (byte)((b[8] & 0x3F) | 0x80); // RFC 4122 variant

            // Guid(byte[]) expects little-endian first three fields; b is in RFC (big-endian) order.
            return new Guid(
                (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3],
                (short)((b[4] << 8) | b[5]),
                (short)((b[6] << 8) | b[7]),
                b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15]);
        }
    }
}
