using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GHMenuStyles
{
    /// <summary>
    /// The "whoosh" when Hero Power sets the highway on fire. The sound is synthesized here (no game audio is used):
    /// a burst of noise through a sweeping filter, a low thump, and fire crackle that dies away. It is written once to
    /// BepInEx/plugins/GHMenuStyles/Sounds/hero-ignite-&lt;volume&gt;.wav and played with Windows' PlaySound, which mixes
    /// with the game's own audio. Put your own hero-ignite.wav in that folder to use it instead.
    /// </summary>
    internal static class HeroSound
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySound(string file, IntPtr mod, uint flags);
        const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_FILENAME = 0x00020000;

        public enum Kind { Fire, Zap }

        /// <summary>Fire = GH Live whoosh (hero-ignite.wav); Zap = GH3-style electric crackle (hero-zap.wav).
        /// Either can be replaced by putting a wav of that name in the Sounds folder.</summary>
        public static void Play(Kind kind = Kind.Fire)
        {
            if (!Plugin.HeroPowerSound.Value) return;
            try
            {
                var file = Ensure(kind);
                if (file != null) PlaySound(file, IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_FILENAME);
            }
            catch (Exception e) { Plugin.L.LogWarning($"Hero Power sound: {e.Message}"); }
        }

        static string Ensure(Kind kind)
        {
            string name = kind == Kind.Zap ? "hero-zap" : "hero-ignite";
            var dir = Path.Combine(BepInEx.Paths.PluginPath, "GHMenuStyles", "Sounds");
            var custom = Path.Combine(dir, name + ".wav");
            if (File.Exists(custom)) return custom;
            int vol = (int)Math.Round(Math.Clamp(Plugin.HeroPowerVolume.Value, 0f, 1f) * 100);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{name}-{vol}.wav");
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, kind == Kind.Zap ? SynthZap(vol / 100f) : Synth(vol / 100f));
                Plugin.L.LogInfo($"Wrote Hero Power sound {path}");
            }
            return path;
        }

        // 1.4 s electric crackle: a sharp snap, a buzzing arc (60 Hz hum with harmonics, gated on and off), and
        // bright noise crackles that thin out
        static byte[] SynthZap(float volume)
        {
            const int rate = 44100; int n = (int)(rate * 1.4);
            var s = new float[n]; var rnd = new Random(11);
            float hp = 0, prev = 0, gate = 1, gateT = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, noise = (float)(rnd.NextDouble() * 2 - 1);
                hp = 0.92f * (hp + noise - prev); prev = noise;                    // high-passed noise: sizzle
                float env = t < 0.01f ? t / 0.01f : MathF.Exp(-(t - 0.01f) * 2.4f);
                // arc gates flicker on and off every few ms
                gateT -= 1f / rate; if (gateT <= 0) { gate = rnd.NextDouble() < 0.7 ? 1f : 0.15f; gateT = 0.004f + (float)rnd.NextDouble() * 0.03f; }
                float hum = 0f; for (int h = 1; h <= 7; h += 2) hum += MathF.Sin(2 * MathF.PI * 60f * h * t + h) / h;
                float buzz = MathF.Sign(hum) * MathF.Min(1f, MathF.Abs(hum) * 3f) * 0.35f;   // clipped: harsh, electric
                float snap = t < 0.06f ? hp * (1f - t / 0.06f) * 2.2f : 0f;
                float crackle = rnd.NextDouble() < 0.004 * MathF.Exp(-t * 1.5f) + 0.0006 ? noise * 1.1f : 0f;
                float tail = t > 1.25f ? MathF.Max(0f, 1f - (t - 1.25f) / 0.15f) : 1f;
                s[i] = (snap + (buzz + hp * 0.45f) * gate * env + crackle * env) * tail;
            }
            return Wav(s, rate, volume);
        }

        static byte[] Wav(float[] s, int rate, float volume)
        {
            int n = s.Length; float peak = 1e-6f; foreach (var v in s) peak = MathF.Max(peak, MathF.Abs(v));
            float gain = 0.707f / peak * volume;
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + n * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(n * 2);
            foreach (var v in s) w.Write((short)Math.Clamp((int)(v * gain * 32767f), -32768, 32767));
            w.Flush(); return ms.ToArray();
        }
        // 1.7 s, 44.1 kHz mono 16-bit
        static byte[] Synth(float volume)
        {
            const int rate = 44100; int n = (int)(rate * 1.7);
            var s = new float[n];
            var rnd = new Random(7);
            float lp1 = 0, lp2 = 0, bp = 0, crackLp = 0;
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);

                // whoosh: noise through a two-pole lowpass whose cutoff sweeps up fast, then settles lower
                float cutoff = t < 0.32f ? 180f + (3200f - 180f) * (t / 0.32f) * (t / 0.32f) : 3200f * MathF.Exp(-(t - 0.32f) * 1.6f) + 500f;
                float a = 1f - MathF.Exp(-2f * MathF.PI * cutoff / rate);
                lp1 += a * (noise - lp1); lp2 += a * (lp1 - lp2);
                float env = t < 0.3f ? MathF.Pow(t / 0.3f, 1.6f) : MathF.Exp(-(t - 0.3f) * 2.2f);
                float whoosh = lp2 * env * 1.6f;

                // body roar: band of low noise that swells with the whoosh
                bp += 0.04f * (noise - bp);
                float roar = bp * env * 1.4f;

                // thump as it catches: falling sine
                float f = 70f - 30f * MathF.Min(1f, t / 0.4f);
                phase += 2 * Math.PI * f / rate;
                float thump = (float)Math.Sin(phase) * (t > 0.22f ? MathF.Exp(-(t - 0.22f) * 7f) : 0f) * 0.55f;

                // crackle: sparse pops, thinning out over time
                float density = 0.0025f * MathF.Exp(-t * 1.2f) + 0.0004f;
                float pop = rnd.NextDouble() < density && t > 0.2f ? (float)(rnd.NextDouble() * 2 - 1) * 0.9f : 0f;
                crackLp += 0.5f * (pop - crackLp);
                float crackle = (pop - crackLp) * MathF.Min(1f, t / 0.35f);

                // fade the very end to silence
                float tail = t > 1.5f ? MathF.Max(0f, 1f - (t - 1.5f) / 0.2f) : 1f;
                s[i] = (whoosh + roar + thump + crackle) * tail;
            }
            // normalise to -3 dB, then apply the volume setting
            float peak = 1e-6f; foreach (var v in s) peak = MathF.Max(peak, MathF.Abs(v));
            float gain = 0.707f / peak * volume;

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + n * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(n * 2);
            foreach (var v in s) w.Write((short)Math.Clamp((int)(v * gain * 32767f), -32768, 32767));
            w.Flush();
            return ms.ToArray();
        }
    }
}
