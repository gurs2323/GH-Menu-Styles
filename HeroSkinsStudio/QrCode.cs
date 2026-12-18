using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HeroSkinsStudio
{
    /// <summary>A small QR code encoder (byte mode, error correction level M, versions 1-10: up to 213 bytes,
    /// plenty for a link). Follows the QR Code standard: data and Reed-Solomon codewords in blocks, interleaved,
    /// laid out in the zig-zag order, with the mask that gives the lowest penalty.</summary>
    sealed class QrCode
    {
        // level M, versions 0..10 (index 0 unused)
        static readonly int[] EccPerBlock = { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        static readonly int[] NumBlocks = { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
        const int FormatBitsM = 0;

        public readonly int Version, Size;
        readonly bool[,] _dark, _func;   // [y, x]

        public bool this[int x, int y] => _dark[y, x];

        QrCode(int version)
        {
            Version = version; Size = version * 4 + 17;
            _dark = new bool[Size, Size]; _func = new bool[Size, Size];
        }

        public static QrCode Encode(string text)
        {
            var data = Encoding.UTF8.GetBytes(text);
            int ver = 1;
            for (; ver <= 10; ver++) if (4 + (ver < 10 ? 8 : 16) + data.Length * 8 <= DataCodewords(ver) * 8) break;
            if (ver > 10) throw new ArgumentException("Too long for a QR code here.");

            // bit stream: byte mode, length, data, terminator, padding
            var bits = new List<bool>();
            void Put(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0); }
            Put(0b0100, 4); Put(data.Length, ver < 10 ? 8 : 16);
            foreach (var b in data) Put(b, 8);
            int cap = DataCodewords(ver) * 8;
            Put(0, Math.Min(4, cap - bits.Count));
            Put(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) Put(pad, 8);
            var cw = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) cw[i >> 3] |= (byte)(1 << (7 - (i & 7)));

            var q = new QrCode(ver);
            q.DrawFunctionPatterns();
            q.DrawCodewords(q.AddEccAndInterleave(cw));

            // pick the mask with the lowest penalty
            int best = 0; long bestScore = long.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                q.ApplyMask(m); q.DrawFormatBits(m);
                long s = q.Penalty();
                if (s < bestScore) { best = m; bestScore = s; }
                q.ApplyMask(m);   // undo (XOR)
            }
            q.ApplyMask(best); q.DrawFormatBits(best);
            return q;
        }

        static int RawDataModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2) { int na = ver / 7 + 2; r -= (25 * na - 10) * na - 55; if (ver >= 7) r -= 36; }
            return r;
        }
        static int DataCodewords(int ver) => RawDataModules(ver) / 8 - EccPerBlock[ver] * NumBlocks[ver];

        // ---- function patterns ------------------------------------------------------------------------------------

        void Set(int x, int y, bool dark) { _dark[y, x] = dark; _func[y, x] = true; }

        void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            Finder(3, 3); Finder(Size - 4, 3); Finder(3, Size - 4);
            var al = AlignmentPositions();
            int n = al.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    if (!(i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0))
                        for (int dy = -2; dy <= 2; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                                Set(al[i] + dx, al[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            DrawFormatBits(0);   // reserve; redrawn with the real mask
            if (Version >= 7)
            {
                int rem = Version;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int b = Version << 12 | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((b >> i) & 1) != 0;
                    int a = Size - 11 + i % 3, c = i / 3;
                    Set(a, c, bit); Set(c, a, bit);
                }
            }
        }

        void Finder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) Set(xx, yy, d != 2 && d != 4);
                }
        }

        int[] AlignmentPositions()
        {
            if (Version == 1) return Array.Empty<int>();
            int n = Version / 7 + 2;
            int step = (Version * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
            var r = new int[n]; r[0] = 6;
            for (int i = n - 1, pos = Size - 7; i >= 1; i--, pos -= step) r[i] = pos;
            return r;
        }

        void DrawFormatBits(int mask)
        {
            int data = FormatBitsM << 3 | mask, rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int b = (data << 10 | rem) ^ 0x5412;
            bool Bit(int i) => ((b >> i) & 1) != 0;
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
            Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
            for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(i));
            Set(8, Size - 8, true);
        }

        // ---- codewords --------------------------------------------------------------------------------------------

        byte[] AddEccAndInterleave(byte[] data)
        {
            int nb = NumBlocks[Version], ecc = EccPerBlock[Version], raw = RawDataModules(Version) / 8;
            int nShort = nb - raw % nb, shortLen = raw / nb;
            var div = RsDivisor(ecc);
            var blocks = new List<byte[]>();
            for (int i = 0, k = 0; i < nb; i++)
            {
                int len = shortLen - ecc + (i < nShort ? 0 : 1);
                var dat = new byte[len]; Array.Copy(data, k, dat, 0, len); k += len;
                var e = RsRemainder(dat, div);
                var block = new byte[shortLen + 1];
                Array.Copy(dat, block, len);
                // short blocks have a gap before their ecc so all blocks line up
                Array.Copy(e, 0, block, block.Length - ecc, ecc);
                blocks.Add(block);
            }
            var res = new List<byte>(raw);
            for (int i = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < blocks.Count; j++)
                    if (i != shortLen - ecc || j >= nShort) res.Add(blocks[j][i]);
            return res.ToArray();
        }

        static byte[] RsDivisor(int degree)
        {
            var r = new byte[degree]; r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    r[j] = Mul(r[j], root);
                    if (j + 1 < degree) r[j] ^= r[j + 1];
                }
                root = Mul(root, 0x02);
            }
            return r;
        }

        static byte[] RsRemainder(byte[] data, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (var b in data)
            {
                int f = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1); r[^1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], f);
            }
            return r;
        }

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
            return (byte)z;
        }

        void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int v = 0; v < Size; v++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool up = ((right + 1) & 2) == 0;
                        int y = up ? Size - 1 - v : v;
                        if (!_func[y, x] && i < data.Length * 8)
                        {
                            _dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int m)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (_func[y, x]) continue;
                    bool inv = m switch
                    {
                        0 => (x + y) % 2 == 0,
                        1 => y % 2 == 0,
                        2 => x % 3 == 0,
                        3 => (x + y) % 3 == 0,
                        4 => (x / 3 + y / 2) % 2 == 0,
                        5 => x * y % 2 + x * y % 3 == 0,
                        6 => (x * y % 2 + x * y % 3) % 2 == 0,
                        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    };
                    if (inv) _dark[y, x] = !_dark[y, x];
                }
        }

        long Penalty()
        {
            long p = 0;
            // runs of 5+ in rows and columns
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < Size; b++)
                    {
                        bool cur = pass == 0 ? _dark[a, b] : _dark[b, a], prev = pass == 0 ? _dark[a, b - 1] : _dark[b - 1, a];
                        if (cur == prev) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                        else run = 1;
                    }
                }
            // 2x2 blocks
            for (int y = 0; y < Size - 1; y++)
                for (int x = 0; x < Size - 1; x++)
                {
                    bool c = _dark[y, x];
                    if (c == _dark[y, x + 1] && c == _dark[y + 1, x] && c == _dark[y + 1, x + 1]) p += 3;
                }
            // finder-like patterns 1:1:3:1:1 with 4 light on a side
            bool[] pat = { true, false, true, true, true, false, true };
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                    for (int b = 0; b + 7 <= Size; b++)
                    {
                        bool ok = true;
                        for (int k = 0; k < 7 && ok; k++) ok = (pass == 0 ? _dark[a, b + k] : _dark[b + k, a]) == pat[k];
                        if (!ok) continue;
                        bool Light(int s, int e) { for (int k = s; k < e; k++) { if (k < 0 || k >= Size) continue; if (pass == 0 ? _dark[a, k] : _dark[k, a]) return false; } return true; }
                        if (Light(b - 4, b) || Light(b + 7, b + 11)) p += 40;
                    }
            // dark/light balance
            int dark = 0;
            foreach (var d in _dark) if (d) dark++;
            int total = Size * Size;
            int steps = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;   // each 5% away from half dark
            p += Math.Max(0, steps) * 10;
            return p;
        }

        // ---- drawing ----------------------------------------------------------------------------------------------

        /// <summary>The code as a crisp black-on-white image with the standard 4-module quiet zone.</summary>
        public ImageSource ToImage(int pixelsPerModule = 8)
        {
            int n = Size + 8, px = n * pixelsPerModule, stride = px * 4;
            var buf = new byte[stride * px];
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                {
                    int mx = x / pixelsPerModule - 4, my = y / pixelsPerModule - 4;
                    bool dark = mx >= 0 && my >= 0 && mx < Size && my < Size && _dark[my, mx];
                    byte v = dark ? (byte)0 : (byte)255;
                    int o = y * stride + x * 4;
                    buf[o] = buf[o + 1] = buf[o + 2] = v; buf[o + 3] = 255;
                }
            var bmp = BitmapSource.Create(px, px, 96, 96, PixelFormats.Bgra32, null, buf, stride);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>The code as text rows of 0/1 (for tests).</summary>
        public string ToText()
        {
            var sb = new StringBuilder();
            for (int y = 0; y < Size; y++) { for (int x = 0; x < Size; x++) sb.Append(_dark[y, x] ? '1' : '0'); sb.Append('\n'); }
            return sb.ToString();
        }
    }
}
