using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace HeroSkinsStudio
{
    /// <summary>Every option in the mod's BepInEx settings file, with its description. The mod reloads it live.</summary>
    sealed class SettingsPage : UserControl, IPage
    {
        readonly StackPanel _body = new() { Margin = new Thickness(28, 22, 28, 30), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        CfgFile _cfg;
        Button _save;
        TextBlock _status = NewStatus();
        static TextBlock NewStatus() => new() { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };

        public SettingsPage() { Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; }

        /// <summary>Re-read the file each time the page is opened, unless there are unsaved edits.</summary>
        public void Shown() { if (_save == null || !_save.IsEnabled) Reload(); }

        /// <summary>A switch that is saved as soon as it is clicked (these are Studio's own, not the mod's file).</summary>
        static UIElement PlayOption(string title, string about, bool on, System.Action<bool> set)
        {
            var c = new CheckBox { IsChecked = on, Content = title, Margin = new Thickness(0, 6, 0, 0) };
            c.Checked += (s, a) => set(true);
            c.Unchecked += (s, a) => set(false);
            var hint = Ui.Dim(about); hint.Margin = new Thickness(24, 2, 0, 8);
            return new StackPanel { Children = { c, hint } };
        }

        static string Pretty(string key) => Regex.Replace(key, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");

        // friendlier section order and titles
        static readonly (string Section, string Title)[] Sections =
        {
            ("General", "Style"), ("Parts", "What the mod changes in the menus"), ("Gameplay", "Gameplay HUD and effects"),
            ("SongList", "Song list and voice search"), ("GHLarp", "GHLarp"), ("Hotkeys", "Hotkeys"),
        };

        public void Reload()
        {
            _body.Children.Clear();
            _status = NewStatus();   // the old one still belongs to the old header row
            _save = Ui.Btn("Save", Save, primary: true); _save.IsEnabled = false;
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var right = Ui.Hz(Ui.Btn("Undo changes", Reload), _save);
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
            head.Children.Add(Ui.Hz(new TextBlock { Text = "Mod settings", Style = Ui.St("H1"), Margin = new Thickness(0) }, _status));
            _body.Children.Add(head);

            _body.Children.Add(Ui.H2("While you play"));
            _body.Children.Add(PlayOption("Open Studio when Clone Hero starts", "Studio opens minimized with the game, so the phone page and live style changes are ready.",
                WhilePlaying.OpenWithGame, WhilePlaying.SetOpenWithGame));
            _body.Children.Add(PlayOption("Keep the laptop on with the lid closed", "For playing on a TV: while Clone Hero is open and the laptop is plugged in, closing the lid does nothing. " +
                "Windows' own lid setting is put back when Clone Hero closes. Studio has to be open for this, so turn on the option above too.",
                WhilePlaying.KeepLidAwake, WhilePlaying.SetKeepLidAwake));

            if (!File.Exists(Paths.ModConfig)) { _body.Children.Add(Ui.Dim("The settings file doesn't exist yet. Start Clone Hero once with the mod installed.")); return; }
            _cfg = new CfgFile(Paths.ModConfig);
            var styleIds = StyleDoc.LoadAll().Select(d => d.Id).ToList();

            var order = Sections.Select(s => s.Section).ToList();
            foreach (var group in _cfg.Entries.GroupBy(e => e.Section).OrderBy(g => { int i = order.IndexOf(g.Key); return i < 0 ? 99 : i; }))
            {
                _body.Children.Add(Ui.H2(Sections.FirstOrDefault(s => s.Section == group.Key).Title ?? group.Key));
                foreach (var e in group)
                {
                    var entry = e;
                    UIElement editor;
                    if (e.Section == "General" && e.Key == "Style")
                    {
                        var items = styleIds.Concat(new[] { "off" }).ToList();
                        var cb = new ComboBox { ItemsSource = items, SelectedItem = items.Contains(e.Value) ? e.Value : null, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
                        cb.SelectionChanged += (s, a) => Change(entry, (string)cb.SelectedItem);
                        editor = cb;
                    }
                    else if (e.Type == "Boolean")
                    {
                        var c = new CheckBox { IsChecked = e.Value.ToLowerInvariant() == "true" };
                        c.Checked += (s, a) => Change(entry, "true");
                        c.Unchecked += (s, a) => Change(entry, "false");
                        editor = c;
                    }
                    else if (e.Acceptable.Count > 0)
                    {
                        var cb = new ComboBox { ItemsSource = e.Acceptable, SelectedItem = e.Value, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
                        cb.SelectionChanged += (s, a) => Change(entry, (string)cb.SelectedItem);
                        editor = cb;
                    }
                    else
                    {
                        bool numeric = e.Type is "Single" or "Double" or "Int32";
                        var t = new TextBox { Text = e.Value, Width = numeric ? 110 : 260, HorizontalAlignment = HorizontalAlignment.Left };
                        t.TextChanged += (s, a) =>
                        {
                            bool ok = !numeric || double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
                            t.BorderBrush = ok ? Ui.Res("Line") : System.Windows.Media.Brushes.IndianRed;
                            if (ok) Change(entry, t.Text.Trim());
                        };
                        editor = t;
                    }
                    var hint = e.Description;
                    if (!string.IsNullOrEmpty(e.Default) && e.Type != "Boolean") hint += $"  (default {e.Default})";
                    _body.Children.Add(Ui.Row(Pretty(e.Key), editor, hint));
                }
            }
        }

        void Change(CfgFile.Entry e, string v)
        {
            if (v == null || v == e.Value) return;
            _cfg.Set(e, v);
            _save.IsEnabled = true; _status.Text = "Unsaved changes";
        }

        void Save()
        {
            _cfg.Save();
            _save.IsEnabled = false; _status.Text = "Saved";
        }
    }
}
