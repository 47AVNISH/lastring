using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LastRing.Core
{
    /// <summary>Player-authored arena dressing for the in-game map maker.
    ///
    /// Pieces sit on a <see cref="Cell"/>-metre grid in cell coordinates, so a
    /// whole arena is a few hundred bytes of text: small enough to travel in
    /// the join handshake (clients rebuild the identical layout) and cheap to
    /// keep in <see cref="PlayerPrefs"/>-style storage. The layout is applied
    /// *after* the procedural map has been built, so it can never move a
    /// building, tree, crate or loot spawn - it only adds cover.</summary>
    public static class MapLayout
    {
        /// <summary>Metres per cell. Fine enough for cover, coarse enough that
        /// a thumb on a phone can hit the cell it means.</summary>
        public const int Cell = 2;

        /// <summary>Cells from the centre. Keeps hand-placed walls inside the
        /// arena and away from the outfield.</summary>
        public const int Radius = 28;

        /// <summary>Palette size. Indices are stable: they are serialised.
        /// 6 and 7 were appended after v1.18 shipped, so old layouts still
        /// load (and old builds simply dropped the unknown types).
        ///
        /// 8..13 are v1.20 **markers** (phase 3): spawn pads, Domination
        /// flags and vehicle pads. They are not solid cover; they tell the
        /// arena where the modes should put things.</summary>
        public const int Palette = 14;

        public const int FirstMarker = 8;
        public const int SpawnA = 8, SpawnB = 9;
        public const int FlagA = 10, FlagB = 11, FlagC = 12;
        public const int VehiclePad = 13;
        public const int MaxVehiclePads = 2;

        public static bool IsMarker(int type) => type >= FirstMarker && type < Palette;

        /// <summary>Hard ceiling on stored pieces. `Solids` is scanned
        /// linearly by movement, bullets and bots, so a layout has to stay in
        /// the low hundreds to keep an 8-player match at 50 Hz on a phone.
        /// The editor shows the count against this and refuses the extra
        /// piece; a decoded share code is truncated to it as well.</summary>
        public const int MaxPieces = 240;

        public struct Piece
        {
            public byte Type;
            public sbyte X;
            public sbyte Z;
            public byte Rot;    // quarter turns, 0..3
        }

        public static readonly List<Piece> List = new List<Piece>();

        /// <summary>Whether the saved layout is used when a match starts.
        /// Host-controlled; travels to clients as "no layout" when off.</summary>
        public static bool Enabled = true;

        /// <summary>Per-map rules (v1.20 phase 3). Travelling in the same
        /// layout code as the pieces, so a client builds the identical match.
        /// <see cref="Mode"/> -1 keeps the lobby's mode; 0..3 forces one
        /// (0 BR, 1 TDM, 2 Domination, 3 Gun Game). <see cref="Score"/> 0 and
        /// <see cref="Minutes"/> 0 mean "use the mode's own default".</summary>
        public static int Mode = -1;
        public static int Score = 0;
        public static int Minutes = 0;

        public const int MinScore = 10, MaxScore = 500;
        public const int MinMinutes = 1, MaxMinutes = 30;

        public static bool HasRules => Mode >= 0 || Score > 0 || Minutes > 0;

        /// <summary>The mode a lobby choice resolves to once this map's rule
        /// is applied: a forced mode wins, otherwise the lobby's own pick.</summary>
        public static int EffectiveMode(int lobbyMode)
        {
            int m = Mode >= 0 ? Mode : lobbyMode;
            return m < 0 ? 0 : m > 3 ? 3 : m;
        }

        /// <summary>Forget pieces and rules (a full reset, e.g. a deleted map).</summary>
        public static void Reset()
        {
            List.Clear();
            Mode = -1;
            Score = 0;
            Minutes = 0;
        }

        public static string RulesText(int currentMode = -1)
        {
            if (!HasRules) return "";
            int m = Mode >= 0 ? Mode : currentMode;
            string[] names = { "BR", "TDM", "DOM", "GUN GAME" };
            string s = "";
            if (Mode >= 0 && Mode < 4) s += names[Mode];
            if (Score > 0) s += (s.Length > 0 ? "  ·  " : "") + "SCORE " + Score;
            if (Minutes > 0) s += (s.Length > 0 ? "  ·  " : "") + Minutes + " MIN";
            return s;
        }

        public static string Name(int type)
        {
            switch (type)
            {
                case 0: return "WALL";
                case 1: return "CRATE";
                case 2: return "CONTAINER";
                case 3: return "LOW WALL";
                case 4: return "TOWER";
                case 5: return "BARRIER";
                case 6: return "DOORWAY";
                case 7: return "PILLAR";
                case SpawnA: return "SPAWN A";
                case SpawnB: return "SPAWN B";
                case FlagA: return "FLAG A";
                case FlagB: return "FLAG B";
                case FlagC: return "FLAG C";
                case VehiclePad: return "CAR PAD";
                default: return "PIECE";
            }
        }

        /// <summary>Palette colour per piece type, as 0xRRGGBB. Kept in Core so
        /// the editor swatch, the placed mesh and the minimap all agree.</summary>
        public static int ColorOf(int type)
        {
            switch (type)
            {
                case 0: return 0x9AA0A6;   // concrete wall
                case 1: return 0xA9814B;   // timber crate
                case 2: return 0x3E6B7A;   // shipping container
                case 3: return 0xB0A48A;   // sandbag low wall
                case 4: return 0x7C838B;   // scaffold tower
                case 5: return 0xC0662A;   // plastic barrier
                case 6: return 0x8D939A;   // doorway wall
                case 7: return 0x74797F;   // concrete pillar
                case SpawnA: return 0x3D7BD9;// alpha spawn pad
                case SpawnB: return 0xD8574A;// bravo spawn pad
                case FlagA: return 0x4FA3E0; // domination flag blue
                case FlagB: return 0xE0C24F; // domination flag amber
                case FlagC: return 0x64C46A; // domination flag green
                case VehiclePad: return 0xE0A33C; // vehicle pad
                default: return 0x74797F;
            }
        }

        /// <summary>Solid extent of a piece in metres, already rotated. The
        /// gameplay AABB and the visual mesh both come from this, so a wall
        /// can never be wider than the thing bullets stop on.</summary>
        public static void Extent(int type, int rot,
            out float w, out float d, out float h)
        {
            float bw, bd, bh;
            switch (type)
            {
                case 0: bw = 2.00f; bd = 0.42f; bh = 2.60f; break;  // WALL
                case 1: bw = 1.62f; bd = 1.62f; bh = 1.62f; break;  // CRATE
                case 2: bw = 2.00f; bd = 1.90f; bh = 2.60f; break;  // CONTAINER
                case 3: bw = 2.00f; bd = 0.46f; bh = 1.15f; break;  // LOW WALL
                case 4: bw = 1.70f; bd = 1.70f; bh = 3.40f; break;  // TOWER
                case 5: bw = 2.00f; bd = 0.72f; bh = 1.40f; break;  // BARRIER
                case 6: bw = 2.00f; bd = 0.44f; bh = 2.60f; break;  // DOORWAY
                case 7: bw = 0.62f; bd = 0.62f; bh = 3.60f; break;  // PILLAR
                default: bw = 1.90f; bd = 1.90f; bh = 0.08f; break; // markers: flat pads
            }

            if ((rot & 1) != 0) { w = bd; d = bw; }
            else { w = bw; d = bd; }
            h = bh;
        }

        /// <summary>Whether a piece's rotated footprint stays inside the
        /// editable ring. Rotated walls are thin, so a cell is always legal;
        /// this exists for callers placing at arbitrary offsets.</summary>
        public static bool Inside(float worldX, float worldZ)
        {
            float limit = Radius * (float)Cell;
            return worldX >= -limit && worldX <= limit
                && worldZ >= -limit && worldZ <= limit;
        }

        public static int Count => List.Count;

        public static int CountType(int type)
        {
            int n = 0;
            for (int i = 0; i < List.Count; i++)
                if (List[i].Type == type) n++;
            return n;
        }

        /// <summary>Place (or replace) the piece occupying a cell. Replacing
        /// is always allowed (it does not grow the list); adding past
        /// <see cref="MaxPieces"/> is ignored, and <see cref="IsFull"/> lets
        /// the editor say why.
        ///
        /// Markers follow their own caps: spawn pads and flags are unique
        /// (placing one moves the old one), vehicle pads allow
        /// <see cref="MaxVehiclePads"/>.</summary>
        public static void Add(int type, int x, int z, int rot)
        {
            if (x < -Radius || x > Radius || z < -Radius || z > Radius) return;
            if (type < 0 || type >= Palette) return;

            bool sameCell = false;
            for (int i = 0; i < List.Count; i++)
                if (List[i].X == x && List[i].Z == z) sameCell = List[i].Type == type;
            Erase(x, z);

            if (IsMarker(type))
            {
                if (type == VehiclePad)
                {
                    if (!sameCell && CountType(type) >= MaxVehiclePads) return;
                }
                else
                {
                    for (int i = List.Count - 1; i >= 0; i--)
                        if (List[i].Type == type) List.RemoveAt(i);
                }
                // Moving a marker or covering a cell never grows past the cap;
                // a brand-new marker at the cap would, so it is refused.
                if (List.Count >= MaxPieces && !sameCell) return;
                List.Add(new Piece { Type = (byte)type, X = (sbyte)x, Z = (sbyte)z, Rot = 0 });
                return;
            }

            // Erase can only shrink; anything at the cap now would be new.
            if (List.Count >= MaxPieces) return;

            List.Add(new Piece
            {
                Type = (byte)type,
                X = (sbyte)x,
                Z = (sbyte)z,
                Rot = (byte)(((rot % 4) + 4) % 4),
            });
        }

        /// <summary>World position of the <paramref name="index"/>-th marker of
        /// a type, if the layout has one. Lets the sim and the builder read
        /// spawn / flag / vehicle overrides without scanning pieces themselves.</summary>
        public static bool FindMarker(int type, int index, out float wx, out float wz)
        {
            for (int i = 0; i < List.Count; i++)
            {
                if (List[i].Type != type) continue;
                if (index-- > 0) continue;
                wx = WorldX(List[i].X);
                wz = WorldZ(List[i].Z);
                return true;
            }
            wx = wz = 0f;
            return false;
        }

        public static bool FindMarker(int type, out float wx, out float wz) =>
            FindMarker(type, 0, out wx, out wz);

        /// <summary>True when the layout has hit <see cref="MaxPieces"/>.</summary>
        public static bool IsFull => List.Count >= MaxPieces;

        /// <summary>Whether a cell already holds a piece. The editor uses it to
        /// allow replacing a piece at the cap while refusing new ones.</summary>
        public static bool HasPiece(int x, int z)
        {
            for (int i = 0; i < List.Count; i++)
                if (List[i].X == x && List[i].Z == z) return true;
            return false;
        }

        /// <summary>Remove whatever occupies a cell. Returns the removed count
        /// so the editor can report "nothing there".</summary>
        public static int Erase(int x, int z)
        {
            int removed = 0;
            for (int i = List.Count - 1; i >= 0; i--)
            {
                if (List[i].X == x && List[i].Z == z)
                {
                    List.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        public static void Clear() => List.Clear();

        /// <summary>Serialise to "v2;mode,score,minutes;t,x,z,r;...". Empty
        /// string = no layout and no rules. v2 (v1.20 phase 3) carries the
        /// per-map rules in the first field; v1 codes from older builds still
        /// decode (with no rules).</summary>
        public static string Encode()
        {
            if (List.Count == 0 && !HasRules) return "";
            var sb = new StringBuilder("v2");
            sb.Append(';')
              .Append(Mode.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(Score.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(Minutes.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < List.Count; i++)
            {
                var p = List[i];
                sb.Append(';')
                  .Append(p.Type.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.X.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Z.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Rot.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Parse a layout produced by <see cref="Encode"/> (v1 or v2).
        /// Tolerance is deliberate: a malformed or truncated payload yields a
        /// smaller layout rather than an exception in the middle of a join,
        /// and anything past <see cref="MaxPieces"/> is dropped so a shared
        /// code cannot smuggle a match-killing solid count past the editor.</summary>
        public static void Decode(string s)
        {
            List.Clear();
            Mode = -1;
            Score = 0;
            Minutes = 0;
            if (string.IsNullOrEmpty(s)) return;

            var parts = s.Split(';');
            if (parts.Length == 0) return;
            int start;
            if (parts[0] == "v1") start = 1;
            else if (parts[0] == "v2")
            {
                start = 2;
                if (parts.Length > 1)
                {
                    var h = parts[1].Split(',');
                    if (h.Length == 3
                        && int.TryParse(h[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)
                        && int.TryParse(h[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int score)
                        && int.TryParse(h[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins))
                    {
                        Mode = mode >= 0 && mode <= 3 ? mode : -1;
                        Score = score < 0 ? 0 : score > MaxScore ? MaxScore : score;
                        Minutes = mins < 0 ? 0 : mins > MaxMinutes ? MaxMinutes : mins;
                    }
                }
            }
            else return;

            for (int i = start; i < parts.Length && List.Count < MaxPieces; i++)
            {
                var f = parts[i].Split(',');
                if (f.Length != 4) continue;
                if (!byte.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte type)) continue;
                if (!sbyte.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte x)) continue;
                if (!sbyte.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte z)) continue;
                if (!byte.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte rot)) continue;
                if (type >= Palette) continue;
                if (x < -Radius || x > Radius || z < -Radius || z > Radius) continue;

                List.Add(new Piece { Type = type, X = x, Z = z, Rot = (byte)(rot & 3) });
            }
        }

        /// <summary>World-space centre of a cell (the map is centred on 0,0).</summary>
        public static float WorldX(int cellX) => cellX * (float)Cell;

        public static float WorldZ(int cellZ) => cellZ * (float)Cell;

        /// <summary>Nearest cell for a world position.</summary>
        public static int CellOf(float world) =>
            (int)Math.Round(world / Cell, MidpointRounding.AwayFromZero);
    }
}
