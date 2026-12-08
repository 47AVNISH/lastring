using System.Collections.Generic;
using UnityEngine;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Builds the arena procedurally from a FIXED seed so every player
    /// on the LAN sees an identical map (no scene file, no asset bundles).
    /// Exposes footprint rects for the minimap.</summary>
    public static class WorldBuilder
    {
        public const uint MapSeed = 20260101u;

        /// <summary>Footprints (x, z, width, depth) of solid structures — used
        /// by the minimap.</summary>
        public static readonly List<Rect> Obstacles = new List<Rect>();

        /// <summary>The same structures as AABB boxes with heights — fed to
        /// MatchSim so grenades bounce off walls/buildings/platforms.</summary>
        public static readonly List<MatchSim.Solid> Solids = new List<MatchSim.Solid>();

        private static readonly Dictionary<int, Material> Mats = new Dictionary<int, Material>();
        private static Transform _root;

        // Decorative palettes (flat colours read best with the Standard shader).
        private static readonly int[] BuildingPalette =
        {
            0x8C8C8C, 0xA6906B, 0x6E7F8F, 0xB9A88F, 0x7E8A78, 0x9AA7B5,
        };
        private static readonly int[] CanopyPalette =
        {
            0x3F7A34, 0x47853B, 0x37702E, 0x4A8C41,
        };
        private static readonly int[] CratePalette = { 0x8A6B42, 0x9A7B4F, 0xA98C5E };
        private static readonly Color WindowCol = ColorFrom(0x2E3E4E);

        public static void Build()
        {
            if (_root != null) return;
            _root = new GameObject("World").transform;
            Obstacles.Clear();
            Solids.Clear();

            var rng = new Prng(MapSeed);
            float half = Rules.MapHalfSize;

            // Ground — flat plane wearing a procedurally mottled grass texture.
            var ground = Make(PrimitiveType.Cube, "ground", new Vector3(0f, -0.5f, 0f),
                new Vector3(half * 2f + 8f, 1f, half * 2f + 8f), Color.white, Quaternion.identity);
            var gmat = Fx.Std(Color.white);
            gmat.mainTexture = MakeGroundTexture();
            gmat.mainTextureScale = new Vector2(10f, 10f);
            gmat.SetFloat("_Glossiness", 0.06f);   // dry grass, not plastic
            ground.GetComponent<Renderer>().sharedMaterial = gmat;

            // Roads: two asphalt strips crossing the arena with dashed lane
            // markings — visual only (colliders stripped) so movement and
            // ground queries never notice them, but the map reads like a
            // real place from the air and on foot.
            float roadLen = half * 2f;
            MakeDecal(PrimitiveType.Cube, "road_x", new Vector3(0f, 0.012f, 0f),
                new Vector3(roadLen, 0.024f, 7f), ColorFrom(0x3A3E44),
                Quaternion.identity, 0.08f);
            MakeDecal(PrimitiveType.Cube, "road_z", new Vector3(0f, 0.014f, 0f),
                new Vector3(7f, 0.024f, roadLen), ColorFrom(0x3A3E44),
                Quaternion.identity, 0.08f);
            var laneCol = new Color(0.93f, 0.88f, 0.62f);
            for (float x = -half + 6f; x < half - 4f; x += 9f)
                MakeDecal(PrimitiveType.Cube, "lane", new Vector3(x, 0.03f, 0f),
                    new Vector3(3.2f, 0.02f, 0.35f), laneCol, Quaternion.identity, 0.05f);
            for (float z = -half + 6f; z < half - 4f; z += 9f)
                MakeDecal(PrimitiveType.Cube, "lane", new Vector3(0f, 0.032f, z),
                    new Vector3(0.35f, 0.02f, 3.2f), laneCol, Quaternion.identity, 0.05f);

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

            // Central platform with four ramps — the crown of the arena.
            Make(PrimitiveType.Cube, "platform", new Vector3(0f, 1.5f, 0f),
                new Vector3(18f, 3f, 18f), ColorFrom(0x7A6A55), Quaternion.identity);
            AddObstacle(0f, 0f, 18f, 18f, 3f);
            for (int i = 0; i < 4; i++)
            {
                float ang = i * 90f;
                Vector3 dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                Vector3 pos = dir * 12.5f;
                // Local +z points outward; +18° pitch drops the outer end to the ground.
                Make(PrimitiveType.Cube, "ramp_" + i, new Vector3(pos.x, 1.5f, pos.z),
                    new Vector3(6f, 0.6f, 9f), ColorFrom(0x8A7A63),
                    Quaternion.Euler(0f, ang, 0f) * Quaternion.Euler(18f, 0f, 0f));
            }
            // Dark trim band around the platform crown.
            var trim = ColorFrom(0x5A4E3E);
            Make(PrimitiveType.Cube, "trim_n", new Vector3(0f, 2.9f, 9.1f),
                new Vector3(18.6f, 0.4f, 0.5f), trim, Quaternion.identity);
            Make(PrimitiveType.Cube, "trim_s", new Vector3(0f, 2.9f, -9.1f),
                new Vector3(18.6f, 0.4f, 0.5f), trim, Quaternion.identity);
            Make(PrimitiveType.Cube, "trim_e", new Vector3(9.1f, 2.9f, 0f),
                new Vector3(0.5f, 0.4f, 18.6f), trim, Quaternion.identity);
            Make(PrimitiveType.Cube, "trim_w", new Vector3(-9.1f, 2.9f, 0f),
                new Vector3(0.5f, 0.4f, 18.6f), trim, Quaternion.identity);

            // Buildings — rejected-sampled so nothing overlaps the platform or
            // another building. Each gets a palette colour, window bands, a
            // door and a rooftop lip so it reads as a place, not a box.
            int buildingTries = 0;
            for (int i = 0; i < 13 && buildingTries < 300; buildingTries++)
            {
                float w = rng.Range(7f, 15f);
                float d = rng.Range(7f, 15f);
                float h = rng.Range(4.5f, 10f);
                float x = rng.Range(-half + 12f, half - 12f);
                float z = rng.Range(-half + 12f, half - 12f);

                if (Mathf.Abs(x) < 16f + w * 0.5f && Mathf.Abs(z) < 16f + d * 0.5f) continue; // platform
                bool clash = false;
                foreach (var o in Obstacles)
                    if (Mathf.Abs(o.center.x - x) < (o.width + w) * 0.5f + 4f &&
                        Mathf.Abs(o.center.y - z) < (o.height + d) * 0.5f + 4f) { clash = true; break; }
                if (clash) continue;

                i++;
                var col = ColorFrom(BuildingPalette[rng.Range(0, BuildingPalette.Length)]);
                float byaw = rng.Range(-6f, 6f);
                var brot = Quaternion.Euler(0f, byaw, 0f);
                Make(PrimitiveType.Cube, "building_" + i, new Vector3(x, h * 0.5f, z),
                    new Vector3(w, h, d), col, brot);
                AddObstacle(x, z, w + 1f, d + 1f, h);

                // Rooftop lip so silhouettes read well.
                Make(PrimitiveType.Cube, "building_lip_" + i, new Vector3(x, h + 0.25f, z),
                    new Vector3(w + 0.7f, 0.5f, d + 0.7f), ColorFrom(0x595959), Quaternion.identity);

                // Window bands (up to 2 floors, all four faces).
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

                // Door on a random face.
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
            for (int i = 0; i < 30; i++)
            {
                float x = rng.Range(-half + 6f, half - 6f);
                float z = rng.Range(-half + 6f, half - 6f);
                if (Mathf.Abs(x) < 11f && Mathf.Abs(z) < 11f) continue; // keep platform clear
                float s = rng.Range(1.2f, 2.2f);
                Make(PrimitiveType.Cube, "crate_" + i, new Vector3(x, s * 0.5f, z),
                    new Vector3(s, s, s), ColorFrom(CratePalette[rng.Range(0, CratePalette.Length)]),
                    Quaternion.Euler(0f, rng.Range(0f, 90f), 0f), 0.3f);
                AddObstacle(x, z, s + 0.6f, s + 0.6f, s); // inflated: rotation grows footprint
            }

            // Trees: trunk (collider) + canopy (no collider), varied greens
            for (int i = 0; i < 22; i++)
            {
                float x = rng.Range(-half + 5f, half - 5f);
                float z = rng.Range(-half + 5f, half - 5f);
                if (Mathf.Abs(x) < 13f && Mathf.Abs(z) < 13f) continue;
                Make(PrimitiveType.Cylinder, "trunk_" + i, new Vector3(x, 1.6f, z),
                    new Vector3(0.55f, 3.2f, 0.55f), ColorFrom(0x6B4F2E), Quaternion.identity);
                Make(PrimitiveType.Sphere, "canopy_" + i, new Vector3(x, 4.6f, z),
                    new Vector3(4.4f, 3.6f, 4.4f),
                    ColorFrom(CanopyPalette[rng.Range(0, CanopyPalette.Length)]),
                    Quaternion.identity, 0.3f);
            }

            // A few low walls for mid-range cover
            for (int i = 0; i < 10; i++)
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

            // Rocks — natural squashed shapes break up the boxiness and give
            // solid mid-range cover. Placed LAST so the rng stream feeding
            // buildings/crates/trees stays byte-identical to older builds.
            for (int i = 0; i < 14; i++)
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
        }

        /// <summary>Seamless mottled-grass texture generated from the map seed
        /// (patch blobs + per-pixel grain) — no image files in the build.</summary>
        private static Texture2D MakeGroundTexture()
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
            };

            var rng = new Prng(MapSeed ^ 0x60ADC0DEu);
            var baseCol = (Color32)ColorFrom(0x4C6B3F);
            var light = (Color32)ColorFrom(0x557A46);
            var dark = (Color32)ColorFrom(0x43603A);
            var pixels = new Color32[n * n];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = baseCol;

            // Patch blobs.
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

            // Fine grain.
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
            Obstacles.Clear();
            Solids.Clear();
        }
    }
}
