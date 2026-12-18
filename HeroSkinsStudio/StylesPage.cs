using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>Menu styles: pick a style on the left, edit its logo and colours, see a preview on the right.</summary>
    sealed class StylesPage : UserControl, IPage
    {
        List<StyleDoc> _docs;
        StyleDoc _cur;
        readonly ListBox _list = new() { Width = 270 };
        readonly StackPanel _form = new() { Margin = new Thickness(24, 0, 24, 30) };
        readonly Border _preview = new() { CornerRadius = new CornerRadius(6), ClipToBounds = true, Height = 300 };
        readonly Border _setlist = new() { CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 14, 0, 0) };
        readonly TextBlock _title = new() { Style = Ui.St("H1"), Margin = new Thickness(0) };
        readonly TextBlock _status = new() { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Button _save, _revert, _activate;
        readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };

        public StylesPage()
        {
            _previewTimer.Tick += (s, e) => { _previewTimer.Stop(); DrawPreview(); };

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });

            _list.SelectionChanged += (s, e) => { if (_list.SelectedItem is ListBoxItem i) Open((StyleDoc)i.Tag); };
            root.Children.Add(new Border { Background = Ui.Res("Panel"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1, 0, 1, 0), Child = _list });

            // editor column: header bar + scrolling form
            var editor = new DockPanel();
            _save = Ui.Btn("Save", Save, primary: true);
            _revert = Ui.Btn("Undo changes", Revert);
            _activate = Ui.Btn("Use this style", Activate);
            var bar = new StackPanel { Margin = new Thickness(24, 20, 24, 12) };
            bar.Children.Add(_title);
            _status.Margin = new Thickness(0, 2, 0, 10);
            bar.Children.Add(_status);
            bar.Children.Add(Ui.Hz(_save, _revert, _activate));
            DockPanel.SetDock(bar, Dock.Top);
            editor.Children.Add(bar);
            editor.Children.Add(new ScrollViewer { Content = _form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Grid.SetColumn(editor, 1);
            root.Children.Add(editor);

            var right = new StackPanel { Margin = new Thickness(0, 20, 24, 0) };
            right.Children.Add(Ui.H2("Main menu preview"));
            right.Children.Add(_preview);
            right.Children.Add(Ui.H2("Song list preview"));
            right.Children.Add(_setlist);
            right.Children.Add(Ui.Dim("Previews are approximate. Saving updates a running Clone Hero within a second."));
            Grid.SetColumn(right, 2);
            root.Children.Add(right);

            Content = root;
            LoadList(null);
        }

        public void Shown() { }

        string ActiveId()
        {
            try { return new CfgFile(Paths.ModConfig).Get("General", "Style")?.Value; } catch { return null; }
        }

        void LoadList(string select)
        {
            _docs = StyleDoc.LoadAll();
            var active = ActiveId();
            _list.Items.Clear();
            foreach (var d in _docs)
            {
                var logo = new Image { Source = LogoImage(d, 160), Width = 80, Height = 40, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0) };
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = d.Name + (d.Id == active ? "   ●" : ""), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Width = 160 });
                text.Children.Add(new TextBlock { Text = d.Id + (d.Id == active ? " · in use" : ""), Style = Ui.St("DimText") });
                var item = new ListBoxItem { Content = Ui.Hz(logo, text), Tag = d, Padding = new Thickness(10, 6, 10, 6) };
                _list.Items.Add(item);
            }
            var sel = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((StyleDoc)i.Tag).Id == (select ?? active)) ?? _list.Items.Cast<ListBoxItem>().FirstOrDefault();
            if (sel != null) _list.SelectedItem = sel;
        }

        void Open(StyleDoc d)
        {
            if (_cur != null && _cur != d && _cur.Dirty)
            {
                var r = MessageBox.Show($"Save your changes to {_cur.Name} first?", "Unsaved changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) { Dispatcher.BeginInvoke(() => _list.SelectedItem = _list.Items.Cast<ListBoxItem>().First(i => i.Tag == _cur)); return; }
                if (r == MessageBoxResult.Yes) _cur.Save(); else _cur.Reload();
            }
            _cur = d;
            BuildForm();
            DrawPreview();
            UpdateBar();
        }

        void Dirty()
        {
            if (_cur == null) return;
            _cur.Dirty = true;
            UpdateBar();
            _previewTimer.Stop(); _previewTimer.Start();
        }

        void UpdateBar()
        {
            _title.Text = _cur?.Name ?? "";
            _status.Text = _cur == null ? "" : _cur.Dirty ? "Unsaved changes" : _cur.Era;
            _save.IsEnabled = _revert.IsEnabled = _cur?.Dirty == true;
            _activate.IsEnabled = _cur != null && _cur.Id != ActiveId();
        }

        void Save()
        {
            _cur.Save();
            UpdateBar();
            RefreshListItem();
        }

        void Revert()
        {
            _cur.Reload();
            BuildForm(); DrawPreview(); UpdateBar();
        }

        void Activate()
        {
            if (_cur.Dirty) _cur.Save();
            var cfg = new CfgFile(Paths.ModConfig);
            var e = cfg.Get("General", "Style");
            if (e == null) { MessageBox.Show("The mod's settings file has no Style entry yet. Start Clone Hero once with the mod installed."); return; }
            cfg.Set(e, _cur.Id); cfg.Save();
            LoadList(_cur.Id);
            MessageBox.Show($"{_cur.Name} is now the menu style.\n\nGHLarp's gameplay theme switches with it; GHLarp only reads that when Clone Hero starts, so restart the game to see the new highway.",
                "Style changed", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void RefreshListItem()
        {
            var item = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag == _cur);
            if (item?.Content is StackPanel p && p.Children[0] is Image img) img.Source = LogoImage(_cur, 160);
        }

        // ---- the form ----------------------------------------------------------------------------------------

        void BuildForm()
        {
            _form.Children.Clear();
            if (_cur == null) return;
            var j = _cur.Json;
            void A(UIElement e) => _form.Children.Add(e);

            A(Ui.H2("Name"));
            A(Ui.JsonText(j, "Name", "Style name", Dirty));
            A(Ui.JsonText(j, "Era", "Description", Dirty, "Shown when you switch styles in the game."));

            // logo
            A(Ui.H2("Logo"));
            var logoImg = new Image { Source = LogoImage(_cur, 600), MaxHeight = 120, MaxWidth = 380, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            var logoBox = new Border { Background = new SolidColorBrush(Color.FromRgb(12, 12, 14)), Padding = new Thickness(10), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 200, MinHeight = 60,
                Child = logoImg.Source != null ? logoImg : (UIElement)Ui.Dim("No logo image: the game draws the text wordmark below.") };
            A(Ui.Row("Logo image", logoBox));
            A(Ui.Row("", Ui.Hz(Ui.Btn(File.Exists(_cur.LogoPath) ? "Replace logo…" : "Add your logo…", ReplaceLogo, primary: !File.Exists(_cur.LogoPath)), File.Exists(_cur.LogoPath) ? Ui.Btn("Remove logo", RemoveLogo) : Ui.Btn(UsesText(_cur) ? "Use the placeholder" : "Use text instead", ToggleText), Ui.Btn("Open style folder", () => System.Diagnostics.Process.Start("explorer.exe", _cur.Folder))),
                "PNG with a transparent background works best. The old image is kept as a backup in the style folder."));
            var logo = _cur.Obj("Logo");
            A(Ui.JsonText(logo, "Text", "Wordmark text", Dirty, "Shown when you choose Use text instead. \\n starts a new line; TextMeshPro tags like <size=140%> work."));
            A(Ui.JsonColor(logo, "Top", "Wordmark top colour", Dirty));
            A(Ui.JsonColor(logo, "Bottom", "Wordmark bottom colour", Dirty));
            A(Ui.JsonColor(logo, "OutlineColor", "Wordmark outline", Dirty));
            A(Ui.JsonColor(logo, "GlowColor", "Wordmark glow", Dirty, "Last two hex digits are opacity; 00 = no glow."));

            // menus
            A(Ui.H2("Menu colours"));
            A(Ui.JsonColor(j, "Panel", "Panels", Dirty, "Tint for menu panels and backgrounds. Last two digits = opacity."));
            A(Ui.JsonColor(j, "Accent", "Selection bar", Dirty));
            var text = _cur.Obj("Text");
            A(Ui.JsonColor(text, "Color", "Text", Dirty));
            A(Ui.JsonColor(text, "Highlight", "Selected text", Dirty));
            A(Ui.JsonColor(text, "OutlineColor", "Text outline", Dirty));
            A(Ui.JsonColor(text, "ShadowColor", "Text shadow", Dirty, "Last two digits = opacity; 00 = no shadow."));

            A(Ui.H2("Text style"));
            A(Ui.JsonList(text, "Fonts", "Menu fonts", Dirty, "Windows font names, comma separated. The first one installed is used."));
            A(Ui.JsonList(text, "ListFonts", "Song list fonts", Dirty, "Narrower fonts fit long song names."));
            A(Ui.JsonBool(text, "Uppercase", "Uppercase", Dirty));
            A(Ui.JsonBool(text, "Bold", "Bold", Dirty));
            A(Ui.JsonBool(text, "Italic", "Italic", Dirty));
            A(Ui.JsonNumber(text, "Spacing", "Letter spacing", Dirty));
            A(Ui.JsonNumber(text, "OutlineWidth", "Outline width", Dirty, "0 to 0.5"));

            // background
            var bg = _cur.Obj("Background");
            A(Ui.H2("Menu background"));
            A(Ui.Dim("The mod paints the menu background from these settings (no images)."));
            A(Ui.JsonColor(bg, "Top", "Top colour", Dirty));
            A(Ui.JsonColor(bg, "Bottom", "Bottom colour", Dirty));
            A(Ui.JsonColor(bg, "GlowColor", "Glow", Dirty));
            A(Ui.JsonNumber(bg, "GlowX", "Glow position X", Dirty, "0 = left, 1 = right"));
            A(Ui.JsonNumber(bg, "GlowY", "Glow position Y", Dirty, "0 = bottom, 1 = top"));
            A(Ui.JsonNumber(bg, "GlowRadius", "Glow size", Dirty));
            A(Ui.JsonNumber(bg, "Rays", "Sunburst rays", Dirty, "Number of rays; 0 = none", integer: true));
            A(Ui.JsonColor(bg, "RayColor", "Ray colour", Dirty));
            A(Ui.JsonNumber(bg, "Beams", "Spotlight beams", Dirty, "0 = none", integer: true));
            A(Ui.JsonColor(bg, "BeamColor", "Beam colour", Dirty));
            A(Ui.JsonNumber(bg, "Flames", "Flames", Dirty, "0 to 1: height of a flame band at the bottom"));
            A(Ui.JsonColor(bg, "FlameA", "Flame colour 1", Dirty));
            A(Ui.JsonColor(bg, "FlameB", "Flame colour 2", Dirty));
            A(Ui.JsonNumber(bg, "Stars", "Sparkles", Dirty, "Number of sparkles; 0 = none", integer: true));
            A(Ui.JsonColor(bg, "StarColor", "Sparkle colour", Dirty));
            A(Ui.JsonNumber(bg, "Smoke", "Smoke", Dirty, "0 to 1"));
            A(Ui.JsonColor(bg, "SmokeColor", "Smoke colour", Dirty));
            A(Ui.JsonNumber(bg, "Halftone", "Halftone dots", Dirty, "0 to 1"));
            A(Ui.JsonColor(bg, "HalftoneColor", "Halftone colour", Dirty));
            A(Ui.JsonNumber(bg, "Grain", "Film grain", Dirty));
            A(Ui.JsonNumber(bg, "Vignette", "Dark edges", Dirty));
            A(Ui.JsonNumber(bg, "Scanlines", "Scanlines", Dirty, "0 to 1"));
            A(Ui.JsonNumber(bg, "Seed", "Random seed", Dirty, "Change it for a different arrangement of rays, sparkles and smoke.", integer: true));

            // setlist
            var list = _cur.Obj("List");
            A(Ui.H2("Song list"));
            A(Ui.Dim("While all colours are empty and the paper is \"Style's own look\", the built-in song list look for this style is used (shown in the preview)."));
            foreach (var (k, label) in new[] { ("Row", "Rows"), ("Header", "Section headers"), ("Selected", "Selected row"), ("Text", "Song names"),
                         ("ArtistText", "Artists"), ("ScoreText", "Scores"), ("HeaderText", "Header text"), ("SelectedText", "Selected song"),
                         ("SelectedArtistText", "Selected artist"), ("PageColor", "Paper"), ("LineColor", "Ruled lines"), ("MarginColor", "Margin line") })
                A(Ui.JsonColor(list, k, label, Dirty, allowEmpty: true));
            var page = new ComboBox { Width = 210, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Style's own look", "None", "notebook", "legal", "parchment", "torn", "live", "rb" } };
            var pv = list["Page"]?.GetValue<string>();
            page.SelectedIndex = pv == null ? 0 : pv == "" ? 1 : Math.Max(0, Array.IndexOf(new[] { "", "", "notebook", "legal", "parchment", "torn", "live", "rb" }, pv));
            page.SelectionChanged += (s, e) => { if (page.SelectedIndex == 0) list.Remove("Page"); else list["Page"] = page.SelectedIndex == 1 ? "" : (string)page.SelectedItem; Dirty(); };
            A(Ui.Row("Paper behind the list", page, "notebook = ruled paper, legal = yellow legal pad, parchment = aged paper, torn = notebook sheet on a wooden desk with tabs, a Setlist heading, a song-count note and a framed album photo, live = GH Live dark rows over a sepia backdrop, rb = Rock Band Music Library"));
            A(Ui.JsonList(list, "Fonts", "List fonts", Dirty, "Overrides the song list fonts for this look."));
            A(Ui.JsonList(list, "ArtistFonts", "Artist fonts", Dirty, "Font for artists and section titles, if different from the song titles."));
        }

        static bool UsesText(StyleDoc d) => d.Obj("Logo")["UseText"]?.GetValue<bool>() ?? false;

        /// <summary>What the game shows for this style: its own logo image, else the placeholder card. null = the text wordmark.</summary>
        static System.Windows.Media.Imaging.BitmapImage LogoImage(StyleDoc d, int width)
        {
            var own = Ui.LoadImage(d.LogoPath, width);
            return own ?? (UsesText(d) ? null : Ui.LoadImage(HeroSkins.StyleDef.PlaceholderLogo(d.Id), width));
        }

        void ToggleText()
        {
            _cur.Obj("Logo")["UseText"] = !UsesText(_cur);
            Dirty(); BuildForm(); DrawPreview(); RefreshListItem(); UpdateBar();
        }

        void ReplaceLogo()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg", Title = "Choose a logo image" };
            if (dlg.ShowDialog() != true) return;
            BackupLogo();
            if (dlg.FileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) File.Copy(dlg.FileName, _cur.LogoPath, true);
            else
            {
                // convert to PNG so the mod can load it
                var img = Ui.LoadImage(dlg.FileName);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                using var fs = File.Create(_cur.LogoPath);
                enc.Save(fs);
            }
            TouchAndRefresh();
        }

        void RemoveLogo()
        {
            if (!File.Exists(_cur.LogoPath)) return;
            if (MessageBox.Show("Remove this logo image? It is kept as a backup in the style folder.", "Logo", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            BackupLogo();
            File.Delete(_cur.LogoPath);
            TouchAndRefresh();
        }

        void BackupLogo()
        {
            if (!File.Exists(_cur.LogoPath)) return;
            File.Copy(_cur.LogoPath, Path.Combine(_cur.Folder, $"logo.backup-{DateTime.Now:yyyyMMdd-HHmmss}.png"), true);
        }

        void TouchAndRefresh()
        {
            // the mod reloads styles when a style.json changes
            File.SetLastWriteTimeUtc(_cur.JsonPath, DateTime.UtcNow);
            bool dirty = _cur.Dirty;
            BuildForm(); DrawPreview(); RefreshListItem();
            _cur.Dirty = dirty; UpdateBar();
        }

        // ---- preview -----------------------------------------------------------------------------------------

        static Color C(string hex, Color fallback) => Ui.ParseHex(hex) ?? fallback;
        static string S(JsonNode n) => n?.GetValue<string>();

        static FontFamily PickFont(JsonArray fonts)
        {
            if (fonts != null)
            {
                var installed = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
                foreach (var f in fonts.Select(S))
                {
                    if (f == null) continue;
                    var fam = Regex.Replace(f, @"\s+(Bold|Italic|Semibold|Light)$", "", RegexOptions.IgnoreCase);
                    if (installed.Contains(f)) return new FontFamily(f);
                    if (installed.Contains(fam)) return new FontFamily(fam);
                }
            }
            return new FontFamily("Segoe UI");
        }

        void DrawPreview()
        {
            if (_cur == null) return;
            var j = _cur.Json;
            var bg = j["Background"] as JsonObject ?? new JsonObject();
            var text = j["Text"] as JsonObject ?? new JsonObject();
            var logo = j["Logo"] as JsonObject ?? new JsonObject();

            var g = new Grid();
            g.Background = new LinearGradientBrush(C(S(bg["Top"]), Colors.Black), C(S(bg["Bottom"]), Colors.Black), 90);
            // glow
            double gx = bg["GlowX"]?.GetValue<double>() ?? 0.5, gy = bg["GlowY"]?.GetValue<double>() ?? 0.5, gr = bg["GlowRadius"]?.GetValue<double>() ?? 0.6;
            var glow = C(S(bg["GlowColor"]), Colors.Transparent);
            g.Children.Add(new Border
            {
                Background = new RadialGradientBrush(glow, Color.FromArgb(0, glow.R, glow.G, glow.B))
                { Center = new Point(gx, 1 - gy), GradientOrigin = new Point(gx, 1 - gy), RadiusX = gr, RadiusY = gr * 1.78 }
            });
            // vignette
            double vig = bg["Vignette"]?.GetValue<double>() ?? 0.6;
            g.Children.Add(new Border { Background = new RadialGradientBrush(Colors.Transparent, Color.FromArgb((byte)(Math.Clamp(vig, 0, 1) * 220), 0, 0, 0)) { RadiusX = 0.75, RadiusY = 0.75 } });

            var col = new Grid { Margin = new Thickness(18) };
            col.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            col.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // menu panel with items
            var font = PickFont(text["Fonts"] as JsonArray);
            bool upper = text["Uppercase"]?.GetValue<bool>() ?? true, bold = text["Bold"]?.GetValue<bool>() ?? false, italic = text["Italic"]?.GetValue<bool>() ?? false;
            var tc = C(S(text["Color"]), Colors.White); var hc = C(S(text["Highlight"]), Colors.Gold);
            var shadow = C(S(text["ShadowColor"]), Colors.Transparent);
            var panel = new Border { Background = new SolidColorBrush(C(S(j["Panel"]), Color.FromArgb(0, 0, 0, 0))), CornerRadius = new CornerRadius(3), Padding = new Thickness(0, 10, 0, 10), VerticalAlignment = VerticalAlignment.Center };
            var items = new StackPanel();
            string[] names = { "Quickplay", "Online", "Practice", "Settings", "Exit" };
            for (int i = 0; i < names.Length; i++)
            {
                var t = new TextBlock
                {
                    Text = upper ? names[i].ToUpperInvariant() : names[i], FontFamily = font, FontSize = 17,
                    FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = italic ? FontStyles.Italic : FontStyles.Normal,
                    Foreground = new SolidColorBrush(i == 0 ? hc : tc), Margin = new Thickness(14, 3, 14, 3),
                };
                if (shadow.A > 0) t.Effect = new DropShadowEffect { Color = shadow, Opacity = shadow.A / 255.0, ShadowDepth = 2, BlurRadius = 3 };
                var accent = C(S(j["Accent"]), Colors.White);
                items.Children.Add(i == 0
                    ? new Border { Background = new LinearGradientBrush(Color.FromArgb(150, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B), 0), Child = t }
                    : (UIElement)t);
            }
            panel.Child = items;
            col.Children.Add(panel);

            // logo
            UIElement logoEl;
            var img = LogoImage(_cur, 400);
            if (img != null) logoEl = new Image { Source = img, Stretch = Stretch.Uniform, MaxHeight = 120 };
            else
            {
                var word = Regex.Replace(S(logo["Text"]) ?? _cur.Name, "<[^>]+>", "");
                var fill = new LinearGradientBrush(C(S(logo["Top"]), Colors.White), C(S(logo["Bottom"]), Colors.Silver), 90);
                var lt = new TextBlock { Text = word, FontFamily = PickFont(logo["Fonts"] is JsonArray a && a.Count > 0 ? a : text["Fonts"] as JsonArray), FontSize = 26, FontWeight = FontWeights.Black, Foreground = fill, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
                var oc = C(S(logo["OutlineColor"]), Colors.Black);
                lt.Effect = new DropShadowEffect { Color = oc, ShadowDepth = 0, BlurRadius = 6, Opacity = 1 };
                logoEl = lt;
            }
            var logoHolder = new Border { Child = logoEl, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(logoHolder, 1);
            col.Children.Add(logoHolder);
            g.Children.Add(col);
            _preview.Child = g;

            DrawSetlist(j, font);
        }

        void DrawSetlist(JsonObject j, FontFamily menuFont)
        {
            var list = Defaults.List(_cur);
            var text = j["Text"] as JsonObject ?? new JsonObject();
            var tc = C(S(text["Color"]), Colors.White);
            Color L(string k, Color f) => C(S(list[k]), f);
            var panel = C(S(j["Panel"]), Color.FromArgb(200, 20, 20, 20));
            var accent = C(S(j["Accent"]), Colors.Gold);
            var font = PickFont(list["Fonts"] is JsonArray a && a.Count > 0 ? a : text["ListFonts"] is JsonArray b && b.Count > 0 ? b : text["Fonts"] as JsonArray);
            var page = S(list["Page"]);
            var paper = L("PageColor", page == "legal" ? Color.FromRgb(241, 229, 195) : page == "notebook" ? Color.FromRgb(233, 236, 238) : page == "torn" ? Color.FromRgb(238, 227, 198) : page == "parchment" ? Color.FromRgb(217, 205, 178) : Colors.Transparent);

            var sp = new StackPanel { Background = new SolidColorBrush(string.IsNullOrEmpty(page) ? Color.FromRgb(20, 20, 24) : paper) };
            var rows = new[] { ("header", "5 SONGS", ""), ("row", "Hang Me Up to Dry", "Cold War Kids"), ("sel", "Roxanne", "The Police"), ("row", "Ace of Spades", "Motörhead"), ("row", "Santa Monica", "Everclear") };
            foreach (var (kind, title, artist) in rows)
            {
                Color back = kind == "header" ? L("Header", panel) : kind == "sel" ? L("Selected", accent) : L("Row", panel);
                Color fg = kind == "header" ? L("HeaderText", tc) : kind == "sel" ? L("SelectedText", Colors.Black) : L("Text", tc);
                Color art = kind == "sel" ? L("SelectedArtistText", fg) : L("ArtistText", fg);
                var line = L("LineColor", Colors.Transparent);
                var r = new Border { Background = new SolidColorBrush(back), Padding = new Thickness(12, 5, 12, 5), BorderBrush = new SolidColorBrush(line), BorderThickness = new Thickness(0, 0, 0, 1) };
                var st = new StackPanel();
                st.Children.Add(new TextBlock { Text = title, FontFamily = font, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(fg) });
                if (artist != "") st.Children.Add(new TextBlock { Text = artist, FontFamily = font, FontSize = 12, Foreground = new SolidColorBrush(art) });
                r.Child = st;
                sp.Children.Add(r);
            }
            _setlist.Child = sp;
        }
    }
}
