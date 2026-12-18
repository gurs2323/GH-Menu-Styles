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
        }

        public void Shown() { }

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
