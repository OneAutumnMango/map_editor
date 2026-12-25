using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MapEditor.Format.Editing
{
    public static class MapIds
    {
        private const int MinLength = 3;
        private const int MaxLength = 64;
        private const string Fallback = "map";
        private static readonly char[] Edges = { '-', '.', '_' };

        /// <summary>
        /// A valid map id (see <see cref="MapValidator.IsValidId"/>) made from a display name, not equal (ignoring
        /// case, as ids name files) to any of <paramref name="existing"/>.
        /// </summary>
        public static string FromName(string name, IEnumerable<string> existing = null)
        {
            var taken = new HashSet<string>(existing ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            string id = Slug(name ?? "");
            if (id.Length == 0) id = Fallback;
            else if (id.Length < MinLength) id = Fallback + "-" + id;
            id = Truncate(id, MaxLength);

            string candidate = id;
            for (int n = 2; taken.Contains(candidate); n++)
            {
                string suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
                candidate = Truncate(id, MaxLength - suffix.Length) + suffix;
            }
            return candidate;
        }

        private static string Truncate(string s, int length) =>
            s.Length <= length ? s : s.Substring(0, length).TrimEnd(Edges);

        private static string Slug(string name)
        {
            // Decompose so accented letters keep their base letter.
            try { name = name.Normalize(NormalizationForm.FormD); }
            catch (ArgumentException) { } // unpaired surrogate: use the name as it is

            var sb = new StringBuilder(name.Length);
            foreach (char raw in name)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark) continue;
                char c = char.ToLowerInvariant(raw);
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '.') sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            return sb.ToString().Trim(Edges);
        }
    }
}
