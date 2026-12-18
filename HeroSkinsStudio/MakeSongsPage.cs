using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>"Make songs": chart a song that nobody has charted yet, with Moonscraper Chart Editor. Studio sets
    /// up the song folder (music from YouTube or a file, cover art, details, a starter chart with the tempo) and
    /// opens it in Moonscraper; the list on the right shows how far each chart has got, and finds a music video
    /// once you're done.</summary>
    /// <summary>A YouTube result in the music list (WPF binds to properties only).</summary>
    sealed class AudioPick
    {
        public AudioPick(SearchResult r) => R = r;
        public SearchResult R { get; }
        public string Title => R.Title;
        public string Info => $"{R.Info}  ·  {(R.Confidence == "Strong" ? "best match" : R.Confidence == "Likely" ? "likely match" : "unlikely")}";
    }

    sealed class MakeSongsPage : UserControl, IPage
    {
        readonly TextBlock _msState = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300 };
        readonly Button _install, _findMs;
        readonly TextBox _artist = new(), _title = new(), _album = new(), _year = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left }, _genre = new(), _charter = new();
        readonly ComboBox _group = new() { IsEditable = true }, _saveTo = new();
        readonly RadioButton _fromYt = new() { Content = "From YouTube", GroupName = "src", IsChecked = true }, _fromFile = new() { Content = "A music file on this PC", GroupName = "src", Margin = new Thickness(16, 0, 0, 0) };
        readonly StackPanel _ytPanel = new(), _filePanel = new() { Visibility = Visibility.Collapsed };
        readonly ListBox _ytResults = new() { Height = 170 };
        readonly TextBox _ytLink = new(), _audioFile = new() { Width = 300 }, _artFile = new() { Width = 300 }, _bpm = new() { Text = "", Width = 70, HorizontalAlignment = HorizontalAlignment.Left };
        readonly CheckBox _auto = new() { Content = "Auto-chart it: write a first-draft chart to fix up in Moonscraper", IsChecked = true, Margin = new Thickness(0, 12, 0, 4) };
        readonly CheckBox _autoGuitar = new() { Content = "Guitar", IsChecked = true }, _autoBass = new() { Content = "Bass", IsChecked = true, Margin = new Thickness(14, 0, 0, 0) }, _autoDrums = new() { Content = "Drums", IsChecked = true, Margin = new Thickness(14, 0, 0, 0) };
        readonly TextBox _link = new() { Width = 235 };
        SongInfo _fromLink;   // what the link filled in
        readonly Button _create;
        readonly TextBox _log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 11.5 };
        readonly DataGrid _projects = new() { IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column, MinHeight = 200 };
        readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(4) };
        CancellationTokenSource _busy;
        bool _loaded;

        public MakeSongsPage()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(560) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _fromYt.Foreground = _fromFile.Foreground = Ui.Res("Fg");

            // ---- left: new song
            var left = new StackPanel { Margin = new Thickness(24, 20, 20, 30) };
            left.Children.Add(Ui.H1("Make songs"));
            left.Children.Add(new TextBlock { Text = "Chart a song nobody has charted yet. Studio sets up the song (music, cover, details and tempo) and opens it in Moonscraper Chart Editor, where you place the notes.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Dim"), Margin = new Thickness(0, 6, 0, 10) });
            _install = Ui.Btn("Install Moonscraper", () => _ = Install(), primary: true);
            _findMs = Ui.Btn("Find it…", PickMoonscraper);
            _findMs.ToolTip = "Pick Moonscraper's .exe if you installed it somewhere else.";
            _install.Margin = _findMs.Margin = new Thickness(10, 0, 0, 0);
            left.Children.Add(new Border { Background = Ui.Res("Panel2"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8), Child = Ui.Hz(_msState, _install, _findMs) });

            left.Children.Add(Ui.H2("The song"));
            var fill = Ui.Btn("Fill in", () => _ = FillFromLink()); fill.Margin = new Thickness(8, 0, 0, 0);
            _link.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = FillFromLink(); };
            left.Children.Add(Ui.Row("Song link (optional)", Ui.Hz(_link, fill), "Spotify, Apple Music or YouTube. Fills in the details and finds the same recording on YouTube."));
            left.Children.Add(Ui.Row("Artist", _artist));
            left.Children.Add(Ui.Row("Song title", _title));
            left.Children.Add(Ui.Row("Album (optional)", _album));
            left.Children.Add(Ui.Row("Year (optional)", _year));
            left.Children.Add(Ui.Row("Genre (optional)", _genre));
            left.Children.Add(Ui.Row("Charted by", _charter, "Your name, shown in the song list."));
            left.Children.Add(Ui.Row("Group (optional)", _group, "Puts it in that pack folder and playlist, like Get songs."));
            left.Children.Add(Ui.Row("Save in", _saveTo));

            left.Children.Add(Ui.H2("The music"));
            left.Children.Add(Ui.Hz(_fromYt, _fromFile));
            _fromYt.Checked += (s, e) => { _ytPanel.Visibility = Visibility.Visible; _filePanel.Visibility = Visibility.Collapsed; };
            _fromFile.Checked += (s, e) => { _ytPanel.Visibility = Visibility.Collapsed; _filePanel.Visibility = Visibility.Visible; };
            var find = Ui.Btn("Find the song on YouTube", () => _ = FindAudio());
            find.Margin = new Thickness(0, 8, 0, 6); find.HorizontalAlignment = HorizontalAlignment.Left;
            _ytPanel.Children.Add(find);
            _ytResults.ItemTemplate = ResultTemplate();
            _ytResults.SelectionChanged += (s, e) => { if (_ytResults.SelectedItem is AudioPick r) _ytLink.Text = r.R.Url; };
            _ytPanel.Children.Add(_ytResults);
            _ytPanel.Children.Add(Ui.Row("Or paste a link", _ytLink, "The studio version (\"Topic\" or \"Official Audio\" uploads) charts best: music videos often have intros or skits."));
            left.Children.Add(_ytPanel);
            _filePanel.Children.Add(Ui.Row("Music file", Ui.Hz(_audioFile, Browse(_audioFile, "Music|*.mp3;*.ogg;*.opus;*.wav;*.flac;*.m4a;*.aac;*.wma|All files|*.*")), "Any common audio file: it is converted to song.ogg."));
            left.Children.Add(_filePanel);
            left.Children.Add(Ui.Row("Cover art (optional)", Ui.Hz(_artFile, Browse(_artFile, "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files|*.*")), "Leave empty to use the YouTube thumbnail (cropped square)."));
            left.Children.Add(Ui.Row("Tempo (BPM)", _bpm, "Leave empty to detect it. If you know it, type it: the auto-chart then can't lock onto the wrong pulse."));
            left.Children.Add(_auto);
            var parts = Ui.Hz(_autoGuitar, _autoBass, _autoDrums); parts.Margin = new Thickness(24, 0, 0, 0);
            left.Children.Add(parts);
            left.Children.Add(new TextBlock { Text = "Studio listens for the beat and the notes and writes Expert, Hard, Medium and Easy with star power and sections. It hears the whole mix, so expect to fix notes, especially lanes and drums.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Dim"), Margin = new Thickness(24, 4, 0, 0) });
            _auto.Checked += (s, e) => parts.IsEnabled = true; _auto.Unchecked += (s, e) => parts.IsEnabled = false;

            _create = Ui.Btn("Create song and open in Moonscraper", () => _ = Create(), primary: true);
            _create.Margin = new Thickness(0, 14, 0, 0); _create.HorizontalAlignment = HorizontalAlignment.Left;
            var stop = Ui.Btn("Stop", () => _busy?.Cancel()); stop.Margin = new Thickness(8, 14, 0, 0);
            left.Children.Add(Ui.Hz(_create, stop));
            left.Children.Add(Ui.H2("Activity"));
            left.Children.Add(_log);
            grid.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            // ---- right: songs being made
            var right = new DockPanel { Margin = new Thickness(0, 20, 24, 20) };
            var head = new StackPanel();
            head.Children.Add(Ui.H2("Songs you're making"));
            DockPanel.SetDock(head, Dock.Top); right.Children.Add(head);

            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            void B(string t, Action<SongProject> a, string tip = null)
            {
                var b = Ui.Btn(t, () => { if (_projects.SelectedItem is SongProject p) a(p); else Log("Pick a song in the list first."); });
                b.Margin = new Thickness(0, 0, 8, 8); b.ToolTip = tip; buttons.Children.Add(b);
            }
            B("Open in Moonscraper", p => { try { SongMaker.Open(p.Folder); } catch (Exception e) { Log(e.Message); } });
            B("Open folder", p => System.Diagnostics.Process.Start("explorer.exe", $"\"{p.Folder}\""));
            B("Auto-chart", p => _ = AutoChart(p), "Writes a first-draft chart from the music (guitar, bass and drums, all difficulties). The current chart is kept as a backup (notes.chart.<date>.bak).");
            B("Find music video", p => _ = FindVideo(p), "Looks for the song's music video on YouTube and lines it up, like Get songs does.");
            B("Remove from list", p => { SongMaker.Forget(p.Folder); Refresh(); }, "Only takes it off this list; the song stays in Clone Hero.");
            var tips = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var t in new[]
            {
                "In Moonscraper: save with Ctrl+S. It saves notes.chart in the song folder, which is what Clone Hero plays.",
                "Get the tempo right first: once the beat lines match the music, notes snap to the beat.",
                "Then chart Expert, and make the easier difficulties from it.",
                "To play it, scan songs in Clone Hero (Settings). A music video can be added at any time with Find music video.",
            }) tips.Children.Add(new TextBlock { Text = "•  " + t, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Dim"), Margin = new Thickness(0, 3, 0, 0) });
            var bottom = new StackPanel(); bottom.Children.Add(buttons); bottom.Children.Add(Ui.H2("Tips")); bottom.Children.Add(tips);
            DockPanel.SetDock(bottom, Dock.Bottom); right.Children.Add(bottom);
            _projects.Columns.Add(new DataGridTextColumn { Header = "Song", Binding = new Binding(nameof(SongProject.Title)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _projects.Columns.Add(new DataGridTextColumn { Header = "Chart so far", Binding = new Binding(nameof(SongProject.Status)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
            _projects.MouseDoubleClick += (s, e) => { if (_projects.SelectedItem is SongProject p) { try { SongMaker.Open(p.Folder); } catch (Exception ex) { Log(ex.Message); } } };
            right.Children.Add(_projects);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            Content = grid;

            _poll.Tick += (s, e) => { if (IsVisible) Refresh(); };
        }

        public void Shown()
        {
            UpdateMoonscraper();
            Refresh();
            _poll.Start();
            if (_loaded) return;
            _loaded = true;
            _charter.Text = Library.Prefs().GetValueOrDefault("charter") ?? "";
            _ = LoadFolders();
        }

        async Task LoadFolders()
        {
            try { await Library.EnsureLoaded(); } catch (Exception e) { Log("Couldn't scan the song folders: " + e.Message); return; }
            var folders = Library.Folders;
            _saveTo.ItemsSource = folders.Select(f => f.Label).ToList();
            var want = Library.Prefs().GetValueOrDefault("makeSaveTo") ?? Library.DefaultSaveTo();
            _saveTo.SelectedIndex = Math.Max(0, folders.FindIndex(f => string.Equals(f.Path, want, StringComparison.OrdinalIgnoreCase)));
            _group.ItemsSource = new[] { "" }.Concat(Library.Groups).ToList();
        }

        void UpdateMoonscraper()
        {
            var exe = SongMaker.MoonscraperExe();
            _msState.Text = exe != null ? "Moonscraper is installed." : "Moonscraper isn't installed yet. It's free; Studio can download and install it for you (about 23 MB).";
            _msState.Foreground = exe != null ? Brushes.MediumSeaGreen : Ui.Res("Fg");
            _install.Visibility = exe != null ? Visibility.Collapsed : Visibility.Visible;
            _findMs.Content = exe != null ? "Change…" : "Find it…";
        }

        void Refresh()
        {
            var keep = (_projects.SelectedItem as SongProject)?.Folder;
            var list = SongMaker.Projects();
            _projects.ItemsSource = list;
            _projects.SelectedItem = list.FirstOrDefault(p => p.Folder == keep);
        }

        static DataTemplate ResultTemplate()
        {
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.MarginProperty, new Thickness(2, 3, 2, 3));
            var t = new FrameworkElementFactory(typeof(TextBlock));
            t.SetBinding(TextBlock.TextProperty, new Binding(nameof(AudioPick.Title)));
            t.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            var i = new FrameworkElementFactory(typeof(TextBlock));
            i.SetBinding(TextBlock.TextProperty, new Binding(nameof(AudioPick.Info)));
            i.SetValue(TextBlock.ForegroundProperty, Application.Current.Resources["Dim"]);
            sp.AppendChild(t); sp.AppendChild(i);
            return new DataTemplate { VisualTree = sp };
        }

        Button Browse(TextBox target, string filter)
        {
            var b = Ui.Btn("Browse…", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = filter };
                if (d.ShowDialog() == true) target.Text = d.FileName;
            });
            b.Margin = new Thickness(8, 0, 0, 0);
            return b;
        }

        void PickMoonscraper()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Moonscraper|*.exe", Title = "Pick Moonscraper Chart Editor's .exe" };
            if (d.ShowDialog() != true) return;
            SongMaker.SetMoonscraperExe(d.FileName);
            UpdateMoonscraper();
        }

        // ---- actions ------------------------------------------------------------------------------------------------

        bool Begin()
        {
            if (_busy != null) { Log("Still working on the last step. Press Stop to cancel it."); return false; }
            _busy = new CancellationTokenSource();
            return true;
        }

        async Task Install()
        {
            if (!Begin()) return;
            _install.IsEnabled = false;
            try { await SongMaker.InstallMoonscraper(Log, _busy.Token); }
            catch (OperationCanceledException) { Log("Stopped."); }
            catch (Exception e) { Log("Couldn't install Moonscraper: " + e.Message); }
            finally { _busy = null; _install.IsEnabled = true; UpdateMoonscraper(); }
        }

        bool LinkStillFits => _fromLink != null && ChartLibrary.Key(_fromLink.Artist, _fromLink.Title) == ChartLibrary.Key(_artist.Text, _title.Text);

        async Task FillFromLink()
        {
            if (_link.Text.Trim().Length == 0) { Log("Paste a Spotify, Apple Music or YouTube link first."); return; }
            if (MusicLink.FindLink(_link.Text) == null) { Log("That isn't a Spotify, Apple Music or YouTube link."); return; }
            if (!Begin()) return;
            SongInfo s;
            try { Log("Reading the link…"); s = (await MusicLink.Find(_link.Text, _busy.Token)).First(); }
            catch (OperationCanceledException) { Log("Stopped."); return; }
            catch (Exception e) { Log("Couldn't read the link: " + e.Message); return; }
            finally { _busy = null; }
            _fromLink = s;
            _artist.Text = s.Artist; _title.Text = s.Title; _album.Text = s.Album; _year.Text = s.Year; _genre.Text = s.Genre;
            var g = Library.SuggestGroup(new EncoreChart { Genre = s.Genre }); if (g != null) _group.Text = g;
            Log($"{s.Source}: {s.Artist} - {s.Title}" + (s.LengthSec > 0 ? $" ({(int)s.LengthSec / 60}:{(int)s.LengthSec % 60:00})" : ""));
            _fromYt.IsChecked = true;
            if (s.YouTubeId != null) { _ytResults.ItemsSource = null; _ytLink.Text = "https://www.youtube.com/watch?v=" + s.YouTubeId; }
            else await FindAudio();
        }

        async Task FindAudio()
        {
            if (_artist.Text.Trim().Length == 0 || _title.Text.Trim().Length == 0) { Log("Type the artist and song title first."); return; }
            if (!VideoTools.ToolsPresent(out var missing)) { Log($"{missing} is missing. Open the Setup page to get it."); return; }
            if (!Begin()) return;
            try
            {
                Log($"Searching YouTube for {_artist.Text.Trim()} - {_title.Text.Trim()}…");
                var res = await SongMaker.FindAudio(_artist.Text.Trim(), _title.Text.Trim(), _busy.Token, LinkStillFits ? _fromLink.LengthSec : 0);
                _ytResults.ItemsSource = res.Select(r => new AudioPick(r)).ToList();
                if (res.Count > 0) _ytResults.SelectedIndex = 0;
                Log(res.Count == 0 ? "Nothing found. Paste a link instead." : "Pick the right upload (the best guess is selected).");
            }
            catch (OperationCanceledException) { Log("Stopped."); }
            catch (Exception e) { Log("Search failed: " + e.Message); }
            finally { _busy = null; }
        }

        async Task Create()
        {
            var n = new NewSong
            {
                Artist = _artist.Text.Trim(), Title = _title.Text.Trim(), Album = _album.Text.Trim(), Year = _year.Text.Trim(),
                Genre = _genre.Text.Trim(), Charter = _charter.Text.Trim(), Group = _group.Text.Trim(),
                ArtFile = _artFile.Text.Trim().Length > 0 ? _artFile.Text.Trim() : null,
                ArtUrl = LinkStillFits ? _fromLink.ArtUrl : null,
            };
            if (n.Artist.Length == 0 || n.Title.Length == 0) { Log("Type the artist and song title."); return; }
            if (!Library.ValidGroup(n.Group)) { Log("The group name can't contain \\ / : * ? \" < > | or start or end with a dot or space."); return; }
            double typedBpm = 0;
            if (_bpm.Text.Trim().Length > 0 && (!double.TryParse(_bpm.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out typedBpm) || typedBpm < 40 || typedBpm > 300)) { Log("The tempo should be a number of beats per minute, like 120, or empty to detect it."); return; }
            n.Bpm = typedBpm > 0 ? typedBpm : 120;
            var autoOpts = _auto.IsChecked == true ? new AutoCharter.Options { Guitar = _autoGuitar.IsChecked == true, Bass = _autoBass.IsChecked == true, Drums = _autoDrums.IsChecked == true, BpmHint = typedBpm } : null;
            if (autoOpts != null && !autoOpts.Guitar && !autoOpts.Bass && !autoOpts.Drums) autoOpts = null;
            if (_fromFile.IsChecked == true)
            {
                n.AudioFile = _audioFile.Text.Trim();
                if (!File.Exists(n.AudioFile)) { Log("Pick the music file."); return; }
            }
            else
            {
                n.YouTubeId = SongMaker.ParseYouTubeId(_ytLink.Text);
                if (n.YouTubeId == null) { Log("Find the song on YouTube and pick an upload, or paste a YouTube link."); return; }
            }
            if (n.ArtFile != null && !File.Exists(n.ArtFile)) { Log("The cover art file doesn't exist."); return; }
            var folders = Library.Folders;
            if (_saveTo.SelectedIndex < 0 || _saveTo.SelectedIndex >= folders.Count) { Log("Pick where to save the song."); return; }
            var saveTo = folders[_saveTo.SelectedIndex].Path;
            n.Parent = Library.ParentFor(saveTo, n.Group);

            // already in the game?
            var probe = new EncoreChart { Artist = n.Artist, Name = n.Title, Charter = n.Charter };
            Library.MarkCopies(probe);
            if (probe.InLibrary && MessageBox.Show($"You already have {n.Artist} - {n.Title} ({string.Join(", ", probe.Copies.Select(c => c.Pack.Length > 0 ? c.Pack : "top folder").Distinct())}). Make another one anyway?",
                    "Already in your library", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            if (!Begin()) return;
            _create.IsEnabled = false;
            Library.SavePref("charter", n.Charter); Library.SavePref("makeSaveTo", saveTo);
            try
            {
                Log($"— {n.Artist} - {n.Title}");
                var folder = await SongMaker.Create(n, Log, _busy.Token);
                if (autoOpts != null)
                {
                    try { await AutoCharter.Run(folder, autoOpts, Log, _busy.Token); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e) { Log("Auto-chart failed: " + e.Message + " The song is set up; you can chart it by hand."); }
                }
                _ = Library.Reload();
                Refresh();
                _projects.SelectedItem = (_projects.ItemsSource as List<SongProject>)?.FirstOrDefault(p => p.Folder == folder);
                if (SongMaker.MoonscraperExe() != null) { SongMaker.Open(folder); Log("Opened in Moonscraper. Save with Ctrl+S as you go."); }
                else Log("Install Moonscraper (above), then use Open in Moonscraper on the right.");
            }
            catch (OperationCanceledException) { Log("Stopped."); }
            catch (Exception e) { Log("Couldn't create the song: " + e.Message); }
            finally { _busy = null; _create.IsEnabled = true; }
        }

        async Task AutoChart(SongProject p)
        {
            if (p.Status != "Not charted yet" && p.Status != "No chart file" &&
                MessageBox.Show($"{p.Title} already has notes ({p.Status}).\n\nReplace them with a new auto-chart? The current chart is kept as a backup (notes.chart.<date>.bak).", "Auto-chart", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            double hint = 0;
            if (_bpm.Text.Trim().Length > 0) double.TryParse(_bpm.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out hint);
            if (hint < 40 || hint > 300) hint = 0;
            if (!Begin()) return;
            try
            {
                Log($"— Auto-charting {p.Title}" + (hint > 0 ? $" at about {hint:0.#} BPM" : ""));
                await AutoCharter.Run(p.Folder, new AutoCharter.Options { Guitar = _autoGuitar.IsChecked == true, Bass = _autoBass.IsChecked == true, Drums = _autoDrums.IsChecked == true, BpmHint = hint }, Log, _busy.Token);
                Refresh();
                Log("Open it in Moonscraper to check and fix it.");
            }
            catch (OperationCanceledException) { Log("Stopped."); }
            catch (Exception e) { Log("Auto-chart failed: " + e.Message); }
            finally { _busy = null; }
        }

        async Task FindVideo(SongProject p)
        {
            if (!Begin()) return;
            try
            {
                Log($"— {p.Title}");
                Log(await Library.FindVideo(p.Folder, Log, _busy.Token) ? "Music video added." : "No music video added.");
            }
            catch (OperationCanceledException) { Log("Stopped."); }
            finally { _busy = null; }
        }

        void Log(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Dispatcher.BeginInvoke(() =>
            {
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
