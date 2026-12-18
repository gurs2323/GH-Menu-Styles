using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroSkinsStudio
{
    /// <summary>Writes a first-draft chart from a song's audio, for finishing in Moonscraper:
    /// <list type="bullet">
    /// <item>the beat: an onset-strength envelope, its tempo (autocorrelation, or the BPM given) and the beats
    /// themselves (dynamic-programming beat tracking), which become the chart's tempo map;</item>
    /// <item>notes: onsets in a frequency band per instrument, snapped to the beat grid; guitar and bass lanes follow
    /// the pitch contour (the newly sounding pitch at each onset, ranked against its neighbours); drums split
    /// into kick, snare, hi-hat and crash by band;</item>
    /// <item>difficulties: the same notes thinned to a coarser grid and fewer lanes for Hard, Medium and Easy;
    /// star power phrases, sections every 8 bars, sustains where the sound rings.</item>
    /// </list>
    /// It hears the whole mix, not separate instruments, so it is a starting point, not a finished chart.</summary>
    static class AutoCharter
    {
        const int Sr = 22050, N = 1024, Res = 192;
        /// <summary>Low notes (bass, kick) show up about this much late in the onset curve (measured on real songs).</summary>
        const double LowBandLag = 0.012;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public sealed class Options
        {
            public bool Guitar = true, Bass = true, Drums = true;
            public double BpmHint;   // 0 = detect
        }

        public sealed class Result
        {
            public double Bpm;
            public bool SteadyTempo;
            public Dictionary<string, int> Notes = new();   // section name → notes
            public string Summary;
        }

        sealed class Onset { public double Time, Strength, Pitch, Clarity, Ring; }

        /// <summary>Guitar onsets less clearly pitched than this share of the song's onsets are dropped as percussion. 0 = keep all: against human charts, dropping lost more real notes than it removed wrong ones.</summary>
        internal static double MinClarity = 0;

        /// <summary>Finds the note played at each onset; drops the ones that sound like percussion.</summary>
        static List<Onset> Pitched(List<Onset> on, float[] x, int midiLo, int midiHi, double minClarity)
        {
            on = on.OrderBy(n => n.Time).ToList();
            var (midi, clarity) = PitchLanes.Detect(x, on.Select(n => n.Time).ToArray(), midiLo, midiHi);
            for (int i = 0; i < on.Count; i++) { on[i].Pitch = midi[i]; on[i].Clarity = clarity[i]; on[i].Strength *= 0.5 + clarity[i]; }
            return on.Where(n => n.Clarity >= minClarity).ToList();
        }

        // ---- entry point -----------------------------------------------------------------------------------------

        /// <summary>Charts the song in <paramref name="folder"/> (its song.ogg or other music file) and writes
        /// notes.chart, keeping the [Song] details of an existing one; the old file is kept as notes.chart.&lt;date-time&gt;.bak.</summary>
        public static async Task<Result> Run(string folder, Options o, Action<string> log, CancellationToken ct)
        {
            var audio = new[] { "song.ogg", "song.opus", "song.mp3", "song.wav", "guitar.ogg", "guitar.opus", "guitar.mp3" }.Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists)
                ?? throw new Exception("No song.ogg (or other song audio) in the folder.");
            log("Reading the music…");
            var samples = await Decode(audio, ct);
            if (samples.Length < Sr * 5) throw new Exception("The music is too short to chart.");
            log("Listening for the beat and the notes…");
            var res = await Task.Run(() => Analyse(samples, o, folder, ct, log), ct);
            log(res.Summary);
            return res;
        }

        static async Task<float[]> Decode(string file, CancellationToken ct)
        {
            var raw = Path.Combine(Path.GetTempPath(), "heroskins-autochart-" + Guid.NewGuid().ToString("N") + ".f32");
            try
            {
                var code = await VideoTools.Run(Paths.Ffmpeg, new[] { "-v", "error", "-y", "-i", file, "-vn", "-ac", "1", "-ar", Sr.ToString(Inv), "-f", "f32le", raw }, null, ct);
                if (code != 0 || !File.Exists(raw)) throw new Exception("ffmpeg couldn't read the music file.");
                var bytes = await File.ReadAllBytesAsync(raw, ct);
                var s = new float[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, s, 0, s.Length * 4);
                return s;
            }
            finally { try { File.Delete(raw); } catch { } }
        }

        // ---- spectrum ----------------------------------------------------------------------------------------------

        sealed class Spec
        {
            public int Hop, Frames;
            public float[][] Mag;   // log magnitude per frame, bins 0..N/2
            public double FrameTime(int f) => (f * Hop + N * 0.75) / Sr;   // calibrated on clicks
            public int Bin(double hz) => Math.Clamp((int)Math.Round(hz * N / Sr), 1, N / 2);
        }

        static Spec Stft(float[] x, CancellationToken ct)
        {
            int hop = x.Length > Sr * 60 * 8 ? 512 : 256;
            int frames = (x.Length - N) / hop + 1;
            var win = Enumerable.Range(0, N).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)).ToArray();
            var mag = new float[frames][];
            Parallel.For(0, frames, new ParallelOptions { CancellationToken = ct }, () => (re: new double[N], im: new double[N]), (f, _, buf) =>
            {
                int o = f * hop;
                for (int i = 0; i < N; i++) { buf.re[i] = x[o + i] * win[i]; buf.im[i] = 0; }
                Fft(buf.re, buf.im);
                var m = new float[N / 2 + 1];
                for (int k = 0; k <= N / 2; k++) m[k] = (float)Math.Log(1 + 100 * Math.Sqrt(buf.re[k] * buf.re[k] + buf.im[k] * buf.im[k]));
                mag[f] = m;
                return buf;
            }, _ => { });
            return new Spec { Hop = hop, Frames = frames, Mag = mag };
        }

        internal static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }

        /// <summary>Spectral flux (rise in log magnitude) over a band, with its slow trend removed and scaled to
        /// unit spread, so peaks mean "something new started here".</summary>
        static double[] Flux(Spec s, double loHz, double hiHz)
        {
            int lo = s.Bin(loHz), hi = s.Bin(hiHz);
            var e = new double[s.Frames];
            for (int f = 1; f < s.Frames; f++)
            {
                double sum = 0;
                var a = s.Mag[f]; var b = s.Mag[f - 1];
                for (int k = lo; k <= hi; k++) { var d = a[k] - b[k]; if (d > 0) sum += d; }
                e[f] = sum / (hi - lo + 1);
            }
            // remove the local average (about 0.4 s) and normalise
            int w = Math.Max(4, (int)(0.2 * Sr / s.Hop));
            var pre = new double[e.Length + 1];
            for (int i = 0; i < e.Length; i++) pre[i + 1] = pre[i] + e[i];
            var r = new double[e.Length];
            for (int i = 0; i < e.Length; i++)
            {
                int a = Math.Max(0, i - w), b = Math.Min(e.Length, i + w + 1);
                r[i] = Math.Max(0, e[i] - (pre[b] - pre[a]) / (b - a));
            }
            double sd = Math.Sqrt(r.Select(v => v * v).Average());
            if (sd > 0) for (int i = 0; i < r.Length; i++) r[i] /= sd;
            return r;
        }

        static double[] BandEnergy(Spec s, double loHz, double hiHz)
        {
            int lo = s.Bin(loHz), hi = s.Bin(hiHz);
            var e = new double[s.Frames];
            for (int f = 0; f < s.Frames; f++) { double sum = 0; for (int k = lo; k <= hi; k++) sum += s.Mag[f][k]; e[f] = sum / (hi - lo + 1); }
            return e;
        }

        // ---- tempo and beats ---------------------------------------------------------------------------------------

        static double EstimatePeriod(double[] env, double hop, double hintBpm)
        {
            double fps = Sr / hop;
            // autocorrelation for every lag up to 4 slow beats
            int maxLag = (int)(fps * 60 / 30) + 2;
            var ac = new double[maxLag + 1];
            for (int lag = 1; lag <= maxLag; lag++)
            {
                double s = 0;
                for (int i = lag; i < env.Length; i++) s += env[i] * env[i - lag];
                ac[lag] = s / (env.Length - lag);
            }
            double Ac(double lag)
            {
                if (lag < 1 || lag >= maxLag) return 0;
                int i = (int)lag; double fr = lag - i;
                return ac[i] * (1 - fr) + ac[i + 1] * fr;
            }
            // a beat's halves and doubles should repeat too (4/4: eighths, bars): this stops it picking a
            // dotted or 2-against-3 pulse
            double Score(double lag) => Ac(lag) + 0.5 * (Ac(lag / 2) + Ac(lag * 2)) + 0.25 * (Ac(lag / 4) + Ac(lag * 4));
            double lo = hintBpm > 0 ? hintBpm * 0.96 : 70, hi = hintBpm > 0 ? hintBpm * 1.04 : 190;
            double best = double.MinValue, bestLag = fps * 60 / 120;
            for (double lag = fps * 60 / hi; lag <= fps * 60 / lo; lag += 0.25)
            {
                double bpm = fps * 60 / lag;
                double w = hintBpm > 0 ? 1 : Math.Exp(-0.5 * Math.Pow(Math.Log(bpm / 125, 2) / 1.0, 2));
                double v = Score(lag) * w;
                if (v > best) { best = v; bestLag = lag; }
            }
            // fine search around the winner on the plain autocorrelation
            double fine = bestLag, fb = double.MinValue;
            for (double lag = bestLag - 1; lag <= bestLag + 1; lag += 0.05) { var v = Ac(lag) + 0.5 * Ac(lag * 2) + 0.25 * Ac(lag * 4); if (v > fb) { fb = v; fine = lag; } }
            return fine;
        }

        /// <summary>Beat frames by dynamic programming (Ellis 2007): each beat is an onset peak about one period
        /// after the previous beat.</summary>
        static List<int> TrackBeats(double[] env, double period)
        {
            int n = env.Length;
            var score = new double[n]; var back = new int[n];
            const double tight = 250;
            int pmin = (int)Math.Round(period * 0.5), pmax = (int)Math.Round(period * 2);
            for (int t = 0; t < n; t++)
            {
                double best = 0; int arg = -1;
                for (int tau = t - pmax; tau <= t - pmin; tau++)
                {
                    if (tau < 0) continue;
                    double d = Math.Log((t - tau) / period);
                    double v = score[tau] - tight * d * d;
                    if (arg < 0 || v > best) { best = v; arg = tau; }
                }
                score[t] = env[t] + (arg >= 0 ? Math.Max(0, best) : 0);
                back[t] = arg >= 0 && best > 0 ? arg : -1;
            }
            // best end within the last period
            int end = n - 1; double bs = double.MinValue;
            for (int t = Math.Max(0, n - (int)period - 1); t < n; t++) if (score[t] > bs) { bs = score[t]; end = t; }
            var beats = new List<int>();
            for (int t = end; t >= 0; t = back[t]) beats.Add(t);
            beats.Reverse();
            return beats;
        }

        /// <summary>The chart's tempo map: beat times (seconds), each one Res ticks apart.</summary>
        sealed class TempoMap
        {
            public double[] Beat;      // time of grid beat i
            public int FirstTick;      // tick of Beat[0]
            public double LeadBpm;     // tempo from tick 0 to Beat[0]
            public bool Steady;
            public double Bpm;

            public double TickAt(double t)
            {
                if (t <= Beat[0]) return FirstTick * Math.Max(0, t) / Beat[0];
                int i = Array.BinarySearch(Beat, t);
                if (i < 0) i = ~i - 1;
                if (i >= Beat.Length - 1)
                {
                    double p = Beat[^1] - Beat[^2];
                    return FirstTick + (Beat.Length - 1) * Res + Res * (t - Beat[^1]) / p;
                }
                return FirstTick + i * Res + Res * (t - Beat[i]) / (Beat[i + 1] - Beat[i]);
            }
            public double TimeAt(double tick)
            {
                if (tick <= FirstTick) return Beat[0] * tick / Math.Max(1, FirstTick);
                double b = (tick - FirstTick) / Res;
                int i = (int)Math.Floor(b);
                if (i >= Beat.Length - 1) return Beat[^1] + (b - (Beat.Length - 1)) * (Beat[^1] - Beat[^2]);
                return Beat[i] + (b - i) * (Beat[i + 1] - Beat[i]);
            }
            public double PeriodAt(double t)
            {
                int i = Array.BinarySearch(Beat, t);
                if (i < 0) i = ~i - 1;
                i = Math.Clamp(i, 0, Beat.Length - 2);
                return Beat[i + 1] - Beat[i];
            }
        }

        static TempoMap BuildTempo(List<double> beats, double period, double hint)
        {
            // steady tempo (most recorded-to-a-click music): a straight line through the beats
            // fit a straight line (fixed tempo), then again without the beats that miss it badly (a fill, a
            // break, a tracking slip): steady when nearly all beats sit within a few milliseconds of the line
            int n = beats.Count;
            var use = Enumerable.Range(0, n).ToList();
            double a = 0, p = period;
            for (int pass = 0; pass < 3; pass++)
            {
                double mx = use.Average(), my = use.Average(i => beats[i]), sxx = 0, sxy = 0;
                foreach (var i in use) { sxx += (i - mx) * (i - mx); sxy += (i - mx) * (beats[i] - my); }
                p = sxy / sxx; a = my - p * mx;
                double aa = a, pp = p;
                var keep = Enumerable.Range(0, n).Where(i => Math.Abs(beats[i] - (aa + pp * i)) < 0.06).ToList();
                if (keep.Count < n / 2) break;
                use = keep;
            }
            double fitA = a, fitP = p;
            var resid = use.Select(i => Math.Abs(beats[i] - (fitA + fitP * i))).ToList();
            double rms = Math.Sqrt(resid.Average(r => r * r));
            double[] grid; bool steady = use.Count >= 0.85 * n && rms < 0.025;
            if (steady)
            {
                if (hint > 0 && Math.Abs(60 / p - hint) / hint < 0.02) p = 60 / hint;   // trust a BPM the user gave
                // first grid beat: the earliest at or after 0
                double first = a - Math.Floor(a / p) * p;
                int count = (int)Math.Ceiling((beats[^1] + 4 * p - first) / p) + 1;
                grid = Enumerable.Range(0, count).Select(i => first + i * p).ToArray();
            }
            else
            {
                // tempo that drifts (a live band): follow the beats, but smoothly. Each beat's time comes from a
                // line fitted through the beats around it (nearer beats count more, beats
                // that miss badly are ignored; 6 beats each way keeps notes on the hits), so single-beat tracking jitter doesn't become tempo changes.
                // Then the tempo is held for a whole bar at a time.
                const int W = 6;
                var smooth = new double[n];
                for (int i = 0; i < n; i++)
                {
                    int lo = Math.Max(0, i - W), hi = Math.Min(n - 1, i + W);
                    double sa = 0, sp = 0;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        double sw = 0, sx = 0, sy = 0, sxx2 = 0, sxy2 = 0;
                        for (int j = lo; j <= hi; j++)
                        {
                            double w = 1.0 - Math.Abs(j - i) / (W + 1.0);
                            if (pass == 1 && Math.Abs(beats[j] - (sa + sp * (j - i))) > 0.05) continue;
                            sw += w; sx += w * (j - i); sy += w * beats[j]; sxx2 += w * (j - i) * (j - i); sxy2 += w * (j - i) * beats[j];
                        }
                        double den = sw * sxx2 - sx * sx;
                        if (den <= 0) { sa = beats[i]; sp = period; break; }
                        sp = (sw * sxy2 - sx * sy) / den; sa = (sy - sp * sx) / sw;
                    }
                    smooth[i] = sa;
                }
                // hold the tempo for a bar: beats inside a bar evenly spaced between its downbeats
                var bars = new List<double>();
                for (int i = 0; i < n; i += 4) bars.Add(smooth[i]);
                double lastP = (smooth[n - 1] - smooth[Math.Max(0, n - 9)]) / Math.Min(8, n - 1);
                while (bars.Count < 2 || bars[^1] < smooth[n - 1] + 4 * lastP) bars.Add(bars[^1] + 4 * lastP);
                var list = new List<double>();
                for (int b = 0; b < bars.Count - 1; b++)
                    for (int k = 0; k < 4; k++) list.Add(bars[b] + (bars[b + 1] - bars[b]) * k / 4.0);
                list.Add(bars[^1]);
                grid = list.ToArray();
                var gaps = Enumerable.Range(1, grid.Length - 1).Select(i => grid[i] - grid[i - 1]).OrderBy(x => x).ToArray();
                p = gaps[gaps.Length / 2];
            }
            // lead-in: tick 0 is time 0; the first grid beat must be a sensible number of beats in
            int skip = 0;
            while (grid[skip] < 0.5 * (grid[skip + 1] - grid[skip]) && skip < grid.Length - 3) skip++;
            if (skip > 0 && grid[skip] < 1e-3) skip++;
            grid = grid.Skip(skip).ToArray();
            double p0 = grid[1] - grid[0];
            int m = Math.Max(1, (int)Math.Round(grid[0] / p0));
            return new TempoMap { Beat = grid, FirstTick = m * Res, LeadBpm = 60.0 * m / grid[0], Steady = steady, Bpm = 60 / p };
        }

        // ---- onsets ------------------------------------------------------------------------------------------------

        /// <summary>Peaks in an onset envelope stronger than their surroundings; keeps the stronger ones (above the
        /// <paramref name="keep"/> quantile of all peaks and at least <paramref name="floor"/>).</summary>
        static List<Onset> Peaks(double[] env, Spec s, double keep, double floor)
        {
            var peaks = new List<(int F, double V)>();
            int w = 3, back = (int)(0.25 * Sr / s.Hop);
            for (int f = w; f < env.Length - w; f++)
            {
                double v = env[f];
                if (v <= floor) continue;
                bool max = true;
                for (int k = -w; k <= w && max; k++) if (env[f + k] > v) max = false;
                if (!max) continue;
                double mean = 0; int c = 0;
                for (int k = Math.Max(0, f - back); k < f + 2 && k < env.Length; k++) { mean += env[k]; c++; }
                if (v < mean / c + 0.3) continue;
                peaks.Add((f, v));
            }
            if (peaks.Count == 0) return new List<Onset>();
            var sorted = peaks.Select(p => p.V).OrderBy(v => v).ToArray();
            double thr = Math.Max(floor, sorted[(int)(keep * (sorted.Length - 1))]);
            return peaks.Where(p => p.V >= thr).Select(p => new Onset { Time = s.FrameTime(p.F), Strength = p.V, Pitch = p.F }).ToList();
        }

        /// <summary>How long the sound keeps ringing after an onset: seconds until the band energy falls back to
        /// halfway between its level before the onset and its peak.</summary>
        static double Ring(double[] energy, Spec s, int f, double maxSec)
        {
            int before = Math.Max(0, f - 3), end = Math.Min(energy.Length - 1, f + (int)(maxSec * Sr / s.Hop));
            double peak = 0; for (int g = f; g < Math.Min(energy.Length, f + 4); g++) peak = Math.Max(peak, energy[g]);
            double floor = energy[before], half = floor + 0.5 * (peak - floor);
            int t = f + 3;
            while (t < end && energy[t] > half) t++;
            return (t - f) * (double)s.Hop / Sr;
        }

        // ---- charting ------------------------------------------------------------------------------------------------

        sealed class ChartNote { public int Tick, Lane, Len; public bool Cymbal; }

        static readonly string[] Diffs = { "Expert", "Hard", "Medium", "Easy" };

        static Result Analyse(float[] x, Options o, string folder, CancellationToken ct, Action<string> log)
        {
            var s = Stft(x, ct);
            ct.ThrowIfCancellationRequested();
            double songLen = x.Length / (double)Sr;

            // beat
            var env = Flux(s, 30, 10000);
            double period = EstimatePeriod(env, s.Hop, o.BpmHint);
            var beatFrames = TrackBeats(env, period);
            if (beatFrames.Count < 8) throw new Exception("Couldn't find a steady beat in this song.");
            // beat times finer than a frame: the top of a parabola through the onset peak
            var beatTimes = beatFrames.Select(f =>
            {
                double off = 0;
                if (f > 0 && f < env.Length - 1)
                {
                    double y0 = env[f - 1], y1 = env[f], y2 = env[f + 1], den = y0 - 2 * y1 + y2;
                    if (den < -1e-9) off = Math.Clamp(0.5 * (y0 - y2) / den, -0.5, 0.5);
                }
                return s.FrameTime(f) + off * s.Hop / Sr;
            }).ToList();
            var tempo = BuildTempo(beatTimes, period, o.BpmHint);
            ct.ThrowIfCancellationRequested();

            // where the music actually plays (skip silence at the start and end)
            var loud = BandEnergy(s, 60, 8000);
            double loudThr = loud.OrderBy(v => v).ElementAt(loud.Length / 2) * 0.35;
            int firstF = Array.FindIndex(loud, v => v > loudThr), lastF = Array.FindLastIndex(loud, v => v > loudThr);
            double startT = s.FrameTime(Math.Max(0, firstF)), endT = s.FrameTime(Math.Max(0, lastF));

            var tracks = new List<(string Name, List<ChartNote>[] ByDiff)>();
            var res = new Result { Bpm = tempo.Bpm, SteadyTempo = tempo.Steady };

            if (o.Guitar)
            {
                var on = Peaks(Flux(s, 150, 5000), s, 0.30, 0.6);
                var en = BandEnergy(s, 150, 5000);
                foreach (var n in on) n.Ring = Ring(en, s, (int)n.Pitch, 4);   // Pitch still holds the frame here
                on = Pitched(on, x, 45, 88, MinClarity);
                tracks.Add(("Single", Fretted(on, tempo, startT, endT, true)));
            }
            if (o.Bass)
            {
                var on = Peaks(Flux(s, 35, 250), s, 0.40, 0.7);
                var en = BandEnergy(s, 35, 250);
                foreach (var n in on) { n.Ring = Ring(en, s, (int)n.Pitch, 4); n.Time -= LowBandLag; }
                on = Pitched(on, x, 28, 55, 0);
                tracks.Add(("DoubleBass", Fretted(on, tempo, startT, endT, false)));
            }
            if (o.Drums)
                tracks.Add(("Drums", DrumChart(s, tempo, startT, endT)));
            ct.ThrowIfCancellationRequested();

            // star power: 2 bars every 16 bars, where each track has notes
            int bar = Res * 4;
            var spStarts = new List<int>();
            int startBar = (int)Math.Ceiling(tempo.TickAt(startT) / bar) + 4, endTick = (int)tempo.TickAt(endT);
            for (int b = startBar; (b + 2) * bar < endTick; b += 16) spStarts.Add(b * bar);

            // write the chart
            var chartPath = Path.Combine(folder, "notes.chart");
            string songBlock = null;
            if (File.Exists(chartPath))
            {
                var old = File.ReadAllText(chartPath);
                var m = Regex.Match(old, @"\[Song\]\s*\{[^}]*\}", RegexOptions.Singleline);
                if (m.Success) songBlock = Regex.Replace(m.Value, @"(?m)^\s*Resolution\s*=.*$", $"  Resolution = {Res}");
                File.Copy(chartPath, Path.Combine(folder, $"notes.chart.{DateTime.Now:yyyyMMdd-HHmmss}.bak"), true);
            }
            var song = new Song { Folder = folder };
            try { song.ReadIni(); } catch { }
            songBlock ??= "[Song]\r\n{\r\n" + $"  Name = \"{song.Name}\"\r\n  Artist = \"{song.Artist}\"\r\n  Charter = \"{song.Charter}\"\r\n  Offset = 0\r\n  Resolution = {Res}\r\n  Player2 = bass\r\n  Difficulty = 0\r\n  PreviewStart = 0\r\n  PreviewEnd = 0\r\n  MediaType = \"cd\"\r\n  MusicStream = \"song.ogg\"\r\n}}";

            var sb = new StringBuilder();
            sb.Append(songBlock.Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n");
            // tempo map
            sb.Append("[SyncTrack]\r\n{\r\n  0 = TS 4\r\n");
            long Mbpm(double bpm) => (long)Math.Round(Math.Clamp(bpm, 10, 1000) * 1000);   // milli-BPM, as .chart stores it
            long last = Mbpm(tempo.LeadBpm);
            sb.Append($"  0 = B {last}\r\n");
            for (int i = 0; i < tempo.Beat.Length - 1; i++)
            {
                long b = Mbpm(60 / (tempo.Beat[i + 1] - tempo.Beat[i]));
                if (b != last) { sb.Append($"  {tempo.FirstTick + i * Res} = B {b}\r\n"); last = b; }
            }
            sb.Append("}\r\n");
            // sections every 8 bars from the first note
            sb.Append("[Events]\r\n{\r\n");
            int secStart = (int)Math.Floor(tempo.TickAt(startT) / bar) * bar;
            for (int t = secStart, k = 1; t < endTick; t += 8 * bar, k++) sb.Append($"  {t} = E \"section Part {k}\"\r\n");
            sb.Append($"  {endTick + bar} = E \"end\"\r\n");
            sb.Append("}\r\n");
            foreach (var (name, byDiff) in tracks)
                for (int d = 0; d < 4; d++)
                {
                    var notes = byDiff[d];
                    if (notes.Count == 0) continue;
                    var lines = new List<(int Tick, int Order, string Text)>();
                    foreach (var n in notes)
                    {
                        lines.Add((n.Tick, 1, $"N {n.Lane} {n.Len}"));
                        if (n.Cymbal) lines.Add((n.Tick, 2, $"N {64 + n.Lane} 0"));
                    }
                    foreach (var sp in spStarts)
                    {
                        var inside = notes.Where(n => n.Tick >= sp && n.Tick < sp + 2 * bar).ToList();
                        if (inside.Count >= 2) lines.Add((inside[0].Tick, 0, $"S 2 {Math.Max(1, sp + 2 * bar - inside[0].Tick)}"));
                    }
                    sb.Append($"[{Diffs[d]}{name}]\r\n{{\r\n");
                    foreach (var l in lines.OrderBy(l => l.Tick).ThenBy(l => l.Order)) sb.Append($"  {l.Tick} = {l.Text}\r\n");
                    sb.Append("}\r\n");
                    res.Notes[Diffs[d] + name] = notes.Select(n => n.Tick).Distinct().Count();
                }
            File.WriteAllText(chartPath, sb.ToString(), new UTF8Encoding(false));

            // difficulty estimates for the song list (0-6, from Expert note density)
            double playSec = Math.Max(10, endT - startT);
            int Diff(string sec) => res.Notes.TryGetValue(sec, out var c) ? Math.Clamp((int)Math.Round(c / playSec * 1.1), 0, 6) : -1;
            if (o.Guitar) song.WriteIni("diff_guitar", Diff("ExpertSingle").ToString(Inv));
            if (o.Bass) song.WriteIni("diff_bass", Diff("ExpertDoubleBass").ToString(Inv));
            if (o.Drums) song.WriteIni("diff_drums", Diff("ExpertDrums").ToString(Inv));

            var parts = new List<string>();
            if (res.Notes.TryGetValue("ExpertSingle", out var g)) parts.Add($"guitar {g}");
            if (res.Notes.TryGetValue("ExpertDoubleBass", out var bn)) parts.Add($"bass {bn}");
            if (res.Notes.TryGetValue("ExpertDrums", out var dn)) parts.Add($"drums {dn}");
            res.Summary = $"Charted at {tempo.Bpm:0.#} BPM ({(tempo.Steady ? "steady tempo" : "tempo follows the song")}): Expert {string.Join(", ", parts)} notes, plus Hard, Medium and Easy.";
            return res;
        }

        /// <summary>Guitar or bass: notes snapped to the grid, lanes from the pitch contour, chords on strong
        /// accents (guitar), sustains where the note rings; easier difficulties thinned from Expert.</summary>
        static List<ChartNote>[] Fretted(List<Onset> on, TempoMap tempo, double startT, double endT, bool guitar)
        {
            on = on.Where(n => n.Time >= startT - 0.05 && n.Time <= endT + 0.1).OrderBy(n => n.Time).ToList();
            double strongCut = on.Count > 0 ? on.Select(n => n.Strength).OrderByDescending(v => v).ElementAt(Math.Min(on.Count - 1, on.Count / 7)) : 0;

            var levels = new[]
            {
                (Grid: Res / 4, Gap: guitar ? 0.105 : 0.14, Lanes: 5, Chords: guitar ? 1.0 : 0),
                (Grid: Res / 2, Gap: guitar ? 0.19 : 0.24, Lanes: 4, Chords: guitar ? 0.5 : 0),
                (Grid: Res / 2, Gap: 0.32, Lanes: 3, Chords: 0.0),
                (Grid: Res, Gap: 0.55, Lanes: 3, Chords: 0.0),
            };
            var result = new List<ChartNote>[4];
            for (int d = 0; d < 4; d++)
            {
                var lv = levels[d];
                // strongest first, each keeps its place if nothing kept is too close in time or on the same grid slot
                var kept = new List<(Onset N, int Tick)>();
                var taken = new HashSet<int>();
                foreach (var n in on.OrderByDescending(n => n.Strength))
                {
                    int tick = (int)(Math.Round(tempo.TickAt(n.Time) / lv.Grid) * lv.Grid);
                    if (taken.Contains(tick)) continue;
                    double t = tempo.TimeAt(tick);
                    if (kept.Any(k => Math.Abs(tempo.TimeAt(k.Tick) - t) < lv.Gap)) continue;
                    kept.Add((n, tick)); taken.Add(tick);
                }
                kept = kept.OrderBy(k => k.Tick).ToList();
                var notes = new List<ChartNote>();
                // frets follow the melody that is left at this difficulty
                var frets = PitchLanes.Lanes(kept.Select(k => k.N.Pitch).ToArray(), kept.Select(k => k.N.Time).ToArray(), lv.Lanes);
                for (int i = 0; i < kept.Count; i++)
                {
                    var (n, tick) = kept[i];
                    int lane = frets[i];
                    // sustain: the note rings for at least a beat and well into the gap before the next note
                    int len = 0;
                    int nextTick = i + 1 < kept.Count ? kept[i + 1].Tick : tick + 4 * Res;
                    double ringEnd = tempo.TickAt(n.Time + n.Ring);
                    if (nextTick - tick >= Res && ringEnd - tick >= Res * 0.9)
                        len = Math.Max(0, (int)(Math.Min(ringEnd, nextTick - Res / 4.0) - tick) / (Res / 4) * (Res / 4));
                    if (len < Res / 2) len = 0;
                    notes.Add(new ChartNote { Tick = tick, Lane = lane, Len = len });
                    // chords on strong strums (many notes at once, so no single clear pitch) that fall on a beat
                    if (lv.Chords > 0 && n.Strength >= strongCut && n.Clarity < 0.6 && tick % Res == 0 && (lv.Chords >= 1 || i % 2 == 0))
                    {
                        int other = lane + 2 < lv.Lanes ? lane + 2 : lane - 2;
                        if (other >= 0 && other < lv.Lanes) notes.Add(new ChartNote { Tick = tick, Lane = other, Len = len });
                    }
                }
                result[d] = notes;
            }
            return result;
        }

        /// <summary>Drums: kick from the low band, snare from the low-mid "crack", hi-hat from the top band and a
        /// crash on loud downbeats; Pro Drums cymbal markers on hats and crashes. Easier levels keep the kick on
        /// strong beats, the snare, and fewer hats.</summary>
        static List<ChartNote>[] DrumChart(Spec s, TempoMap tempo, double startT, double endT)
        {
            List<Onset> P(double lo, double hi, double keep, double floor) =>
                Peaks(Flux(s, lo, hi), s, keep, floor).Where(n => n.Time >= startT - 0.05 && n.Time <= endT + 0.1).ToList();
            var kick = P(35, 120, 0.35, 0.8);
            foreach (var k in kick) k.Time -= LowBandLag;
            var snare = P(180, 3500, 0.45, 0.9);
            var hat = P(6000, 10500, 0.40, 0.8);
            var all = Flux(s, 30, 10000);

            var levels = new[]
            {
                (Kick: Res / 4, Snare: Res / 4, Hat: Res / 2, Gap: 0.10, KickGap: 0.15, HatGap: 0.12),
                (Kick: Res / 2, Snare: Res / 2, Hat: Res / 2, Gap: 0.20, KickGap: 0.26, HatGap: 0.24),
                (Kick: Res, Snare: Res / 2, Hat: Res, Gap: 0.32, KickGap: 0.42, HatGap: 0.45),
                (Kick: Res * 2, Snare: Res, Hat: 0, Gap: 0.55, KickGap: 0.8, HatGap: 9),
            };
            var result = new List<ChartNote>[4];
            int bar = Res * 4;
            for (int d = 0; d < 4; d++)
            {
                var lv = levels[d];
                var byTick = new Dictionary<int, List<ChartNote>>();
                void Place(List<Onset> src, int grid, int lane, double gap, bool cymbal)
                {
                    if (grid == 0) return;
                    var keptTimes = new List<double>();
                    foreach (var n in src.OrderByDescending(n => n.Strength))
                    {
                        int tick = (int)(Math.Round(tempo.TickAt(n.Time) / grid) * grid);
                        double t = tempo.TimeAt(tick);
                        if (keptTimes.Any(k => Math.Abs(k - t) < gap)) continue;
                        if (!byTick.TryGetValue(tick, out var l)) byTick[tick] = l = new List<ChartNote>();
                        if (l.Any(x => x.Lane == lane)) continue;
                        // at most two pads at once besides the kick
                        if (lane != 0 && l.Count(x => x.Lane != 0) >= 2) continue;
                        l.Add(new ChartNote { Tick = tick, Lane = lane, Cymbal = cymbal });
                        keptTimes.Add(t);
                    }
                }
                Place(snare, lv.Snare, 1, lv.Gap, false);
                Place(kick, lv.Kick, 0, lv.KickGap, false);
                Place(hat, lv.Hat, 2, lv.HatGap, true);
                // crash (green cymbal) on the downbeat of a bar that starts loud, replacing the hat there
                if (d < 3)
                {
                    double cut = all.OrderByDescending(v => v).ElementAt(Math.Min(all.Length - 1, all.Length / 200));
                    foreach (var (tick, l) in byTick.ToList())
                    {
                        if (tick % bar != 0) continue;
                        int f = (int)Math.Round((tempo.TimeAt(tick) * Sr - N / 4.0) / s.Hop);
                        double peak = 0; for (int g = Math.Max(0, f - 2); g <= Math.Min(all.Length - 1, f + 2); g++) peak = Math.Max(peak, all[g]);
                        if (peak < cut) continue;
                        l.RemoveAll(x => x.Lane == 2);
                        if (l.Count(x => x.Lane != 0) < 2) l.Add(new ChartNote { Tick = tick, Lane = 4, Cymbal = true });
                    }
                }
                result[d] = byTick.Values.SelectMany(v => v).OrderBy(n => n.Tick).ThenBy(n => n.Lane).ToList();
            }
            return result;
        }
    }
}
