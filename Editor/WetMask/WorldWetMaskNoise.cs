using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The noise of the wet masks, in world space so that nothing repeats with a surface's uv: a value noise for the
    /// moss's blotches, and a gradient noise with rotated octaves and warped coordinates for the puddles, which shows
    /// no rows, rings or grid.
    /// </summary>
    internal static class WorldWetMaskNoise
    {
        private static float Hash(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        private static float Value(Vector3 p)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            float fx = p.x - x, fy = p.y - y, fz = p.z - z;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float a = Mathf.Lerp(Hash(x, y, z), Hash(x + 1, y, z), fx);
            float b = Mathf.Lerp(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx);
            float c = Mathf.Lerp(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx);
            float d = Mathf.Lerp(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx);
            return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c, d, fy), fz);
        }

        /// <summary>Value noise in three dimensions, 0 to 1.</summary>
        public static float Fbm(Vector3 p, int octaves)
        {
            float s = 0, amp = 0.5f, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                s += Value(p) * amp; norm += amp;
                p = p * 2.03f + new Vector3(3.1f, 7.7f, 1.3f);
                amp *= 0.5f;
            }
            return s / norm;
        }

        private static Vector2 Grad(int x, int y, int seed)
        {
            float a = Hash(x, y, seed) * 6.2831853f;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        }

        private static float Perlin2(float px, float py, int seed)
        {
            int x0 = Mathf.FloorToInt(px), y0 = Mathf.FloorToInt(py);
            float fx = px - x0, fy = py - y0;
            float u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
            float n00 = Vector2.Dot(Grad(x0, y0, seed), new Vector2(fx, fy)), n10 = Vector2.Dot(Grad(x0 + 1, y0, seed), new Vector2(fx - 1, fy));
            float n01 = Vector2.Dot(Grad(x0, y0 + 1, seed), new Vector2(fx, fy - 1)), n11 = Vector2.Dot(Grad(x0 + 1, y0 + 1, seed), new Vector2(fx - 1, fy - 1));
            return Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v) * 1.4142f;
        }

        /// <summary>Gradient noise over x and z with every octave turned by 35 degrees, 0 to 1.</summary>
        public static float Fbm2(float x, float z, float freq, int octaves, int seed)
        {
            float s = 0, amp = 0.5f, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                float c = Mathf.Cos(0.61f * i), sn = Mathf.Sin(0.61f * i);
                float rx = (x * c - z * sn) * freq + 13.7f * i, rz = (x * sn + z * c) * freq + 7.1f * i;
                s += Perlin2(rx, rz, seed + 17 * i) * amp; norm += amp;
                freq *= 2.07f; amp *= 0.5f;
            }
            return Mathf.Clamp01(0.5f + 0.5f * s / norm * 1.6f);
        }

        /// <summary>A field with features about `period` metres apart: a coarse field shifts the coordinates before the noise.</summary>
        public static float Field(float x, float z, float period, int seed)
        {
            float wx = Fbm2(x + 31.3f, z, 0.5f / period, 2, seed + 91) - 0.5f;
            float wz = Fbm2(x, z + 17.9f, 0.5f / period, 2, seed + 57) - 0.5f;
            return Fbm2(x + wx * period * 0.8f, z + wz * period * 0.8f, 1f / period, 3, seed);
        }
    }
}
