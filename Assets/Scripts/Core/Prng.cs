using System;

namespace LastRing.Core
{
    /// <summary>Deterministic PRNG (xorshift128+). Same seed → same sequence on
    /// every platform (dotnet, Mono, IL2CPP). System.Random is NOT guaranteed
    /// identical across runtimes, so map/zone layout uses this.</summary>
    public sealed class Prng
    {
        private ulong _s0, _s1;

        public Prng(uint seed)
        {
            // splitmix64 to expand the seed
            ulong z = seed + 0x9E3779B97F4A7C15UL;
            _s0 = Mix(ref z);
            _s1 = Mix(ref z);
            if (_s0 == 0 && _s1 == 0) _s1 = 0x9E3779B97F4A7C15UL;
        }

        private static ulong Mix(ref ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            ulong x = z;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        public ulong NextULong()
        {
            ulong s1 = _s0;
            ulong s0 = _s1;
            ulong result = s0 + s1;
            _s0 = s0;
            s1 ^= s1 << 23;
            _s1 = s1 ^ s0 ^ (s1 >> 18) ^ (s0 >> 5);
            return result;
        }

        /// <summary>Uniform double in [0,1).</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        /// <summary>Uniform int in [min,max) — max exclusive.</summary>
        public int Range(int minIncl, int maxExcl)
        {
            if (maxExcl <= minIncl) return minIncl;
            return minIncl + (int)(NextULong() % (ulong)(maxExcl - minIncl));
        }

        /// <summary>Uniform float in [min,max).</summary>
        public float Range(float minIncl, float maxExcl)
            => minIncl + (float)(NextDouble() * (maxExcl - minIncl));

        /// <summary>Point inside a circle of given radius centered at (0,0).</summary>
        public void InsideCircle(float radius, out float x, out float z)
        {
            double a = NextDouble() * Math.PI * 2.0;
            double r = Math.Sqrt(NextDouble()) * radius;
            x = (float)(Math.Cos(a) * r);
            z = (float)(Math.Sin(a) * r);
        }
    }
}
