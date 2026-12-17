using System;
using System.IO;

// Finds how far into a music video the song starts. Both audio tracks are turned into per-band onset curves
// (short-time spectrum, 24 log-spaced bands, positive change between 20 ms frames); the best shift is where those
// curves correlate most. Two separate stretches of the song are aligned on their own, and they must agree.
public static class AudioSync
{
    const int Rate = 8000, Win = 512, Hop = 160, Bands = 24;   // 20 ms frames

    static float[] Read(string p)
    {
        byte[] b = File.ReadAllBytes(p); float[] s = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, s, 0, s.Length * 4); return s;
    }

    static float[][] Onsets(float[] x)
    {
        int n = Math.Max(0, (x.Length - Win) / Hop);
        var edges = new int[Bands + 1];
        for (int k = 0; k <= Bands; k++)   // 60 Hz .. 3.8 kHz, log spaced, in FFT bins
            edges[k] = Math.Max(1, (int)Math.Round(60 * Math.Pow(3800.0 / 60, (double)k / Bands) * Win / Rate));
        var win = new double[Win];
        for (int i = 0; i < Win; i++) win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win);
        var prev = new double[Bands]; var o = new float[n][];
        var re = new double[Win]; var im = new double[Win];
        for (int f = 0; f < n; f++)
        {
            for (int i = 0; i < Win; i++) { re[i] = x[f * Hop + i] * win[i]; im[i] = 0; }
            Fft(re, im);
            var row = new float[Bands];
            for (int k = 0; k < Bands; k++)
            {
                double e = 0; for (int j = edges[k]; j < Math.Max(edges[k] + 1, edges[k + 1]); j++) e += re[j] * re[j] + im[j] * im[j];
                double l = Math.Log(1e-9 + e);
                row[k] = f == 0 ? 0 : (float)Math.Max(0, l - prev[k]);
                prev[k] = l;
            }
            o[f] = row;
        }
        // remove each band's mean so steady parts don't count
        for (int k = 0; k < Bands; k++)
        {
            double m = 0; for (int f = 0; f < n; f++) m += o[f][k]; m /= Math.Max(1, n);
            for (int f = 0; f < n; f++) o[f][k] -= (float)m;
        }
        return o;
    }

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit;
            if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int p = i + j, q = p + len / 2;
                    double tr = re[q] * cr - im[q] * ci, ti = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - tr; im[q] = im[p] - ti; re[p] += tr; im[p] += ti;
                    double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }

    // best lag (frames) of song frames [from,to) inside the video; returns { lag, score, ratio }
    static double[] Best(float[][] a, float[][] v, int from, int to, int minL, int maxL)
    {
        int count = maxL - minL + 1; var sc = new double[count];
        double best = double.MinValue; int bl = 0;
        for (int L = minL; L <= maxL; L++)
        {
            double s = 0, na = 0, nv = 0;
            for (int i = from; i < to && i < a.Length; i++)
            {
                int k = i + L; if (k < 0 || k >= v.Length) continue;
                float[] x = a[i], y = v[k];
                for (int b = 0; b < Bands; b++) { s += x[b] * y[b]; na += x[b] * x[b]; nv += y[b] * y[b]; }
            }
            double c = na > 0 && nv > 0 ? s / Math.Sqrt(na * nv) : 0;
            sc[L - minL] = c; if (c > best) { best = c; bl = L; }
        }
        double second = 1e-9;
        for (int L = minL; L <= maxL; L++) if (Math.Abs(L - bl) > 50 && sc[L - minL] > second) second = sc[L - minL];
        return new double[] { bl, best, best / second };
    }

    // offsetMs = video time - song time. Three 30 s stretches of the song (10-40, 40-70, 70-100 s) are aligned on
    // their own; the result counts only when at least two agree within 150 ms. Returns "offset|score|agreeing|a|b|c".
    public static string Align(string songRaw, string videoRaw, int maxLeadSec, int maxLagSec)
    {
        float[][] a = Onsets(Read(songRaw)), v = Onsets(Read(videoRaw));
        int minL = -maxLagSec * 50, maxL = maxLeadSec * 50;
        var r = new[] { Best(a, v, 500, 2000, minL, maxL), Best(a, v, 2000, 3500, minL, maxL), Best(a, v, 3500, 5000, minL, maxL) };
        int bestI = -1, bestN = 1; double bestScore = 0;
        for (int i = 0; i < 3; i++)
        {
            int n = 0; double s = 0;
            for (int j = 0; j < 3; j++) if (Math.Abs(r[i][0] - r[j][0]) <= 7) { n++; s += r[j][1]; }
            if (n > bestN || (n == bestN && n > 1 && s > bestScore)) { bestN = n; bestScore = s; bestI = i; }
        }
        int off = bestI >= 0 ? (int)(r[bestI][0] * 20) : 0;
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1:0.000}|{2}|{3}|{4}|{5}",
            off, bestI >= 0 ? bestScore / bestN : 0, bestI >= 0 ? bestN : 0, (int)(r[0][0] * 20), (int)(r[1][0] * 20), (int)(r[2][0] * 20));
    }
}

