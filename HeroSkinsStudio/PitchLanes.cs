using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>Which note is being played at each onset, and which fret it should go on. The pitch is the one whose
    /// harmonics best explain the sound that starts at the onset (drums have no harmonic series, so they score low),
    /// chosen together with its neighbours so one octave slip doesn't break the line. Frets then follow the melody:
    /// up when it goes up, the same fret for a repeated note, bigger steps for bigger intervals.</summary>
    static class PitchLanes
    {
        const int Sr = 22050, Win = 2048, Fft = 8192, Cands = 6;

        /// <summary>MIDI pitch at each time, and how clearly pitched the sound is (0..1 among this song's onsets).</summary>
        public static (double[] Midi, double[] Clarity) Detect(float[] x, double[] times, int midiLo, int midiHi)
        {
            int n = times.Length, span = midiHi - midiLo + 1;
            var cand = new (int Midi, double Score)[n][];
            var raw = new double[n];
            var hann = Enumerable.Range(0, Win).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win)).ToArray();
            Parallel.For(0, n, i =>
            {
                var after = Spectrum(x, (int)((times[i] + 0.012) * Sr), hann);
                var before = Spectrum(x, (int)((times[i] - 0.008) * Sr) - Win, hann);
                // what is new at this onset counts most; what keeps sounding counts a little
                var s = new double[after.Length];
                for (int k = 0; k < s.Length; k++) s[k] = Math.Max(0, after[k] - before[k]) + 0.25 * after[k];
                // flatten: subtract the broadband level (drums, noise) around each bin, keep the peaks
                var flat = new double[s.Length];
                var pre = new double[s.Length + 1];
                for (int k = 0; k < s.Length; k++) pre[k + 1] = pre[k] + s[k];
                double norm = 1e-9;
                for (int k = 1; k < s.Length - 1; k++)
                {
                    int w = Math.Max(24, k / 6), a = Math.Max(0, k - w), b = Math.Min(s.Length, k + w + 1);
                    flat[k] = Math.Max(0, s[k] - 1.5 * (pre[b] - pre[a]) / (b - a));
                    norm += flat[k];
                }
                double total = 1e-9 + pre[^1];
                var score = new double[span];
                for (int m = 0; m < span; m++)
                {
                    double f0 = 440 * Math.Pow(2, (m + midiLo - 69) / 12.0), sum = 0, fund = 0;
                    for (int h = 1; h <= 7; h++)
                    {
                        double f = f0 * h;
                        if (f > 5000) break;
                        int lo = (int)Math.Floor(f * 0.975 * Fft / Sr), hi = (int)Math.Ceiling(f * 1.025 * Fft / Sr);
                        double pk = 0; for (int k = lo; k <= hi && k < flat.Length; k++) pk = Math.Max(pk, flat[k]);
                        if (h == 1) fund = pk;
                        sum += Math.Pow(0.8, h - 1) * Math.Sqrt(pk);
                    }
                    // a real note has some fundamental: without this, the octave below always scores too
                    score[m] = sum * 0.6 + Math.Sqrt(fund) * 1.2;
                }
                cand[i] = Enumerable.Range(0, span)
                    .Where(m => (m == 0 || score[m] >= score[m - 1]) && (m == span - 1 || score[m] >= score[m + 1]))
                    .OrderByDescending(m => score[m]).Take(Cands).Select(m => (m + midiLo, score[m])).ToArray();
                if (cand[i].Length == 0) cand[i] = new[] { (midiLo + span / 2, 0.0) };
                raw[i] = norm / total;   // share of the sound that is in clear peaks
            });

            // best path through the candidates
            var midi = new double[n];
            if (n == 0) return (midi, raw);
            var cost = new double[n][]; var from = new int[n][];
            for (int i = 0; i < n; i++)
            {
                double top = Math.Max(1e-9, cand[i].Max(c => c.Score));
                cost[i] = new double[cand[i].Length]; from[i] = new int[cand[i].Length];
                for (int c = 0; c < cand[i].Length; c++)
                {
                    double own = 4 * (1 - cand[i][c].Score / top), best = 0;
                    if (i > 0)
                    {
                        best = double.MaxValue;
                        double near = Math.Exp(-(times[i] - times[i - 1]) / 1.0);   // neighbours matter less after a pause
                        for (int p = 0; p < cand[i - 1].Length; p++)
                        {
                            double jump = Math.Abs(cand[i][c].Midi - cand[i - 1][p].Midi);
                            double v = cost[i - 1][p] + near * 0.06 * Math.Max(0, jump - 4);
                            if (v < best) { best = v; from[i][c] = p; }
                        }
                    }
                    cost[i][c] = own + best;
                }
            }
            int at = Array.IndexOf(cost[n - 1], cost[n - 1].Min());
            for (int i = n - 1; i >= 0; i--) { midi[i] = cand[i][at].Midi; at = from[i][at]; }

            var order = raw.OrderBy(v => v).ToArray();
            var clarity = raw.Select(v => { int k = Array.BinarySearch(order, v); return (k < 0 ? ~k : k) / (double)Math.Max(1, n - 1); }).ToArray();
            return (midi, clarity);
        }

        static double[] Spectrum(float[] x, int start, double[] hann)
        {
            var re = new double[Fft]; var im = new double[Fft];
            for (int i = 0; i < Win; i++) { int k = start + i; if (k >= 0 && k < x.Length) re[i] = x[k] * hann[i]; }
            AutoCharter.Fft(re, im);
            var m = new double[Fft / 2];
            for (int k = 0; k < m.Length; k++) m[k] = Math.Sqrt(Math.Sqrt(re[k] * re[k] + im[k] * im[k]));   // compressed
            return m;
        }

        /// <summary>A fret for every note (0 = green), chosen over the whole line at once.</summary>
        public static int[] Lanes(double[] midi, double[] times, int lanes)
        {
            int n = midi.Length;
            if (n == 0) return Array.Empty<int>();
            // where each note sits in the range the melody is using around it
            var pos = new double[n];
            for (int i = 0; i < n; i++)
            {
                var near = new List<double>();
                for (int j = Math.Max(0, i - 14); j <= Math.Min(n - 1, i + 14); j++) if (Math.Abs(times[j] - times[i]) < 8) near.Add(midi[j]);
                var u = near.Distinct().OrderBy(v => v).ToList();
                pos[i] = u.Count <= 1 ? (lanes - 1) / 2.0 : u.IndexOf(midi[i]) / (double)(u.Count - 1) * (lanes - 1);
            }
            var cost = new double[n, lanes]; var from = new int[n, lanes];
            for (int i = 0; i < n; i++)
                for (int l = 0; l < lanes; l++)
                {
                    double best = 0;
                    if (i > 0)
                    {
                        best = double.MaxValue;
                        double gap = times[i] - times[i - 1], link = gap < 1.5 ? 1 : 0.2;
                        double d = midi[i] - midi[i - 1], ad = Math.Abs(d);
                        double ideal = ad < 0.5 ? 0 : ad <= 2.5 ? 1 : ad <= 5.5 ? 2 : ad <= 9.5 ? 3 : 4;
                        ideal = Math.Min(ideal, lanes - 1) * Math.Sign(d);
                        for (int p = 0; p < lanes; p++)
                        {
                            int step = l - p;
                            double c = 0.35 * Math.Abs(step - ideal);
                            if (Math.Sign(step) != Math.Sign(ideal)) c += step == 0 ? 1.2 : ideal == 0 ? 2 : 2.5;
                            double v = cost[i - 1, p] + link * c;
                            if (v < best) { best = v; from[i, l] = p; }
                        }
                    }
                    cost[i, l] = best + 0.5 * Math.Abs(l - pos[i]);
                }
            var res = new int[n]; int at = 0;
            for (int l = 1; l < lanes; l++) if (cost[n - 1, l] < cost[n - 1, at]) at = l;
            for (int i = n - 1; i >= 0; i--) { res[i] = at; at = from[i, at]; }
            return res;
        }
    }
}
