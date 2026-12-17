using System;
using UnityEngine;

namespace GHMenuStyles
{
    /// <summary>
    /// Builds an original, procedural menu background from a <see cref="BackgroundDef"/>.
    /// Pure managed math into an RGBA32 buffer (row 0 = bottom, as Unity expects).
    /// </summary>
    public static class BackgroundGen
    {
        public const int W = 1280, H = 720;

        public static byte[] Render(BackgroundDef d)
        {
            var px = new float[W * H * 3];
            Color top = StyleDef.ParseColor(d.Top, Color.black);
            Color bottom = StyleDef.ParseColor(d.Bottom, Color.black);
            Color glow = StyleDef.ParseColor(d.GlowColor, Color.clear);
            Color ray = StyleDef.ParseColor(d.RayColor, Color.clear);
            Color beam = StyleDef.ParseColor(d.BeamColor, Color.clear);
            Color fa = StyleDef.ParseColor(d.FlameA, Color.red);
            Color fb = StyleDef.ParseColor(d.FlameB, Color.yellow);
            Color ht = StyleDef.ParseColor(d.HalftoneColor, Color.white);
            Color smoke = StyleDef.ParseColor(d.SmokeColor, Color.white);
            float aspect = (float)W / H;
            int seed = d.Seed;

            // Beam origins along the top edge, aimed at points along the bottom.
            var beamFrom = new float[Math.Max(d.Beams, 0)];
            var beamTo = new float[beamFrom.Length];
            for (int i = 0; i < beamFrom.Length; i++)
            {
                float t = (i + 0.5f) / beamFrom.Length;
                beamFrom[i] = t;
                beamTo[i] = 0.5f + (t - 0.5f) * -0.6f + (Hash(i, 7, seed) - 0.5f) * 0.3f;
            }

            for (int y = 0; y < H; y++)
            {
                float ty = 1f - (float)y / (H - 1);   // 0 = top of screen, 1 = bottom
                for (int x = 0; x < W; x++)
                {
                    float tx = (float)x / (W - 1);
                    float r = Lerp(top.r, bottom.r, ty);
                    float g = Lerp(top.g, bottom.g, ty);
                    float b = Lerp(top.b, bottom.b, ty);

                    // Haze / smoke
                    if (d.Smoke > 0)
                    {
                        float n = Fbm(tx * 3.2f * aspect, ty * 3.2f, seed);
                        float k = Clamp01(n * n * 1.6f) * d.Smoke * 0.7f;
                        r = Lerp(r, smoke.r, k); g = Lerp(g, smoke.g, k); b = Lerp(b, smoke.b, k);
                    }

                    // Radial glow
                    if (glow.a > 0)
                    {
                        float dx = (tx - d.GlowX) * aspect, dy = ty - d.GlowY;
                        float f = Clamp01(1f - MathF.Sqrt(dx * dx + dy * dy) / Math.Max(d.GlowRadius, 0.01f));
                        f = f * f * glow.a;
                        r += glow.r * f; g += glow.g * f; b += glow.b * f;
                    }

                    // Sunburst
                    if (d.Rays > 0 && ray.a > 0)
                    {
                        float dx = (tx - d.RayX) * aspect, dy = ty - d.RayY;
                        float ang = MathF.Atan2(dy, dx);
                        float s = 0.5f + 0.5f * MathF.Cos(ang * d.Rays + d.RaySpin * 6.2831f);
                        s = MathF.Pow(s, 6f);
                        float dist = MathF.Sqrt(dx * dx + dy * dy);
                        float f = s * ray.a * Clamp01(dist * 2.5f) * Clamp01(1.6f - dist);
                        r += ray.r * f; g += ray.g * f; b += ray.b * f;
                    }

                    // Stage beams
                    for (int i = 0; i < beamFrom.Length; i++)
                    {
                        float ax = beamFrom[i], bx = beamTo[i];
                        float cx = Lerp(ax, bx, ty);          // beam centre at this height
                        float width = 0.015f + ty * 0.09f;          // widening cone
                        float off = MathF.Abs(tx - cx) / width;
                        if (off >= 1f) continue;
                        float f = (1f - off) * (1f - off) * beam.a * (1f - ty * 0.55f);
                        r += beam.r * f; g += beam.g * f; b += beam.b * f;
                    }

                    // Flames rising from the bottom
                    if (d.Flames > 0)
                    {
                        float band = d.Flames;
                        float t = (ty - (1f - band)) / band;         // 0 at flame top, 1 at bottom edge
                        if (t > -0.4f)
                        {
                            float n = Fbm(tx * 9f, ty * 5f + tx * 0.7f, seed + 31);
                            float n2 = Fbm(tx * 22f, ty * 11f, seed + 77);
                            float f = Clamp01(t * 1.25f + (n - 0.5f) * 1.3f + (n2 - 0.5f) * 0.35f);
                            f = SmoothStep(0f, 1f, f);
                            float heat = Clamp01(f * f * 1.2f);
                            float cr = Lerp(fa.r, fb.r, heat), cg = Lerp(fa.g, fb.g, heat), cb = Lerp(fa.b, fb.b, heat);
                            r = Lerp(r, cr, f * 0.9f); g = Lerp(g, cg, f * 0.9f); b = Lerp(b, cb, f * 0.9f);
                        }
                    }

                    // Halftone dots (rotated grid), denser toward the lower right
                    if (d.Halftone > 0)
                    {
                        const float cell = 11f;
                        float u = (x + y) * 0.7071f / cell, v = (x - y) * 0.7071f / cell;
                        float fu = u - MathF.Floor(u) - 0.5f, fv = v - MathF.Floor(v) - 0.5f;
                        float dist = MathF.Sqrt(fu * fu + fv * fv);
                        float rad = Clamp01((tx * 0.6f + ty * 0.7f) - 0.45f) * 0.55f;
                        float f = Clamp01((rad - dist) * 8f) * d.Halftone * 0.35f;
                        r = Lerp(r, ht.r, f); g = Lerp(g, ht.g, f); b = Lerp(b, ht.b, f);
                    }

                    int o = (y * W + x) * 3;
                    px[o] = r; px[o + 1] = g; px[o + 2] = b;
                }
            }

            // Sparkles / bokeh: stamp only their bounding boxes.
            if (d.Stars > 0)
            {
                Color sc = StyleDef.ParseColor(d.StarColor, Color.white);
                var rng = new System.Random(seed * 7919);
                for (int i = 0; i < d.Stars; i++)
                {
                    float sx = (float)rng.NextDouble() * W;
                    float sy = (float)rng.NextDouble() * H;
                    float size = d.StarSize * (0.5f + (float)rng.NextDouble());
                    float bright = 0.35f + 0.65f * (float)rng.NextDouble();
                    int rad = (int)Math.Ceiling(size * 2.5f);
                    for (int yy = Math.Max(0, (int)sy - rad); yy < Math.Min(H, (int)sy + rad); yy++)
                        for (int xx = Math.Max(0, (int)sx - rad); xx < Math.Min(W, (int)sx + rad); xx++)
                        {
                            float dx = xx - sx, dy = yy - sy;
                            float dist = MathF.Sqrt(dx * dx + dy * dy) / size;
                            float f = size > 8 ? Clamp01((1.2f - dist) * 3f) * 0.9f   // soft bokeh disc
                                               : MathF.Exp(-dist * dist * 1.5f);          // point sparkle
                            f *= bright * sc.a;
                            int o = (yy * W + xx) * 3;
                            px[o] += sc.r * f; px[o + 1] += sc.g * f; px[o + 2] += sc.b * f;
                        }
                }
            }

            // Grain, vignette, scanlines, then pack to bytes.
            var bytes = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
            {
                float ty = 1f - (float)y / (H - 1);
                for (int x = 0; x < W; x++)
                {
                    float tx = (float)x / (W - 1);
                    int o = (y * W + x) * 3;
                    float r = px[o], g = px[o + 1], b = px[o + 2];

                    float dx = (tx - 0.5f) * 1.3f, dy = ty - 0.5f;
                    float vig = 1f - Clamp01((dx * dx + dy * dy) * 2.2f) * d.Vignette;
                    float grain = (Hash(x, y, seed) - 0.5f) * d.Grain;
                    float scan = d.Scanlines > 0 && (y & 1) == 0 ? 1f - d.Scanlines * 0.3f : 1f;
                    float m = vig * scan;

                    int p = (y * W + x) * 4;
                    bytes[p] = ToByte(r * m + grain);
                    bytes[p + 1] = ToByte(g * m + grain);
                    bytes[p + 2] = ToByte(b * m + grain);
                    bytes[p + 3] = 255;
                }
            }
            return bytes;
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        static float SmoothStep(float a, float b, float t) { t = Clamp01((t - a) / (b - a)); return t * t * (3 - 2 * t); }

        static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 362437);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        static float ValueNoise(float x, float y, int seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float xf = x - xi, yf = y - yi;
            float u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
            float a = Hash(xi, yi, seed), b = Hash(xi + 1, yi, seed);
            float c = Hash(xi, yi + 1, seed), d = Hash(xi + 1, yi + 1, seed);
            return Lerp(Lerp(a, b, u), Lerp(c, d, u), v);
        }

        static float Fbm(float x, float y, int seed)
        {
            float sum = 0, amp = 0.5f;
            for (int i = 0; i < 4; i++) { sum += ValueNoise(x, y, seed + i * 101) * amp; x *= 2.03f; y *= 2.03f; amp *= 0.5f; }
            return sum / 0.9375f;
        }
    }
}
