using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HeroSkinsStudio
{
    /// <summary>Per style: which GHLarp theme (highway, notes, HUD art) goes with it, and which GHLarp HUD parts show.
    /// Plus Clone Hero's own highway images.</summary>
    sealed class GameplayPage : UserControl, IPage
    {
        readonly StackPanel _body = new() { Margin = new Thickness(28, 22, 28, 30) };
        List<StyleDoc> _docs;
        Button _save;
        readonly TextBlock _status = new() { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };

        public GameplayPage()
        {
            Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Build();
            // for checking the preview: saves a picture of it for every style, then closes
            var shots = Environment.GetEnvironmentVariable("HEROSKINS_PREVIEW_SHOTS");
            if (!string.IsNullOrEmpty(shots))
                Loaded += async (s, e) =>
                {
                    Directory.CreateDirectory(shots);
                    for (int i = 0; i < _docs.Count; i++)
                    {
                        _pvStyle.SelectedIndex = i;
                        _pvStar.IsChecked = i % 4 == 3; RefreshPreview();
                        await System.Threading.Tasks.Task.Delay(700);
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1600, 900, 192, 192, PixelFormats.Pbgra32);
                        bmp.Render(_preview);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using var f = File.Create(Path.Combine(shots, _docs[i].Id + ".png"));
                        enc.Save(f);
                    }
                    _pvHighway.SelectedIndex = 0; _pvStar.IsChecked = true; RefreshPreview();
                    await System.Threading.Tasks.Task.Delay(700);
                    var page = new System.Windows.Media.Imaging.RenderTargetBitmap((int)_body.ActualWidth + 60, (int)Math.Min(_body.ActualHeight, 1400) + 60, 96, 96, PixelFormats.Pbgra32);
                    page.Render(_body);
                    var pe = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    pe.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(page));
                    using (var pf = File.Create(Path.Combine(shots, "page.png"))) pe.Save(pf);
                    Application.Current.Shutdown();
                };
        }

        public void Shown() { }

        GameplayPreview _preview;
        ComboBox _pvStyle, _pvHighway;
        CheckBox _pvStar;
        TextBlock _pvNote;
        List<string> _pvHighways;

        void Dirty() { _save.IsEnabled = true; _status.Text = "Unsaved changes"; }

        void Build()
        {
            _body.Children.Clear();
            _docs = StyleDoc.LoadAll();
            _save = Ui.Btn("Save", Save, primary: true); _save.IsEnabled = false;
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var right = Ui.Hz(Ui.Btn("Undo changes", Build), _save);
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
            head.Children.Add(Ui.Hz(new TextBlock { Text = "Highways & HUD", Style = Ui.St("H1"), Margin = new Thickness(0) }, _status));
            _body.Children.Add(head);
            _body.Children.Add(Ui.Dim("Each style switches GHLarp to a gameplay theme: its highway, notes, frets and HUD art. GHLarp only reads this when Clone Hero starts, so restart the game after changing the style in use."));

            BuildPreview();

            var themes = Directory.Exists(Paths.GhlarpThemes)
                ? Directory.GetDirectories(Paths.GhlarpThemes).Select(Path.GetFileName).Where(n => !n.Equals("fallback", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n).ToList()
                : new List<string>();
            var themeChoices = new List<string> { "(leave GHLarp as it is)" };
            themeChoices.AddRange(themes);

            // table: one row per style
            var grid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            string[] heads = { "Style", "Gameplay theme (highway)", "Rock meter", "Score", "Star power", "Streak", "Extra readouts", "Streak message" };
            double[] widths = { 200, 230, 110, 110, 110, 110, 110, 200 };
            foreach (var w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < heads.Length; c++) Put(grid, new TextBlock { Text = heads[c], Foreground = Ui.Res("Dim"), FontSize = 11.5, Margin = new Thickness(0, 0, 8, 6), TextWrapping = TextWrapping.Wrap }, 0, c);

            string[] parts = { "RockMeter", "Score", "StarPower", "Streak", "ExtraReadouts" };
            int r = 1;
            foreach (var d in _docs)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold });
                name.Children.Add(new TextBlock { Text = d.Id, Style = Ui.St("DimText") });
                Put(grid, name, r, 0);

                var doc = d;
                var cb = new ComboBox { ItemsSource = themeChoices, Margin = new Thickness(0, 4, 10, 4) };
                var cur = Defaults.Theme(doc, out bool themeBuiltIn);
                if (!string.IsNullOrEmpty(cur) && !themeChoices.Contains(cur)) themeChoices.Add(cur + " (not installed)");
                cb.SelectedIndex = string.IsNullOrEmpty(cur) ? 0 : Math.Max(0, themeChoices.FindIndex(t => t == cur || t == cur + " (not installed)"));
                if (themeBuiltIn) cb.ToolTip = "The mod's built-in choice for this style";
                cb.SelectionChanged += (s, e) =>
                {
                    var pick = cb.SelectedIndex == 0 ? "" : ((string)cb.SelectedItem).Replace(" (not installed)", "");
                    Defaults.SetTheme(doc, pick);
                    doc.Dirty = true; Dirty();
                    if (_pvStyle.SelectedIndex != _docs.IndexOf(doc)) _pvStyle.SelectedIndex = _docs.IndexOf(doc); else RefreshPreview();
                };
                Put(grid, cb, r, 1);

                var hud = Defaults.Hud(doc, out _);
                for (int p = 0; p < parts.Length; p++)
                {
                    var key = parts[p];
                    var pc = new ComboBox { ItemsSource = new[] { "Show", "Hide", "Leave" }, Margin = new Thickness(0, 4, 10, 4), ToolTip = "Leave = as set in GHLarp's own F10 menu" };
                    var n = hud?[key];
                    pc.SelectedIndex = n == null ? 2 : n.GetValue<bool>() ? 0 : 1;
                    pc.SelectionChanged += (s, e) =>
                    {
                        var h = Defaults.OwnHud(doc);
                        if (pc.SelectedIndex == 2) h.Remove(key); else h[key] = pc.SelectedIndex == 0;
                        doc.Dirty = true; Dirty();
                        if (_pvStyle.SelectedIndex != _docs.IndexOf(doc)) _pvStyle.SelectedIndex = _docs.IndexOf(doc); else RefreshPreview();
                    };
                    Put(grid, pc, r, 2 + p);
                }
                var streak = new TextBox { Text = hud?["StreakText"]?.GetValue<string>() ?? "", Margin = new Thickness(0, 4, 0, 4), ToolTip = "{streak} = the count. Empty = leave GHLarp's message." };
                streak.TextChanged += (s, e) =>
                {
                    var h = Defaults.OwnHud(doc);
                    if (streak.Text.Trim() == "") h.Remove("StreakText"); else h["StreakText"] = streak.Text;
                    doc.Dirty = true; Dirty();
                };
                Put(grid, streak, r, 7);
                r++;
            }
            _body.Children.Add(grid);
            _body.Children.Add(Ui.Dim("The mod draws its own HUD for Guitar Hero Live, the GH3-era styles (needle, meter lights) and Rock Band (score, crowd meter, overdrive). Those options are on the Mod settings page."));

            BuildHighwayImages();
        }

        // ---- a moving picture of gameplay for one style ------------------------------------------------------------

        void BuildPreview()
        {
            int keepStyle = _pvStyle?.SelectedIndex ?? -1, keepHighway = _pvHighway?.SelectedIndex ?? -1;
            bool keepStar = _pvStar?.IsChecked == true;
            _body.Children.Add(Ui.H2("Gameplay preview"));

            var dir = Path.Combine(Paths.Data, "Custom", "Highways");
            _pvHighways = new List<string> { "" };
            if (Directory.Exists(dir))
                _pvHighways.AddRange(Directory.GetFiles(dir).Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)));

            _pvStyle = new ComboBox { ItemsSource = _docs.Select(d => d.Name).ToList(), Width = 220, Margin = new Thickness(8, 0, 22, 0) };
            _pvHighway = new ComboBox { ItemsSource = _pvHighways.Select(f => f == "" ? "Plain dark" : Path.GetFileNameWithoutExtension(f)).ToList(), Width = 220, Margin = new Thickness(8, 0, 22, 0) };
            _pvStar = new CheckBox { Content = "Star power", IsChecked = keepStar, VerticalAlignment = VerticalAlignment.Center };
            _preview = new GameplayPreview();

            // start on the style in use and the highway the first player has picked in the game
            if (keepStyle < 0)
            {
                string inUse = null;
                try { inUse = File.ReadLines(Paths.ModConfig).Select(l => l.Split('=')).Where(a => a.Length == 2 && a[0].Trim() == "Style").Select(a => a[1].Trim()).FirstOrDefault(); } catch { }
                keepStyle = Math.Max(0, _docs.FindIndex(d => d.Id.Equals(inUse, StringComparison.OrdinalIgnoreCase)));
            }
            if (keepHighway < 0)
            {
                string picked = null;
                try { picked = File.ReadLines(Path.Combine(Paths.Data, "profiles.ini")).Select(l => l.Split('=')).Where(a => a.Length == 2 && a[0].Trim() == "highway_name").Select(a => a[1].Trim()).FirstOrDefault(); } catch { }
                keepHighway = Math.Max(0, _pvHighways.FindIndex(f => Path.GetFileNameWithoutExtension(f).Equals(picked, StringComparison.OrdinalIgnoreCase)));
            }
            _pvStyle.SelectedIndex = Math.Min(keepStyle, _docs.Count - 1);
            _pvHighway.SelectedIndex = Math.Min(keepHighway, _pvHighways.Count - 1);
            _pvStyle.SelectionChanged += (s, e) => RefreshPreview();
            _pvHighway.SelectionChanged += (s, e) => RefreshPreview();
            _pvStar.Click += (s, e) => RefreshPreview();

            TextBlock Label(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Res("Dim") };
            var bar = Ui.Hz(Label("Style"), _pvStyle, Label("Highway image"), _pvHighway, _pvStar);
            bar.Margin = new Thickness(0, 8, 0, 10);
            _body.Children.Add(bar);
            _body.Children.Add(new Border { Width = 800, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(4), Background = Brushes.Black, Child = _preview });
            _pvNote = Ui.Dim("");
            _pvNote.Margin = new Thickness(0, 8, 0, 0); _pvNote.TextWrapping = TextWrapping.Wrap; _pvNote.MaxWidth = 800; _pvNote.HorizontalAlignment = HorizontalAlignment.Left;
            _body.Children.Add(_pvNote);
            _body.Children.Add(Ui.H2("Theme and HUD for each style"));
            RefreshPreview();
        }

        void RefreshPreview()
        {
            if (_preview == null || _docs.Count == 0 || _pvStyle.SelectedIndex < 0) return;
            var doc = _docs[_pvStyle.SelectedIndex];
            _preview.Show(doc, _pvHighways[Math.Max(0, _pvHighway.SelectedIndex)], _pvStar.IsChecked == true);
            _pvNote.Text = (_preview.ThemeFound ? $"Showing the \"{_preview.ThemeName}\" gameplay theme" : "No gameplay theme to show")
                + ", with the choices in the table below even before you save. It is a sketch drawn from the theme's own images: the stage colours stand in for the song's video, and the game's camera, effects and exact HUD positions differ a little.";
        }

        static void Put(Grid g, UIElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); g.Children.Add(e); }

        void Save()
        {
            foreach (var d in _docs.Where(d => d.Dirty)) d.Save();
            _save.IsEnabled = false;
            _status.Text = "Saved. Restart Clone Hero for GHLarp to pick up theme changes.";
        }

        // ---- Clone Hero's own highway images (Custom/Highways), picked per profile in the game --------------------

        void BuildHighwayImages()
        {
            var dir = Path.Combine(Paths.Data, "Custom", "Highways");
            _body.Children.Add(Ui.H2("Clone Hero highway images"));
            _body.Children.Add(Ui.Dim("Images in Clone Hero's Custom\\Highways folder. Pick one in the game under each player's settings (Highway). GHLarp themes draw over these unless their highway is turned off."));
            var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir).Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)))
                {
                    var card = new StackPanel { Width = 150, Margin = new Thickness(0, 0, 14, 14) };
                    card.Children.Add(new Border { Height = 200, Background = new SolidColorBrush(Color.FromRgb(10, 10, 12)), CornerRadius = new CornerRadius(4), Child = new Image { Source = Ui.LoadImage(f, 200), Stretch = Stretch.Uniform } });
                    card.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(f), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                    var file = f;
                    card.Children.Add(Ui.Btn("Remove", () =>
                    {
                        if (MessageBox.Show($"Move {Path.GetFileName(file)} to the Recycle Bin?", "Highway image", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        Build();
                    }));
                    wrap.Children.Add(card);
                }
            _body.Children.Add(wrap);
            _body.Children.Add(Ui.Hz(Ui.Btn("Add highway image…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg", Multiselect = true };
                if (dlg.ShowDialog() != true) return;
                Directory.CreateDirectory(dir);
                foreach (var f in dlg.FileNames) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
                Build();
            }), Ui.Btn("Open folder", () => { Directory.CreateDirectory(dir); System.Diagnostics.Process.Start("explorer.exe", dir); })));
        }
    }
}
