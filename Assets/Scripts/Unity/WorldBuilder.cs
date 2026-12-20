using System.Collections.Generic;
using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Selectable arena. Ids travel in Welcome, so host and clients
    /// always generate the same map from the same seed + preset.</summary>
    public enum MapId : byte
    {
        Crossroads = 0,
        Harbor = 1,
        Foundry = 2,
        Ridge = 3,
        Works = 4,      // hand-authored: lanes, centre building, roof
    }

    /// <summary>Builds the arena procedurally from a FIXED seed so every player
    /// on the LAN sees an identical map (no scene file, no asset bundles).
    /// Exposes footprint rects for the minimap.</summary>
    public static class WorldBuilder
    {
        public const uint MapSeed = 20260101u;
        public const int MapCount = 5;

        public static readonly string[] MapNames =
        { "CROSSROADS", "HARBOR", "FOUNDRY", "RIDGE", "WORKS" };

        public static MapId Current = MapId.Crossroads;

        public static string Name(MapId id) =>
            MapNames[((int)id % MapCount + MapCount) % MapCount];

        public static MapId Cycle(MapId id, int dir) =>
            (MapId)((((int)id + dir) % MapCount + MapCount) % MapCount);

        /// <summary>Footprints (x, z, width, depth) of solid structures — used
        /// by the minimap.</summary>
        public static readonly List<Rect> Obstacles = new List<Rect>();

        /// <summary>The same structures as AABB boxes with heights — fed to
        /// MatchSim so grenades bounce off walls/buildings/platforms.</summary>
        public static readonly List<MatchSim.Solid> Solids = new List<MatchSim.Solid>();

        private static readonly Dictionary<int, Material> Mats = new Dictionary<int, Material>();
        private static readonly int[] CratePalette = { 0x8A6B42, 0x9A7B4F, 0xA98C5E };
        private static readonly Color WindowCol = ColorFrom(0x2E3E4E);
        private static Transform _root;
        private static MapId _built = (MapId)255;

        /// <summary>How many CC0 dressing props the last build placed. Static
        /// so the diag line can report it without a scene lookup.</summary>
        public static int Dressing;

        /// <summary>How many procedural buildings the assembler rebuilt from
        /// imported modules in the last build.</summary>
        public static int Blocks;

        /// <summary>Short list of scenery objects whose bounds exceed 8 m in
        /// any axis, e.g. "wall_n(122.0s)". Mis-scaled imported props (a
        /// streetlight scaled by its arm instead of its post) show up here as
        /// a 20 m "pipe" nobody can explain; the list is logged with the
        /// build and copied into the diag header.</summary>
        public static string BigScenery = "";

        /// <summary>City-builder modules: Resources key, native footprint width
        /// and native height. Every module is ~2.0 x 2.0 in its own units.</summary>
        private static readonly (string key, float h)[] BlockModules =
        {
            ("KayKit/City/building_A", 1.65f),
            ("KayKit/City/building_B", 1.65f),
            ("KayKit/City/building_C", 2.98f),
            ("KayKit/City/building_D", 2.97f),
            ("KayKit/City/building_E", 2.35f),
            ("KayKit/City/building_F", 2.35f),
        };

        // Per-map layout + palette. Counts are deliberately different so the
        // four arenas read as different places, not recolours of one street.
        private struct Style
        {
            public int[] Buildings;
            public int[] Canopy;
            public int BuildingCount;
            public int TreeCount;
            public int CrateCount;
            public int LowWallCount;
            public int RockCount;
            public bool Roads;
            public bool Lamps;
            public int CenterKind;     // 0 platform, 1 container yard, 2 foundry, 3 outcrop
            public int GroundBase, GroundLight, GroundDark;
            public int RoadColor;
            // Downtown kit ground atlas (Assets/Resources/Models/Downtown) and
            // its tint. Null keeps the procedural mottled ground (Ridge scrub,
            // Works yard); a city map sets a real paved tile so the seeded
            // streets stop looking like buildings dropped on a lawn.
            public string GroundTex;
            public int GroundTint;
            public float FogDensity;
            public Color FogColor;
        }

        private static Style StyleFor(MapId id)
        {
            switch (id)
            {
                case MapId.Harbor:
                    return new Style
                    {
                        Buildings = new[] { 0x8A8F8A, 0x6E8592, 0x9A8E76, 0x7A8A82, 0xA0A6A2 },
                        Canopy = new[] { 0x3F7A34, 0x47853B, 0x37702E },
                        BuildingCount = 9, TreeCount = 7, CrateCount = 46,
                        LowWallCount = 6, RockCount = 5,
                        Roads = true, Lamps = false, CenterKind = 1,
                        GroundBase = 0x6E6A57, GroundLight = 0x7C7864,
                        GroundDark = 0x605D4C, RoadColor = 0x353940,
                        GroundTex = "T_Concrete_BaseColor", GroundTint = 0xC3C7C6,
                        FogDensity = 0.0062f, FogColor = new Color(0.70f, 0.78f, 0.84f),
                    };

                case MapId.Foundry:
                    return new Style
                    {
                        Buildings = new[] { 0x6B5A4C, 0x7A7268, 0x5E6468, 0x8A6E52, 0x707A7C },
                        Canopy = new[] { 0x3C5A30, 0x446B36, 0x33502A },
                        BuildingCount = 10, TreeCount = 1, CrateCount = 26,
                        LowWallCount = 16, RockCount = 9,
                        Roads = true, Lamps = true, CenterKind = 2,
                        GroundBase = 0x565A5E, GroundLight = 0x62666A,
                        GroundDark = 0x4B4F53, RoadColor = 0x2F3338,
                        GroundTex = "T_Concrete_Asphalt_BaseColor", GroundTint = 0xCFCBC6,
                        FogDensity = 0.0055f, FogColor = new Color(0.63f, 0.67f, 0.70f),
                    };

                case MapId.Ridge:
                    return new Style
                    {
                        Buildings = new[] { 0x8A7A62, 0x9A8A70, 0x6E7A62, 0x7E8A6E, 0xA19278 },
                        Canopy = new[] { 0x3F7A34, 0x47853B, 0x37702E, 0x4A8C41 },
                        BuildingCount = 12, TreeCount = 36, CrateCount = 16,
                        LowWallCount = 8, RockCount = 28,
                        Roads = true, Lamps = true, CenterKind = 3,
                        GroundBase = 0x5B6B3E, GroundLight = 0x6A7B49,
                        GroundDark = 0x4D5C35, RoadColor = 0x4A4438,
                        FogDensity = 0.0038f, FogColor = new Color(0.70f, 0.78f, 0.72f),
                    };

                case MapId.Works:
                    // Hand-authored arena: no seeded city at all (every
                    // count is zero), so the layout in BuildWorks is the whole
                    // map. Cold north-light haze instead of the warm others.
                    return new Style
                    {
                        Buildings = new[] { 0x8C8C8C, 0x7E8A94 },
                        Canopy = new[] { 0x3F7A34, 0x47853B },
                        BuildingCount = 0, TreeCount = 0, CrateCount = 0,
                        LowWallCount = 0, RockCount = 0,
                        Roads = false, Lamps = false, CenterKind = 4,
                        GroundBase = 0x60625F, GroundLight = 0x6C6E6B,
                        GroundDark = 0x535553, RoadColor = 0x33363B,
                        FogDensity = 0.0042f,
                        FogColor = new Color(0.66f, 0.70f, 0.74f),
                    };

                default:
                    return new Style
                    {
                        Buildings = new[] { 0x8C8C8C, 0xA6906B, 0x6E7F8F, 0xB9A88F, 0x7E8A78, 0x9AA7B5 },
                        Canopy = new[] { 0x3F7A34, 0x47853B, 0x37702E, 0x4A8C41 },
                        BuildingCount = 13, TreeCount = 22, CrateCount = 30,
                        LowWallCount = 10, RockCount = 14,
                        Roads = true, Lamps = true, CenterKind = 0,
                        GroundBase = 0x4C6B3F, GroundLight = 0x557A46,
                        GroundDark = 0x43603A, RoadColor = 0x3A3E44,
                        GroundTex = "T_Concrete_BaseColor", GroundTint = 0xC6C8C2,
                        FogDensity = 0.0045f, FogColor = new Color(0.66f, 0.76f, 0.88f),
                    };
            }
        }

        public static void Build() => Build(Current);

        public static void Build(MapId id)
        {
            if (_root != null && _built == id) return;
            if (_root != null)
            {
                // Disable first: Destroy is deferred to end of frame and a
                // half-living duplicate arena would keep its colliders.
                _root.gameObject.SetActive(false);
                Object.Destroy(_root.gameObject);
                _root = null;
            }

            Current = id;
            _built = id;
            _root = new GameObject("World").transform;
            Obstacles.Clear();
            Solids.Clear();
            Dressing = 0;
            Blocks = 0;
            // Arena arrays were just emptied: the previous layout's start
            // indices no longer mean anything.
            _pieceSolid0 = -1;
            _pieceObs0 = -1;
            LayoutPieces = 0;

            var st = StyleFor(id);
            uint seed = MapSeed + (uint)id * 0x9E3779B1u;
            var rng = new Prng(seed);
            float half = Rules.MapHalfSize;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = st.FogDensity;
            RenderSettings.fogColor = st.FogColor;

            // Roof and canopy anchors recorded during placement (no rng
            // spent) so polish can be generated AFTER the rocks without
            // shifting the seeded stream for anything above.
            var buildings = new List<(float x, float z, float w, float d, float h,
                float yaw, bool downtown)>();
            // Child range of each procedural building, so the KayKit
            // assembler below can hide exactly that building's parts.
            var bparts = new List<(int first, int count)>();
            var trees = new List<Vector3>();

            // Ground: on city maps a real paved tile from the Downtown kit
            // (Resources/Models/Downtown), tinted to the map's palette so the
            // streets sit on concrete instead of a lawn; Ridge and Works keep
            // the procedurally mottled ground.
            var ground = Make(PrimitiveType.Cube, "ground", new Vector3(0f, -0.5f, 0f),
                new Vector3(half * 2f + 8f, 1f, half * 2f + 8f), Color.white, Quaternion.identity);
            var gmat = Fx.Std(Color.white);
            var gtex = GroundAtlas(st.GroundTex);
            if (gtex != null)
            {
                gmat.mainTexture = gtex;
                gmat.color = ColorFrom(st.GroundTint == 0 ? 0xFFFFFF : st.GroundTint);
                float tiles = (half * 2f + 8f) / 4f;   // one atlas tile = 4 m
                gmat.mainTextureScale = new Vector2(tiles, tiles);
            }
            else
            {
                gmat.mainTexture = MakeGroundTexture(st);
                gmat.mainTextureScale = new Vector2(10f, 10f);
            }
            gmat.SetFloat("_Glossiness", 0.06f);   // dry ground, not plastic
            ground.GetComponent<Renderer>().sharedMaterial = gmat;

            // Roads: two asphalt strips crossing the arena with dashed lane
            // markings.
            if (st.Roads)
            {
                float roadLen = half * 2f;
                var roadCol = ColorFrom(st.RoadColor);
                var roadX = MakeDecal(PrimitiveType.Cube, "road_x", new Vector3(0f, 0.012f, 0f),
                    new Vector3(roadLen, 0.024f, 7f), roadCol,
                    Quaternion.identity, 0.08f);
                var roadZ = MakeDecal(PrimitiveType.Cube, "road_z", new Vector3(0f, 0.014f, 0f),
                    new Vector3(7f, 0.024f, roadLen), roadCol,
                    Quaternion.identity, 0.08f);
                // Real asphalt speckle wherever the atlas is present; the
                // flat-colour material from MakeDecal already covers the rest.
                TextureStrip(roadX, "T_Concrete_Asphalt_BaseColor", Color.white,
                    roadLen / 4f, 7f / 4f);
                TextureStrip(roadZ, "T_Concrete_Asphalt_BaseColor", Color.white,
                    7f / 4f, roadLen / 4f);
                var laneCol = new Color(0.93f, 0.88f, 0.62f);
                for (float x = -half + 6f; x < half - 4f; x += 9f)
                    MakeDecal(PrimitiveType.Cube, "lane", new Vector3(x, 0.03f, 0f),
                        new Vector3(3.2f, 0.02f, 0.35f), laneCol, Quaternion.identity, 0.05f);
                for (float z = -half + 6f; z < half - 4f; z += 9f)
                    MakeDecal(PrimitiveType.Cube, "lane", new Vector3(0f, 0.032f, z),
                        new Vector3(0.35f, 0.02f, 3.2f), laneCol, Quaternion.identity, 0.05f);

                StreetPass(half);
            }

            // Border walls (with a darker cap so the rim reads against the sky).
            float wallH = 7f, wallT = 2f, span = half * 2f + wallT * 2f;
            var wallCol = ColorFrom(0x6C7481);
            var capCol = ColorFrom(0x464D57);
            var skirtCol = ColorFrom(0x565D68);
            var revealCol = ColorFrom(0x7E8794);
            AddObstacle(0f, half + 1f, span, wallT, wallH);
            Make(PrimitiveType.Cube, "wall_n", new Vector3(0f, wallH * 0.5f, half + 1f),
                new Vector3(span, wallH, wallT), wallCol, Quaternion.identity);
            AddObstacle(0f, -half - 1f, span, wallT, wallH);
            Make(PrimitiveType.Cube, "wall_s", new Vector3(0f, wallH * 0.5f, -half - 1f),
                new Vector3(span, wallH, wallT), wallCol, Quaternion.identity);
            AddObstacle(half + 1f, 0f, wallT, span, wallH);
            Make(PrimitiveType.Cube, "wall_e", new Vector3(half + 1f, wallH * 0.5f, 0f),
                new Vector3(wallT, wallH, span), wallCol, Quaternion.identity);
            AddObstacle(-half - 1f, 0f, wallT, span, wallH);
            Make(PrimitiveType.Cube, "wall_w", new Vector3(-half - 1f, wallH * 0.5f, 0f),
                new Vector3(wallT, wallH, span), wallCol, Quaternion.identity);

            Make(PrimitiveType.Cube, "cap_n", new Vector3(0f, wallH + 0.15f, half + 1f),
                new Vector3(span, 0.3f, wallT + 0.3f), capCol, Quaternion.identity);
            Make(PrimitiveType.Cube, "cap_s", new Vector3(0f, wallH + 0.15f, -half - 1f),
                new Vector3(span, 0.3f, wallT + 0.3f), capCol, Quaternion.identity);
            Make(PrimitiveType.Cube, "cap_e", new Vector3(half + 1f, wallH + 0.15f, 0f),
                new Vector3(wallT + 0.3f, 0.3f, span), capCol, Quaternion.identity);
            Make(PrimitiveType.Cube, "cap_w", new Vector3(-half - 1f, wallH + 0.15f, 0f),
                new Vector3(wallT + 0.3f, 0.3f, span), capCol, Quaternion.identity);

            // Wall relief. A 7 m plane of one flat colour reads as a black
            // void once you are close and it is in shadow; a plinth, two
            // reveals and pilasters every 12 m give it scale and a repeated
            // rhythm without touching collision. Everything here is a decal:
            // the four AABBs above are still the whole wall as far as the sim
            // and bullets are concerned.
            for (int side = 0; side < 4; side++)
            {
                bool alongX = side < 2;                 // north/south run along X
                float sign = (side & 1) == 0 ? 1f : -1f;
                float face = sign * half;               // inner face coordinate

                // Full-length pieces: plinth + two reveals, floating 5 cm
                // proud of the wall so they never z-fight with it.
                var length = alongX ? new Vector3(span, 1f, 1f)
                                    : new Vector3(1f, 1f, span);
                var pos = alongX ? new Vector3(0f, 0f, face - sign * 0.05f)
                                 : new Vector3(face - sign * 0.05f, 0f, 0f);

                void Band(float y, float hgt, float thick, Color c)
                {
                    var p = pos + Vector3.up * y;
                    var s = length;
                    if (alongX) { s.y = hgt; s.z = thick; }
                    else { s.y = hgt; s.x = thick; }
                    MakeDecal(PrimitiveType.Cube, "wall_band", p, s, c,
                        Quaternion.identity);
                }

                Band(0.45f, 0.9f, 0.20f, skirtCol);          // plinth
                Band(2.60f, 0.14f, 0.10f, revealCol);        // lower reveal
                Band(5.10f, 0.14f, 0.10f, revealCol);        // upper reveal

                // Pilasters: a bay every 12 m, proud of the face.
                for (float t = -half + 6f; t <= half - 6f; t += 12f)
                {
                    var p = pos + Vector3.up * (wallH * 0.5f);
                    var s = alongX ? new Vector3(0.7f, wallH, 0.5f)
                                   : new Vector3(0.5f, wallH, 0.7f);
                    if (alongX) p.z = face - sign * 0.15f;
                    else p.x = face - sign * 0.15f;
                    if (alongX) p.x = t; else p.z = t;
                    MakeDecal(PrimitiveType.Cube, "wall_pilaster", p, s,
                        capCol, Quaternion.identity, 0.12f);
                }
            }

            BuildCenter(st, rng);

            // Buildings — rejected-sampled so nothing overlaps the platform,
            // a domination flag or another building. Three distinct typologies
            // (glass office, ribbed warehouse, gabled villa) keep the street
            // from reading as one box repeated.
            int made = 0;
            for (int tries = 0; tries < 420 && made < st.BuildingCount; tries++)
            {
                int kind = rng.Range(0, 3);
                float w = kind == 1 ? rng.Range(11f, 17f) : rng.Range(8f, 14f);
                float d = kind == 1 ? rng.Range(9f, 15f) : rng.Range(8f, 14f);
                float h = kind == 0 ? rng.Range(9f, 15f)
                        : kind == 1 ? rng.Range(5f, 7.5f)
                        : rng.Range(4.5f, 6.5f);
                float x = rng.Range(-half + 12f, half - 12f);
                float z = rng.Range(-half + 12f, half - 12f);

                if (Mathf.Abs(x) < 16f + w * 0.5f && Mathf.Abs(z) < 16f + d * 0.5f) continue; // centre
                if (Rules.NearDomPoint(x, z, 5f)) continue; // keep flags fightable
                if (NearTeamBase(x, z, 6f)) continue;       // keep spawn lanes open
                bool clash = false;
                foreach (var o in Obstacles)
                    if (Mathf.Abs(o.center.x - x) < (o.width + w) * 0.5f + 4f &&
                        Mathf.Abs(o.center.y - z) < (o.height + d) * 0.5f + 4f) { clash = true; break; }
                if (clash) continue;

                made++;
                var col = ColorFrom(st.Buildings[rng.Range(0, st.Buildings.Length)]);
                float byaw = rng.Range(-6f, 6f);
                int firstChild = _root.childCount;
                BuildBuilding(kind, made, x, z, w, d, h, byaw, col, rng);
                bparts.Add((firstChild, _root.childCount - firstChild));
                AddObstacle(x, z, w + 1f, d + 1f, h);
                // Downtown kit (CC0, Quaternius): if the pack is present, the
                // box's renderers are hidden and a real facade is dropped on
                // the same footprint. The box keeps the collision, so the
                // seeded layout and every solid stay byte-identical.
                bool dt = DressBuilding(kind, x, z, w, d, h, byaw, firstChild);
                buildings.Add((x, z, w, d, h, byaw, dt));
            }

            // Crates
            for (int i = 0; i < st.CrateCount; i++)
            {
                float x = rng.Range(-half + 6f, half - 6f);
                float z = rng.Range(-half + 6f, half - 6f);
                if (Mathf.Abs(x) < 11f && Mathf.Abs(z) < 11f) continue; // keep centre clear
                if (Rules.NearDomPoint(x, z, 2.5f)) continue;
                float s = rng.Range(1.2f, 2.2f);
                float cyaw = rng.Range(0f, 90f);
                var crate = Make(PrimitiveType.Cube, "crate_" + i, new Vector3(x, s * 0.5f, z),
                    new Vector3(s, s, s), ColorFrom(CratePalette[rng.Range(0, CratePalette.Length)]),
                    Quaternion.Euler(0f, cyaw, 0f), 0.3f);
                ReplaceVisuals(i % 2 == 0 ? "KayKit/City/box_A" : "KayKit/City/box_B",
                    new[] { crate }, new Vector3(x, 0f, z), cyaw, s, byWidth: true);
                AddObstacle(x, z, s + 0.6f, s + 0.6f, s);
            }

            // Trees: three species (broadleaf / pine / palm). Trunks collide;
            // every leaf layer is visual-only so bullets pass through canopies.
            for (int i = 0; i < st.TreeCount; i++)
            {
                float x = rng.Range(-half + 5f, half - 5f);
                float z = rng.Range(-half + 5f, half - 5f);
                if (Mathf.Abs(x) < 13f && Mathf.Abs(z) < 13f) continue;
                if (Rules.NearDomPoint(x, z, 4f)) continue;
                if (NearTeamBase(x, z, 5f)) continue;
                int species = id == MapId.Harbor
                        ? (rng.NextDouble() < 0.5 ? 2 : 0)
                        : id == MapId.Ridge
                        ? (rng.NextDouble() < 0.55 ? 1 : 0)
                        : (rng.NextDouble() < 0.32 ? 1 : 0);
                BuildTree(species, x, z, st, rng);
                trees.Add(new Vector3(x, 0f, z));
            }

            // Low walls for mid-range cover.
            for (int i = 0; i < st.LowWallCount; i++)
            {
                float x = rng.Range(-half + 10f, half - 10f);
                float z = rng.Range(-half + 10f, half - 10f);
                if (Mathf.Abs(x) < 14f && Mathf.Abs(z) < 14f) continue;
                bool alongX = rng.NextDouble() < 0.5;
                Vector3 size = alongX ? new Vector3(8f, 1.6f, 0.8f) : new Vector3(0.8f, 1.6f, 8f);
                Make(PrimitiveType.Cube, "lowwall_" + i, new Vector3(x, 0.8f, z),
                    size, ColorFrom(0x70757E), Quaternion.identity);
                AddObstacle(x, z, size.x + 0.5f, size.z + 0.5f, 1.6f);
            }

            // Rocks — natural squashed shapes break up the boxiness.
            for (int i = 0; i < st.RockCount; i++)
            {
                float x = rng.Range(-half + 6f, half - 6f);
                float z = rng.Range(-half + 6f, half - 6f);
                if (Mathf.Abs(x) < 12f && Mathf.Abs(z) < 12f) continue;
                float s = rng.Range(1.3f, 2.8f);
                var rockCol = ColorFrom(0x6E6A63 + rng.Range(0, 3) * 0x080808);
                var rock = Make(PrimitiveType.Sphere, "rock_" + i, new Vector3(x, s * 0.32f, z),
                    new Vector3(s, s * 0.7f, s * rng.Range(0.8f, 1.2f)), rockCol,
                    Quaternion.Euler(0f, rng.Range(0f, 360f), 0f), 0.12f);
                AddObstacle(x, z, s + 0.4f, s + 0.4f, s * 0.67f);
                SwapRockVisual(rock, i, x, z, s, rockCol);
            }

            /* ============ world polish ============
             Everything below runs AFTER the rocks, so the seeded rng stream
             feeding the gameplay structures stays stable. Visual-only unless noted. */

            MakeDecal(PrimitiveType.Cube, "outfield",
                new Vector3(0f, -0.62f, 0f),
                new Vector3(half * 2f + 900f, 1f, half * 2f + 900f),
                ColorFrom(0x46603B), Quaternion.identity, 0.05f);

            // Horizon: two staggered rings of low domes, not one. A single
            // ring of big spheres read as isolated eggs floating over the
            // haze; overlapping a nearer, smaller ring against a farther,
            // darker one gives a continuous ridge line at every angle, and
            // the darker tint survives the fog instead of blowing out white.
            for (int i = 0; i < 22; i++)
            {
                float ang = i * (360f / 22f) + rng.Range(-9f, 9f);
                float dist = half + rng.Range(180f, 340f);
                float w = rng.Range(85f, 185f);
                float hgt = rng.Range(30f, 70f);
                var dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                MakeDecal(PrimitiveType.Sphere, "mountain_far_" + i,
                    new Vector3(dir.x * dist, hgt * 0.20f, dir.z * dist),
                    new Vector3(w, hgt, w * rng.Range(0.75f, 1.35f)),
                    ColorFrom(0x49535F + rng.Range(0, 3) * 0x05070A),
                    Quaternion.Euler(0f, ang + 90f, 0f), 0.04f);
            }

            for (int i = 0; i < 15; i++)
            {
                float ang = i * (360f / 15f) + 12f + rng.Range(-8f, 8f);
                float dist = half + rng.Range(70f, 150f);
                float w = rng.Range(42f, 95f);
                float hgt = rng.Range(14f, 34f);
                var dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                MakeDecal(PrimitiveType.Sphere, "hill_" + i,
                    new Vector3(dir.x * dist, hgt * 0.22f, dir.z * dist),
                    new Vector3(w, hgt, w * rng.Range(0.8f, 1.3f)),
                    ColorFrom(0x59646F + rng.Range(0, 3) * 0x05070A),
                    Quaternion.Euler(0f, ang + 90f, 0f), 0.04f);
            }

            // No procedural cloud spheres: at the sizes needed to read as
            // clouds they became huge floating eggs against the sky gradient.
            // The skybox sun + haze does the job cleanly on a phone.

            if (st.Lamps)
            {
                var lampCol = ColorFrom(0x3A3F46);
                var headCol = new Color(1f, 0.93f, 0.72f);
                for (float t = -half + 8f; t <= half - 8f; t += 18f)
                {
                    foreach (bool onX in new[] { true, false })
                    {
                        float side = ((int)(t / 18f) & 1) == 0 ? 1f : -1f;
                        float lx = onX ? t : side * 5.6f;
                        float lz = onX ? side * 5.6f : t;
                        if (Mathf.Abs(lx) < 10f && Mathf.Abs(lz) < 10f) continue;

                        bool inside = false;
                        foreach (var o in Obstacles)
                            if (lx > o.xMin - 1f && lx < o.xMax + 1f &&
                                lz > o.yMin - 1f && lz < o.yMax + 1f) { inside = true; break; }
                        if (inside) continue;

                        var pole = Make(PrimitiveType.Cylinder, "lamp_pole",
                            new Vector3(lx, 2.75f, lz),
                            new Vector3(0.22f, 5.5f, 0.22f), lampCol, Quaternion.identity, 0.5f, 0.6f);
                        AddObstacle(lx, lz, 0.4f, 0.4f, 5.5f);
                        Vector3 armDir = onX ? new Vector3(0f, 0f, -side) : new Vector3(-side, 0f, 0f);
                        var arm = Make(PrimitiveType.Cube, "lamp_arm",
                            new Vector3(lx, 5.4f, lz) + armDir * 0.9f,
                            new Vector3(onX ? 0.16f : 1.9f, 0.16f, onX ? 1.9f : 0.16f),
                            lampCol, Quaternion.identity, 0.5f, 0.6f);
                        var head = MakeDecal(PrimitiveType.Cube, "lamp_head",
                            new Vector3(lx, 5.28f, lz) + armDir * 1.75f,
                            new Vector3(0.7f, 0.22f, 0.7f), headCol, Quaternion.identity, 0.9f);
                        // Imported streetlight deliberately NOT used (v1.20):
                        // the KayKit asset imports lying on its side, so the
                        // height-fit scales the *arm* to 5.5 m and the model
                        // becomes a ~20 m tube across the road — the "giant
                        // pipe you can walk through" players reported. The
                        // procedural pole/arm/head above already matches the
                        // 5.5 m collision box, so it stays the visual.
                    }
                }
            }

            foreach (var b in buildings)
            {
                int kinds = 1 + rng.Range(0, 3);
                var brot = Quaternion.Euler(0f, b.yaw, 0f);
                for (int k = 0; k < kinds; k++)
                {
                    float ox = rng.Range(-b.w * 0.32f, b.w * 0.32f);
                    float oz = rng.Range(-b.d * 0.32f, b.d * 0.32f);
                    var off = brot * new Vector3(ox, 0f, oz);
                    int kind = rng.Range(0, 3);
                    if (kind == 0)
                    {
                        MakeDecal(PrimitiveType.Cube, "ac_unit",
                            new Vector3(b.x + off.x, b.h + 0.55f, b.z + off.z),
                            new Vector3(1.5f, 1.1f, 1.2f), ColorFrom(0x9AA0A6),
                            brot, 0.4f, 0.5f);
                    }
                    else if (kind == 1)
                    {
                        MakeDecal(PrimitiveType.Cylinder, "water_tank",
                            new Vector3(b.x + off.x, b.h + 1.05f, b.z + off.z),
                            new Vector3(1.7f, 2.1f, 1.7f), ColorFrom(0x6F7B57),
                            Quaternion.identity, 0.35f);
                    }
                    else
                    {
                        MakeDecal(PrimitiveType.Cube, "vent",
                            new Vector3(b.x + off.x, b.h + 0.75f, b.z + off.z),
                            new Vector3(0.8f, 1.5f, 0.8f), ColorFrom(0x7C828A),
                            brot, 0.5f, 0.4f);
                    }
                }
            }

            // Street furniture: dumpsters, jersey barriers and planters
            // tucked against building fronts — the "lived-in city" read.
            foreach (var bb in buildings)
            {
                var brot = Quaternion.Euler(0f, bb.yaw, 0f);
                float px = bb.x, pz = bb.z;
                bool placed = false;
                for (int tries = 0; tries < 6 && !placed; tries++)
                {
                    var off = brot * new Vector3(
                        rng.Range(-bb.w * 0.34f, bb.w * 0.34f),
                        0f, bb.d * 0.5f + rng.Range(1.7f, 2.6f));
                    px = bb.x + off.x;
                    pz = bb.z + off.z;
                    if (Mathf.Abs(px) > half - 5f || Mathf.Abs(pz) > half - 5f) continue;
                    if (Rules.NearDomPoint(px, pz, 2f)) continue;
                    bool clash = false;
                    foreach (var o in Obstacles)
                        if (px > o.xMin - 1f && px < o.xMax + 1f &&
                            pz > o.yMin - 1f && pz < o.yMax + 1f) { clash = true; break; }
                    placed = !clash;
                }
                if (!placed) continue;

                int pick = rng.Range(0, 3);
                if (pick == 0)
                {
                    var body = ColorFrom(rng.NextDouble() < 0.5 ? 0x2E5B46 : 0x4A5A66);
                    var dBody = Make(PrimitiveType.Cube, "dumpster", new Vector3(px, 0.7f, pz),
                        new Vector3(2.3f, 1.4f, 1.25f), body, brot, 0.5f, 0.35f);
                    var dLid = MakeDecal(PrimitiveType.Cube, "dumpster_lid", new Vector3(px, 1.45f, pz),
                        new Vector3(2.4f, 0.12f, 1.35f), Mul(body, 0.8f), brot, 0.4f, 0.4f);
                    ReplaceVisuals("KayKit/City/dumpster", new[] { dBody, dLid },
                        new Vector3(px, 0f, pz), bb.yaw, 1.45f);
                    AddObstacle(px, pz, 2.5f, 1.5f, 1.45f);
                }
                else if (pick == 1)
                {
                    Make(PrimitiveType.Cube, "jersey", new Vector3(px, 0.55f, pz),
                        new Vector3(2.8f, 1.1f, 0.72f), ColorFrom(0xB9B4AA), brot);
                    Make(PrimitiveType.Cube, "jersey_base", new Vector3(px, 0.14f, pz),
                        new Vector3(3.0f, 0.28f, 0.95f), ColorFrom(0x9C978D), brot);
                    AddObstacle(px, pz, 3.0f, 0.95f, 1.1f);
                }
                else
                {
                    var pot = Make(PrimitiveType.Cube, "planter", new Vector3(px, 0.42f, pz),
                        new Vector3(1.7f, 0.84f, 1.7f), ColorFrom(0x8B8579), brot);
                    var leaf = MakeDecal(PrimitiveType.Sphere, "planter_leaf",
                        new Vector3(px, 1.15f, pz), new Vector3(1.7f, 1.15f, 1.7f),
                        ColorFrom(st.Canopy[rng.Range(0, st.Canopy.Length)]),
                        Quaternion.identity, 0.3f);
                    ReplaceVisuals("KayKit/City/bush", new[] { pot, leaf },
                        new Vector3(px, 0f, pz), bb.yaw, 2.1f, byWidth: true);
                    AddObstacle(px, pz, 1.9f, 1.9f, 0.84f);
                }
            }

            // Rooftop water towers and street micro-props from the CC0 KayKit
            // City bits. These use their own Prng so the gameplay seed stream
            // (and therefore every existing building, tree, crate and loot
            // spawn) stays byte-identical; only the dressing differs.
            var drng = new Prng(seed ^ 0x51DEC0DEu);

            // City blocks: rebuild the procedural buildings from KayKit
            // modules inside their existing footprints, then hide the box that
            // stood there. Collision is untouched - it is the same AddObstacle
            // box, and the modules fill it exactly.
            var assembled = new bool[buildings.Count];
            for (int i = 0; i < buildings.Count && i < bparts.Count; i++)
            {
                var bb = buildings[i];
                if (bb.downtown) continue;   // Downtown kit already dressed it
                if (bb.w < 4f || bb.d < 4f) continue;
                if (!AssembleBlock(bb.x, bb.z, bb.w, bb.d, bb.h, bb.yaw)) continue;

                var (first, count) = bparts[i];
                for (int c = 0; c < count; c++)
                {
                    var t = _root.GetChild(first + c);
                    foreach (var rr in t.GetComponentsInChildren<Renderer>(true))
                        rr.enabled = false;
                }
                assembled[i] = true;
                Blocks++;
            }

            for (int i = 0; i < buildings.Count; i++)
            {
                // An assembled block already carries a water tower on every
                // module roof; a second one would just float above the carpark.
                if (assembled[i]) continue;
                var bb = buildings[i];
                if (bb.downtown) continue;   // kit roof, not our decals
                if (bb.h < 7f || bb.w < 7f || bb.d < 7f) continue;
                if (drng.NextDouble() > 0.6) continue;
                var brot = Quaternion.Euler(0f, bb.yaw, 0f);
                var local = new Vector3(
                    (drng.NextDouble() < 0.5 ? -1f : 1f) * (bb.w * 0.5f - 2.4f), bb.h,
                    (drng.NextDouble() < 0.5 ? -1f : 1f) * (bb.d * 0.5f - 2.4f));
                Prop("KayKit/City/watertower", new Vector3(bb.x, 0f, bb.z) + brot * local,
                    bb.yaw + drng.Range(-20f, 20f), 3.4f, groundY: bb.h);
            }

            foreach (var bb in buildings)
            {
                var brot = Quaternion.Euler(0f, bb.yaw, 0f);
                int kind = drng.Range(0, 3);
                string key = kind == 0 ? "KayKit/City/bench"
                           : kind == 1 ? "KayKit/City/firehydrant"
                           : "KayKit/City/trash_A";
                float fw = kind == 0 ? 1.9f : kind == 1 ? 0.5f : 0.7f;
                float fh = kind == 0 ? 0.85f : kind == 1 ? 0.95f : 1.15f;
                float target = kind == 0 ? 1.8f : kind == 1 ? 0.95f : 1.15f;

                // Along the shopfront, clear of the awning and of the
                // dumpster/planter strip tucked against the wall.
                float sx = (drng.NextDouble() < 0.5 ? -1f : 1f) * (bb.w * 0.5f - 1.2f);
                var off = brot * new Vector3(sx, 0f, bb.d * 0.5f + 2.6f);
                float px = bb.x + off.x, pz = bb.z + off.z;
                if (Mathf.Abs(px) > half - 4f || Mathf.Abs(pz) > half - 4f) continue;
                if (Rules.NearDomPoint(px, pz, 2.2f)) continue;

                bool clash = false;
                foreach (var o in Obstacles)
                    if (px > o.xMin - 0.3f && px < o.xMax + 0.3f &&
                        pz > o.yMin - 0.3f && pz < o.yMax + 0.3f) { clash = true; break; }
                if (clash) continue;

                if (Prop(key, new Vector3(px, 0f, pz), bb.yaw, target,
                        byWidth: kind == 0) == null) continue;
                AddObstacle(px, pz, fw, fw, fh);
            }

            StaticBatchingUtility.Combine(_root.gameObject);
            AuditScenery();

            // Hand-placed cover goes on last, after batching, so editing a
            // layout never has to rebuild or un-batch the procedural arena.
            ApplyLayout();
        }

        /* ================================================================
         *  Map-maker cover (player-authored layout)
         * ================================================================ */

        private static Transform _pieceRoot;
        private static int _pieceSolid0 = -1;
        private static int _pieceObs0 = -1;

        /// <summary>How many player-authored pieces the last apply placed.
        /// A skipped piece (cell occupied by the arena) is not counted, so
        /// host and client can compare the number in the diag log.</summary>
        public static int LayoutPieces;

        /// <summary>Re-apply the current layout to a live arena - the editor
        /// calls this after every edit, and a joining client calls it once the
        /// host's layout has arrived.</summary>
        public static void RefreshLayout() => ApplyLayout();

        /// <summary>(Re)build every piece of <see cref="MapLayout"/> in the
        /// live arena. Collision bookkeeping is restored to the pre-layout
        /// count first, so calling this on every edit neither leaks solids
        /// nor disturbs the procedural map's own obstacles.</summary>
        public static void ApplyLayout()
        {
            if (_root == null) return;

            if (_pieceRoot != null)
            {
                // Deactivate before Destroy: Destroy is deferred to the end of
                // the frame and a half-dead duplicate would keep colliders on.
                _pieceRoot.gameObject.SetActive(false);
                Object.Destroy(_pieceRoot.gameObject);
                _pieceRoot = null;
            }
            if (_pieceSolid0 >= 0 && _pieceSolid0 <= Solids.Count)
                Solids.RemoveRange(_pieceSolid0, Solids.Count - _pieceSolid0);
            if (_pieceObs0 >= 0 && _pieceObs0 <= Obstacles.Count)
                Obstacles.RemoveRange(_pieceObs0, Obstacles.Count - _pieceObs0);

            _pieceSolid0 = Solids.Count;
            _pieceObs0 = Obstacles.Count;
            LayoutPieces = 0;

            if (!MapLayout.Enabled || MapLayout.Count == 0) return;

            _pieceRoot = new GameObject("MapPieces").transform;
            _pieceRoot.SetParent(_root, false);

            for (int i = 0; i < MapLayout.List.Count; i++)
            {
                var p = MapLayout.List[i];
                if (CellBlocked(p.X, p.Z)) continue;
                BuildPiece(p, MapLayout.WorldX(p.X), MapLayout.WorldZ(p.Z));
            }
        }

        /// <summary>Whether the arena already owns the cell a piece would sit
        /// in. Checked with the cell's full square (not the piece's thinner
        /// profile) so a wall cannot be poked into a building wall, and so the
        /// editor's greyed-out cells match what will actually spawn.</summary>
        public static bool CellBlocked(int cellX, int cellZ)
        {
            float wx = MapLayout.WorldX(cellX);
            float wz = MapLayout.WorldZ(cellZ);
            const float half = MapLayout.Cell * 0.5f - 0.02f;
            int end = _pieceSolid0 >= 0 ? _pieceSolid0 : Solids.Count;

            for (int i = 0; i < end; i++)
            {
                var s = Solids[i];
                if (wx + half > s.MinX && wx - half < s.MaxX &&
                    wz + half > s.MinZ && wz - half < s.MaxZ) return true;
            }
            return false;
        }

        private static void BuildPiece(MapLayout.Piece p, float x, float z)
        {
            MapLayout.Extent(p.Type, p.Rot, out float w, out float d, out float h);
            var rot = Quaternion.Euler(0f, p.Rot * 90f, 0f);
            var b = new Vector3(x, 0f, z);
            var col = ColorFrom(MapLayout.ColorOf(p.Type));
            var dark = Mul(col, 0.72f);

            // Markers (v1.20 phase 3): spawn pads, Domination flag sockets
            // and car bays. Visual-only — no collider and no solid — so a
            // respawn, flag or hull can sit on the pad without ever being
            // blocked by it.
            if (MapLayout.IsMarker(p.Type))
            {
                BuildMarker(p.Type, b, w, col);
                LayoutPieces++;
                return;
            }

            switch (p.Type)
            {
                case 0:  // concrete wall: slab + coping
                    PiecePart("mm_wall", b, rot, new Vector3(0f, h * 0.46f, 0f),
                        new Vector3(w, h * 0.92f, d), col);
                    PiecePart("mm_wall_cap", b, rot, new Vector3(0f, h * 0.95f, 0f),
                        new Vector3(w + 0.06f, h * 0.09f, d + 0.08f), dark);
                    break;

                case 1:  // timber crate: body, lid, two corner straps
                    PiecePart("mm_crate", b, rot, new Vector3(0f, h * 0.5f, 0f),
                        new Vector3(w, h, d), col);
                    PiecePart("mm_crate_lid", b, rot, new Vector3(0f, h - 0.05f, 0f),
                        new Vector3(w * 1.03f, 0.10f, d * 1.03f), dark);
                    PiecePart("mm_crate_strap", b, rot, new Vector3(0f, h * 0.5f, 0f),
                        new Vector3(w * 1.02f, 0.09f, d * 1.02f), dark);
                    break;

                case 2:  // container: body + corrugation ribs
                    PiecePart("mm_box", b, rot, new Vector3(0f, h * 0.5f, 0f),
                        new Vector3(w, h, d), col, 0.4f, 0.3f);
                    for (int i = 0; i < 2; i++)
                        PiecePart("mm_box_rib", b, rot,
                            new Vector3(0f, h * (0.34f + i * 0.34f), 0f),
                            new Vector3(w * 1.015f, 0.10f, d * 1.015f), dark);
                    break;

                case 3:  // sandbag low wall: body + capped top row
                    PiecePart("mm_low", b, rot, new Vector3(0f, h * 0.45f, 0f),
                        new Vector3(w, h * 0.9f, d), col, 0.15f);
                    PiecePart("mm_low_top", b, rot, new Vector3(0f, h * 0.94f, 0f),
                        new Vector3(w, h * 0.16f, d * 1.16f), dark, 0.15f);
                    break;

                case 4:  // tower: tall block with a dark observation band
                    PiecePart("mm_tower", b, rot, new Vector3(0f, h * 0.5f, 0f),
                        new Vector3(w, h, d), col, 0.5f, 0.25f);
                    PiecePart("mm_tower_slit", b, rot,
                        new Vector3(0f, h * 0.74f, d * 0.5f + 0.03f),
                        new Vector3(w * 0.66f, h * 0.16f, 0.10f), ColorFrom(0x1A2228));
                    PiecePart("mm_tower_cap", b, rot, new Vector3(0f, h + 0.06f, 0f),
                        new Vector3(w * 1.12f, 0.12f, d * 1.12f), dark);
                    break;

                case 5:  // jersey barrier: wide foot, tapered body, stripe
                    PiecePart("mm_jersey_foot", b, rot, new Vector3(0f, 0.17f, 0f),
                        new Vector3(w, 0.34f, d * 1.18f), dark);
                    PiecePart("mm_jersey", b, rot,
                        new Vector3(0f, 0.34f + (h - 0.34f) * 0.5f, 0f),
                        new Vector3(w, h - 0.34f, d * 0.72f), col);
                    PiecePart("mm_jersey_band", b, rot, new Vector3(0f, h * 0.78f, 0f),
                        new Vector3(w * 1.01f, 0.16f, d * 0.78f),
                        ColorFrom(0xD8D5CC));
                    break;

                case 6:  // doorway: two gateposts with a 1.1 m gap the player fits
                {
                    float post = 0.45f;
                    float off = (w - post) * 0.5f;
                    bool along = (p.Rot & 1) == 0;   // posts spread along world X
                    foreach (float s in new[] { -1f, 1f })
                    {
                        PiecePart("mm_gatepost", b, rot,
                            new Vector3(s * off, h * 0.5f, 0f),
                            new Vector3(post, h, d), col);
                        PiecePart("mm_gatepost_cap", b, rot,
                            new Vector3(s * off, h + 0.05f, 0f),
                            new Vector3(post + 0.10f, 0.12f, d + 0.10f), dark);

                        // One AABB per post: the sim sees a real gap between
                        // them instead of a two-metre slab.
                        var wp = rot * new Vector3(s * off, 0f, 0f);
                        AddObstacle(x + wp.x, z + wp.z,
                            along ? post : d, along ? d : post, h);
                    }
                    break;
                }

                case 7:  // pillar: base, shaft, cap - a thin full-height sight break
                    PiecePart("mm_pillar_base", b, rot, new Vector3(0f, 0.15f, 0f),
                        new Vector3(w * 1.16f, 0.30f, d * 1.16f), dark);
                    PiecePart("mm_pillar", b, rot, new Vector3(0f, h * 0.5f, 0f),
                        new Vector3(w, h, d), col, 0.45f);
                    PiecePart("mm_pillar_cap", b, rot, new Vector3(0f, h + 0.06f, 0f),
                        new Vector3(w * 1.24f, 0.12f, d * 1.24f), dark);
                    break;
            }

            // A doorway already registered its two posts; every other piece is
            // one solid footprint.
            if (p.Type != 6) AddObstacle(x, z, w, d, h);
            LayoutPieces++;
        }

        /// <summary>One cube of a map-maker piece, parented to the piece root
        /// so a re-apply can throw the whole lot away in one go.</summary>
        private static void PiecePart(string name, Vector3 b, Quaternion rot,
            Vector3 local, Vector3 size, Color c, float smooth = -1f, float metal = 0f)
        {
            var go = Make(PrimitiveType.Cube, name, b + rot * local, size, c, rot,
                smooth, metal);
            if (_pieceRoot != null) go.transform.SetParent(_pieceRoot, true);
        }

        /// <summary>Flat marker cube: no collider (destroyed at once, not
        /// just disabled) and no shadow, parented to the piece root.</summary>
        private static void MarkerPart(string name, Vector3 b, Vector3 local,
            Vector3 size, Color c, float smooth = -1f, float metal = 0f)
        {
            var go = Make(PrimitiveType.Cube, name, b + local, size, c,
                Quaternion.identity, smooth, metal);
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                Object.Destroy(col);
            }
            var rend = go.GetComponent<Renderer>();
            if (rend != null)
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (_pieceRoot != null) go.transform.SetParent(_pieceRoot, true);
        }

        /// <summary>Marker dressing for the map maker's v1.20 palette: a
        /// team-coloured spawn deck with a banner pole, a flag socket that
        /// marks a Domination capture point, or an amber-lined car bay.</summary>
        private static void BuildMarker(int type, Vector3 b, float w, Color col)
        {
            var dark = Mul(col, 0.55f);
            var light = Color.Lerp(col, Color.white, 0.55f);
            switch (type)
            {
                case MapLayout.SpawnA:
                case MapLayout.SpawnB:
                {
                    MarkerPart("mk_spawn_base", b, new Vector3(0f, 0.03f, 0f),
                        new Vector3(w, 0.06f, w), dark);
                    MarkerPart("mk_spawn_deck", b, new Vector3(0f, 0.065f, 0f),
                        new Vector3(w * 0.82f, 0.03f, w * 0.82f), col);
                    MarkerPart("mk_spawn_in", b, new Vector3(0f, 0.085f, 0f),
                        new Vector3(w * 0.44f, 0.02f, w * 0.44f), light);
                    for (int i = 0; i < 4; i++)
                    {
                        float sx = (i & 1) == 0 ? -1f : 1f;
                        float sz = (i & 2) == 0 ? -1f : 1f;
                        MarkerPart("mk_spawn_stud", b,
                            new Vector3(sx * w * 0.39f, 0.09f, sz * w * 0.39f),
                            new Vector3(0.10f, 0.08f, 0.10f), light);
                    }
                    float px = w * 0.46f, pz = w * 0.46f;
                    MarkerPart("mk_spawn_pole", b, new Vector3(px, 1.05f, pz),
                        new Vector3(0.07f, 2.10f, 0.07f), dark, 0.4f, 0.3f);
                    MarkerPart("mk_spawn_banner", b, new Vector3(px - 0.30f, 1.82f, pz),
                        new Vector3(0.56f, 0.36f, 0.04f), col);
                    MarkerPart("mk_spawn_foot", b, new Vector3(px, 0.07f, pz),
                        new Vector3(0.22f, 0.07f, 0.22f), dark);
                    break;
                }
                case MapLayout.FlagA:
                case MapLayout.FlagB:
                case MapLayout.FlagC:
                {
                    MarkerPart("mk_flag_base", b, new Vector3(0f, 0.035f, 0f),
                        new Vector3(w * 0.76f, 0.07f, w * 0.76f), dark);
                    MarkerPart("mk_flag_ringx", b, new Vector3(0f, 0.062f, 0f),
                        new Vector3(w * 0.70f, 0.03f, 0.16f), col);
                    MarkerPart("mk_flag_ringz", b, new Vector3(0f, 0.062f, 0f),
                        new Vector3(0.16f, 0.03f, w * 0.70f), col);
                    MarkerPart("mk_flag_pole", b, new Vector3(0f, 1.30f, 0f),
                        new Vector3(0.08f, 2.40f, 0.08f), ColorFrom(0xD9DCE2), 0.5f, 0.35f);
                    MarkerPart("mk_flag_ball", b, new Vector3(0f, 2.56f, 0f),
                        new Vector3(0.15f, 0.15f, 0.15f), col);
                    MarkerPart("mk_flag_banner", b, new Vector3(0.42f, 2.12f, 0f),
                        new Vector3(0.80f, 0.52f, 0.05f), col);
                    break;
                }
                default:  // VehiclePad
                {
                    MarkerPart("mk_car_slab", b, new Vector3(0f, 0.03f, 0f),
                        new Vector3(w, 0.06f, w), ColorFrom(0x2E3238));
                    float e = w * 0.5f - 0.09f;
                    MarkerPart("mk_car_edge_l", b, new Vector3(-e, 0.065f, 0f),
                        new Vector3(0.12f, 0.03f, w * 0.92f), col);
                    MarkerPart("mk_car_edge_r", b, new Vector3(e, 0.065f, 0f),
                        new Vector3(0.12f, 0.03f, w * 0.92f), col);
                    MarkerPart("mk_car_bar_f", b, new Vector3(0f, 0.065f, e * 0.82f),
                        new Vector3(w * 0.92f, 0.03f, 0.12f), col);
                    MarkerPart("mk_car_bar_b", b, new Vector3(0f, 0.065f, -e * 0.82f),
                        new Vector3(w * 0.92f, 0.03f, 0.12f), col);
                    break;
                }
            }
        }

        /* ================================================================
         *  Building + tree kit
         * ================================================================ */

        private static Color Mul(Color c, float f) => new Color(c.r * f, c.g * f, c.b * f, c.a);

        /// <summary>One part of a building, placed in its local frame
        /// (origin = footprint centre at ground level). Visual-only unless
        /// <paramref name="solid"/>, so window frames add no physics cost.</summary>
        private static void P(string name, Vector3 basePos, Quaternion rot,
            Vector3 local, Vector3 size, Color c,
            float smooth = -1f, float metal = 0f)
        {
            MakeDecal(PrimitiveType.Cube, name, basePos + rot * local, size, c, rot, smooth, metal);
        }

        /// <summary>Glass office tower: floor bands, full-height glazing with
        /// mullions, corner pilasters, a shopfront awning and a parapet roof.</summary>
        private static void BuildOffice(Vector3 b, Quaternion rot, float w, float d, float h,
            Color col, Prng rng)
        {
            var dark = Mul(col, 0.74f);
            var glass = ColorFrom(0x22384C);
            var frame = ColorFrom(0x99A2AC);
            var concrete = ColorFrom(0x70757C);

            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    P("pilaster", b, rot,
                        new Vector3(sx * (w * 0.5f - 0.2f), h * 0.5f, sz * (d * 0.5f - 0.2f)),
                        new Vector3(0.95f, h, 0.95f), dark);

            for (int f = 0; f * 3.1f + 3.0f < h; f++)
            {
                float gy = 1.95f + f * 3.1f;
                float by = 3.15f + f * 3.1f;
                P("band", b, rot, new Vector3(0f, by, 0f),
                    new Vector3(w + 0.55f, 0.28f, d + 0.55f), concrete);
                P("glass_f", b, rot, new Vector3(0f, gy, d * 0.5f + 0.07f),
                    new Vector3(w * 0.86f, 1.9f, 0.14f), glass, 0.92f, 0.45f);
                P("glass_b", b, rot, new Vector3(0f, gy, -d * 0.5f - 0.07f),
                    new Vector3(w * 0.86f, 1.9f, 0.14f), glass, 0.92f, 0.45f);
                P("glass_l", b, rot, new Vector3(-w * 0.5f - 0.07f, gy, 0f),
                    new Vector3(0.14f, 1.9f, d * 0.86f), glass, 0.92f, 0.45f);
                P("glass_r", b, rot, new Vector3(w * 0.5f + 0.07f, gy, 0f),
                    new Vector3(0.14f, 1.9f, d * 0.86f), glass, 0.92f, 0.45f);

                int mull = Mathf.Max(2, Mathf.RoundToInt(w / 2.4f));
                for (int m = 1; m < mull; m++)
                {
                    float mx = -w * 0.43f + m * (w * 0.86f / mull);
                    P("mullion", b, rot, new Vector3(mx, gy, d * 0.5f + 0.14f),
                        new Vector3(0.09f, 1.92f, 0.1f), frame);
                    P("mullion", b, rot, new Vector3(mx, gy, -d * 0.5f - 0.14f),
                        new Vector3(0.09f, 1.92f, 0.1f), frame);
                }
            }

            // Shopfront: door, awning on posts, sign board.
            P("door", b, rot, new Vector3(0f, 1.35f, d * 0.5f + 0.1f),
                new Vector3(2.5f, 2.7f, 0.14f), ColorFrom(0x1C262E), 0.9f, 0.35f);
            P("awning", b, rot, new Vector3(0f, 3.12f, d * 0.5f + 1.0f),
                new Vector3(4.2f, 0.18f, 2.0f), ColorFrom(0xC2622C), 0.45f, 0.15f);
            P("awning_lip", b, rot, new Vector3(0f, 3.02f, d * 0.5f + 1.92f),
                new Vector3(4.2f, 0.1f, 0.12f), ColorFrom(0x8E441C));
            P("post", b, rot, new Vector3(-1.95f, 1.55f, d * 0.5f + 1.75f),
                new Vector3(0.16f, 3.1f, 0.16f), frame);
            P("post", b, rot, new Vector3(1.95f, 1.55f, d * 0.5f + 1.75f),
                new Vector3(0.16f, 3.1f, 0.16f), frame);
            P("sign", b, rot, new Vector3(0f, 3.6f, d * 0.5f + 0.14f),
                new Vector3(3.5f, 0.8f, 0.14f),
                ColorFrom(rng.NextDouble() < 0.5 ? 0x2F8F8A : 0xB24A3C), 0.5f, 0.2f);

            // Parapet roof + a mechanical yard.
            P("parapet_f", b, rot, new Vector3(0f, h + 0.45f, d * 0.5f - 0.12f),
                new Vector3(w + 0.4f, 0.9f, 0.28f), dark);
            P("parapet_b", b, rot, new Vector3(0f, h + 0.45f, -d * 0.5f + 0.12f),
                new Vector3(w + 0.4f, 0.9f, 0.28f), dark);
            P("parapet_l", b, rot, new Vector3(-w * 0.5f + 0.12f, h + 0.45f, 0f),
                new Vector3(0.28f, 0.9f, d + 0.4f), dark);
            P("parapet_r", b, rot, new Vector3(w * 0.5f - 0.12f, h + 0.45f, 0f),
                new Vector3(0.28f, 0.9f, d + 0.4f), dark);
            P("roof_cap", b, rot, new Vector3(0f, h + 0.92f, d * 0.5f - 0.12f),
                new Vector3(w + 0.62f, 0.12f, 0.42f), concrete);

            float ox = rng.Range(-w * 0.28f, w * 0.28f);
            float oz = rng.Range(-d * 0.28f, d * 0.28f);
            P("roof_ac", b, rot, new Vector3(ox, h + 1.35f, oz),
                new Vector3(2.2f, 1.0f, 1.6f), ColorFrom(0xA8AEB5), 0.35f, 0.5f);
            P("roof_louvre", b, rot, new Vector3(ox, h + 1.9f, oz),
                new Vector3(2.0f, 0.14f, 1.4f), ColorFrom(0x6D737A), 0.3f, 0.6f);
            if (rng.NextDouble() < 0.6)
                P("roof_vent", b, rot, new Vector3(-ox, h + 1.5f, -oz),
                    new Vector3(0.7f, 1.6f, 0.7f), ColorFrom(0x828990), 0.3f, 0.6f);
        }

        /// <summary>Ribbed warehouse: corrugated panels, a roller door,
        /// skylight strips and a wide low roof.</summary>
        private static void BuildWarehouse(Vector3 b, Quaternion rot, float w, float d, float h,
            Color col, Prng rng)
        {
            var dark = Mul(col, 0.76f);
            var steel = ColorFrom(0x59616A);
            var plinth = ColorFrom(0x5A5E63);

            P("plinth", b, rot, new Vector3(0f, 0.45f, 0f),
                new Vector3(w + 0.3f, 0.9f, d + 0.3f), plinth);

            for (float rx = -w * 0.5f + 1.0f; rx <= w * 0.5f - 0.6f; rx += 1.8f)
            {
                P("rib", b, rot, new Vector3(rx, h * 0.55f, d * 0.5f + 0.06f),
                    new Vector3(0.16f, h - 1.2f, 0.14f), dark, 0.3f, 0.35f);
                P("rib", b, rot, new Vector3(rx, h * 0.55f, -d * 0.5f - 0.06f),
                    new Vector3(0.16f, h - 1.2f, 0.14f), dark, 0.3f, 0.35f);
            }
            for (float rz = -d * 0.5f + 1.0f; rz <= d * 0.5f - 0.6f; rz += 1.8f)
            {
                P("rib", b, rot, new Vector3(w * 0.5f + 0.06f, h * 0.55f, rz),
                    new Vector3(0.14f, h - 1.2f, 0.16f), dark, 0.3f, 0.35f);
                P("rib", b, rot, new Vector3(-w * 0.5f - 0.06f, h * 0.55f, rz),
                    new Vector3(0.14f, h - 1.2f, 0.16f), dark, 0.3f, 0.35f);
            }

            // Roof slab + skylights.
            P("roof", b, rot, new Vector3(0f, h + 0.14f, 0f),
                new Vector3(w + 1.2f, 0.3f, d + 1.2f), steel, 0.25f, 0.3f);
            for (int i = -1; i <= 1; i++)
                P("skylight", b, rot, new Vector3(i * w * 0.29f, h + 0.33f, 0f),
                    new Vector3(w * 0.17f, 0.1f, d * 0.58f),
                    new Color(0.62f, 0.78f, 0.86f), 0.95f, 0.2f);
            P("ridge", b, rot, new Vector3(0f, h + 0.55f, 0f),
                new Vector3(w * 0.62f, 0.55f, 0.9f), dark, 0.3f, 0.4f);

            // Roller door + slats + loading canopy.
            P("roller", b, rot, new Vector3(0f, 2.0f, d * 0.5f + 0.09f),
                new Vector3(4.6f, 4.0f, 0.16f), ColorFrom(0x3E454D), 0.35f, 0.4f);
            for (int s = 0; s < 4; s++)
                P("slat", b, rot, new Vector3(0f, 0.55f + s * 0.95f, d * 0.5f + 0.18f),
                    new Vector3(4.4f, 0.07f, 0.1f), ColorFrom(0x6C747D));
            P("canopy", b, rot, new Vector3(0f, 4.35f, d * 0.5f + 1.05f),
                new Vector3(5.6f, 0.16f, 2.1f), steel, 0.3f, 0.4f);
            P("canopy_lip", b, rot, new Vector3(0f, 4.24f, d * 0.5f + 2.05f),
                new Vector3(5.6f, 0.14f, 0.1f), ColorFrom(0x2E353C));
        }

        /// <summary>Gabled villa: stone plinth, framed windows, a porch and a
        /// pitched roof with a balcony — the residential read.</summary>
        private static void BuildVilla(Vector3 b, Quaternion rot, float w, float d, float h,
            Color col, Prng rng)
        {
            var stone = ColorFrom(0xA79F92);
            var frame = ColorFrom(0xE4DED2);
            var roof = ColorFrom(0x55463F);
            var glass = ColorFrom(0x2A3C4C);

            P("plinth", b, rot, new Vector3(0f, 0.55f, 0f),
                new Vector3(w + 0.2f, 1.1f, d + 0.2f), stone);

            for (int floor = 0; floor < 2; floor++)
            {
                float wy = 2.3f + floor * 2.2f;
                if (wy + 0.8f > h) break;
                for (int wi = -1; wi <= 1; wi += 2)
                {
                    float wx = wi * w * 0.26f;
                    P("window", b, rot, new Vector3(wx, wy, d * 0.5f + 0.08f),
                        new Vector3(1.4f, 1.5f, 0.1f), glass, 0.9f, 0.3f);
                    P("win_top", b, rot, new Vector3(wx, wy + 0.8f, d * 0.5f + 0.12f),
                        new Vector3(1.6f, 0.1f, 0.16f), frame);
                    P("win_bot", b, rot, new Vector3(wx, wy - 0.8f, d * 0.5f + 0.12f),
                        new Vector3(1.6f, 0.1f, 0.16f), frame);
                    P("win_l", b, rot, new Vector3(wx - 0.75f, wy, d * 0.5f + 0.12f),
                        new Vector3(0.1f, 1.6f, 0.16f), frame);
                    P("win_r", b, rot, new Vector3(wx + 0.75f, wy, d * 0.5f + 0.12f),
                        new Vector3(0.1f, 1.6f, 0.16f), frame);
                    P("sill", b, rot, new Vector3(wx, wy - 0.87f, d * 0.5f + 0.22f),
                        new Vector3(1.7f, 0.1f, 0.34f), stone);
                }
            }

            P("door", b, rot, new Vector3(0f, 1.25f, d * 0.5f + 0.09f),
                new Vector3(1.3f, 2.4f, 0.14f), ColorFrom(0x4A3423));
            P("door_frame", b, rot, new Vector3(0f, 2.55f, d * 0.5f + 0.14f),
                new Vector3(1.8f, 0.16f, 0.2f), frame);
            P("porch", b, rot, new Vector3(0f, 2.72f, d * 0.5f + 0.95f),
                new Vector3(3.6f, 0.16f, 1.9f), stone);
            P("porch_post", b, rot, new Vector3(-1.6f, 1.36f, d * 0.5f + 1.7f),
                new Vector3(0.16f, 2.72f, 0.16f), frame);
            P("porch_post", b, rot, new Vector3(1.6f, 1.36f, d * 0.5f + 1.7f),
                new Vector3(0.16f, 2.72f, 0.16f), frame);

            // Pitched roof: two slabs meeting at a ridge along Z.
            const float pitch = 34f;
            float slabLen = w * 0.5f / Mathf.Cos(pitch * Mathf.Deg2Rad) + 1.0f;
            MakeDecal(PrimitiveType.Cube, "roof_l",
                b + rot * new Vector3(-w * 0.25f, h + 0.55f, 0f),
                new Vector3(slabLen, 0.18f, d + 1.5f), roof,
                rot * Quaternion.Euler(0f, 0f, pitch));
            MakeDecal(PrimitiveType.Cube, "roof_r",
                b + rot * new Vector3(w * 0.25f, h + 0.55f, 0f),
                new Vector3(slabLen, 0.18f, d + 1.5f), roof,
                rot * Quaternion.Euler(0f, 0f, -pitch));
            P("ridge", b, rot, new Vector3(0f, h + 1.18f, 0f),
                new Vector3(0.3f, 0.26f, d + 1.7f), Mul(roof, 0.8f));

            // Balcony on the front face.
            if (h > 5.4f)
            {
                P("balcony", b, rot, new Vector3(0f, 3.45f, d * 0.5f + 0.7f),
                    new Vector3(w * 0.56f, 0.16f, 1.5f), stone);
                for (int i = -3; i <= 3; i++)
                    P("rail_post", b, rot,
                        new Vector3(i * w * 0.08f, 3.9f, d * 0.5f + 1.38f),
                        new Vector3(0.08f, 0.9f, 0.08f), frame);
                P("rail", b, rot, new Vector3(0f, 4.36f, d * 0.5f + 1.38f),
                    new Vector3(w * 0.56f, 0.09f, 0.14f), frame);
            }

            P("chimney", b, rot, new Vector3(w * 0.3f, h + 0.9f, -d * 0.22f),
                new Vector3(0.9f, 1.6f, 0.9f), Mul(stone, 0.82f));
        }

        private static void BuildBuilding(int kind, int idx, float x, float z,
            float w, float d, float h, float yaw, Color col, Prng rng)
        {
            var b = new Vector3(x, 0f, z);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Make(PrimitiveType.Cube, "building_" + idx, new Vector3(x, h * 0.5f, z),
                new Vector3(w, h, d), col, rot);
            if (kind == 0) BuildOffice(b, rot, w, d, h, col, rng);
            else if (kind == 1) BuildWarehouse(b, rot, w, d, h, col, rng);
            else BuildVilla(b, rot, w, d, h, col, rng);
        }

        /// <summary>0 = broadleaf, 1 = pine, 2 = palm. Only the trunk is
        /// solid: leaf layers are decals so bullets and sight lines pass.</summary>
        private static void BuildTree(int species, float x, float z, Style st, Prng rng)
        {
            var b = new Vector3(x, 0f, z);
            var bark = ColorFrom(0x6B4F2E);
            var leaf = ColorFrom(st.Canopy[rng.Range(0, st.Canopy.Length)]);
            int first = _root.childCount;

            if (species == 2) // palm
            {
                float leanX = rng.Range(-0.75f, 0.75f);
                float leanZ = rng.Range(-0.75f, 0.75f);
                for (int s = 0; s < 5; s++)
                {
                    float sy = 0.65f + s * 1.15f;
                    Make(PrimitiveType.Cylinder, "palm_trunk",
                        new Vector3(x + leanX * s * 0.22f, sy, z + leanZ * s * 0.22f),
                        new Vector3(0.44f - s * 0.035f, 1.2f, 0.44f - s * 0.035f),
                        bark, Quaternion.Euler(leanZ * 5f, 0f, -leanX * 5f));
                }
                AddObstacle(x, z, 0.9f, 0.9f, 4.2f);
                float topX = x + leanX * 1.05f, topZ = z + leanZ * 1.05f;
                for (int f = 0; f < 7; f++)
                {
                    float ang = f * (360f / 7f) + rng.Range(-8f, 8f);
                    var yaw = Quaternion.Euler(0f, ang, 0f);
                    var frondRot = yaw * Quaternion.Euler(-20f, 0f, 0f);
                    MakeDecal(PrimitiveType.Cube, "frond",
                        new Vector3(topX, 6.1f, topZ) + yaw * Vector3.forward * 1.55f,
                        new Vector3(0.72f, 0.07f, 3.4f),
                        Color.Lerp(leaf, ColorFrom(0x2F6B2A), rng.Range(0f, 0.45f)),
                        frondRot, 0.35f);
                }
                MakeDecal(PrimitiveType.Sphere, "palm_nut",
                    new Vector3(topX + 0.35f, 5.75f, topZ), Vector3.one * 0.5f,
                    ColorFrom(0x6B5A2A), Quaternion.identity, 0.4f);
                SwapTreeVisual(first, species, x, z, bark, leaf);
                return;
            }

            if (species == 1) // pine
            {
                float th = rng.Range(2.6f, 3.4f);
                Make(PrimitiveType.Cylinder, "pine_trunk",
                    new Vector3(x, th * 0.5f, z), new Vector3(0.5f, th, 0.5f),
                    bark, Quaternion.identity);
                AddObstacle(x, z, 0.8f, 0.8f, th);
                int layers = 4 + rng.Range(0, 2);
                for (int i = 0; i < layers; i++)
                {
                    float r = 3.0f - i * 0.48f;
                    MakeDecal(PrimitiveType.Sphere, "pine_canopy",
                        new Vector3(x, th * 0.75f + i * 1.05f, z),
                        new Vector3(r * 2f, 1.5f, r * 2f),
                        Color.Lerp(leaf, ColorFrom(0x28502A), i * 0.06f),
                        Quaternion.identity, 0.3f);
                }
                MakeDecal(PrimitiveType.Sphere, "pine_tip",
                    new Vector3(x, th * 0.75f + layers * 1.05f + 0.35f, z),
                    new Vector3(1.0f, 1.2f, 1.0f), leaf, Quaternion.identity, 0.3f);
                SwapTreeVisual(first, species, x, z, bark, leaf);
                return;
            }

            // Broadleaf: tapered trunk, three offset canopy blobs, bushes.
            float h = rng.Range(3.1f, 3.9f);
            Make(PrimitiveType.Cylinder, "trunk",
                new Vector3(x, h * 0.5f, z), new Vector3(0.66f, h, 0.66f),
                bark, Quaternion.identity);
            Make(PrimitiveType.Cylinder, "trunk_top",
                new Vector3(x, h + 0.55f, z), new Vector3(0.4f, 1.3f, 0.4f),
                bark, Quaternion.identity);
            AddObstacle(x, z, 0.95f, 0.95f, h);

            int blobs = 3 + rng.Range(0, 2);
            for (int i = 0; i < blobs; i++)
            {
                float bx = rng.Range(-1.5f, 1.5f);
                float bz = rng.Range(-1.5f, 1.5f);
                float by = h + 1.4f + i * 0.7f;
                float s = 3.9f - i * 0.55f;
                MakeDecal(PrimitiveType.Sphere, "canopy",
                    new Vector3(x + bx, by, z + bz),
                    new Vector3(s, s * 0.78f, s),
                    Color.Lerp(leaf, ColorFrom(0x2E5F2A), rng.Range(0f, 0.35f)),
                    Quaternion.identity, 0.28f);
            }
            MakeDecal(PrimitiveType.Sphere, "canopy_top",
                new Vector3(x, h + 4.1f, z), new Vector3(2.3f, 1.8f, 2.3f),
                Color.Lerp(leaf, Color.white, 0.16f), Quaternion.identity, 0.28f);
            for (int i = 0; i < 2; i++)
                MakeDecal(PrimitiveType.Sphere, "bush",
                    new Vector3(x + rng.Range(-1.8f, 1.8f), 0.45f, z + rng.Range(-1.8f, 1.8f)),
                    new Vector3(1.8f, 1.1f, 1.8f), Mul(leaf, 0.78f), Quaternion.identity, 0.3f);
            SwapTreeVisual(first, species, x, z, bark, leaf);
        }

        /// <summary>Spawn a cosmetic CC0 prop only when the model is present.
        /// Used for dressing that has no procedural stand-in, so a build
        /// without the pack simply has fewer street props.</summary>
        private static GameObject Prop(string key, Vector3 pos, float yaw,
            float target, bool byWidth = false, float groundY = 0f)
        {
            if (!ModelLibrary.Has(key)) return null;
            var go = ModelLibrary.Spawn(key, _root, pos, yaw, target,
                byWidth ? ModelLibrary.Fit.Width : ModelLibrary.Fit.Height, groundY);
            if (go != null) Dressing++;
            return go;
        }

        /// <summary>Rebuild one procedural building from KayKit city modules.
        ///
        /// A module is not a storey: it is a *complete* little building (2 m
        /// square) with its own plinth, roof slab and rooftop props, one to
        /// three storeys tall. So they are tiled once across the footprint and
        /// stretched uniformly in height - never stacked. Stacking put one
        /// module's roof and water tower inside the next one, which is what
        /// made the first v1.18 blocks look like open scaffolding with tanks
        /// growing out of the walls.
        ///
        /// The chosen grid and module minimise the horizontal distortion that
        /// filling the collision box exactly requires; height is exact by
        /// construction, so the mesh the player sees matches the box the sim
        /// already owns - no invisible walls, no bullets stopping in mid air
        /// above a short model.</summary>
        private static bool AssembleBlock(float x, float z, float w, float d, float h,
            float yaw)
        {
            int bestMod = 0, bestNx = 1, bestNz = 1;
            float bestScore = float.MaxValue;

            for (int m = 0; m < BlockModules.Length; m++)
            {
                // Uniform cell side at this module's natural aspect.
                float cell = 2f * (h / BlockModules[m].h);
                for (int nx = 1; nx <= 3; nx++)
                for (int nz = 1; nz <= 3; nz++)
                {
                    float ex = Mathf.Abs(w / (nx * cell) - 1f);
                    float ez = Mathf.Abs(d / (nz * cell) - 1f);
                    if (ex > 0.55f || ez > 0.55f) continue;

                    // Prefer a small stretch, then the fewest modules.
                    float score = ex + ez + (nx * nz - 1) * 0.06f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestMod = m;
                        bestNx = nx;
                        bestNz = nz;
                    }
                }
            }

            if (bestScore == float.MaxValue)
            {
                // Nothing lands inside the tolerance (very tall or very thin
                // block): take the module closest to the height and accept the
                // stretch rather than leaving a hole in the city.
                bestMod = 0;
                float bestErr = float.MaxValue;
                for (int m = 0; m < BlockModules.Length; m++)
                {
                    float err = Mathf.Abs(BlockModules[m].h * 2f - h);
                    if (err < bestErr) { bestErr = err; bestMod = m; }
                }
                bestNx = 1;
                bestNz = 1;
            }

            string key = BlockModules[bestMod].key;
            float cellW = w / bestNx;
            float cellD = d / bestNz;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var centre = new Vector3(x, 0f, z);

            for (int ix = 0; ix < bestNx; ix++)
            for (int iz = 0; iz < bestNz; iz++)
            {
                float lx = -w * 0.5f + cellW * (ix + 0.5f);
                float lz = -d * 0.5f + cellD * (iz + 0.5f);
                var pos = centre + rot * new Vector3(lx, 0f, lz);

                var go = ModelLibrary.Spawn(key, _root, pos, yaw,
                    cellW * 0.995f, ModelLibrary.Fit.Width, 0f);
                if (go == null) return false;

                var rs = go.GetComponentsInChildren<Renderer>();
                if (rs.Length == 0) continue;

                var b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                // X already equals the cell width. Force the height to the
                // collision height and the depth to the cell depth, so the
                // visible block can never poke through its own AABB.
                var ls = go.transform.localScale;
                if (b.size.y > 0.05f) ls.y *= h / b.size.y;
                if (b.size.z > 0.05f) ls.z *= cellD / b.size.z;
                go.transform.localScale = ls;

                // Re-ground after the vertical scale (min.y is 0 in the
                // module's own space, but stay honest for imported variants).
                var nb = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) nb.Encapsulate(rs[i].bounds);
                go.transform.position += Vector3.up * (0f - nb.min.y);
            }
            return true;
        }

        /// <summary>Swap freshly built procedural prop visuals for a CC0
        /// KayKit model. Collision and the seeded layout are untouched: the
        /// procedural meshes stay as the fallback when the model is missing.</summary>
        private static bool ReplaceVisuals(string key, GameObject[] hide,
            Vector3 pos, float yaw, float target, bool byWidth = false)
        {
            if (!ModelLibrary.Has(key)) return false;
            for (int i = 0; i < hide.Length; i++)
            {
                if (hide[i] == null) continue;
                var r = hide[i].GetComponent<Renderer>();
                if (r != null) r.enabled = false;
            }
            return ModelLibrary.Spawn(key, _root, pos, yaw, target,
                byWidth ? ModelLibrary.Fit.Width : ModelLibrary.Fit.Height) != null;
        }

        /// <summary>Replace the just-built primitive tree with an imported
        /// CC0 model, when one is present. The procedural mesh is disabled,
        /// not deleted: its trunk collider and the sim's trunk footprint stay
        /// exactly where they were, so gameplay and the seeded layout are
        /// untouched and a missing pack simply leaves the old tree visible.</summary>
        private static void SwapTreeVisual(int first, int species, float x, float z,
            Color bark, Color leaf)
        {
            string key = species == 2 ? "tree_palmTall"
                       : species == 1 ? "tree_pineTallA"
                       : (Mathf.Abs(x) + Mathf.Abs(z)) % 2f < 1f ? "tree_oak" : "tree_default";
            if (!ModelLibrary.Has(key)) return;

            for (int i = first; i < _root.childCount; i++)
                foreach (var r in _root.GetChild(i).GetComponentsInChildren<Renderer>())
                    r.enabled = false;

            float yaw = Mathf.Repeat(x * 37f + z * 91f, 360f);
            float h = species == 2 ? 7.4f : species == 1 ? 8.2f : 6.6f;
            var model = ModelLibrary.Spawn(key, _root, new Vector3(x, 0f, z), yaw, h);
            if (model != null) ModelLibrary.TintTree(model, bark, leaf);
        }

        /// <summary>Same swap for the rock line: hide the squashed-sphere
        /// stand-in, keep its collider and footprint, and drop in a CC0 rock
        /// scaled to the same width. The rock is re-coloured to the palette
        /// colour the procedural version drew, so the two never disagree.</summary>
        private static void SwapRockVisual(GameObject procedural, int i, float x, float z,
            float s, Color stone)
        {
            string key = i % 3 == 0 ? "rock_largeA" : i % 3 == 1 ? "rock_largeB" : "rock_smallA";
            if (!ModelLibrary.Has(key)) return;

            var r = procedural.GetComponent<Renderer>();
            if (r != null) r.enabled = false;

            float yaw = Mathf.Repeat(x * 53f + z * 17f, 360f);
            var model = ModelLibrary.Spawn(key, _root, new Vector3(x, 0f, z), yaw, s,
                ModelLibrary.Fit.Width);
            if (model != null) ModelLibrary.TintRock(model, stone);
        }

        /// <summary>"WORKS" — the hand-authored arena. Every other map is a
        /// seeded city variant; this one is drawn by hand around three lanes
        /// and a centre building you can run *through* and stand *on*, and it
        /// is 180° rotationally symmetric (every piece is emitted with its
        /// mirror through the origin), so neither team owns a better half.
        ///
        /// Coordinates are metres from the centre (the arena is ±60). Two
        /// things must stay clear: the ±x spawn lanes (|x| &gt; 38) and the
        /// Domination rings at (-32, 4), (32, 4) and (0, -34) — the sim places
        /// flags, buy stations, loot, vehicles and airdrops against
        /// <see cref="Solids"/>, and a flag inside a container is dead weight.
        /// </summary>
        private static void BuildWorks()
        {
            const int Concrete = 0x8F908A;
            const int ConcreteDark = 0x6E706F;
            const int Trim = 0x7B7E7C;
            const int Steel = 0x556270;
            const int Rust = 0x9A5C35;
            const int Paint = 0xC9772A;      // safety orange, used sparingly
            const int Asphalt = 0x33363B;
            const int Deck = 0x7C7F7F;

            // A cube that is also a solid: the mesh and the sim's AABB come
            // from the same call, which is the only way they stay in sync.
            void Box(string n, float x, float z, float w, float d,
                float y0, float h, int col)
            {
                Make(PrimitiveType.Cube, n, new Vector3(x, y0 + h * 0.5f, z),
                    new Vector3(w, h, d), ColorFrom(col), Quaternion.identity, 0.3f);
                AddObstacle(x, z, w, d, y0 + h);
            }

            // Emit a piece and its 180° twin, so the map is symmetric by
            // construction instead of by review.
            void Pair(string n, float x, float z, float w, float d,
                float y0, float h, int col)
            {
                Box(n, x, z, w, d, y0, h, col);
                if (x != 0f || z != 0f)
                    Box(n + "_m", -x, -z, w, d, y0, h, col);
            }

            /* ---------------- ground treatment ---------------- */
            MakeDecal(PrimitiveType.Cube, "works_apron", new Vector3(0f, 0.008f, 0f),
                new Vector3(112f, 0.016f, 26f), ColorFrom(ConcreteDark),
                Quaternion.identity, 0.05f);
            MakeDecal(PrimitiveType.Cube, "works_road", new Vector3(0f, 0.016f, 0f),
                new Vector3(112f, 0.02f, 13f), ColorFrom(Asphalt),
                Quaternion.identity, 0.05f);
            for (float x = -52f; x <= 52f; x += 8f)
                for (int s = -1; s <= 1; s += 2)
                    MakeDecal(PrimitiveType.Cube, "works_dash",
                        new Vector3(x, 0.032f, s * 5.2f),
                        new Vector3(3.4f, 0.02f, 0.3f),
                        new Color(0.92f, 0.88f, 0.66f), Quaternion.identity, 0.05f);
            // Hazard chevrons where the ramps meet the apron.
            for (int sx = -1; sx <= 1; sx += 2)
                for (int i = 0; i < 3; i++)
                    MakeDecal(PrimitiveType.Cube, "works_hazard",
                        new Vector3(sx * (3.6f + i * 1.5f), 0.034f, 8.6f),
                        new Vector3(0.9f, 0.02f, 1.4f), ColorFrom(Paint),
                        Quaternion.Euler(0f, 28f, 0f), 0.05f);

            /* ---------------- the Works: 20 x 16 m, two levels ----------------
             * Ground floor is a cross corridor (doors on all four faces) lit by
             * a 6 m light well; the roof deck is the power position, reachable
             * by a ramp on the north and the south face, with parapet cover.
             */
            Box("works_deck_n", 0f, 5.5f, 20f, 5f, 3.0f, 0.4f, Deck);
            Box("works_deck_s", 0f, -5.5f, 20f, 5f, 3.0f, 0.4f, Deck);

            Box("works_wall_n_w", -5.75f, 8f, 8.5f, 0.6f, 0f, 3.0f, Concrete);
            Box("works_wall_n_e", 5.75f, 8f, 8.5f, 0.6f, 0f, 3.0f, Concrete);
            Box("works_wall_s_w", -5.75f, -8f, 8.5f, 0.6f, 0f, 3.0f, Concrete);
            Box("works_wall_s_e", 5.75f, -8f, 8.5f, 0.6f, 0f, 3.0f, Concrete);
            Box("works_wall_w_n", -10f, 5.5f, 0.6f, 5f, 0f, 3.0f, ConcreteDark);
            Box("works_wall_w_s", -10f, -5.5f, 0.6f, 5f, 0f, 3.0f, ConcreteDark);
            Box("works_wall_e_n", 10f, 5.5f, 0.6f, 5f, 0f, 3.0f, ConcreteDark);
            Box("works_wall_e_s", 10f, -5.5f, 0.6f, 5f, 0f, 3.0f, ConcreteDark);

            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("works_pier", sx * 9.6f, sz * 7.6f, 1.1f, 1.1f, 0f, 3.4f, Trim);

            // Railing around the light well, parapet around the outer edge.
            Box("works_rail_n", 0f, 3.15f, 19.4f, 0.3f, 3.4f, 0.9f, Steel);
            Box("works_rail_s", 0f, -3.15f, 19.4f, 0.3f, 3.4f, 0.9f, Steel);
            Box("works_par_n", 0f, 8.15f, 20.6f, 0.3f, 3.4f, 1.05f, ConcreteDark);
            Box("works_par_s", 0f, -8.15f, 20.6f, 0.3f, 3.4f, 1.05f, ConcreteDark);
            for (int s = -1; s <= 1; s += 2)
            {
                Box("works_par_e", 10.15f, s * 5.5f, 0.3f, 5f, 3.4f, 1.05f, ConcreteDark);
                Box("works_par_w", -10.15f, s * 5.5f, 0.3f, 5f, 3.4f, 1.05f, ConcreteDark);
            }
            // Roof cover, mirrored so the deck plays the same from both ends.
            Pair("works_roof_cover", 6f, 5.6f, 5f, 0.9f, 3.4f, 1.1f, ConcreteDark);

            // Ramps: 24° over 8.6 m lifts 3.5 m to the 3.4 m deck. No solid:
            // the CharacterController walks the real collider, exactly like
            // the Crossroads ramps.
            for (int s = -1; s <= 1; s += 2)
                Make(PrimitiveType.Cube, "works_ramp",
                    new Vector3(0f, 1.75f, s * 12.2f),
                    new Vector3(5.2f, 0.5f, 8.6f), ColorFrom(ConcreteDark),
                    Quaternion.Euler(s * 24f, 0f, 0f), 0.3f);

            /* ---------------- north lane: container zig-zag ---------------- */
            Pair("works_c1", 18f, 26f, 12f, 2.6f, 0f, 2.6f, Steel);
            Pair("works_c1b", 18f, 26f, 12f, 2.6f, 2.6f, 2.6f, Rust);
            Pair("works_c2", 30f, 20f, 2.6f, 10f, 0f, 2.6f, Rust);
            Pair("works_lw_n", 6f, 31f, 7f, 0.7f, 0f, 1.15f, ConcreteDark);
            Pair("works_crate_n1", 25f, 31f, 1.6f, 1.6f, 0f, 1.6f, 0x8A6B42);
            Pair("works_crate_n2", 26.7f, 31f, 1.6f, 1.6f, 0f, 1.6f, 0x9A7B4F);

            // Container ribbing: eight thin vertical decals per box. Without
            // it a flat rust slab 5 m tall reads as a wall, not a container.
            for (int i = 0; i < 8; i++)
            {
                float rx = 13f + i * 1.4f;
                MakeDecal(PrimitiveType.Cube, "works_rib",
                    new Vector3(rx, 2.55f, 24.66f),
                    new Vector3(0.16f, 5.1f, 0.06f), ColorFrom(0x7A4526),
                    Quaternion.identity, 0.2f);
                MakeDecal(PrimitiveType.Cube, "works_rib",
                    new Vector3(-rx, 2.55f, -24.66f),
                    new Vector3(0.16f, 5.1f, 0.06f), ColorFrom(0x7A4526),
                    Quaternion.identity, 0.2f);
            }

            /* ---------------- mid apron: break the long sightlines -------- */
            Pair("works_apron_block", 8f, 10f, 3.2f, 0.8f, 0f, 1.15f, Concrete);
            Pair("works_apron_block2", 8f, -10f, 0.8f, 3.2f, 0f, 1.15f, Concrete);

            /* ---------------- south lane: long sightline, low cover -------- */
            Pair("works_jersey", 10f, -27f, 8f, 0.7f, 0f, 1.2f, Concrete);
            Pair("works_wreck", 21f, -25f, 4.8f, 2.2f, 0f, 1.15f, 0x6A5B4C);
            Pair("works_wreck_cab", 20.2f, -25f, 2f, 2f, 1.15f, 0.7f, Steel);
            Pair("works_kiosk", 31f, -30f, 3.6f, 3.6f, 0f, 2.6f, Concrete);
            Pair("works_block_s", 30f, -20f, 1.6f, 4f, 0f, 1.6f, ConcreteDark);

            /* ---------------- flank sightline breakers -------------------- */
            Pair("works_flank_n", 14f, 18f, 0.6f, 5f, 0f, 1.1f, ConcreteDark);
            Pair("works_flank_s", 14f, -18f, 5f, 0.6f, 0f, 1.1f, ConcreteDark);
            Pair("works_approach", 14f, 0f, 2.4f, 2.4f, 0f, 1.2f, Concrete);

            /* ---------------- silhouette: masts, gantry, corner yard ------- */
            for (int s = -1; s <= 1; s += 2)
            {
                // Floodlight masts: solid, 0.6 m square, so they are cover
                // and not a walk-through ghost.
                Box("works_mast", 13f, s * 13f, 0.6f, 0.6f, 0f, 7.2f, Trim);
                Box("works_mast_m", -13f, -s * 13f, 0.6f, 0.6f, 0f, 7.2f, Trim);
                MakeDecal(PrimitiveType.Cube, "works_lamp_head",
                    new Vector3(13f, 7.3f, s * 13f), new Vector3(0.5f, 0.5f, 0.5f),
                    ColorFrom(0xD8D2A8), Quaternion.identity, 0.9f);
                MakeDecal(PrimitiveType.Cube, "works_lamp_head",
                    new Vector3(-13f, 7.3f, -s * 13f), new Vector3(0.5f, 0.5f, 0.5f),
                    ColorFrom(0xD8D2A8), Quaternion.identity, 0.9f);
            }

            // Gantry framing the mid lane: posts are solid, the beam is 6 m up
            // (out of reach) and therefore visual only. Written once each side
            // so the two halves are exact twins.
            for (int sx = -1; sx <= 1; sx += 2)
                for (int zz = -1; zz <= 1; zz += 2)
                    Box("works_gantry_post", sx * 20f, zz * 4.4f,
                        0.5f, 0.5f, 0f, 6.2f, Steel);
            for (int sx = -1; sx <= 1; sx += 2)
                MakeDecal(PrimitiveType.Cube, "works_gantry_beam",
                    new Vector3(sx * 20f, 6.3f, 0f), new Vector3(0.7f, 0.6f, 9.4f),
                    ColorFrom(Steel), Quaternion.identity, 0.4f);

            Pair("works_yard_crate", 34f, 34f, 3f, 3f, 0f, 2.4f, 0x8A6B42);
            Pair("works_yard_crate_b", 34f, 30.6f, 2.2f, 2.2f, 0f, 1.4f, Trim);

            // A little paint so the concrete is not one flat grey: a safety
            // band on each container's inner face and a sign on each kiosk.
            MakeDecal(PrimitiveType.Cube, "works_band",
                new Vector3(18f, 2.1f, 24.65f), new Vector3(12.2f, 0.4f, 0.06f),
                ColorFrom(Paint), Quaternion.identity, 0.1f);
            MakeDecal(PrimitiveType.Cube, "works_band",
                new Vector3(-18f, 2.1f, -24.65f), new Vector3(12.2f, 0.4f, 0.06f),
                ColorFrom(Paint), Quaternion.identity, 0.1f);
            MakeDecal(PrimitiveType.Cube, "works_sign",
                new Vector3(31f, 2.9f, -28.15f), new Vector3(2.8f, 1.2f, 0.08f),
                ColorFrom(Paint), Quaternion.identity, 0.1f);
            MakeDecal(PrimitiveType.Cube, "works_sign",
                new Vector3(-31f, 2.9f, 28.15f), new Vector3(2.8f, 1.2f, 0.08f),
                ColorFrom(Paint), Quaternion.identity, 0.1f);
        }

        /// <summary>The map's signature centrepiece. All four are readable from
        /// a distance and give the map a different fight shape: a raised
        /// crossroads platform, a container maze, a foundry silo yard, or a
        /// rocky outcrop with a watchtower.</summary>
        private static void BuildCenter(Style st, Prng rng)
        {
            switch (st.CenterKind)
            {
                case 1: // Harbour container yard
                {
                    var cols = new[]
                    {
                        ColorFrom(0x8A2F2C), ColorFrom(0x2F5E8A), ColorFrom(0x2F7A4A),
                        ColorFrom(0xB07A2A), ColorFrom(0x6A4A8A), ColorFrom(0x9A9A8A),
                    };
                    for (int gx = -1; gx <= 1; gx++)
                    for (int gz = -1; gz <= 1; gz++)
                    {
                        if (gx == 0 && gz == 0) continue; // leave a crossing gap
                        float cx = gx * 8.5f, cz = gz * 8.5f;
                        int levels = (Mathf.Abs(gx) + Mathf.Abs(gz)) % 2 == 0 ? 2 : 1;
                        for (int lv = 0; lv < levels; lv++)
                        {
                            var c = cols[rng.Range(0, cols.Length)];
                            Make(PrimitiveType.Cube, "container",
                                new Vector3(cx, 1.35f + lv * 2.7f, cz),
                                new Vector3(7.2f, 2.6f, 2.5f), c, Quaternion.identity, 0.35f, 0.25f);
                            // Ribs give the container its corrugated read.
                            for (int rib = -2; rib <= 2; rib++)
                                MakeDecal(PrimitiveType.Cube, "container_rib",
                                    new Vector3(cx + rib * 1.4f, 1.35f + lv * 2.7f, cz + 1.27f),
                                    new Vector3(0.12f, 2.4f, 0.05f),
                                    c * 0.72f, Quaternion.identity, 0.3f, 0.3f);
                        }
                        AddObstacle(cx, cz, 7.4f, 2.7f, 2.7f * levels);
                    }
                    // Dock bollards ringing the yard.
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI * 2f / 8f;
                        Make(PrimitiveType.Cylinder, "bollard",
                            new Vector3(Mathf.Cos(a) * 15f, 0.45f, Mathf.Sin(a) * 15f),
                            new Vector3(0.5f, 0.9f, 0.5f), ColorFrom(0x4A4A48),
                            Quaternion.identity, 0.4f, 0.4f);
                    }
                    break;
                }

                case 2: // Foundry silo yard
                {
                    Make(PrimitiveType.Cube, "foundry_slab", new Vector3(0f, 0.4f, 0f),
                        new Vector3(22f, 0.8f, 22f), ColorFrom(0x5A5E62), Quaternion.identity);
                    AddObstacle(0f, 0f, 22f, 22f, 0.8f);
                    for (int i = 0; i < 3; i++)
                    {
                        float x = (i - 1) * 7f;
                        Make(PrimitiveType.Cylinder, "silo", new Vector3(x, 4.6f, -3f),
                            new Vector3(4.4f, 9.2f, 4.4f), ColorFrom(0x8A8E90),
                            Quaternion.identity, 0.3f, 0.55f);
                        Make(PrimitiveType.Cylinder, "silo_cap", new Vector3(x, 9.4f, -3f),
                            new Vector3(4.8f, 0.8f, 4.8f), ColorFrom(0x6C7072),
                            Quaternion.identity, 0.4f, 0.5f);
                        AddObstacle(x, -3f, 4.6f, 4.6f, 9.8f);
                        // Pipework out of each silo, over the yard, ending at
                        // the catwalk. Raised to 7.6 m: the catwalk deck is
                        // 4.45 m, so a player standing on it (eyes ≈ 6.2 m)
                        // passes under this instead of through it. It is
                        // deliberately unreachable, which is why it needs no
                        // collider — the old version sat at 6.2 m where the
                        // catwalk player's head went straight through it.
                        Make(PrimitiveType.Cylinder, "pipe",
                            new Vector3(x, 7.6f, 2.9f),
                            new Vector3(0.42f, 4.5f, 0.42f), ColorFrom(0x9A6A3A),
                            Quaternion.Euler(90f, 0f, 0f), 0.35f, 0.5f);
                    }
                    // Raised catwalk across the yard.
                    Make(PrimitiveType.Cube, "catwalk", new Vector3(0f, 4.2f, 8.5f),
                        new Vector3(20f, 0.5f, 3f), ColorFrom(0x6E7378), Quaternion.identity);
                    AddObstacle(0f, 8.5f, 20f, 3f, 4.45f);
                    for (float x = -9f; x <= 9f; x += 6f)
                        Make(PrimitiveType.Cylinder, "catwalk_leg",
                            new Vector3(x, 2.1f, 8.5f),
                            new Vector3(0.4f, 4.2f, 0.4f), ColorFrom(0x4E5256),
                            Quaternion.identity, 0.4f, 0.5f);
                    break;
                }

                case 3: // Ridge outcrop + watchtower
                {
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * Mathf.PI / 3f;
                        float x = Mathf.Cos(a) * 6.5f, z = Mathf.Sin(a) * 6.5f;
                        Make(PrimitiveType.Sphere, "outcrop",
                            new Vector3(x, 0.9f, z), new Vector3(5.2f, 2.6f, 4.6f),
                            ColorFrom(0x6E6A63), Quaternion.Euler(0f, i * 31f, 0f), 0.1f);
                        AddObstacle(x, z, 5.0f, 4.4f, 1.8f);
                    }
                    // Watchtower: four legs, deck, roof.
                    var wood = ColorFrom(0x6B5437);
                    for (int lx = -1; lx <= 1; lx += 2)
                    for (int lz = -1; lz <= 1; lz += 2)
                        Make(PrimitiveType.Cube, "tower_leg",
                            new Vector3(lx * 1.7f, 2.6f, lz * 1.7f),
                            new Vector3(0.4f, 5.2f, 0.4f), wood, Quaternion.identity, 0.3f);
                    Make(PrimitiveType.Cube, "tower_deck", new Vector3(0f, 5.2f, 0f),
                        new Vector3(4.6f, 0.4f, 4.6f), wood, Quaternion.identity, 0.3f);
                    Make(PrimitiveType.Cube, "tower_roof", new Vector3(0f, 7.5f, 0f),
                        new Vector3(5.4f, 0.35f, 5.4f), ColorFrom(0x4A4438),
                        Quaternion.identity, 0.3f);
                    AddObstacle(0f, 0f, 4.8f, 4.8f, 7.7f);
                    break;
                }

                case 4: // Works — the hand-authored arena
                    BuildWorks();
                    break;

                default: // Crossroads platform + ramps
                {
                    Make(PrimitiveType.Cube, "platform", new Vector3(0f, 1.5f, 0f),
                        new Vector3(18f, 3f, 18f), ColorFrom(0x7A6A55), Quaternion.identity);
                    AddObstacle(0f, 0f, 18f, 18f, 3f);
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = i * 90f;
                        Vector3 dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                        Vector3 pos = dir * 12.5f;
                        Make(PrimitiveType.Cube, "ramp_" + i, new Vector3(pos.x, 1.325f, pos.z),
                            new Vector3(6f, 0.6f, 9f), ColorFrom(0x8A7A63),
                            Quaternion.Euler(0f, ang, 0f) * Quaternion.Euler(18f, 0f, 0f));
                    }
                    var trim = ColorFrom(0x5A4E3E);
                    Make(PrimitiveType.Cube, "trim_n", new Vector3(0f, 2.9f, 9.1f),
                        new Vector3(18.6f, 0.4f, 0.5f), trim, Quaternion.identity);
                    Make(PrimitiveType.Cube, "trim_s", new Vector3(0f, 2.9f, -9.1f),
                        new Vector3(18.6f, 0.4f, 0.5f), trim, Quaternion.identity);
                    Make(PrimitiveType.Cube, "trim_e", new Vector3(9.1f, 2.9f, 0f),
                        new Vector3(0.5f, 0.4f, 18.6f), trim, Quaternion.identity);
                    Make(PrimitiveType.Cube, "trim_w", new Vector3(-9.1f, 2.9f, 0f),
                        new Vector3(0.5f, 0.4f, 18.6f), trim, Quaternion.identity);
                    break;
                }
            }
        }

        /// <summary>Seamless mottled ground texture generated per map seed
        /// (patch blobs + per-pixel grain) — no image files in the build.</summary>
        private static Texture2D MakeGroundTexture(Style st)
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
            };

            var rng = new Prng(MapSeed ^ 0x60ADC0DEu ^ (uint)st.GroundBase);
            var baseCol = (Color32)ColorFrom(st.GroundBase);
            var light = (Color32)ColorFrom(st.GroundLight);
            var dark = (Color32)ColorFrom(st.GroundDark);
            var pixels = new Color32[n * n];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = baseCol;

            for (int p = 0; p < 220; p++)
            {
                int cx = rng.Range(0, n), cy = rng.Range(0, n);
                int r = rng.Range(3, 10);
                Color32 target = rng.NextDouble() < 0.5 ? light : dark;
                for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x++)
                {
                    if (x * x + y * y > r * r) continue;
                    int px = (cx + x + n) % n, py = (cy + y + n) % n;
                    pixels[py * n + px] = target;
                }
            }

            for (int i = 0; i < pixels.Length; i++)
            {
                if (rng.NextDouble() < 0.35) continue;
                int d = rng.Range(-10, 11);
                var c = pixels[i];
                pixels[i] = new Color32(
                    (byte)Mathf.Clamp(c.r + d, 0, 255),
                    (byte)Mathf.Clamp(c.g + d, 0, 255),
                    (byte)Mathf.Clamp(c.b + d, 0, 255),
                    c.a);
            }

            tex.SetPixels32(pixels);
            tex.Apply(true);
            return tex;
        }

        /// <summary>Street surface pass (v1.20): pale sidewalks with a curb line
        /// either side of both roads, crosswalk bars at the intersection, and
        /// Downtown kit props along them. The strips are decals — no collision —
        /// so the flat 2D movement solver is untouched and a 15 cm curb cannot
        /// wall the road off. Props that a player can actually bump into
        /// (bollards, planters) do get a Solid, because a 1 m post you can walk
        /// through is the same bug as the lamp that started this.</summary>
        private static void StreetPass(float half)
        {
            var walk = ColorFrom(0x9A9C9B);
            var curb = ColorFrom(0x6E7172);
            float len = half * 2f;

            for (int s = -1; s <= 1; s += 2)
            {
                // Sidewalk band outside the 7 m road, plus the curb edge.
                var wx = MakeDecal(PrimitiveType.Cube, "walk_x", new Vector3(0f, 0.05f, s * 5.6f),
                    new Vector3(len, 0.02f, 3.2f), walk, Quaternion.identity, 0.05f);
                TextureStrip(wx, "T_Concrete_BaseColor", new Color(0.86f, 0.87f, 0.86f),
                    len / 4f, 3.2f / 4f);
                MakeDecal(PrimitiveType.Cube, "walk_curb", new Vector3(0f, 0.07f, s * 3.95f),
                    new Vector3(len, 0.03f, 0.24f), curb, Quaternion.identity, 0.05f);
                var wz = MakeDecal(PrimitiveType.Cube, "walk_z", new Vector3(s * 5.6f, 0.05f, 0f),
                    new Vector3(3.2f, 0.02f, len), walk, Quaternion.identity, 0.05f);
                TextureStrip(wz, "T_Concrete_BaseColor", new Color(0.86f, 0.87f, 0.86f),
                    3.2f / 4f, len / 4f);
                MakeDecal(PrimitiveType.Cube, "walk_curb", new Vector3(s * 3.95f, 0.07f, 0f),
                    new Vector3(0.24f, 0.03f, len), curb, Quaternion.identity, 0.05f);

                // Spawn lantern: a paler apron slab under the spawn lanes with a
                // painted edge, so a team knows where it starts instead of
                // appearing on open pavement.
                float sx = s * (Rules.MapHalfSize - 16f);
                var apron = MakeDecal(PrimitiveType.Cube, "apron", new Vector3(sx, 0.006f, 0f),
                    new Vector3(26f, 0.01f, 30f), ColorFrom(0xB4B6B4),
                    Quaternion.identity, 0.05f);
                TextureStrip(apron, "T_Concrete_BaseColor", ColorFrom(0xB9BBBA),
                    26f / 4f, 30f / 4f);
                var edgeCol = s < 0 ? ColorFrom(0x4E8FD8) : ColorFrom(0xD85A4E);
                MakeDecal(PrimitiveType.Cube, "apron_line", new Vector3(sx - s * 12.6f, 0.03f, 0f),
                    new Vector3(0.28f, 0.02f, 30f), edgeCol, Quaternion.identity, 0.05f);
                MakeDecal(PrimitiveType.Cube, "apron_line", new Vector3(sx, 0.03f, 15.1f),
                    new Vector3(25.4f, 0.02f, 0.28f), edgeCol, Quaternion.identity, 0.05f);
                MakeDecal(PrimitiveType.Cube, "apron_line", new Vector3(sx, 0.03f, -15.1f),
                    new Vector3(25.4f, 0.02f, 0.28f), edgeCol, Quaternion.identity, 0.05f);

                // Crosswalks: the kit's painted decal (atlas T_Street_Decals,
                // cracks and wear included) laid on the approach, with the
                // old flat white bars kept as the fallback when the kit or
                // the atlas is missing. Visual only - no collision.
                // Crossings sit just outside the centre building (the old
                // 4.3 m position was hidden under its footprint), so the
                // paint is actually seen on every approach.
                float cw = s * 11.5f;
                bool kitX = KitDecal("Downtown/Decal_Crosswalk",
                    new Vector3(0f, 0f, cw), 0f,
                    new Vector3(1.3f, 1f, 0.6f), 0.05f) != null;
                bool kitZ = KitDecal("Downtown/Decal_Crosswalk",
                    new Vector3(cw, 0f, 0f), 90f,
                    new Vector3(1.3f, 1f, 0.6f), 0.05f) != null;
                if (!kitX || !kitZ)
                    for (int i = -3; i <= 3; i++)
                    {
                        if (!kitX)
                            MakeDecal(PrimitiveType.Cube, "crosswalk",
                                new Vector3(i * 0.92f, 0.075f, s * 11.3f),
                                new Vector3(0.5f, 0.02f, 3.2f),
                                new Color(0.90f, 0.90f, 0.86f), Quaternion.identity, 0.05f);
                        if (!kitZ)
                            MakeDecal(PrimitiveType.Cube, "crosswalk",
                                new Vector3(s * 11.3f, 0.075f, i * 0.92f),
                                new Vector3(3.2f, 0.02f, 0.5f),
                                new Color(0.90f, 0.90f, 0.86f), Quaternion.identity, 0.05f);
                    }
            }

            // Lane arrows (kit decal, atlas T_Street_Decals): both lanes of
            // every approach point toward the junction, so the eye is pulled
            // into the fight. Still flat paint - no collision, no shadows.
            foreach (float t in new[] { 15.5f, 28f })
                foreach (int sd in new[] { -1, 1 })
                    foreach (int lane in new[] { -1, 1 })
                    {
                        float lz = lane * 1.75f;
                        KitDecal("Downtown/Decal_ArrowStraight",
                            new Vector3(sd * t, 0f, lz), sd > 0 ? -90f : 90f,
                            Vector3.one, 0.05f);
                        KitDecal("Downtown/Decal_ArrowStraight",
                            new Vector3(lz, 0f, sd * t), sd > 0 ? 180f : 0f,
                            Vector3.one, 0.05f);
                    }

            // Paving joints every 8 m: thin dark seams that break the big
            // concrete plane into city blocks. Decals only — no collision.
            var seam = new Color(0.40f, 0.41f, 0.42f);
            for (float t = -half + 8f; t < half - 2f; t += 8f)
            {
                MakeDecal(PrimitiveType.Cube, "pave_x", new Vector3(t, 0.004f, 0f),
                    new Vector3(0.10f, 0.008f, len), seam, Quaternion.identity, 0.05f);
                MakeDecal(PrimitiveType.Cube, "pave_z", new Vector3(0f, 0.004f, t),
                    new Vector3(len, 0.008f, 0.10f), seam, Quaternion.identity, 0.05f);
            }

            // --- kit props ------------------------------------------------
            if (ModelLibrary.Has("Downtown/Prop_Bollard"))
            {
                for (float t = -half + 14f; t <= half - 14f; t += 22f)
                {
                    // Skip the junction box: with half = 60 the loop lands on
                    // t = -2, which put four bollards in the middle of the
                    // crossing lanes (they are Solids — cars and players
                    // bumped a post that belongs on the pavement).
                    if (Mathf.Abs(t) < 7f) continue;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        PlaceStreetProp("Downtown/Prop_Bollard",
                            new Vector3(t, 0f, s * 5.2f), 1.0f, 0.34f);
                        PlaceStreetProp("Downtown/Prop_Bollard",
                            new Vector3(s * 5.2f, 0f, t), 1.0f, 0.34f);
                    }
                }
            }
            if (ModelLibrary.Has("Downtown/Prop_Planter_Single"))
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        PlaceStreetProp("Downtown/Prop_Planter_Single",
                            new Vector3(sx * 8.6f, 0f, sz * 8.6f), 1.1f, 1.2f);
            if (ModelLibrary.Has("Downtown/Prop_ManholeCover"))
                for (int i = 0; i < 8; i++)
                {
                    // Flat, so no Solid: a manhole is paint, not a post. Lifted
                    // 7 cm because SpawnCentred grounds the model on y = 0, and
                    // the road decal's top face is at 2.6 cm.
                    float t = -half + 18f + i * 13f;
                    var mh = ModelLibrary.SpawnCentred("Downtown/Prop_ManholeCover",
                        _root, new Vector3(t, 0f, (i % 3 - 1) * 1.7f), i * 40f,
                        0.7f, ModelLibrary.Fit.Width);
                    if (mh != null) mh.transform.position += Vector3.up * 0.07f;
                }

            // --- kit sidewalk (v1.23): real curb geometry at the junction.
            // The rounded corner return tiles the four junction corners — its
            // model-space cut corner is NW, so each copy is yawed to face the
            // intersection — and straight slabs continue every sidewalk outward
            // with their 3 cm gutter lip (+z in model space) toward the road.
            // SpawnCentred grounds the 15 cm body on y = 0, so the slab edge
            // reads as a proper curb; a runtime BoxCollider lets the
            // CharacterController (stepOffset 0.35) step up onto it. Deliberately
            // NO sim Solid: the flat movement solver, the seeded obstacle list
            // and the capture points must not grow a wall where there is
            // walkable pavement. A missing kit model is a no-op.
            foreach (float t in new[] { 8f, 11f, 14f, 17f })
            {
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(t, 0f, 5f), 180f);    // north sidewalk: road south
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(-t, 0f, 5f), 180f);
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(t, 0f, -5f), 0f);     // south sidewalk: road north
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(-t, 0f, -5f), 0f);
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(5f, 0f, t), 270f);    // east sidewalk: road west
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(5f, 0f, -t), 270f);
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(-5f, 0f, t), 90f);    // west sidewalk: road east
                KitSidewalk("Downtown/Sidewalk_Straight_3m",
                    new Vector3(-5f, 0f, -t), 90f);
            }
            // Corner returns: yaw maps the model's NW cut corner onto the
            // direction of the junction centre (SW/NW/NE/SE respectively).
            KitSidewalk("Downtown/Sidewalk_Corner_Round_3m",
                new Vector3(5f, 0f, 5f), 270f);
            KitSidewalk("Downtown/Sidewalk_Corner_Round_3m",
                new Vector3(5f, 0f, -5f), 0f);
            KitSidewalk("Downtown/Sidewalk_Corner_Round_3m",
                new Vector3(-5f, 0f, -5f), 90f);
            KitSidewalk("Downtown/Sidewalk_Corner_Round_3m",
                new Vector3(-5f, 0f, 5f), 180f);

            // Low planters on the outer edge of the sidewalk line at each
            // crossing (1.6 m of walkway stays clear inside them). They sit
            // outside the centre platform (|c| > 9) and clear of the ramps,
            // so on every centre style they read as street furniture, not as
            // geometry swallowed by the centrepiece.
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    PlaceStreetProp("Downtown/Sidewalk_Planter",
                        new Vector3(sx * 6.5f, 0f, sz * 11.5f), 0.5f, 1.8f);
                    PlaceStreetProp("Downtown/Sidewalk_Planter",
                        new Vector3(sx * 11.5f, 0f, sz * 6.5f), 0.5f, 1.8f);
                }
        }

        /// <summary>Ground atlas from the Downtown kit, or null when absent.</summary>
        private static Texture2D GroundAtlas(string name) =>
            string.IsNullOrEmpty(name) ? null
                : Resources.Load<Texture2D>("Models/Downtown/" + name);

        /// <summary>Re-material a flat decal strip with an atlas tile. A no-op
        /// when the atlas is missing, which leaves MakeDecal's flat colour.</summary>
        private static void TextureStrip(GameObject go, string atlas, Color tint,
            float tileX, float tileZ)
        {
            if (go == null) return;
            var tex = GroundAtlas(atlas);
            if (tex == null) return;
            var m = Fx.Std(tint);
            m.mainTexture = tex;
            m.mainTextureScale = new Vector2(tileX, tileZ);
            m.SetFloat("_Glossiness", 0.08f);
            go.GetComponent<Renderer>().sharedMaterial = m;
        }

        private static Material _streetDecalMat;

        /// <summary>Shared transparent material for the kit's street-paint
        /// decals (T_Street_Decals is RGBA with a transparent background, so
        /// the Standard shader has to run in Fade mode or the quad would
        /// paint a black rectangle over the road).</summary>
        private static Material StreetDecalMat()
        {
            if (_streetDecalMat != null) return _streetDecalMat;
            var tex = GroundAtlas("T_Street_Decals");
            if (tex == null) return null;
            var m = Fx.Std(Color.white);
            m.name = "street_decals";
            m.mainTexture = tex;
            m.SetFloat("_Glossiness", 0.04f);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Mode", 2f);                  // Standard: Fade
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;
            _streetDecalMat = m;
            return m;
        }

        /// <summary>Instantiate a flat kit decal (crosswalk / arrow) at a
        /// position and yaw, scaled freely, with its lowest vertex raised to
        /// <paramref name="topY"/> so it sits just above the road paint.
        /// Returns null (caller keeps its procedural fallback) when the model
        /// or the atlas is missing.</summary>
        private static GameObject KitDecal(string key, Vector3 pos, float yaw,
            Vector3 scale, float topY)
        {
            var src = ModelLibrary.Get(key);
            var mat = StreetDecalMat();
            if (src == null || mat == null) return null;
            var go = Object.Instantiate(src, _root);
            go.name = "decal_" + key.Substring(key.LastIndexOf('/') + 1);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = scale;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
                Object.Destroy(c);
            bool lifted = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (!lifted)
                {
                    lifted = true;
                    go.transform.position += Vector3.up * (topY - r.bounds.min.y);
                }
            }
            Dressing++;
            return go;
        }

        /// <summary>Place a street prop, count it as dressing, and register a
        /// Solid so it is cover rather than scenery you walk through.</summary>
        private static void PlaceStreetProp(string key, Vector3 pos, float h,
            float footprint)
        {
            var go = ModelLibrary.SpawnCentred(key, _root, pos, 0f, h,
                ModelLibrary.Fit.Height);
            if (go == null) return;
            AddObstacle(pos.x, pos.z, footprint, footprint, h);
            Dressing++;
        }

        /// <summary>Place a kit sidewalk slab (v1.23): SpawnCentred grounds
        /// its 15 cm body on y = 0 so the slab edge reads as a real curb, then
        /// a runtime BoxCollider sized from the final bounds lets the
        /// CharacterController (stepOffset 0.35) step up onto it. No sim Solid
        /// is registered on purpose — pavement you can walk on must not become
        /// a wall in the flat movement solver or in the seeded obstacle list
        /// the layout tests read. Returns false, leaving nothing behind, when
        /// the kit model is missing.</summary>
        private static bool KitSidewalk(string key, Vector3 pos, float yaw)
        {
            var go = ModelLibrary.SpawnCentred(key, _root, pos, yaw, 3f,
                ModelLibrary.Fit.Width);
            if (go == null) return false;
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0)
            {
                Object.Destroy(go);
                return false;
            }
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            var col = go.AddComponent<BoxCollider>();
            var ls = go.transform.lossyScale;
            col.center = go.transform.InverseTransformPoint(b.center);
            col.size = new Vector3(b.size.x / ls.x, b.size.y / ls.y,
                b.size.z / ls.z);
            Dressing++;
            return true;
        }

        /// <summary>Dress one procedural building with a Downtown kit model
        /// (Quaternius, CC0). The procedural box keeps its collider; only its
        /// renderers are hidden, so the sim and the seeded layout are
        /// untouched and a missing pack leaves the old box on screen.
        ///
        /// Fit by height (the box height is what the player can shoot over),
        /// then re-fit by width if the kit model turns out wider than the
        /// footprint — an overhanging facade would let you walk into a wall
        /// that bullets pass through.</summary>
        private static bool DressBuilding(int kind, float x, float z,
            float w, float d, float h, float yaw, int firstChild)
        {
            string key = kind == 0 ? "Downtown/Building_Large_2"
                       : kind == 1 ? "Downtown/Building_Medium_2_001"
                       : "Downtown/Building_Small_1";
            if (!ModelLibrary.Has(key)) return false;

            for (int i = firstChild; i < _root.childCount; i++)
                foreach (var r in _root.GetChild(i).GetComponentsInChildren<Renderer>())
                    r.enabled = false;

            var pos = new Vector3(x, 0f, z);
            var go = ModelLibrary.SpawnCentred(key, _root, pos, yaw, h);
            if (go == null) return false;

            var rs = go.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            if (b.size.x > w + 0.4f || b.size.z > d + 0.4f)
            {
                Object.Destroy(go);
                ModelLibrary.SpawnCentred(key, _root, pos, yaw,
                    Mathf.Min(w, d) + 0.2f, ModelLibrary.Fit.Width);
            }
            Dressing++;
            return true;
        }

        /// <summary>Keep procedurally scattered geometry out of the two team
        /// spawn lanes (x = ±(MapHalfSize-16), |z| &lt; 16). A tree canopy
        /// directly over a spawn looks like a floating ball in first person,
        /// and a building there would wall the base in.</summary>
        private static bool NearTeamBase(float x, float z, float margin)
        {
            float bx = Rules.MapHalfSize - 16f;
            return Mathf.Abs(z) < 16f + margin
                && Mathf.Abs(x) > bx - 10f - margin;
        }

        /// <summary>Log every scenery object whose bounds are suspiciously
        /// large. This is how a mis-scaled imported model ("a giant pipe you
        /// can walk through") gets named instead of guessed at.</summary>
        private static void AuditScenery()
        {
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (var r in _root.GetComponentsInChildren<Renderer>())
            {
                var b = r.bounds;
                float m = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (m < 8f) continue;
                // The arena shells are supposed to be huge: ground plane, the
                // two roads, four border walls and their caps. Everything else
                // this large is a mistake.
                string nm = r.gameObject.name;
                if (nm == "ground" || nm.StartsWith("road_") || nm == "outfield"
                    || nm.StartsWith("wall_") || nm.StartsWith("cap_")
                    || nm.StartsWith("walk_") || nm.StartsWith("pave_")
                    || nm.StartsWith("apron") || nm.StartsWith("hill_")
                    || nm.StartsWith("mountain_"))
                    continue;
                bool solid = r.GetComponent<Collider>() != null;
                sb.Append(nm).Append('(')
                  .Append(m.ToString("F1")).Append(solid ? "s" : "v").Append(") ");
                if (++n >= 10) break;
            }
            BigScenery = n == 0 ? "none" : sb.ToString().Trim();
            Debug.Log("[world] big: " + BigScenery);
        }

        private static void AddObstacle(float x, float z, float w, float d, float top)
        {
            Obstacles.Add(new Rect(x - w * 0.5f, z - d * 0.5f, w, d));
            Solids.Add(new MatchSim.Solid
            {
                MinX = x - w * 0.5f,
                MaxX = x + w * 0.5f,
                MinZ = z - d * 0.5f,
                MaxZ = z + d * 0.5f,
                Top = top,
            });
        }

        private static GameObject Make(PrimitiveType type, string name, Vector3 pos,
            Vector3 scale, Color color, Quaternion rot, float smooth = -1f, float metal = 0f)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(_root, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            // Explicit collider from managed code. CreatePrimitive's implicit
            // shape is created natively and the IL2CPP engine stripper cannot
            // see it: the Android build shipped the whole arena with no
            // BoxCollider/SphereCollider at all (device diag cols=28 vs 387 on
            // desktop, phys=2, every ray missed). The map rendered, the player
            // free-fell, the rescue dropped them at SurfaceBelow()'s 0
            // fallback and they fell again — the below/above-ground loop.
            // Adding the component here is a managed reference, so the type is
            // kept in every build, and the shape set is deterministic.
            // Reuse the implicit collider when it exists (desktop) so nothing
            // is ever duplicated or destroyed.
            var col = go.GetComponent<Collider>();
            if (col == null)
            {
                switch (type)
                {
                    case PrimitiveType.Cube: col = go.AddComponent<BoxCollider>(); break;
                    case PrimitiveType.Sphere: col = go.AddComponent<SphereCollider>(); break;
                    default: col = go.AddComponent<CapsuleCollider>(); break;
                }
            }
            if (col != null) col.enabled = true;

            go.GetComponent<Renderer>().sharedMaterial = Mat(color, smooth, metal);
            return go;
        }

        /// <summary>Visual-only geometry (road strips, lane markings): the
        /// collider is disabled immediately and destroyed, so ground probes,
        /// sweeps and bullets never see a 2 cm strip sticking out of the
        /// floor.</summary>
        private static GameObject MakeDecal(PrimitiveType type, string name, Vector3 pos,
            Vector3 scale, Color color, Quaternion rot, float smooth = -1f, float metal = 0f)
        {
            var go = Make(type, name, pos, scale, color, rot, smooth, metal);
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;         // leaves the physics world at once
                Object.Destroy(col);
            }
            var rend = go.GetComponent<Renderer>();
            if (rend != null)
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static Material Mat(Color c, float smooth = -1f, float metal = 0f)
        {
            if (smooth < 0f) smooth = 0.18f;  // default: slightly satin paint
            int key = c.r.GetHashCode() ^ c.g.GetHashCode() << 8 ^ c.b.GetHashCode() << 16
                    ^ (int)(smooth * 1023f) << 20 ^ (int)(metal * 1023f) << 27;
            if (!Mats.TryGetValue(key, out var m))
            {
                m = Fx.Std(c);
                m.SetFloat("_Glossiness", smooth);
                m.SetFloat("_Metallic", metal);
                Mats[key] = m;
            }
            return m;
        }

        private static Color ColorFrom(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);

        public static void Clear()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
            _root = null;
            _built = (MapId)255;
            Obstacles.Clear();
            Solids.Clear();
        }
    }
}
