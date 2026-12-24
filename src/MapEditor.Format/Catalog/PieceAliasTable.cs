using System;
using System.Collections.Generic;
using System.Linq;

namespace MapEditor.Format.Catalog
{
    /// <summary>
    /// Old piece id -&gt; canonical id (+ a payload, e.g. the old instance's native rotation). Each alias has
    /// exactly one target; registering the same alias for a different target is refused (first one wins and
    /// the conflict is reported), so resolution never depends on registration order silently.
    /// Legacy prop ids <c>&lt;anyLevel&gt;/prop/&lt;path&gt;</c> of shared biome prefabs resolve whatever level prefix they
    /// carry: they are registered under the level-free key <c>prop:&lt;path&gt;</c>.
    /// </summary>
    public sealed class PieceAliasTable<T>
    {
        public struct Entry
        {
            public string Target;
            public T Payload;
        }

        private readonly Dictionary<string, Entry> _map = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly List<string> _conflicts = new List<string>();

        public int Count => _map.Count;
        public IReadOnlyList<string> Conflicts => _conflicts;

        /// <summary>Level-free key for a shared (biome) prop path.</summary>
        public static string SharedPropKey(string legacyPropKey) => "prop:" + legacyPropKey;

        /// <summary>Registers <paramref name="alias"/>. Returns false (and records a conflict) if it already points elsewhere.</summary>
        public bool Add(string alias, string target, T payload)
        {
            if (string.IsNullOrEmpty(alias) || string.IsNullOrEmpty(target)) return false;
            if (_map.TryGetValue(alias, out var e))
            {
                if (e.Target == target) return true;
                _conflicts.Add($"{alias} -> {e.Target} (kept), {target} (refused)");
                return false;
            }
            _map.Add(alias, new Entry { Target = target, Payload = payload });
            return true;
        }

        /// <summary>Exact alias, then (for legacy <c>&lt;level&gt;/prop/&lt;path&gt;</c>) the shared prop key.</summary>
        public bool TryResolve(string id, out Entry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(id)) return false;
            if (_map.TryGetValue(id, out entry)) return true;
            if (PieceIds.TryParseLegacy(id, out _, out var kind, out var key) && kind == "prop")
                return _map.TryGetValue(SharedPropKey(key), out entry);
            return false;
        }

        /// <summary>All aliases, ordinal-sorted.</summary>
        public IEnumerable<KeyValuePair<string, Entry>> Sorted() => _map.OrderBy(kv => kv.Key, StringComparer.Ordinal);

        public void Clear() { _map.Clear(); _conflicts.Clear(); }
    }
}
