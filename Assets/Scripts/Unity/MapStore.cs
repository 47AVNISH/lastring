using LastRing.Core;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Persistence for <see cref="MapLayout"/>: one layout per arena,
    /// stored as the same compact text that travels in the join handshake.
    /// Lives in the Unity layer because Core stays engine-free (the test
    /// project compiles Core on its own).</summary>
    public static class MapStore
    {
        private const string KeyPrefix = "mml.";
        private const string EnabledKey = "mml.on";

        private static string Key(int mapId) => KeyPrefix + mapId;

        public static bool Has(int mapId) =>
            PlayerPrefs.GetString(Key(mapId), "").Length > 0;

        /// <summary>Read the saved layout for an arena into
        /// <see cref="MapLayout.List"/>. A missing key means "no layout", not
        /// an error: the procedural map is the default game.</summary>
        public static void Load(int mapId)
        {
            MapLayout.Decode(PlayerPrefs.GetString(Key(mapId), ""));
            MapLayout.Enabled = PlayerPrefs.GetInt(EnabledKey, 1) != 0;
        }

        public static void Save(int mapId)
        {
            // A rules-only map (no cover pieces) is still a real map.
            if (MapLayout.Count == 0 && !MapLayout.HasRules)
            {
                PlayerPrefs.DeleteKey(Key(mapId));
            }
            else
            {
                PlayerPrefs.SetString(Key(mapId), MapLayout.Encode());
            }
            PlayerPrefs.SetInt(EnabledKey, MapLayout.Enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void Clear(int mapId)
        {
            MapLayout.Reset();
            PlayerPrefs.DeleteKey(Key(mapId));
            PlayerPrefs.Save();
        }

        /* ---------------- named map library (v1.20 phase 3) ----------------
         * A small shelf of named share codes, independent of the per-arena
         * slot: authors save a build ("TDM Yard"), load it onto the current
         * arena later, or delete it. Codes are the same MapLayout.Encode()
         * text the clipboard copies, so a library entry can still be imported
         * on another machine by pasting its code. */

        public const int MaxLibrary = 12;
        private const string LibCountKey = "mml.lib.n";

        public static int LibraryCount =>
            Mathf.Clamp(PlayerPrefs.GetInt(LibCountKey, 0), 0, MaxLibrary);

        public static string LibraryName(int i) =>
            i >= 0 && i < LibraryCount ? PlayerPrefs.GetString("mml.lib." + i + ".n", "") : "";

        public static string LibraryCode(int i) =>
            i >= 0 && i < LibraryCount ? PlayerPrefs.GetString("mml.lib." + i + ".c", "") : "";

        /// <summary>Store a layout code under a player-chosen name. The same
        /// name overwrites its slot; otherwise the entry is appended. False
        /// only when the name is empty, the code is empty, or the shelf is full.</summary>
        public static bool LibrarySave(string name, string code)
        {
            name = CleanName(name);
            if (name.Length == 0 || string.IsNullOrEmpty(code)) return false;
            int n = LibraryCount;
            int slot = -1;
            for (int i = 0; i < n; i++)
            {
                if (string.Equals(LibraryName(i), name, System.StringComparison.OrdinalIgnoreCase))
                {
                    slot = i;
                    break;
                }
            }
            if (slot < 0)
            {
                if (n >= MaxLibrary) return false;
                slot = n;
                PlayerPrefs.SetInt(LibCountKey, n + 1);
            }
            PlayerPrefs.SetString("mml.lib." + slot + ".n", name);
            PlayerPrefs.SetString("mml.lib." + slot + ".c", code);
            PlayerPrefs.Save();
            return true;
        }

        public static bool LibraryDelete(int i)
        {
            int n = LibraryCount;
            if (i < 0 || i >= n) return false;
            for (int k = i; k < n - 1; k++)
            {
                PlayerPrefs.SetString("mml.lib." + k + ".n", LibraryName(k + 1));
                PlayerPrefs.SetString("mml.lib." + k + ".c", LibraryCode(k + 1));
            }
            PlayerPrefs.DeleteKey("mml.lib." + (n - 1) + ".n");
            PlayerPrefs.DeleteKey("mml.lib." + (n - 1) + ".c");
            PlayerPrefs.SetInt(LibCountKey, n - 1);
            PlayerPrefs.Save();
            return true;
        }

        /// <summary>Uppercase, trim, strip layout-code delimiters, cap at 16
        /// characters — the shelf stores names in plain PlayerPrefs strings.</summary>
        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new System.Text.StringBuilder(16);
            foreach (char c in name.Trim())
            {
                if (c == ';' || c == '\n' || c == '\r' || c == '\t') continue;
                sb.Append(char.ToUpperInvariant(c));
                if (sb.Length >= 16) break;
            }
            return sb.ToString().Trim();
        }
    }
}
