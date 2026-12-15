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
            if (MapLayout.Count == 0)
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
            MapLayout.Clear();
            PlayerPrefs.DeleteKey(Key(mapId));
            PlayerPrefs.Save();
        }
    }
}
