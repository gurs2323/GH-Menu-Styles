using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace HeroSkinsStudio
{
    /// <summary>"Get songs": search Chorus Encore (the chart library Bridge uses), add charts to the song folders as
    /// normal song folders, optionally into a group (its own pack folder, tagged as genre and playlist), and fetch a
    /// YouTube music video for charts that come without one.</summary>
    sealed class GetSongsPage : UserControl, IPage
    {
        readonly ObservableCollection<EncoreChart> _results = new();
        readonly DataGrid _grid = new() { SelectionMode = DataGridSelectionMode.Extended };
        readonly TextBox _query = new() { Width = 380 };
        readonly TextBlock _count = new() { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        readonly Button _more;
        readonly StackPanel _info = new();
        readonly ComboBox _saveTo = new() { MinWidth = 300 };
        readonly ComboBox _group = new() { IsEditable = true, MinWidth = 300 };
        readonly CheckBox _findVideo = new() { Content = "Find a music video on YouTube when the chart has none", IsChecked = true };
        readonly CheckBox _chartVideo = new() { Content = "Keep the chart's own background video when it has one", IsChecked = true };
        readonly Button _add;
        readonly TextBox _log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 11.5 };
        readonly TextBlock _groupHint = new() { Style = Ui.St("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(170, 2, 0, 0) };

        List<(string Path, string Label)> _folders = new();
        string _lastQuery = "*";
        int _page = 1, _found;
        CancellationTokenSource _busy;
        bool _loaded;


        public GetSongsPage()
        {
            var root = new DockPanel();

            // top bar: search
            var bar = new DockPanel { Margin = new Thickness(24, 20, 24, 12) };
            var go = Ui.Btn("Search", () => _ = DoSearch(_query.Text, false), primary: true);
            go.Margin = new Thickness(8, 0, 0, 0);
            _query.KeyDown += (s, e) => { if (e.Key == Key.Enter) _ = DoSearch(_query.Text, false); };
            bar.Children.Add(Ui.Hz(new TextBlock { Text = "Get songs", Style = Ui.St("H1"), Margin = new Thickness(0, 0, 20, 0) },
                new TextBlock { Text = "Song, artist, album or charter", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Ui.Res("Dim") },
                _query, go, _count));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            // results + side panel
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500) });

            var left = new DockPanel { Margin = new Thickness(24, 0, 0, 20) };
            _more = Ui.Btn("Show more results", () => _ = DoSearch(_lastQuery, true));
            _more.Margin = new Thickness(0, 8, 0, 0); _more.HorizontalAlignment = HorizontalAlignment.Left; _more.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_more, Dock.Bottom);
            left.Children.Add(_more);
            _grid.Columns.Add(new DataGridTextColumn { Header = "Have it", Binding = new Binding(nameof(EncoreChart.InLibraryText)), Width = 58 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Artist", Binding = new Binding(nameof(EncoreChart.Artist)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Song", Binding = new Binding(nameof(EncoreChart.Name)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Genre", Binding = new Binding(nameof(EncoreChart.Genre)), Width = new DataGridLength(0.7, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Year", Binding = new Binding(nameof(EncoreChart.Year)), Width = 50 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Charter", Binding = new Binding(nameof(EncoreChart.Charter)), Width = new DataGridLength(0.8, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Length", Binding = new Binding(nameof(EncoreChart.LengthText)), Width = 58 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Video", Binding = new Binding(nameof(EncoreChart.VideoText)), Width = 50 });
            _grid.ItemsSource = _results;
            _grid.SelectionChanged += (s, e) => ShowSelection();
            left.Children.Add(_grid);
            body.Children.Add(left);

            var side = new StackPanel { Margin = new Thickness(20, 16, 20, 30) };
            side.Children.Add(_info);
            side.Children.Add(Ui.H2("Add to Clone Hero"));
            side.Children.Add(Ui.Row("Save in", _saveTo, "A folder Clone Hero scans for songs."));
            side.Children.Add(Ui.Row("Group (optional)", _group, "e.g. Bachata or Hip Hop: puts the songs in that pack folder and sets their genre and playlist to it, so they sort together. Pick one you have or type a new name."));
            side.Children.Add(_groupHint);
            side.Children.Add(new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _findVideo, new FrameworkElement { Height = 4 }, _chartVideo } });
            _add = Ui.Btn("Add selected song", () => _ = AddSelected(), primary: true);
            _add.Margin = new Thickness(0, 12, 0, 0); _add.HorizontalAlignment = HorizontalAlignment.Left; _add.IsEnabled = false;
            side.Children.Add(_add);
            side.Children.Add(Ui.Dim("After adding, scan songs in Clone Hero (Settings) or restart it to see them."));
            side.Children.Add(Ui.H2("Activity"));
            side.Children.Add(_log);
            side.Children.Add(Ui.Hz(Ui.Btn("Stop", () => _busy?.Cancel())));
            var sideBorder = new Border { Background = Ui.Res("Panel"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1, 0, 0, 0), Margin = new Thickness(16, 0, 0, 0),
                Child = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            Grid.SetColumn(sideBorder, 1);
            body.Children.Add(sideBorder);
            root.Children.Add(body);
            Content = root;

            _info.Children.Add(Ui.Dim("Search Chorus Encore for a song, then pick one or more results (Ctrl/Shift-click to pick several)."));
            _info.Children.Add(Ui.Dim("Charts come from the same library Bridge uses."));
            _info.Children.Add(Ui.Dim("Have it: ✔ you already have this chart · ≈ you have this song, charted by someone else."));
        }

        public void Shown()
        {
            if (_loaded) return;
            _loaded = true;
            _ = LoadLibrary();
            _ = DoSearch("*", false);   // like Bridge: start with the most recently added charts
            _query.Focus();
        }

        // ---- library: where songs can go, and what is already there ------------------------------------------------

        async Task LoadLibrary()
        {
            try { await Library.EnsureLoaded(); }
            catch (Exception e) { Log("Couldn't scan the song folders: " + e.Message); return; }
            Library.Changed += () => Dispatcher.BeginInvoke(RefreshFromLibrary);
            RefreshFromLibrary();
            var prefs = Library.Prefs();
            if (prefs.TryGetValue("video", out var v)) _findVideo.IsChecked = v == "1";
            if (_folders.Count == 0) Log("There's no song folder yet. Open the Setup page to make one.");
        }

        void RefreshFromLibrary()
        {
            foreach (var c in _results) Library.MarkCopies(c);
            _grid.Items.Refresh();
            var keepSave = _saveTo.SelectedIndex >= 0 && _saveTo.SelectedIndex < _folders.Count ? _folders[_saveTo.SelectedIndex].Path : Library.DefaultSaveTo();
            _folders = Library.Folders;
            _saveTo.ItemsSource = _folders.Select(f => f.Label).ToList();
            _saveTo.SelectedIndex = Math.Max(0, _folders.FindIndex(f => string.Equals(f.Path, keepSave, StringComparison.OrdinalIgnoreCase)));
            var keepGroup = _group.Text;
            _group.ItemsSource = new[] { "" }.Concat(Library.Groups).ToList();
            _group.Text = keepGroup;
        }

        // ---- search -------------------------------------------------------------------------------------------------

        async Task DoSearch(string text, bool more)
        {
            if (_busy != null) { Log("Still working on the last step. Press Stop to cancel it."); return; }
            _busy = new CancellationTokenSource();
            try
            {
                if (!more) { _lastQuery = string.IsNullOrWhiteSpace(text) ? "*" : text.Trim(); _page = 1; }
                else _page++;
                _count.Text = "Searching…";
                var (charts, found) = await ChartLibrary.Search(_lastQuery, _page, _busy.Token);
                if (!more) _results.Clear();
                foreach (var c in charts) { Library.MarkCopies(c); _results.Add(c); }
                _found = found;
                _count.Text = _lastQuery == "*" ? $"Recently added charts ({_results.Count} shown)" : $"{found} charts found ({_results.Count} shown)";
                _more.Visibility = _results.Count < found && charts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (!more && _results.Count > 0) _grid.ScrollIntoView(_results[0]);
            }
            catch (OperationCanceledException) { _count.Text = "Search stopped."; if (more) _page--; }
            catch (Exception e) { _count.Text = "Search failed: " + e.Message; if (more) _page--; }
            finally { _busy = null; }
        }

        // ---- selection panel ------------------------------------------------------------------------------------

        List<EncoreChart> Selected => _grid.SelectedItems.Cast<EncoreChart>().ToList();

        void ShowSelection()
        {
            var sel = Selected;
            _info.Children.Clear();
            _add.IsEnabled = sel.Count > 0;
            _add.Content = sel.Count > 1 ? $"Add {sel.Count} selected songs" : "Add selected song";
            if (sel.Count == 0) { _info.Children.Add(Ui.Dim("Pick a result on the left.")); _groupHint.Text = ""; return; }

            // suggest a group from the genre (for several charts, only when they all point to the same group)
            var sugg = sel.Select(Library.SuggestGroup).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var genres = string.Join(", ", sel.Select(c => c.Genre).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(3));
            if (sugg.Count == 1 && sugg[0] != null) { _group.Text = sugg[0]; _groupHint.Text = $"Suggested from the genre ({genres}). Change it if you like."; }
            else
            {
                _group.Text = "";
                _groupHint.Text = sugg.Count > 1 && sugg.Any(x => x != null) ? "These charts fit different groups: add them separately, or pick one group for all."
                    : genres.Length > 0 ? $"No group of yours matches the genre ({genres}). Pick one or type a new name, or leave it empty." : "";
            }
            if (sel.Count > 1)
            {
                _info.Children.Add(new TextBlock { Text = $"{sel.Count} charts selected", FontSize = 18, FontWeight = FontWeights.SemiBold });
                foreach (var c in sel.Take(12)) _info.Children.Add(Ui.Dim($"{c.Artist} - {c.Name}" + (c.SameChart ? "  (you have this chart)" : c.InLibrary ? "  (you have this song)" : "")));
                int dup = sel.Count(c => c.InLibrary);
                if (dup > 0) _info.Children.Add(new TextBlock { Text = $"{dup} of these {(dup == 1 ? "is" : "are")} already in your library.", Foreground = Brushes.Goldenrod, Margin = new Thickness(0, 6, 0, 0) });
                if (sel.Count > 12) _info.Children.Add(Ui.Dim($"…and {sel.Count - 12} more"));
                return;
            }
            var ch = sel[0];
            var art = new Image { Source = ch.AlbumArtUrl != null ? Ui.LoadUrl(ch.AlbumArtUrl, 240) : null, Width = 120, Height = 120, Margin = new Thickness(0, 0, 14, 0) };
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = ch.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
            names.Children.Add(new TextBlock { Text = ch.Artist, Foreground = Ui.Res("Dim"), TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
            names.Children.Add(new TextBlock { Text = string.Join("  ·  ", new[] { ch.Album, ch.Year, ch.Genre }.Where(x => !string.IsNullOrWhiteSpace(x))), Style = Ui.St("DimText"), TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
            _info.Children.Add(Ui.Hz(art, names));
            _info.Children.Add(Ui.H2("Chart"));
            _info.Children.Add(Ui.Row("Charted by", new TextBlock { Text = ch.Charter }));
            _info.Children.Add(Ui.Row("Length", new TextBlock { Text = ch.LengthText }));
            _info.Children.Add(Ui.Row("Parts (difficulty 0-6)", new TextBlock { Text = ch.PartsText, TextWrapping = TextWrapping.Wrap }));
            _info.Children.Add(Ui.Row("Background video", new TextBlock { Text = ch.HasVideo ? "Comes with its own video" : "None (a music video can be found on YouTube)", TextWrapping = TextWrapping.Wrap }));
            if (ch.InLibrary)
            {
                _info.Children.Add(Ui.H2("Already in your library"));
                _info.Children.Add(new TextBlock { Text = ch.SameChart ? "You already have this chart." : "You have this song, charted by someone else:", Foreground = Brushes.Goldenrod, TextWrapping = TextWrapping.Wrap });
                foreach (var s in ch.Copies.Take(6))
                {
                    var where = Ui.Dim($"{s.Artist} - {s.Name}" + (s.Charter != "" ? $"  ·  charted by {s.Charter}" : "") + $"  ·  {(s.Pack != "" ? s.Pack : "top folder")}");
                    where.Cursor = Cursors.Hand; where.ToolTip = "Open the folder"; where.TextWrapping = TextWrapping.Wrap;
                    var path = s.Folder;
                    where.MouseLeftButtonUp += (o, e) => System.Diagnostics.Process.Start("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"");
                    _info.Children.Add(where);
                }
            }
        }

        // ---- add ------------------------------------------------------------------------------------------------

        async Task AddSelected()
        {
            var sel = Selected;
            if (sel.Count == 0) return;
            if (_busy != null) { Log("Still working on the last step. Press Stop to cancel it."); return; }
            if (_saveTo.SelectedIndex < 0 || _saveTo.SelectedIndex >= _folders.Count) { Log("Pick where to save the songs first."); return; }
            var saveTo = _folders[_saveTo.SelectedIndex].Path;
            var group = _group.Text.Trim();
            if (!Library.ValidGroup(group)) { Log("The group name can't contain \\ / : * ? \" < > | or start or end with a dot or space."); return; }
            var parent = Library.ParentFor(saveTo, group);

            // duplicates: say which ones are already in the game, and let the user skip them
            var dups = sel.Where(c => c.InLibrary).ToList();
            if (dups.Count > 0)
            {
                var list = string.Join("\n", dups.Take(10).Select(c => $"•  {c.Artist} - {c.Name}" + (c.SameChart ? "  (this same chart)" : $"  (you have it charted by {string.Join(", ", c.Copies.Select(s => s.Charter).Where(x => x != "").Distinct().DefaultIfEmpty("someone else"))})")))
                    + (dups.Count > 10 ? $"\n…and {dups.Count - 10} more" : "");
                var ans = MessageBox.Show($"{(dups.Count == 1 ? "This song is" : $"These {dups.Count} songs are")} already in your library:\n\n{list}\n\nYes: skip {(dups.Count == 1 ? "it" : "them")} and add the rest.\nNo: add {(dups.Count == 1 ? "it" : "them")} anyway.\nCancel: add nothing.",
                    "Already in your library", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Cancel) return;
                if (ans == MessageBoxResult.Yes) sel = sel.Where(c => !c.InLibrary).ToList();
                if (sel.Count == 0) { Log("Nothing to add: every selected song is already in your library."); return; }
            }
            bool findVideo = _findVideo.IsChecked == true, keepChartVideo = _chartVideo.IsChecked == true;
            bool tools = VideoTools.ToolsPresent(out var missing);
            if (findVideo && !tools) Log($"Music videos are skipped: {missing} is missing. Open the Setup page to get it.");
            Library.SavePref("saveTo", saveTo); Library.SavePref("video", findVideo ? "1" : "0");

            _busy = new CancellationTokenSource(); var ct = _busy.Token;
            _add.IsEnabled = false;
            int added = 0, videos = 0, failed = 0;
            try
            {
                foreach (var c in sel)
                {
                    ct.ThrowIfCancellationRequested();
                    Log($"— {c.Artist} - {c.Name} (charted by {c.Charter})");
                    try { var (_, video) = await Library.AddChart(c, parent, group, findVideo && tools, keepChartVideo, Log, ct); added++; if (video) videos++; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e) { Log("Couldn't add it: " + e.Message); failed++; }
                }
                Log($"Done: {added} added" + (videos > 0 ? $", {videos} with a music video" : "") + (failed > 0 ? $", {failed} failed" : "") + ". Scan songs in Clone Hero to see them.");
            }
            catch (OperationCanceledException) { Log($"Stopped ({added} added before stopping)."); }
            finally
            {
                _busy = null;
                _add.IsEnabled = Selected.Count > 0;
                RefreshFromLibrary();
            }
        }

        void Log(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Dispatcher.BeginInvoke(() =>
            {
                // progress lines replace the previous one
                if (line.StartsWith("[download]") && _log.LineCount > 0)
                {
                    var lines = _log.Text.TrimEnd('\n').Split('\n').ToList();
                    if (lines.Count > 0 && lines[^1].StartsWith("[download]")) lines[^1] = line; else lines.Add(line);
                    _log.Text = string.Join("\n", lines.TakeLast(300)) + "\n";
                }
                else _log.AppendText(line + "\n");
                _log.ScrollToEnd();
            });
        }
    }
}
