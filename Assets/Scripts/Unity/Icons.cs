using System.Collections.Generic;
using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Procedurally painted HUD icons — no image assets, so the
    /// Android build carries no extra textures and every icon stays crisp at
    /// any button size. Each icon is a 64 px white-alpha mask; the HUD tints
    /// it per button with GUI.color.</summary>
    public static class Icons
    {
        public enum Kind
        {
            Fire, Jump, Reload, Swap, Grenade, Medkit, Revive, Enter,
            Ability, Aim, Score, Pause, View, Crouch, Prone, Shoulder,
        }

        private const int Size = 64;
        private static readonly Dictionary<Kind, Texture2D> Cache =
            new Dictionary<Kind, Texture2D>();

        public static Texture2D Get(Kind k)
        {
            if (Cache.TryGetValue(k, out var t) && t != null) return t;
            t = Paint(k);
            Cache[k] = t;
            return t;
        }

        /* ---------------- primitives (normalised, y up) ---------------- */

        private static float Circle(float u, float v, float cx, float cy, float r)
            => (u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r ? 1f : 0f;

        private static float Ring(float u, float v, float cx, float cy,
            float r, float t)
            => Mathf.Abs(Mathf.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy)) - r) <= t
                ? 1f : 0f;

        private static float Box(float u, float v, float x0, float y0,
            float x1, float y1)
            => u >= x0 && u <= x1 && v >= y0 && v <= y1 ? 1f : 0f;

        /// <summary>Distance from a point to a segment, as a thickness mask.</summary>
        private static float Seg(float u, float v, float ax, float ay,
            float bx, float by, float t)
        {
            float dx = bx - ax, dy = by - ay;
            float len = dx * dx + dy * dy;
            float s = len <= 0.00001f ? 0f
                : Mathf.Clamp01(((u - ax) * dx + (v - ay) * dy) / len);
            float px = ax + dx * s, py = ay + dy * s;
            return (u - px) * (u - px) + (v - py) * (v - py) <= t * t ? 1f : 0f;
        }

        private static float Tri(float u, float v,
            float ax, float ay, float bx, float by, float cx, float cy)
        {
            float d1 = (u - bx) * (ay - by) - (ax - bx) * (v - by);
            float d2 = (u - cx) * (by - cy) - (bx - cx) * (v - cy);
            float d3 = (u - ax) * (cy - ay) - (cx - ax) * (v - ay);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos) ? 1f : 0f;
        }

        private static float Max(float a, float b) => Mathf.Max(a, b);
        private static float Max(float a, float b, float c) => Mathf.Max(a, Mathf.Max(b, c));
        private static float Max(float a, float b, float c, float d)
            => Mathf.Max(Mathf.Max(a, b), Mathf.Max(c, d));
        private static float Max(float a, float b, float c, float d, float e)
            => Mathf.Max(Mathf.Max(Mathf.Max(a, b), Mathf.Max(c, d)), e);
        private static float Max(float a, float b, float c, float d, float e,
            float f)
            => Mathf.Max(Max(a, b, c, d), Mathf.Max(e, f));

        /* ---------------- the icon shapes ---------------- */

        private static float Shape(Kind k, float u, float v)
        {
            switch (k)
            {
                case Kind.Fire:
                    // Bullet: rounded body + pointed tip, with two short
                    // tracer fins so it reads as "shoot" not "loot".
                    return Max(
                        Box(u, v, 0.41f, 0.10f, 0.59f, 0.56f),
                        Tri(u, v, 0.41f, 0.56f, 0.59f, 0.56f, 0.50f, 0.86f),
                        Seg(u, v, 0.41f, 0.16f, 0.30f, 0.05f, 0.045f),
                        Seg(u, v, 0.59f, 0.16f, 0.70f, 0.05f, 0.045f));

                case Kind.Jump:
                    // Double chevron up.
                    return Max(
                        Seg(u, v, 0.20f, 0.40f, 0.50f, 0.70f, 0.075f),
                        Seg(u, v, 0.50f, 0.70f, 0.80f, 0.40f, 0.075f),
                        Seg(u, v, 0.20f, 0.16f, 0.50f, 0.46f, 0.075f),
                        Seg(u, v, 0.50f, 0.46f, 0.80f, 0.16f, 0.075f));

                case Kind.Reload:
                    // Circular arrow: open ring + arrowhead.
                    return Max(
                        Ring(u, v, 0.48f, 0.50f, 0.40f, 0.065f)
                            - Tri(u, v, 0.62f, 0.94f, 0.94f, 0.94f, 0.78f, 0.58f),
                        Tri(u, v, 0.68f, 0.92f, 0.94f, 0.86f, 0.80f, 0.55f));

                case Kind.Swap:
                    // Two opposing arrows.
                    return Max(
                        Box(u, v, 0.18f, 0.56f, 0.64f, 0.68f),
                        Tri(u, v, 0.64f, 0.46f, 0.64f, 0.78f, 0.86f, 0.62f),
                        Box(u, v, 0.36f, 0.32f, 0.82f, 0.44f),
                        Tri(u, v, 0.36f, 0.22f, 0.36f, 0.54f, 0.14f, 0.38f));

                case Kind.Grenade:
                    // Pineapple body + neck + pull ring.
                    return Max(
                        Circle(u, v, 0.5f, 0.40f, 0.34f),
                        Box(u, v, 0.42f, 0.72f, 0.58f, 0.84f),
                        Seg(u, v, 0.50f, 0.82f, 0.70f, 0.90f, 0.045f),
                        Ring(u, v, 0.75f, 0.90f, 0.07f, 0.035f));

                case Kind.Medkit:
                    // Bold plus (heal).
                    return Max(
                        Box(u, v, 0.41f, 0.16f, 0.59f, 0.84f),
                        Box(u, v, 0.16f, 0.41f, 0.84f, 0.59f));

                case Kind.Revive:
                    // Plus inside a ring — "bring a teammate back".
                    return Max(
                        Ring(u, v, 0.5f, 0.5f, 0.46f, 0.055f),
                        Box(u, v, 0.44f, 0.28f, 0.56f, 0.72f),
                        Box(u, v, 0.28f, 0.44f, 0.72f, 0.56f));

                case Kind.Enter:
                    // Door frame with an arrow through it.
                    return Max(
                        Box(u, v, 0.22f, 0.12f, 0.31f, 0.88f),
                        Box(u, v, 0.22f, 0.79f, 0.72f, 0.88f),
                        Box(u, v, 0.22f, 0.12f, 0.72f, 0.21f),
                        Box(u, v, 0.36f, 0.45f, 0.64f, 0.55f),
                        Tri(u, v, 0.64f, 0.34f, 0.64f, 0.66f, 0.88f, 0.50f));

                case Kind.Ability:
                    // Lightning bolt.
                    return Max(
                        Tri(u, v, 0.58f, 0.94f, 0.28f, 0.50f, 0.50f, 0.52f),
                        Tri(u, v, 0.42f, 0.06f, 0.72f, 0.50f, 0.50f, 0.48f));

                case Kind.Aim:
                    // Crosshair ring + four ticks.
                    return Max(
                        Ring(u, v, 0.5f, 0.5f, 0.36f, 0.055f),
                        Circle(u, v, 0.5f, 0.5f, 0.075f),
                        Seg(u, v, 0.5f, 0.44f, 0.5f, 0.70f, 0.045f),
                        Seg(u, v, 0.5f, 0.56f, 0.5f, 0.30f, 0.045f),
                        Seg(u, v, 0.44f, 0.5f, 0.70f, 0.5f, 0.045f),
                        Seg(u, v, 0.56f, 0.5f, 0.30f, 0.5f, 0.045f));

                case Kind.Score:
                    // Leaderboard bars.
                    return Max(
                        Box(u, v, 0.18f, 0.14f, 0.32f, 0.48f),
                        Box(u, v, 0.43f, 0.14f, 0.57f, 0.68f),
                        Box(u, v, 0.68f, 0.14f, 0.82f, 0.86f));

                case Kind.Pause:
                    return Max(
                        Box(u, v, 0.33f, 0.20f, 0.44f, 0.80f),
                        Box(u, v, 0.56f, 0.20f, 0.67f, 0.80f));

                case Kind.View:
                    // Camera with a hollow lens (body minus lens + lens ring).
                    {
                        float body = Max(
                            Box(u, v, 0.08f, 0.22f, 0.92f, 0.70f),
                            Box(u, v, 0.32f, 0.68f, 0.60f, 0.82f));
                        float hole = Circle(u, v, 0.5f, 0.46f, 0.19f);
                        float lens = Ring(u, v, 0.5f, 0.46f, 0.19f, 0.05f);
                        return Max(Mathf.Max(0f, body - hole), lens);
                    }

                case Kind.Crouch:
                    // Chevron pointing down onto a ground line: "duck down".
                    return Max(
                        Seg(u, v, 0.20f, 0.74f, 0.50f, 0.44f, 0.075f),
                        Seg(u, v, 0.50f, 0.44f, 0.80f, 0.74f, 0.075f),
                        Box(u, v, 0.16f, 0.16f, 0.84f, 0.26f));

                case Kind.Prone:
                    // Low horizontal figure: body bar + head at the far end.
                    return Max(
                        Box(u, v, 0.12f, 0.24f, 0.70f, 0.38f),
                        Box(u, v, 0.66f, 0.28f, 0.78f, 0.40f),
                        Circle(u, v, 0.82f, 0.44f, 0.13f));

                case Kind.Shoulder:
                    // Double-headed arrow: flip the camera to the other shoulder.
                    return Max(
                        Box(u, v, 0.26f, 0.43f, 0.74f, 0.57f),
                        Tri(u, v, 0.74f, 0.32f, 0.74f, 0.68f, 0.94f, 0.50f),
                        Tri(u, v, 0.26f, 0.32f, 0.26f, 0.68f, 0.06f, 0.50f));
            }
            return 0f;
        }

        /* ---------------- painting ---------------- */

        private static Texture2D Paint(Kind k)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "icon_" + k,
            };
            var px = new Color32[Size * Size];
            const int SS = 3;   // 3x3 supersampling -> clean edges at 64 px
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float cov = 0f;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                        {
                            float u = (x + (sx + 0.5f) / SS) / Size;
                            float v = (y + (sy + 0.5f) / SS) / Size;
                            cov += Shape(k, u, v);
                        }
                    cov /= SS * SS;
                    cov = Mathf.Clamp01(cov);
                    px[y * Size + x] = new Color32(255, 255, 255,
                        (byte)Mathf.RoundToInt(cov * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
