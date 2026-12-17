using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Cosmetic palettes — procedurally tinted, no downloaded
    /// assets. Team colour stays in every outfit (mixed 40-60% into the
    /// torso/helmet) so Alpha and Bravo remain readable at a distance while
    /// players still look distinct.</summary>
    public static class Skins
    {
        public const int OutfitCount = 6;
        public const int WeaponCount = 6;
        public const int VehicleCount = 6;
        public const int CharCount = 4;

        public static readonly string[] OutfitNames =
        { "RANGER", "JUNGLE", "DESERT", "URBAN", "ARCTIC", "NIGHT OPS" };

        public static readonly string[] WeaponNames =
        { "STANDARD", "MIDNIGHT", "DESERT FOX", "DIGITAL", "GOLD", "NEON" };

        public static readonly string[] VehicleNames =
        { "OLIVE", "SAND", "URBAN", "CRIMSON", "ICE", "BLACK" };

        /// <summary>Optional imported bodies (v1.20). Index 0 is the shipped
        /// procedural soldier; 1..3 are CC0 grab3d.com rigged characters that
        /// only replace the LOCAL player's body when the file is present, so a
        /// missing model always falls back to the soldier.</summary>
        public static readonly string[] CharNames =
        { "DEFAULT", "HOODED ROGUE", "GUITARIST", "SAMURAI" };

        private static readonly string[] CharKeys =
        {
            null,
            "Characters/hooded-rogue-rigged",
            "Characters/guitarist-rigged",
            "Characters/samurai-rigged",
        };

        public static string CharKey(int idx)
        {
            int i = ((idx % CharCount) + CharCount) % CharCount;
            return CharKeys[i];
        }

        /// <summary>Locker swatch colours for a body choice: a readable
        /// three-band card without rendering a full character preview.</summary>
        public static Color[] CharSwatch(int idx)
        {
            switch (((idx % CharCount) + CharCount) % CharCount)
            {
                case 1: return new[] { new Color(0.30f, 0.27f, 0.40f),
                    new Color(0.55f, 0.50f, 0.62f), new Color(0.20f, 0.18f, 0.26f) };
                case 2: return new[] { new Color(0.56f, 0.24f, 0.20f),
                    new Color(0.30f, 0.36f, 0.52f), new Color(0.80f, 0.74f, 0.60f) };
                case 3: return new[] { new Color(0.28f, 0.25f, 0.26f),
                    new Color(0.72f, 0.18f, 0.16f), new Color(0.80f, 0.64f, 0.30f) };
                default: return new[] { new Color(0.40f, 0.44f, 0.50f),
                    new Color(0.22f, 0.25f, 0.30f), new Color(0.62f, 0.66f, 0.72f) };
            }
        }

        private static readonly Color AlphaTeam = new Color(0.25f, 0.5f, 0.95f);
        private static readonly Color BravoTeam = new Color(0.95f, 0.32f, 0.28f);

        private static Color TeamColor(Team t) =>
            t == Team.Alpha ? AlphaTeam : BravoTeam;

        /// <summary>Outfit palette. Index 0 is the shipped ranger look.</summary>
        public static void Outfit(Team team, int idx,
            out Color torso, out Color helmet, out Color vest,
            out Color sleeve, out Color pants)
        {
            Color tc = TeamColor(team);
            Color Team(Color c, float w) => Color.Lerp(c, tc, w);

            switch (((idx % OutfitCount) + OutfitCount) % OutfitCount)
            {
                default:
                case 0: // RANGER — team colour, the original look
                    torso = tc;
                    helmet = tc * 0.55f;
                    vest = new Color(0.16f, 0.17f, 0.19f);
                    sleeve = tc * 0.8f;
                    pants = new Color(0.20f, 0.22f, 0.26f);
                    break;

                case 1: // JUNGLE — faded olive with a team wash
                    torso = Team(new Color(0.30f, 0.38f, 0.20f), 0.45f);
                    helmet = Team(new Color(0.20f, 0.27f, 0.14f), 0.45f);
                    vest = new Color(0.22f, 0.25f, 0.15f);
                    sleeve = Team(new Color(0.26f, 0.33f, 0.18f), 0.40f);
                    pants = new Color(0.27f, 0.29f, 0.20f);
                    break;

                case 2: // DESERT — sand and leather
                    torso = Team(new Color(0.66f, 0.56f, 0.36f), 0.45f);
                    helmet = Team(new Color(0.55f, 0.45f, 0.28f), 0.45f);
                    vest = new Color(0.34f, 0.27f, 0.18f);
                    sleeve = Team(new Color(0.58f, 0.49f, 0.32f), 0.40f);
                    pants = new Color(0.42f, 0.35f, 0.24f);
                    break;

                case 3: // URBAN — concrete greys with a team edge
                    torso = Team(new Color(0.46f, 0.48f, 0.52f), 0.50f);
                    helmet = Team(new Color(0.32f, 0.34f, 0.38f), 0.50f);
                    vest = new Color(0.18f, 0.19f, 0.21f);
                    sleeve = Team(new Color(0.40f, 0.42f, 0.46f), 0.45f);
                    pants = new Color(0.24f, 0.25f, 0.28f);
                    break;

                case 4: // ARCTIC — snow white with cold blue gear
                    torso = Team(new Color(0.86f, 0.89f, 0.93f), 0.30f);
                    helmet = Team(new Color(0.92f, 0.95f, 0.99f), 0.26f);
                    vest = new Color(0.55f, 0.62f, 0.70f);
                    sleeve = Team(new Color(0.80f, 0.84f, 0.90f), 0.30f);
                    pants = new Color(0.60f, 0.65f, 0.72f);
                    break;

                case 5: // NIGHT OPS — black kit, team stripe only
                    torso = Team(new Color(0.11f, 0.12f, 0.14f), 0.40f);
                    helmet = Team(new Color(0.07f, 0.08f, 0.10f), 0.38f);
                    vest = new Color(0.10f, 0.11f, 0.13f);
                    sleeve = Team(new Color(0.13f, 0.14f, 0.17f), 0.36f);
                    pants = new Color(0.10f, 0.11f, 0.13f);
                    break;
            }
        }

        /// <summary>Gun finish: body / metal / furniture. The rarity accent
        /// stays separate, so a gold skin on a legendary gun still shows its
        /// legendary glow ring.</summary>
        public static void Weapon(int idx, out Color body, out Color metal,
            out Color furniture)
        {
            switch (((idx % WeaponCount) + WeaponCount) % WeaponCount)
            {
                default:
                case 0: // STANDARD
                    body = new Color(0.24f, 0.25f, 0.29f);
                    metal = new Color(0.15f, 0.15f, 0.18f);
                    furniture = new Color(0.40f, 0.29f, 0.18f);
                    break;
                case 1: // MIDNIGHT
                    body = new Color(0.10f, 0.12f, 0.20f);
                    metal = new Color(0.05f, 0.06f, 0.09f);
                    furniture = new Color(0.12f, 0.17f, 0.28f);
                    break;
                case 2: // DESERT FOX
                    body = new Color(0.52f, 0.42f, 0.27f);
                    metal = new Color(0.30f, 0.28f, 0.24f);
                    furniture = new Color(0.42f, 0.31f, 0.19f);
                    break;
                case 3: // DIGITAL
                    body = new Color(0.26f, 0.34f, 0.22f);
                    metal = new Color(0.18f, 0.22f, 0.16f);
                    furniture = new Color(0.30f, 0.36f, 0.24f);
                    break;
                case 4: // GOLD
                    body = new Color(0.62f, 0.46f, 0.12f);
                    metal = new Color(0.88f, 0.70f, 0.26f);
                    furniture = new Color(0.45f, 0.32f, 0.08f);
                    break;
                case 5: // NEON
                    body = new Color(0.90f, 0.90f, 0.94f);
                    metal = new Color(0.14f, 0.14f, 0.18f);
                    furniture = new Color(0.95f, 0.20f, 0.65f);
                    break;
            }
        }

        public static void Vehicle(int idx, out Color body, out Color trim)
        {
            switch (((idx % VehicleCount) + VehicleCount) % VehicleCount)
            {
                default:
                case 0: body = new Color(0.40f, 0.47f, 0.24f); break; // OLIVE
                case 1: body = new Color(0.74f, 0.64f, 0.43f); break; // SAND
                case 2: body = new Color(0.42f, 0.45f, 0.50f); break; // URBAN
                case 3: body = new Color(0.66f, 0.16f, 0.15f); break; // CRIMSON
                case 4: body = new Color(0.62f, 0.76f, 0.86f); break; // ICE
                case 5: body = new Color(0.13f, 0.13f, 0.15f); break; // BLACK
            }
            trim = body * 0.72f;
        }

        /// <summary>Deterministic outfit for other players (their chosen
        /// finish is local-only for now), so a match never looks cloned.</summary>
        public static int DeriveOutfit(int id, Team team) =>
            ((id * 2 + (team == Team.Bravo ? 3 : 1)) % OutfitCount + OutfitCount)
            % OutfitCount;
    }
}
