using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Every movable touch control. Order is part of the save
    /// format (PlayerPrefs keys use the index), so append only.</summary>
    public enum HudCtrl
    {
        Fire = 0,
        Jump = 1,
        Reload = 2,
        Switch = 3,
        Grenade = 4,
        Medkit = 5,
        Revive = 6,
        Enter = 7,
        Ability = 8,
        Aim = 9,
        Score = 10,
    }

    /// <summary>Player-customisable touch layout (CODM/PUBGM style): every
    /// button's centre is stored as a fraction of the safe canvas, so a
    /// layout authored on one phone/resolution lands in the same relative
    /// spot on another. Defaults are the hand-tuned positions this build
    /// shipped with; only a control the player actually dragged is saved.
    ///
    /// The radii stay fixed — moving a button changes its anchor, not its
    /// reach — which keeps the hit-test and the drawing in lockstep.
    /// Existing installs have no "hud." keys, so they keep the defaults.</summary>
    public static class HudConfig
    {
        public static int Count => 11;

        /// <summary>Number of controls the player has actually moved (shown
        /// in the diag header so a device log proves the layout was saved).</summary>
        public static int CustomCount
        {
            get
            {
                EnsureLoaded();
                int n = 0;
                for (int i = 0; i < Count; i++) if (_custom[i]) n++;
                return n;
            }
        }

        // Centre offset from the bottom-right corner (GUI units), matching
        // the layout this build has always used.
        private static readonly Vector2[] Off =
        {
            new Vector2(-150f, -160f),  // Fire
            new Vector2(-320f,  -95f),  // Jump
            new Vector2(-310f, -255f),  // Reload
            new Vector2(-150f, -350f),  // Switch
            new Vector2(-470f, -170f),  // Grenade
            new Vector2(-460f, -320f),  // Medkit
            new Vector2(-310f, -425f),  // Revive
            new Vector2(-475f, -432f),  // Enter
            new Vector2(-485f,  -55f),  // Ability
            new Vector2(-620f, -140f),  // Aim
            new Vector2( -74f,  148f),  // Score: from top-right
        };

        private static readonly float[] Rad =
        {
            76f, 52f, 48f, 48f, 48f, 48f, 54f, 54f, 50f, 54f, 34f
        };

        private static readonly string[] Label =
        {
            "FIRE", "JUMP", "RELOAD", "SWAP", "GRENADE", "MEDKIT",
            "REVIVE", "ENTER", "ABILITY", "ADS", "K/D"
        };

        private static readonly Vector2[] _pos = new Vector2[Count];
        private static readonly bool[] _custom = new bool[Count];
        private static bool _loaded;

        public static float Radius(int i) => Rad[i];
        public static string Name(int i) => Label[i];

        /// <summary>Default centre in GUI units for the current canvas.</summary>
        public static Vector2 Default(int i)
        {
            // Score is anchored to the TOP-right (GUI y grows down), every
            // other control to the bottom-right.
            return i == (int)HudCtrl.Score
                ? new Vector2(HudLayout.W + Off[i].x, Off[i].y)
                : new Vector2(HudLayout.W + Off[i].x, HudLayout.H + Off[i].y);
        }

        public static Vector2 Pos(int i)
        {
            EnsureLoaded();
            if (!_custom[i]) return Default(i);
            return new Vector2(_pos[i].x * HudLayout.W, _pos[i].y * HudLayout.H);
        }

        /// <summary>Move a control to a GUI point, kept fully on-canvas.</summary>
        public static void SetPos(int i, Vector2 gui)
        {
            EnsureLoaded();
            float m = Rad[i] + 6f;
            gui.x = Mathf.Clamp(gui.x, m, Mathf.Max(m, HudLayout.W - m));
            gui.y = Mathf.Clamp(gui.y, m, Mathf.Max(m, HudLayout.H - m));
            _pos[i] = new Vector2(gui.x / Mathf.Max(1f, HudLayout.W),
                                 gui.y / Mathf.Max(1f, HudLayout.H));
            _custom[i] = true;
        }

        /// <summary>Which control is under a GUI point (nearest that contains
        /// it), or -1. Used by the edit mode's drag pick-up.</summary>
        public static int Hit(Vector2 gui)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                float r = Rad[i] + 22f;   // a little slop for fat fingers
                float d = (gui - Pos(i)).sqrMagnitude;
                if (d <= r * r && d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public static void Save()
        {
            for (int i = 0; i < Count; i++)
            {
                if (!_custom[i]) continue;
                PlayerPrefs.SetFloat("hud." + i + ".x", _pos[i].x);
                PlayerPrefs.SetFloat("hud." + i + ".y", _pos[i].y);
            }
            PlayerPrefs.Save();
        }

        public static void ResetAll()
        {
            for (int i = 0; i < Count; i++)
            {
                _custom[i] = false;
                _pos[i] = Vector2.zero;
                PlayerPrefs.DeleteKey("hud." + i + ".x");
                PlayerPrefs.DeleteKey("hud." + i + ".y");
            }
            PlayerPrefs.Save();
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            for (int i = 0; i < Count; i++)
            {
                float x = PlayerPrefs.GetFloat("hud." + i + ".x", -9999f);
                float y = PlayerPrefs.GetFloat("hud." + i + ".y", -9999f);
                if (x > -9000f && y > -9000f)
                {
                    _pos[i] = new Vector2(Mathf.Clamp01(x), Mathf.Clamp01(y));
                    _custom[i] = true;
                }
            }
        }
    }
}
