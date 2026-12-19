using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>A moving sketch of gameplay for one style: the highway in perspective, strings, beat lines, the
    /// gameplay theme's frets and notes, hit flames, and that style's HUD. It is drawn here from the theme's image
    /// files, so it shows what the art looks like together; the game's own camera and effects differ a little.</summary>
    sealed class GameplayPreview : FrameworkElement
    {
        // Everything is laid out on a 1280x720 screen, measured from the game at that size.
        const int W = 1280, H = 720;
        const double VpX = 640, VpY = 162;      // where the highway's edges would meet
        const double StrikeY = 646;             // the fret line
        const double Reach = StrikeY - VpY;
        const double Half = 250;                // half the highway's width at the fret line
        const double Lane = 98.5;               // lane spacing at the fret line
        const double TopY = 321;                // where the highway fades out
        const double Speed = 0.9;               // depth travelled per second
        const double Loop = 8;                  // seconds before the note pattern repeats

        static readonly string[] Lanes = { "green", "red", "yellow", "blue", "orange" };
        static readonly Color[] LaneColors = { Color.FromRgb(40, 200, 60), Color.FromRgb(230, 40, 40), Color.FromRgb(240, 220, 40), Color.FromRgb(50, 120, 240), Color.FromRgb(240, 140, 30) };

        // time, lane, sustain length (seconds), hammer-on
        static readonly (double t, int lane, double len, bool hopo)[] Pattern =
        {
            (0.0, 0, 0, false), (0.5, 1, 0, false), (1.0, 2, 0, false), (1.5, 3, 0, true), (2.0, 4, 0, true),
            (2.5, 2, 0.9, false), (3.75, 1, 0, false), (3.75, 3, 0, false), (4.25, 0, 0, false), (4.5, 1, 0, true),
            (4.75, 2, 0, true), (5.0, 3, 0, true), (5.5, 4, 0.8, false), (6.5, 0, 0, false), (6.5, 2, 0, false),
            (7.0, 1, 0, false), (7.5, 3, 0, false),
        };

        enum Hud { GuitarHero, RockBand, Live }

        StyleDoc _doc;
        string _theme = "", _highway = "";
        bool _star;
        Hud _hud;
        Color _top = Color.FromRgb(10, 10, 14), _bottom = Color.FromRgb(30, 30, 40);

        readonly BitmapSource[] _note = new BitmapSource[5], _hopo = new BitmapSource[5], _fret = new BitmapSource[5], _fretLit = new BitmapSource[5];
        readonly Color[] _sustain = new Color[5];
        BitmapSource _starNote, _starHopo, _barLarge, _barSmall;
        BitmapSource[] _flame;
        Color _string, _side;
        double _noteScale = 1, _fretScale = 1;
        BitmapSource _rockBody, _rockLights, _rockNeedle, _tube, _scoreBody, _counterBody;

        int[] _tex; int _texW, _texH;
        readonly int[] _buf = new int[W * H];
        readonly WriteableBitmap _board = new(W, H, 96, 96, PixelFormats.Pbgra32, null);

        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
        readonly Stopwatch _clock = Stopwatch.StartNew();

        public GameplayPreview()
        {
            ClipToBounds = true;
            SnapsToDevicePixels = true;
            _timer.Tick += (s, e) => InvalidateVisual();
            IsVisibleChanged += (s, e) => { if (IsVisible) _timer.Start(); else _timer.Stop(); };
            Unloaded += (s, e) => _timer.Stop();
        }

        /// <summary>Shows a style with the gameplay theme it uses right now (including unsaved choices on the page).</summary>
        public void Show(StyleDoc doc, string highwayFile, bool starPower)
        {
            _doc = doc; _star = starPower;
            _hud = doc == null ? Hud.GuitarHero : doc.Id.Equals("ghlive", StringComparison.OrdinalIgnoreCase) ? Hud.Live : doc.Id.StartsWith("rb", StringComparison.OrdinalIgnoreCase) ? Hud.RockBand : Hud.GuitarHero;
            var bg = doc?.Json["Background"] as JsonObject;
            _top = Ui.ParseHex(bg?["Top"]?.GetValue<string>()) ?? Color.FromRgb(10, 10, 14);
            _bottom = Ui.ParseHex(bg?["Bottom"]?.GetValue<string>()) ?? Color.FromRgb(30, 30, 40);

            var theme = doc == null ? "" : Defaults.Theme(doc, out _);
            if (string.IsNullOrEmpty(theme)) theme = CurrentGhlarpTheme();
            if (theme != _theme) { _theme = theme; LoadTheme(); }
            if ((highwayFile ?? "") != _highway) { _highway = highwayFile ?? ""; LoadHighway(); }
            InvalidateVisual();
        }

        public string ThemeName => _theme;
        public bool ThemeFound => !string.IsNullOrEmpty(_theme) && Directory.Exists(Path.Combine(Paths.GhlarpThemes, _theme));

        static string CurrentGhlarpTheme()
        {
            try { return JsonNode.Parse(File.ReadAllText(Paths.GhlarpConfig))?["theme"]?.GetValue<string>() ?? "GH3"; }
            catch { return "GH3"; }
        }

        // ---- loading -----------------------------------------------------------------------------------------------

        /// <summary>A theme leaves out what it shares with GH3; HUD art everyone shares sits in "fallback".</summary>
        string Find(string rel)
        {
            foreach (var t in new[] { _theme, "GH3", "fallback" })
            {
                if (string.IsNullOrEmpty(t)) continue;
                var p = Path.Combine(Paths.GhlarpThemes, t, rel);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        static BitmapSource Load(string path, int decodeWidth = 0)
        {
            if (path == null) return null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;
                b.UriSource = new Uri(path);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        /// <summary>Note and fret images are either one 128x64 picture or a sheet of them (animation); take the first.</summary>
        static BitmapSource FirstFrame(BitmapSource b)
        {
            if (b == null) return null;
            if (b.PixelWidth % 128 == 0 && b.PixelHeight % 64 == 0 && (b.PixelWidth > 128 || b.PixelHeight > 64))
            {
                var c = new CroppedBitmap(b, new Int32Rect(0, 0, 128, 64));
                c.Freeze();
                return c;
            }
            return b;
        }

        static byte[] Pixels(BitmapSource b, out int w, out int h)
        {
            var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            w = c.PixelWidth; h = c.PixelHeight;
            var px = new byte[w * h * 4];
            c.CopyPixels(px, w * 4, 0);
            return px;
        }

        /// <summary>The colour of an image's solid part, for things drawn as plain shapes (sustains, strings, rails).</summary>
        static Color Average(BitmapSource b, Color fallback)
        {
            if (b == null) return fallback;
            var px = Pixels(b, out _, out _);
            double r = 0, g = 0, bl = 0, a = 0; int n = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double al = px[i + 3] / 255.0;
                if (al < 0.2) continue;
                bl += px[i] * al; g += px[i + 1] * al; r += px[i + 2] * al; a += al; n++;
            }
            if (n == 0 || a <= 0) return fallback;
            return Color.FromArgb((byte)Math.Min(255, 255 * a / n + 40), (byte)(r / a), (byte)(g / a), (byte)(bl / a));
        }

        /// <summary>Flame sheets are drawn on black and added to the picture in the game; here black becomes clear.</summary>
        static BitmapSource[] FlameFrames(BitmapSource sheet)
        {
            if (sheet == null) return null;
            var px = Pixels(sheet, out int w, out int h);
            bool onBlack = px[3] == 255;
            if (onBlack)
                for (int i = 0; i < px.Length; i += 4)
                    px[i + 3] = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]));
            else
                for (int i = 0; i < px.Length; i += 4)
                {
                    int a = px[i + 3];
                    px[i] = (byte)(px[i] * a / 255); px[i + 1] = (byte)(px[i + 1] * a / 255); px[i + 2] = (byte)(px[i + 2] * a / 255);
                }
            var all = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            all.Freeze();
            int size = w / 4;
            if (size < 8 || h < size) return new[] { all };
            var frames = new List<BitmapSource>();
            for (int row = 0; row < h / size; row++)
                for (int col = 0; col < 4; col++)
                {
                    var c = new CroppedBitmap(all, new Int32Rect(col * size, row * size, size, size));
                    c.Freeze();
                    frames.Add(c);
                }
            return frames.ToArray();
        }

        static double IniNumber(string file, string section, string key, double fallback)
        {
            try
            {
                string cur = "";
                foreach (var raw in File.ReadLines(file))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("[")) { cur = line.Trim('[', ']'); continue; }
                    if (!cur.Equals(section, StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)
                        && double.TryParse(line[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
                }
            }
            catch { }
            return fallback;
        }

        void LoadTheme()
        {
            for (int i = 0; i < 5; i++)
            {
                var l = Lanes[i];
                _note[i] = FirstFrame(Load(Find($@"Notes\{l}\normal.png")));
                _hopo[i] = FirstFrame(Load(Find($@"Notes\{l}\hopo.png"))) ?? _note[i];
                _fret[i] = FirstFrame(Load(Find($@"Frets\{l}\head.png")));
                _fretLit[i] = FirstFrame(Load(Find($@"Frets\{l}\head_lit.png"))) ?? _fret[i];
                _sustain[i] = Average(Load(Find($@"Notes\{l}\sustain.png")), LaneColors[i]);
                _sustain[i].A = 255;
            }
            _starNote = FirstFrame(Load(Find(@"Notes\generic\star_power.png")));
            _starHopo = FirstFrame(Load(Find(@"Notes\generic\star_power_hopo.png"))) ?? _starNote;
            _barLarge = Load(Find(@"Highway\fretbar_large.png"));
            _barSmall = Load(Find(@"Highway\fretbar_small.png")) ?? _barLarge;
            _string = Average(Load(Find(@"Highway\string.png")), Color.FromArgb(120, 150, 150, 150));
            _side = Average(Load(Find(@"Highway\sidebar2d.png")), Color.FromRgb(150, 160, 165));
            _side.A = 255;
            _flame = FlameFrames(Load(Find(@"FX\note_hit.png")));

            var ini = Path.Combine(Paths.GhlarpThemes, _theme ?? "", "settings.ini");
            _noteScale = IniNumber(ini, "notes", "scale", 1.25) / 1.25;
            _fretScale = IniNumber(ini, "fret", "scale", 1.25) / 1.25;

            _rockBody = Load(Find(@"hud\gh3\HUD_rock_body.png"));
            _rockLights = Load(Find(@"hud\gh3\HUD_rock_lights_all.png"));
            _rockNeedle = Load(Find(@"hud\gh3\HUD_rock_needle.png"));
            _tube = Load(Find(@"hud\gh3\HUD_rock_tube.png"));
            _scoreBody = Load(Find(@"hud\gh3\HUD_score_body.png"));
            _counterBody = Load(Find(@"hud\gh3\HUD_counter_body.png"));
        }

        void LoadHighway()
        {
            _tex = null;
            var b = Load(File.Exists(_highway) ? _highway : null, 512);
            if (b == null) return;
            var px = Pixels(b, out _texW, out _texH);
            _tex = new int[_texW * _texH];
            Buffer.BlockCopy(px, 0, _tex, 0, px.Length);
        }

        // ---- drawing -----------------------------------------------------------------------------------------------

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsInfinity(available.Width) ? 760 : available.Width;
            return new Size(w, w * H / W);
        }

        static double ScaleAt(double depth) => 1 / (1 + depth);
        static double YAt(double depth) => VpY + Reach * ScaleAt(depth);

        /// <summary>The highway surface, one screen row at a time: each row is further away, so narrower and further
        /// along the highway image.</summary>
        void DrawBoard(double now)
        {
            Array.Clear(_buf, 0, _buf.Length);
            double scroll = now * Speed / 1.2;
            for (int y = (int)TopY; y < H; y++)
            {
                double s = (y - VpY) / Reach;
                double half = Half * s;
                int x0 = Math.Max(0, (int)Math.Ceiling(VpX - half)), x1 = Math.Min(W - 1, (int)Math.Floor(VpX + half));
                double v = (1 / s - 1) / 1.2 + scroll;
                v -= Math.Floor(v);
                int row = y * W;
                if (_tex == null)
                {
                    int shade = 14 + (int)(10 * Math.Min(1, s));
                    int c = unchecked((int)0xFF000000) | (shade << 16) | (shade << 8) | (shade + 4);
                    for (int x = x0; x <= x1; x++) _buf[row + x] = c;
                    continue;
                }
                int ty = Math.Min(_texH - 1, (int)((1 - v) * _texH)) * _texW;
                double step = _texW / (2 * half), u = (x0 - (VpX - half)) * step;
                for (int x = x0; x <= x1; x++, u += step)
                {
                    int p = _tex[ty + Math.Min(_texW - 1, (int)u)];
                    int a = (p >> 24) & 255;
                    if (a == 255) { _buf[row + x] = p; continue; }
                    if (a == 0) continue;
                    _buf[row + x] = (a << 24) | ((((p >> 16) & 255) * a / 255) << 16) | ((((p >> 8) & 255) * a / 255) << 8) | ((p & 255) * a / 255);
                }
            }
            _board.WritePixels(new Int32Rect(0, 0, W, H), _buf, W * 4, 0);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double k = ActualWidth / W;
            if (k <= 0) return;
            double now = _clock.Elapsed.TotalSeconds;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            dc.PushTransform(new ScaleTransform(k, k));

            // the stage behind: the style's own colours stand in for the song's video
            dc.DrawRectangle(new LinearGradientBrush(_top, _bottom, 90), null, new Rect(0, 0, W, H));
            var glow = new RadialGradientBrush(Color.FromArgb(70, 255, 255, 255), Colors.Transparent) { Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.3), RadiusX = 0.6, RadiusY = 0.5 };
            dc.DrawRectangle(glow, null, new Rect(0, 0, W, H));

            if (!ThemeFound)
            {
                Text(dc, string.IsNullOrEmpty(_theme) ? "No gameplay theme chosen" : $"The theme \"{_theme}\" is not installed", W / 2, H / 2 - 20, 30, Brushes.White, true, 0);
                dc.Pop(); dc.Pop();
                return;
            }

            // everything on the highway fades in at the far end
            var fade = new LinearGradientBrush(Colors.Transparent, Colors.Black, new Point(0, TopY), new Point(0, TopY + 80)) { MappingMode = BrushMappingMode.Absolute };
            dc.PushOpacityMask(fade);
            DrawBoard(now);
            dc.DrawImage(_board, new Rect(0, 0, W, H));
            DrawRails(dc);
            DrawBeatLines(dc, now);
            var lit = new double[5];
            var flames = new List<(int lane, double age)>();
            DrawNotes(dc, now, lit, flames);
            dc.Pop();

            DrawFrets(dc, lit);
            if (_flame != null)
                foreach (var (lane, age) in flames)
                {
                    var f = _flame[Math.Min(_flame.Length - 1, (int)(age / 0.35 * _flame.Length))];
                    double size = Lane * 1.5, x = VpX + (lane - 2) * Lane;
                    dc.DrawImage(f, new Rect(x - size / 2, StrikeY - size * 0.86, size, size));
                }

            switch (_hud)
            {
                case Hud.RockBand: DrawRockBandHud(dc); break;
                case Hud.Live: DrawLiveHud(dc); break;
                default: DrawGuitarHeroHud(dc, now); break;
            }
            dc.Pop(); dc.Pop();
        }

        void DrawRails(DrawingContext dc)
        {
            double sTop = (TopY - VpY) / Reach, sBot = (H - VpY) / Reach;
            var rail = new SolidColorBrush(_side);
            var shine = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
            foreach (int side in new[] { -1, 1 })
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(VpX + side * Half * sTop, TopY), true, true);
                    c.LineTo(new Point(VpX + side * Half * 1.045 * sTop, TopY), true, false);
                    c.LineTo(new Point(VpX + side * Half * 1.045 * sBot, H), true, false);
                    c.LineTo(new Point(VpX + side * Half * sBot, H), true, false);
                }
                dc.DrawGeometry(rail, null, g);
                dc.DrawLine(new Pen(shine, 1.2), new Point(VpX + side * Half * 1.02 * sTop, TopY), new Point(VpX + side * Half * 1.02 * sBot, H));
            }
            // strings run down the middle of each lane
            var str = new SolidColorBrush(_string);
            for (int i = 0; i < 5; i++)
            {
                double lx = (i - 2) * Lane;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(VpX + (lx - 1.6) * sTop, TopY), true, true);
                    c.LineTo(new Point(VpX + (lx + 1.6) * sTop, TopY), true, false);
                    c.LineTo(new Point(VpX + (lx + 1.6), StrikeY), true, false);
                    c.LineTo(new Point(VpX + (lx - 1.6), StrikeY), true, false);
                }
                dc.DrawGeometry(str, null, g);
            }
        }

        void DrawBeatLines(DrawingContext dc, double now)
        {
            if (_barLarge == null) return;
            const double beat = 0.5;
            double first = Math.Floor(now / beat) * beat;
            for (int n = 0; n < 8; n++)
            {
                double t = first + n * beat, depth = (t - now) * Speed;
                if (depth < 0 || depth > 2.2) continue;
                bool big = (int)Math.Round(t / beat) % 4 == 0;
                var img = big ? _barLarge : _barSmall;
                double s = ScaleAt(depth), w = 2 * Half * s, h = Math.Max(2, img.PixelHeight * (2 * Half / img.PixelWidth) * s * 1.6);
                dc.DrawImage(img, new Rect(VpX - w / 2, YAt(depth) - h / 2, w, h));
            }
        }

        void DrawNotes(DrawingContext dc, double now, double[] lit, List<(int, double)> flames)
        {
            double lap = Math.Floor(now / Loop) * Loop;
            var show = new List<(double depth, int lane, double len, bool hopo)>();
            foreach (var (t, lane, len, hopo) in Pattern)
                for (int n = -1; n <= 1; n++)
                {
                    double at = lap + n * Loop + t, depth = (at - now) * Speed, tail = depth + len * Speed;
                    if (depth > 2.3) continue;
                    if (depth <= 0)
                    {
                        double age = now - at;
                        if (age < 0.35) flames.Add((lane, age));
                        if (age < 0.16 || tail > 0) lit[lane] = 1;
                        if (tail <= 0) continue;
                    }
                    show.Add((depth, lane, len, hopo));
                }
            foreach (var (depth, lane, len, hopo) in show.OrderByDescending(x => x.depth))
            {
                double lx = (lane - 2) * Lane;
                if (len > 0)
                {
                    double near = Math.Max(0, depth), far = Math.Min(2.3, depth + len * Speed);
                    double s0 = ScaleAt(near), s1 = ScaleAt(far), wide = Lane * 0.075;
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(VpX + (lx - wide) * s0, YAt(near)), true, true);
                        c.LineTo(new Point(VpX + (lx + wide) * s0, YAt(near)), true, false);
                        c.LineTo(new Point(VpX + (lx + wide) * s1, YAt(far)), true, false);
                        c.LineTo(new Point(VpX + (lx - wide) * s1, YAt(far)), true, false);
                    }
                    dc.DrawGeometry(new SolidColorBrush(_star ? Color.FromRgb(70, 220, 240) : _sustain[lane]), null, g);
                }
                if (depth <= 0) continue;
                var img = _star ? (hopo ? _starHopo : _starNote) ?? _note[lane] : hopo ? _hopo[lane] : _note[lane];
                double s = ScaleAt(depth), w = Lane * 1.3 * _noteScale * s;
                if (img == null) { dc.DrawEllipse(new SolidColorBrush(LaneColors[lane]), null, new Point(VpX + lx * s, YAt(depth)), w * 0.35, w * 0.16); continue; }
                double h = w * img.PixelHeight / img.PixelWidth;
                dc.DrawImage(img, new Rect(VpX + lx * s - w / 2, YAt(depth) - h * 0.62, w, h));
            }
        }

        void DrawFrets(DrawingContext dc, double[] lit)
        {
            for (int i = 0; i < 5; i++)
            {
                var img = lit[i] > 0 ? _fretLit[i] : _fret[i];
                double x = VpX + (i - 2) * Lane, w = Lane * 1.3 * _fretScale;
                if (img == null) { dc.DrawEllipse(null, new Pen(new SolidColorBrush(LaneColors[i]), 4), new Point(x, StrikeY), w * 0.36, w * 0.15); continue; }
                double h = w * img.PixelHeight / img.PixelWidth;
                dc.DrawImage(img, new Rect(x - w / 2, StrikeY - h * 0.55, w, h));
            }
        }

        // ---- HUDs --------------------------------------------------------------------------------------------------

        bool Part(string key)
        {
            var n = _doc == null ? null : Defaults.Hud(_doc, out _)?[key];
            return n == null || n.GetValue<bool>();
        }

        void Text(DrawingContext dc, string s, double x, double y, double size, Brush brush, bool bold, int align, string font = "Bahnschrift")
        {
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font + ", Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(align == 0 ? x - ft.Width / 2 : align > 0 ? x - ft.Width : x, y));
        }

        /// <summary>The GH3-family HUD art that GHLarp draws: score box and streak counter on the left, the rock meter
        /// with its star power tubes on the right.</summary>
        void DrawGuitarHeroHud(DrawingContext dc, double now)
        {
            if (Part("Score") && _scoreBody != null)
            {
                dc.DrawImage(_scoreBody, new Rect(222, 462, 172, 172));
                Text(dc, "35576", 357, 483, 22, new SolidColorBrush(Color.FromRgb(150, 230, 90)), true, 1, "Consolas");
                Text(dc, _star ? "8" : "4", 318, 546, 46, new SolidColorBrush(_star ? Color.FromRgb(120, 220, 255) : Color.FromRgb(200, 110, 255)), true, 0, "Impact");
            }
            if (Part("Streak") && _counterBody != null)
            {
                dc.DrawImage(_counterBody, new Rect(246, 578, 168, 84));
                Text(dc, "♪ 1 4 8", 330, 607, 22, Brushes.White, true, 0, "Consolas");
            }
            if (Part("RockMeter") && _rockBody != null)
            {
                var box = new Rect(884, 472, 180, 180);
                dc.DrawImage(_rockBody, box);
                if (_rockLights != null) dc.DrawImage(_rockLights, new Rect(box.X, box.Y + box.Height * 0.10, box.Width, box.Height / 2));
                if (_rockNeedle != null)
                {
                    double nh = box.Height * 0.40, nw = nh * _rockNeedle.PixelWidth / _rockNeedle.PixelHeight;
                    var pivot = new Point(box.X + box.Width * 0.5, box.Y + box.Height * 0.74);
                    dc.PushTransform(new RotateTransform(38 + 4 * Math.Sin(now * 2.2), pivot.X, pivot.Y));
                    dc.DrawImage(_rockNeedle, new Rect(pivot.X - nw / 2, pivot.Y - nh, nw, nh));
                    dc.Pop();
                }
            }
            if (Part("StarPower") && _tube != null)
                for (int i = 0; i < 3; i++)
                {
                    var at = new Point(912 + i * 24, 488 - i * 7);
                    dc.PushTransform(new RotateTransform(-32 + i * 14, at.X, at.Y));
                    dc.PushOpacity(_star || i == 0 ? 1 : 0.75);
                    dc.DrawImage(_tube, new Rect(at.X - 11, at.Y - 44, 22, 44));
                    dc.Pop(); dc.Pop();
                }
        }

        /// <summary>The mod's own Rock Band HUD: score box and stars top right, crowd meter on the left, the gold strike
        /// line and the multiplier ring under the frets.</summary>
        void DrawRockBandHud(DrawingContext dc)
        {
            var gold = new SolidColorBrush(Color.FromRgb(245, 194, 40));
            dc.DrawLine(new Pen(gold, 3), new Point(VpX - 272, StrikeY + 22), new Point(VpX + 272, StrikeY + 22));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(12, 12, 14)), new Pen(_star ? Brushes.White : gold, 3), new Point(VpX, StrikeY + 46), 23, 23);
            Text(dc, _star ? "8x" : "4x", VpX, StrikeY + 35, 18, Brushes.White, true, 0);

            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(225, 14, 14, 16)), new Pen(Brushes.White, 1.5), new Rect(998, 154, 234, 48));
            Text(dc, "28,680", 1220, 160, 30, Brushes.White, true, 1);
            for (int i = 0; i < 5; i++)
                Text(dc, "★", 1006 + i * 31, 206, 22, i < 2 ? Brushes.White : new SolidColorBrush(Color.FromArgb(90, 20, 20, 20)), false, -1, "Segoe UI Symbol");

            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), null, new Rect(42, 220, 12, 272));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(70, 215, 60)), null, new Rect(44, 222, 8, 268));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(30, 30, 34)), new Pen(Brushes.White, 2), new Point(48, 208), 11, 11);
            Text(dc, "★", 48, 197, 14, Brushes.White, false, 0, "Segoe UI Symbol");
        }

        /// <summary>The mod's own Guitar Hero Live HUD: multiplier ring left of the highway, score and stars below it,
        /// the streak call-out above, and the silver strike bar.</summary>
        void DrawLiveHud(DrawingContext dc)
        {
            var white = new SolidColorBrush(Color.FromRgb(245, 242, 232));
            var cyan = new SolidColorBrush(Color.FromRgb(60, 200, 245));
            var bar = new LinearGradientBrush(Color.FromRgb(235, 238, 240), Color.FromRgb(120, 126, 132), 90);
            dc.DrawRectangle(bar, null, new Rect(VpX - 256, StrikeY - 5, 512, 7));

            var ring = new Pen(_star ? cyan : white, 3.5) { DashStyle = new DashStyle(new double[] { 22, 1.4 }, 0) };
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), ring, new Point(433, 407), 48, 48);
            Text(dc, "x", 410, 398, 18, white, true, -1);
            Text(dc, _star ? "8" : "4", 444, 374, 46, white, true, 0);

            Text(dc, "22,208", 376, 548, 36, white, true, 1);
            for (int i = 0; i < 5; i++)
                Text(dc, "★", 240 + i * 26, 594, 22, i < 2 ? cyan : new SolidColorBrush(Color.FromArgb(110, 30, 30, 30)), false, -1, "Segoe UI Symbol");

            Text(dc, "100", 636, 150, 110, white, true, 1);
            Text(dc, "NOTE", 686, 176, 42, white, true, -1);
            Text(dc, "STREAK", 686, 214, 42, white, true, -1);
        }
    }
}
