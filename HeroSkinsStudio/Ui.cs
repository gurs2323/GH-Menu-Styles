using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HeroSkinsStudio
{
    /// <summary>Small builders for the form-style pages.</summary>
    static class Ui
    {
        public static Brush Res(string key) => (Brush)Application.Current.Resources[key];
        public static Style St(string key) => (Style)Application.Current.Resources[key];

        public static TextBlock H1(string t) => new() { Text = t, Style = St("H1") };
        public static TextBlock H2(string t) => new() { Text = t, Style = St("H2") };
        public static TextBlock Dim(string t) => new() { Text = t, Style = St("DimText") };

        public static Button Btn(string text, Action click, bool primary = false)
        {
            var b = new Button { Content = text };
            if (primary) b.Style = St("Primary");
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>Label on the left, editor on the right, optional hint under the editor.</summary>
        public static FrameworkElement Row(string label, UIElement editor, string hint = null)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextWrapping = TextWrapping.Wrap };
            g.Children.Add(l);
            var right = new StackPanel();
            right.Children.Add(editor);
            if (!string.IsNullOrEmpty(hint)) right.Children.Add(new TextBlock { Text = hint, Style = St("DimText"), Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        public static StackPanel Hz(params UIElement[] items)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) p.Children.Add(i);
            return p;
        }

        // ---- colours: the mod writes #RRGGBB or #RRGGBBAA (alpha last) -----------------------------------

        public static Color? ParseHex(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            var h = hex.Trim().TrimStart('#');
            if (h.Length != 6 && h.Length != 8) return null;
            if (!uint.TryParse(h, NumberStyles.HexNumber, null, out var v)) return null;
            if (h.Length == 6) return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
        }

        public static string ToHex(Color c, bool withAlpha) =>
            withAlpha ? $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        public static bool LooksLikeColor(string s) => s != null && System.Text.RegularExpressions.Regex.IsMatch(s, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");

        static readonly Brush Checker = MakeChecker();
        static Brush MakeChecker()
        {
            var d = new DrawingGroup();
            d.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 10, 10))));
            d.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(200, 200, 200)), null,
                new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 5, 5)), new RectangleGeometry(new Rect(5, 5, 5, 5)) } }));
            var b = new DrawingBrush(d) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 10, 10), ViewportUnits = BrushMappingMode.Absolute };
            b.Freeze();
            return b;
        }

        /// <summary>Swatch + hex box. Click the swatch for the Windows colour picker (alpha is kept).
        /// allowEmpty: an empty box means "automatic".</summary>
        public static FrameworkElement ColorField(string value, bool allowEmpty, Action<string> changed)
        {
            var swatchFill = new Border { Width = 34, Height = 24, CornerRadius = new CornerRadius(3) };
            var swatch = new Border { Width = 34, Height = 24, CornerRadius = new CornerRadius(3), Background = Checker, BorderBrush = Res("Line"), BorderThickness = new Thickness(1), Child = swatchFill, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Pick a colour" };
            var box = new TextBox { Text = value ?? "", Width = 110, Margin = new Thickness(8, 0, 0, 0), FontFamily = new FontFamily("Consolas") };
            var auto = new TextBlock { Text = allowEmpty ? "empty = automatic" : "", Style = St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

            void Paint()
            {
                var c = ParseHex(box.Text);
                swatchFill.Background = c.HasValue ? new SolidColorBrush(c.Value) : null;
                box.BorderBrush = c.HasValue || (allowEmpty && box.Text.Trim() == "") ? Res("Line") : Brushes.IndianRed;
            }
            box.TextChanged += (s, e) =>
            {
                Paint();
                var t = box.Text.Trim();
                if (LooksLikeColor(t) || (allowEmpty && t == "")) changed(t.ToUpperInvariant());
            };
            swatch.MouseLeftButtonUp += (s, e) =>
            {
                var cur = ParseHex(box.Text) ?? Colors.White;
                using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B), AnyColor = true };
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                bool alpha = box.Text.Trim().TrimStart('#').Length == 8;
                var c = Color.FromArgb(alpha ? cur.A : (byte)255, dlg.Color.R, dlg.Color.G, dlg.Color.B);
                box.Text = ToHex(c, alpha);
            };
            Paint();
            return Hz(swatch, box, auto);
        }

        // ---- fields bound straight to a JSON object -----------------------------------------------------------

        public static FrameworkElement JsonColor(JsonObject o, string key, string label, Action dirty, string hint = null, bool allowEmpty = false)
        {
            var v = o[key]?.GetValue<string>() ?? "";
            return Row(label, ColorField(v, allowEmpty || v == "", s => { o[key] = s; dirty(); }), hint);
        }

        public static FrameworkElement JsonText(JsonObject o, string key, string label, Action dirty, string hint = null, bool multiline = false)
        {
            var v = o[key]?.GetValue<string>() ?? "";
            var b = new TextBox { Text = v.Replace("\n", multiline ? "\r\n" : "\\n"), AcceptsReturn = multiline, MinHeight = multiline ? 48 : 0, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
            b.TextChanged += (s, e) => { o[key] = multiline ? b.Text.Replace("\r\n", "\n") : b.Text.Replace("\\n", "\n"); dirty(); };
            return Row(label, b, hint);
        }

        public static FrameworkElement JsonNumber(JsonObject o, string key, string label, Action dirty, string hint = null, bool integer = false)
        {
            var n = o[key];
            var v = n == null ? "" : n.ToJsonString();
            var b = new TextBox { Text = v, Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
            b.TextChanged += (s, e) =>
            {
                bool ok = double.TryParse(b.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d);
                b.BorderBrush = ok ? Res("Line") : Brushes.IndianRed;
                if (!ok) return;
                o[key] = integer ? JsonValue.Create((int)Math.Round(d)) : JsonValue.Create(d);
                dirty();
            };
            return Row(label, b, hint);
        }

        public static FrameworkElement JsonBool(JsonObject o, string key, string label, Action dirty, string hint = null)
        {
            var c = new CheckBox { IsChecked = o[key]?.GetValue<bool>() ?? false };
            c.Checked += (s, e) => { o[key] = true; dirty(); };
            c.Unchecked += (s, e) => { o[key] = false; dirty(); };
            return Row(label, c, hint);
        }

        /// <summary>Three states: on, off, or "leave as GHLarp has it" (removes the key).</summary>
        public static FrameworkElement JsonTriBool(JsonObject o, string key, string label, Action dirty, string hint = null)
        {
            var cb = new ComboBox { Width = 210, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Show", "Hide", "Leave as set in GHLarp" } };
            var n = o[key];
            cb.SelectedIndex = n == null ? 2 : n.GetValue<bool>() ? 0 : 1;
            cb.SelectionChanged += (s, e) =>
            {
                if (cb.SelectedIndex == 2) o.Remove(key); else o[key] = cb.SelectedIndex == 0;
                dirty();
            };
            return Row(label, cb, hint);
        }

        public static FrameworkElement JsonList(JsonObject o, string key, string label, Action dirty, string hint = null)
        {
            var arr = o[key] as JsonArray;
            var v = arr == null ? "" : string.Join(", ", arr.Select(x => x?.GetValue<string>()));
            var b = new TextBox { Text = v };
            b.TextChanged += (s, e) =>
            {
                var a = new JsonArray();
                foreach (var part in b.Text.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)) a.Add(part);
                o[key] = a; dirty();
            };
            return Row(label, b, hint);
        }

        // ---- images that don't lock their file --------------------------------------------------------------

        public static BitmapImage LoadImage(string path, int decodeWidth = 0)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var bi = new BitmapImage();
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
                bi.StreamSource = fs;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        public static BitmapImage LoadImage(byte[] data, int decodeWidth = 0)
        {
            if (data == null) return null;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
            bi.StreamSource = new MemoryStream(data);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        public static BitmapImage LoadUrl(string url, int decodeWidth = 0)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(url);
                if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
                bi.EndInit();
                return bi;
            }
            catch { return null; }
        }
    }
}
