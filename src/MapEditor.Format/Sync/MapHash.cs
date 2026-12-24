using System;
using System.Security.Cryptography;
using System.Text;

namespace MapEditor.Format.Sync
{
    /// <summary>SHA-256 of map file bytes, as 64 lowercase hex characters.</summary>
    public static class MapHash
    {
        public const int HexLength = 64;

        public static string Sha256Hex(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(HexLength);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>True for exactly 64 lowercase hex characters.</summary>
        public static bool IsSha256Hex(string s)
        {
            if (s == null || s.Length != HexLength) return false;
            foreach (char c in s)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        /// <summary>First 8 characters, for file names and log lines.</summary>
        public static string Short(string sha) =>
            string.IsNullOrEmpty(sha) ? "-" : sha.Substring(0, Math.Min(8, sha.Length));
    }
}
