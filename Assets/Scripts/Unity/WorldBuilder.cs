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
    }

    /// <summary>Builds the arena procedurally from a FIXED seed so every player
    /// on the LAN sees an identical map (no scene file, no asset bundles).
    /// Exposes footprint rects for the minimap.</summary>
    public static class WorldBuilder
    {
        public const uint MapSeed = 20260101u;
        public const int MapCount = 4;

        public static readonly string[] MapNames =
        { "CROSSROADS", "HARBOR", "FOUNDRY", "RIDGE" };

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
            var buildings = new List<(float x, float z, float w, float d, float h, float yaw)>();
            var trees = new List<Vector3>();

            // Ground — flat plane wearing a procedurally mottled texture.
            var ground = Make(PrimitiveType.Cube, "ground", new Vector3(0f, -0.5f, 0f),
                new Vector3(half * 2f + 8f, 1f, half * 2f + 8f), Color.white, Quaternion.identity);
            var gmat = Fx.Std(Color.white);
            gmat.mainTexture = MakeGroundTexture(st);
            gmat.mainTextureScale = new Vector2(10f, 10f);
            gmat.SetFloat("_Glossiness", 0.06f);   // dry ground, not plastic
            ground.GetComponent<Renderer>().sharedMaterial = gmat;

            // Roads: two strips crossing the arena with dashed lane markings.
            if (st.Roads)
            {
                float roadLen = half * 2f;
                var roadCol = ColorFrom(st.RoadColor);
                MakeDecal(PrimitiveType.Cube, "road_x", new Vector3(0f, 0.012f, 0f),
                    new Vector3(roadLen, 0.024f, 7f), roadCol,
                    Quaternion.identity, 0.08f);
                MakeDecal(PrimitiveType.Cube, "road_z", new Vector3(0f, 0.014f, 0f),
                    new Vector3(7f, 0.024f, roadLen), roadCol,
                    Quaternion.identity, 0.08f);
                var laneCol = new Color(0.93f, 0.88f, 0.62f);
                for (float x = -half + 6f; x < half - 4f; x += 9f)
                    MakeDecal(PrimitiveType.Cube, "lane", new Vector3(x, 0.03f, 0f),
                        new Vector3(3.2f, 0.02f, 0.35f), laneCol, Quaternion.identity, 0.05f);
                for (float z = -half + 6f; z < half - 4f; z += 9f)
                    MakeDecal(PrimitiveType.Cube, "lane", new Vector3(0f, 0.032f, z),
                        new Vector3(0.35f, 0.02f, 3.2f), laneCol, Quaternion.identity, 0.05f);
            }

            // Border walls (with a darker cap so the rim reads against the sky).
            float wallH = 7f, wallT = 2f, span = half * 2f + wallT * 2f;
            var wallCol = ColorFrom(0x545B66);
            var capCol = ColorFrom(0x3E444C);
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

            BuildCenter(st, rng);

            // Buildings — rejected-sampled so nothing overlaps the platform or
            // another building. Each gets a palette colour, window bands, a
            // door and a rooftop lip so it reads as a place, not a box.
            int buildingTries = 0;
            for (int i = 0; i < st.BuildingCount && buildingTries < 400; buildingTries++)
            {
                float w = rng.Range(7f, 15f);
                float d = rng.Range(7f, 15f);
                float h = rng.Range(4.5f, 10f);
                float x = rng.Range(-half + 12f, half - 12f);
                float z = rng.Range(-half + 12f, half - 12f);

                if (Mathf.Abs(x) < 16f + w * 0.5f && Mathf.Abs(z) < 16f + d * 0.5f) continue; // centre
                bool clash = false;
                foreach (var o in Obstacles)
                    if (Mathf.Abs(o.center.x - x) < (o.width + w) * 0.5f + 4f &&
                        Mathf.Abs(o.center.y - z) < (o.height + d) * 0.5f + 4f) { clash = true; break; }
                if (clash) continue;

                i++;
                var col = ColorFrom(st.Buildings[rng.Range(0, st.Buildings.Length)]);
                float byaw = rng.Range(-6f, 6f);
                var brot = Quaternion.Euler(0f, byaw, 0f);
                Make(PrimitiveType.Cube, "building_" + i, new Vector3(x, h * 0.5f, z),
                    new Vector3(w, h, d), col, brot);
                AddObstacle(x, z, w + 1f, d + 1f, h);
                buildings.Add((x, z, w, d, h, byaw));

                Make(PrimitiveType.Cube, "building_lip_" + i, new Vector3(x, h + 0.25f, z),
                    new Vector3(w + 0.7f, 0.5f, d + 0.7f), ColorFrom(0x595959), Quaternion.identity);

                for (int fl = 0; fl < 2; fl++)
                {
                    float wy = 3.0f + fl * 3f;
                    if (wy + 0.6f > h) break;
                    foreach (float side in new[] { 1f, -1f })
                    {
                        var offZ = brot * new Vector3(0f, wy, side * (d * 0.5f + 0.03f));
                        Make(PrimitiveType.Cube, "window",
                            new Vector3(x + offZ.x, offZ.y, z + offZ.z),
                            new Vector3(w * 0.76f, 1.15f, 0.1f), WindowCol, brot, 0.9f, 0.15f);
                        var offX = brot * new Vector3(side * (w * 0.5f + 0.03f), wy, 0f);
                        Make(PrimitiveType.Cube, "window",
                            new Vector3(x + offX.x, offX.y, z + offX.z),
                            new Vector3(0.1f, 1.15f, d * 0.76f), WindowCol, brot, 0.9f, 0.15f);
                    }
                }

                bool doorOnZ = rng.NextDouble() < 0.5;
                Vector3 doorLocal = doorOnZ
                    ? new Vector3(0f, 1.15f, d * 0.5f + 0.04f)
                    : new Vector3(w * 0.5f + 0.04f, 1.15f, 0f);
                var doorOff = brot * doorLocal;
                Make(PrimitiveType.Cube, "door_" + i,
                    new Vector3(x + doorOff.x, doorOff.y, z + doorOff.z),
                    doorOnZ ? new Vector3(1.7f, 2.3f, 0.1f) : new Vector3(0.1f, 2.3f, 1.7f),
                    ColorFrom(0x4A3826), brot);
            }

            // Crates
            for (int i = 0; i < st.CrateCount; i++)
            {
                float x = rng.Range(-half + 6f, half - 6f);
                float z = rng.Range(-half + 6f, half - 6f);
                if (Mathf.Abs(x) < 11f && Mathf.Abs(z) < 11f) continue; // keep centre clear
                float s = rng.Range(1.2f, 2.2f);
                Make(PrimitiveType.Cube, "crate_" + i, new Vector3(x, s * 0.5f, z),
                    new Vector3(s, s, s), ColorFrom(CratePalette[rng.Range(0, CratePalette.Length)]),
                    Quaternion.Euler(0f, rng.Range(0f, 90f), 0f), 0.3f);
                AddObstacle(x, z, s + 0.6f, s + 0.6f, s);
            }

            // Trees: trunk (collider) + canopy (no collider), varied greens
            for (int i = 0; i < st.TreeCount; i++)
            {
                float x = rng.Range(-half + 5f, half - 5f);
                float z = rng.Range(-half + 5f, half - 5f);
                if (Mathf.Abs(x) < 13f && Mathf.Abs(z) < 13f) continue;
                Make(PrimitiveType.Cylinder, "trunk_" + i, new Vector3(x, 1.6f, z),
                    new Vector3(0.55f, 3.2f, 0.55f), ColorFrom(0x6B4F2E), Quaternion.identity);
                Make(PrimitiveType.Sphere, "canopy_" + i, new Vector3(x, 4.6f, z),
                    new Vector3(4.4f, 3.6f, 4.4f),
                    ColorFrom(st.Canopy[rng.Range(0, st.Canopy.Length)]),
                    Quaternion.identity, 0.3f);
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
                Make(PrimitiveType.Sphere, "rock_" + i, new Vector3(x, s * 0.32f, z),
                    new Vector3(s, s * 0.7f, s * rng.Range(0.8f, 1.2f)), rockCol,
                    Quaternion.Euler(0f, rng.Range(0f, 360f), 0f), 0.12f);
                AddObstacle(x, z, s + 0.4f, s + 0.4f, s * 0.67f);
            }

            /* ============ world polish ============
             Everything below runs AFTER the rocks, so the seeded rng stream
             feeding the gameplay structures stays stable. Visual-only unless noted. */

            MakeDecal(PrimitiveType.Cube, "outfield",
                new Vector3(0f, -0.62f, 0f),
                new Vector3(half * 2f + 900f, 1f, half * 2f + 900f),
                ColorFrom(0x46603B), Quaternion.identity, 0.05f);

            for (int i = 0; i < 26; i++)
            {
                float ang = rng.Range(0f, 360f);
                float dist = half + rng.Range(150f, 330f);
                float w = rng.Range(70f, 170f);
                float hgt = rng.Range(26f, 68f);
                var dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                MakeDecal(PrimitiveType.Sphere, "mountain_" + i,
                    new Vector3(dir.x * dist, hgt * 0.22f, dir.z * dist),
                    new Vector3(w, hgt, w * rng.Range(0.7f, 1.4f)),
                    ColorFrom(0x59636E + rng.Range(0, 3) * 0x070809),
                    Quaternion.Euler(0f, rng.Range(0f, 360f), 0f), 0.1f);
            }

            for (int i = 0; i < 16; i++)
            {
                float x = rng.Range(-half - 130f, half + 130f);
                float z = rng.Range(-half - 130f, half + 130f);
                float s = rng.Range(26f, 70f);
                MakeDecal(PrimitiveType.Sphere, "cloud_" + i,
                    new Vector3(x, rng.Range(70f, 120f), z),
                    new Vector3(s, s * 0.28f, s * rng.Range(0.7f, 1.3f)),
                    new Color(1f, 1f, 1f, 1f), Quaternion.identity, 0.95f);
            }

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

                        Make(PrimitiveType.Cylinder, "lamp_pole",
                            new Vector3(lx, 2.75f, lz),
                            new Vector3(0.22f, 5.5f, 0.22f), lampCol, Quaternion.identity, 0.5f, 0.6f);
                        AddObstacle(lx, lz, 0.4f, 0.4f, 5.5f);
                        Vector3 armDir = onX ? new Vector3(0f, 0f, -side) : new Vector3(-side, 0f, 0f);
                        Make(PrimitiveType.Cube, "lamp_arm",
                            new Vector3(lx, 5.4f, lz) + armDir * 0.9f,
                            new Vector3(onX ? 0.16f : 1.9f, 0.16f, onX ? 1.9f : 0.16f),
                            lampCol, Quaternion.identity, 0.5f, 0.6f);
                        MakeDecal(PrimitiveType.Cube, "lamp_head",
                            new Vector3(lx, 5.28f, lz) + armDir * 1.75f,
                            new Vector3(0.7f, 0.22f, 0.7f), headCol, Quaternion.identity, 0.9f);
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

            foreach (var t in trees)
            {
                float s = rng.Range(2.6f, 3.6f);
                Make(PrimitiveType.Sphere, "canopy_top",
                    t + new Vector3(rng.Range(-0.4f, 0.4f), 6.4f, rng.Range(-0.4f, 0.4f)),
                    new Vector3(s, s * 0.8f, s),
                    ColorFrom(st.Canopy[rng.Range(0, st.Canopy.Length)]),
                    Quaternion.identity, 0.3f);
            }

            StaticBatchingUtility.Combine(_root.gameObject);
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
                        // Pipe runs from each silo to the catwalk.
                        Make(PrimitiveType.Cylinder, "pipe",
                            new Vector3(x, 6.2f, 1.4f),
                            new Vector3(0.5f, 6.4f, 0.5f), ColorFrom(0x9A6A3A),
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
