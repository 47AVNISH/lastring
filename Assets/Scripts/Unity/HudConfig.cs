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
        Pause = 11,
        Fpp = 12,
        Crouch = 13,
        Prone = 14,
        Shoulder = 15,
    }

    /// <summary>Player-customisable touch layout (CODM/PUBGM style): every
    /// button's centre is stored as a fraction of the safe canvas, so a
    /// layout authored on one phone/resolution lands in the same relative
    /// spot on another. Size is stored per control as a multiplier of the
    /// shipped radius. Only a control the player actually changed is saved,
    /// so existing installs keep the shipped layout.
    ///
    /// Radius() is the single source of truth: drawing, hit-testing and the
    /// editor rings all read it, so a resized button can never draw at one
    /// size and accept taps at another.</summary>
    public static class HudConfig
    {
        public static int Count => 16;

        // Kept modest: below 60% a control gets fiddly to hit, above 180% it
        // swallows neighbouring buttons on a phone canvas.
        public const float MinScale = 0.6f;
        public const float MaxScale = 1.8f;
        public const float ScaleStep = 0.1f;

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

        /// <summary>Number of controls the player has resized (diag header,
        /// so a device log proves size changes persisted too).</summary>
        public static int SizeCount
        {
            get
            {
                EnsureLoaded();
                int n = 0;
                for (int i = 0; i < Count; i++) if (_resized[i]) n++;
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
            new Vector2( -46f,   34f),  // Pause: from top-right
            new Vector2(-118f,   34f),  // TPP/FPP: from top-right
            new Vector2(-575f, -300f),  // Crouch
            new Vector2(-680f, -410f),  // Prone
            new Vector2(-190f,   34f),  // Shoulder swap: from top-right
        };

        private static readonly float[] Rad =
        {
            76f, 52f, 48f, 48f, 48f, 48f, 54f, 54f, 50f, 54f, 34f, 30f, 34f,
            42f, 42f, 32f
        };

        private static readonly string[] Label =
        {
            "FIRE", "JUMP", "RELOAD", "SWAP", "GRENADE", "MEDKIT",
            "REVIVE", "ENTER", "ABILITY", "ADS", "K/D", "PAUSE", "VIEW",
            "CROUCH", "PRONE", "SHOULDER"
        };

        /// <summary>Controls anchored to the TOP-right (GUI y grows down);
        /// every other control hangs off the bottom-right corner.</summary>
        private static bool TopAnchored(int i) =>
            i == (int)HudCtrl.Score || i == (int)HudCtrl.Pause || i == (int)HudCtrl.Fpp
            || i == (int)HudCtrl.Shoulder;

        private static readonly Vector2[] _pos = new Vector2[Count];
        private static readonly bool[] _custom = new bool[Count];
        private static readonly float[] _scale = new float[Count];
        private static readonly bool[] _resized = new bool[Count];
        private static bool _loaded;

        public static float Radius(int i) => Rad[i] * Scale(i);
        public static string Name(int i) => Label[i];

        /// <summary>Size multiplier for a control (1 = shipped radius).</summary>
        public static float Scale(int i)
        {
            EnsureLoaded();
            return _scale[i] <= 0f ? 1f : _scale[i];
        }

        /// <summary>Default centre in GUI units for the current canvas.</summary>
        public static Vector2 Default(int i)
        {
            // Score/Pause/View are anchored to the TOP-right (GUI y grows
            // down), every other control to the bottom-right.
            return TopAnchored(i)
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
            float m = Radius(i) + 6f;
            gui.x = Mathf.Clamp(gui.x, m, Mathf.Max(m, HudLayout.W - m));
            gui.y = Mathf.Clamp(gui.y, m, Mathf.Max(m, HudLayout.H - m));
            _pos[i] = new Vector2(gui.x / Mathf.Max(1f, HudLayout.W),
                                 gui.y / Mathf.Max(1f, HudLayout.H));
            _custom[i] = true;
        }

        /// <summary>Resize a control. The anchored position is re-clamped so
        /// a button grown near an edge slides inward instead of hanging off
        /// the canvas; shrinking leaves the anchor alone.</summary>
        public static void SetScale(int i, float s)
        {
            EnsureLoaded();
            float old = Radius(i);
            _scale[i] = Mathf.Clamp(s, MinScale, MaxScale);
            _resized[i] = true;
            if (Radius(i) > old) SetPos(i, Pos(i));
        }

        /// <summary>Which control is under a GUI point (nearest that contains
        /// it), or -1. Used by the edit mode's drag pick-up.</summary>
        public static int Hit(Vector2 gui)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                // Small circular controls (pause/view/K-D) sit close together,
                // so their pick-up radius needs less slop or the neighbour
                // steals the tap.
                float r = Radius(i) + (Radius(i) < 40f ? 10f : 22f);
                float d = (gui - Pos(i)).sqrMagnitude;
                if (d <= r * r && d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public static void Save()
        {
            for (int i = 0; i < Count; i++)
            {
                if (_custom[i])
                {
                    PlayerPrefs.SetFloat("hud." + i + ".x", _pos[i].x);
                    PlayerPrefs.SetFloat("hud." + i + ".y", _pos[i].y);
                }
                if (_resized[i]) PlayerPrefs.SetFloat("hud." + i + ".s", _scale[i]);
            }
            PlayerPrefs.Save();
        }

        public static void ResetAll()
        {
            for (int i = 0; i < Count; i++)
            {
                _custom[i] = false;
                _resized[i] = false;
                _pos[i] = Vector2.zero;
                _scale[i] = 0f;
                PlayerPrefs.DeleteKey("hud." + i + ".x");
                PlayerPrefs.DeleteKey("hud." + i + ".y");
                PlayerPrefs.DeleteKey("hud." + i + ".s");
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
                float s = PlayerPrefs.GetFloat("hud." + i + ".s", -9999f);
                if (s > -9000f)
                {
                    _scale[i] = Mathf.Clamp(s, MinScale, MaxScale);
                    _resized[i] = true;
                }
            }
        }
    }
}
