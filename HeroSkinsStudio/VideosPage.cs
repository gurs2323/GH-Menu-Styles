using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>Every song with its background video: preview, line-up offset, replace / remove, YouTube search and
    /// download, and a batch fetcher for songs that have no video yet.</summary>
    sealed class VideosPage : UserControl, IPage
    {
        readonly ObservableCollection<Song> _songs = new();
        ICollectionView _view;
        readonly DataGrid _grid = new();
        readonly TextBox _filter = new() { Width = 260 };
        readonly CheckBox _onlyMissing = new() { Content = "Only songs without a video", Margin = new Thickness(14, 0, 0, 0) };
        readonly TextBlock _count = new() { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        readonly StackPanel _detail = new() { Margin = new Thickness(20, 16, 20, 30) };
        readonly MediaElement _player = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, IsMuted = true, Stretch = Stretch.Uniform };
        readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
        TextBlock _playerTime;
        readonly TextBox _log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 11.5 };
        Song _cur;
        CancellationTokenSource _busy;
        bool _loaded;

        // batch
        Border _batchPanel; TextBlock _batchStatus; Button _batchStart, _batchStop; ComboBox _batchLevel; CancellationTokenSource _batchCts;

        public VideosPage()
        {
            var root = new DockPanel();

            // top bar
            var bar = new DockPanel { Margin = new Thickness(24, 20, 24, 12) };
            var actions = Ui.Hz(Ui.Btn("Rescan songs", () => _ = Load()), Ui.Btn("Fetch missing videos…", ToggleBatch, primary: true));
            DockPanel.SetDock(actions, Dock.Right);
            bar.Children.Add(actions);
            _filter.TextChanged += (s, e) => _view?.Refresh();
            _onlyMissing.Checked += (s, e) => _view?.Refresh();
            _onlyMissing.Unchecked += (s, e) => _view?.Refresh();
            bar.Children.Add(Ui.Hz(new TextBlock { Text = "Song videos", Style = Ui.St("H1"), Margin = new Thickness(0, 0, 20, 0) },
                new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Ui.Res("Dim") }, _filter, _onlyMissing, _count));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            BuildBatchPanel();
            DockPanel.SetDock(_batchPanel, Dock.Top);
            root.Children.Add(_batchPanel);

            // grid + detail
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Video", Binding = new Binding(nameof(Song.HasVideoText)), Width = 54 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Artist", Binding = new Binding(nameof(Song.Artist)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Song", Binding = new Binding(nameof(Song.Name)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Length", Binding = new Binding(nameof(Song.LengthText)), Width = 60 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Starts at", Binding = new Binding(nameof(Song.OffsetText)), Width = 70 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Pack", Binding = new Binding(nameof(Song.Pack)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _grid.Margin = new Thickness(24, 0, 0, 20);
            _grid.SelectionChanged += (s, e) => Open(_grid.SelectedItem as Song);
            body.Children.Add(_grid);
            var detail = new Border { Background = Ui.Res("Panel"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1, 0, 0, 0), Margin = new Thickness(16, 0, 0, 0),
                Child = new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            Grid.SetColumn(detail, 1);
            body.Children.Add(detail);
            root.Children.Add(body);
            Content = root;

            _clock.Tick += (s, e) => UpdateClock();
            IsVisibleChanged += (s, e) => { if (!IsVisible) { _player.Pause(); _clock.Stop(); } };
            _player.MediaOpened += (s, e) => UpdateClock();
            _detail.Children.Add(Ui.Dim("Pick a song on the left."));
        }

        public void Shown()
        {
            if (!_loaded) { _loaded = true; _ = Load(); }
        }

        async Task Load()
        {
            _count.Text = "Scanning songs…";
            var progress = new Progress<int>(n => _count.Text = $"Scanning songs… {n}");
            List<Song> list;
            try { list = await Task.Run(() => VideoTools.ScanSongs(progress, CancellationToken.None)); }
            catch (Exception e) { _count.Text = "Couldn't scan: " + e.Message; return; }
            var keep = _cur?.Folder;
            _songs.Clear();
            foreach (var s in list) _songs.Add(s);
            _view = CollectionViewSource.GetDefaultView(_songs);
            _view.Filter = o =>
            {
                var s = (Song)o;
                if (_onlyMissing.IsChecked == true && s.VideoFile != null) return false;
                var f = _filter.Text.Trim();
                return f.Length == 0 || s.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || s.Artist.Contains(f, StringComparison.OrdinalIgnoreCase) || s.Pack.Contains(f, StringComparison.OrdinalIgnoreCase);
            };
            _grid.ItemsSource = _view;
            UpdateCount();
            if (keep != null) _grid.SelectedItem = _songs.FirstOrDefault(s => s.Folder == keep);
            if (_songs.Count == 0) _count.Text = "No songs found in the folders Clone Hero is set to scan.";
        }

        void UpdateCount() => _count.Text = $"{_songs.Count(s => s.VideoFile != null)} of {_songs.Count} songs have a video";

        void Log(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Dispatcher.BeginInvoke(() =>
            {
                // yt-dlp progress lines replace the previous one
                if (line.StartsWith("[download]") && _log.LineCount > 0)
                {
                    var lines = _log.Text.TrimEnd('\n').Split('\n').ToList();
                    if (lines.Count > 0 && lines[^1].StartsWith("[download]")) lines[^1] = line; else lines.Add(line);
                    _log.Text = string.Join("\n", lines.TakeLast(200)) + "\n";
                }
                else _log.AppendText(line + "\n");
                _log.ScrollToEnd();
            });
        }

        // ---- detail pane ---------------------------------------------------------------------------------------

        void StopPlayer() { _player.Stop(); _player.Close(); _player.Source = null; _clock.Stop(); }

        void Open(Song s)
        {
            if (s == _cur && s != null) return;
            StopPlayer();
            _cur = s;
            _detail.Children.Clear();
            if (s == null) { _detail.Children.Add(Ui.Dim("Pick a song on the left.")); return; }
            void A(UIElement e) => _detail.Children.Add(e);

            // header
            var art = new Image { Source = s.AlbumArt != null ? Ui.LoadImage(s.AlbumArt, 160) : null, Width = 84, Height = 84, Margin = new Thickness(0, 0, 14, 0) };
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = s.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 });
            names.Children.Add(new TextBlock { Text = s.Artist + (s.Year != "" ? $"  ·  {s.Year}" : ""), Foreground = Ui.Res("Dim") });
            names.Children.Add(new TextBlock { Text = s.Pack, Style = Ui.St("DimText") });
            A(Ui.Hz(art, names));

            // player
            A(Ui.H2("Background video"));
            if (s.VideoFile != null)
            {
                A(new Border { Background = Brushes.Black, Height = 252, CornerRadius = new CornerRadius(4), Child = _player });
                _player.Source = new Uri(s.VideoFile);
                _player.Play(); _player.Pause();
                _playerTime = new TextBlock { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                A(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = {
                    Ui.Btn("Play", () => { _player.Play(); _clock.Start(); }),
                    Ui.Btn("Pause", () => { _player.Pause(); _clock.Stop(); UpdateClock(); }),
                    Ui.Btn("Jump to song start", () => { _player.Position = TimeSpan.FromMilliseconds(Math.Max(0, s.VideoStartMs)); _player.Play(); _clock.Start(); }),
                    _playerTime } });
                A(Ui.Dim($"{Path.GetFileName(s.VideoFile)} · {new FileInfo(s.VideoFile).Length / 1048576.0:0.0} MB" + (s.YouTubeId != null ? " · from YouTube" : "")));

                // offset
                A(Ui.H2("Line-up with the song"));
                var off = new TextBox { Text = (Math.Round(s.VideoStartMs / 1000.0, 2) + 0.0).ToString("0.00", CultureInfo.InvariantCulture), Width = 80 };
                A(Ui.Hz(new TextBlock { Text = "The song starts", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, off,
                    new TextBlock { Text = "seconds into the video", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) },
                    Ui.Btn("Save", () =>
                    {
                        if (!double.TryParse(off.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)) { Log("Type the offset as a number of seconds, e.g. 3.25"); return; }
                        s.WriteIni("video_start_time", ((int)Math.Round(sec * 1000)).ToString(CultureInfo.InvariantCulture)); s.ReadIni(); s.Changed();
                        Log($"Saved: the song starts {sec:0.00} s into the video.");
                    })));
                A(Ui.Dim("Negative = the video starts after the song has begun. Use the current video position:"));
                A(Ui.Hz(Ui.Btn("Set from player position", () => off.Text = (_player.Position.TotalMilliseconds / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)),
                    Ui.Btn("Line up automatically", () => RunBusy(async ct => { var r = await VideoTools.Sync(s, Log, ct); if (r.HasValue) off.Text = (r.Value / 1000.0).ToString("0.00", CultureInfo.InvariantCulture); else off.Text = "0.00"; }))));
                A(new WrapPanel { Margin = new Thickness(0, 14, 0, 0), ItemHeight = 34, Children = {
                    Ui.Btn("Remove video", () =>
                    {
                        if (MessageBox.Show("Move this song's video to the Recycle Bin? The song goes back to the random GH Live backgrounds.", "Remove video", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                        StopPlayer(); VideoTools.Remove(s); Reopen();
                    }),
                    Ui.Btn("Use a video file…", () => PickFile(s)),
                    Ui.Btn("Zoom to fill screen", () => RunBusy(async ct => { StopPlayer(); await VideoTools.Fill(s, Log, ct); var keep = _log.Text; Reopen(); _log.Text = keep; })),
                    Ui.Btn("Open folder", () => System.Diagnostics.Process.Start("explorer.exe", s.Folder)),
                    s.YouTubeId != null ? Ui.Btn("Open on YouTube", () => OpenUrl("https://www.youtube.com/watch?v=" + s.YouTubeId)) : new FrameworkElement() } });
            }
            else
            {
                A(Ui.Dim("No video: this song plays over the random GH Live crowd backgrounds."));
                A(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = {
                    Ui.Btn("Use a video file…", () => PickFile(s)), Ui.Btn("Open folder", () => System.Diagnostics.Process.Start("explorer.exe", s.Folder)) } });
            }

            // YouTube
            A(Ui.H2(s.VideoFile != null ? "Replace from YouTube" : "Find on YouTube"));
            var q = new TextBox { Text = VideoTools.DefaultQuery(s) };
            var results = new StackPanel();
            Button go = null;
            go = Ui.Btn("Search", () => RunBusy(async ct =>
            {
                results.Children.Clear();
                results.Children.Add(Ui.Dim("Searching…"));
                var list = await VideoTools.Search(q.Text, 8, s, ct);
                results.Children.Clear();
                if (list.Count == 0) results.Children.Add(Ui.Dim("Nothing found."));
                foreach (var r in list.OrderByDescending(r => r.Score)) results.Children.Add(ResultCard(s, r));
            }));
            var qRow = new DockPanel();
            DockPanel.SetDock(go, Dock.Right); go.Margin = new Thickness(8, 0, 0, 0);
            qRow.Children.Add(go); qRow.Children.Add(q);
            A(qRow);
            A(results);
            var link = new TextBox();
            var linkRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var dl = Ui.Btn("Download", () =>
            {
                var m = Regex.Match(link.Text, @"(?:v=|youtu\.be/|shorts/|embed/)([A-Za-z0-9_-]{11})");
                var id = m.Success ? m.Groups[1].Value : Regex.IsMatch(link.Text.Trim(), "^[A-Za-z0-9_-]{11}$") ? link.Text.Trim() : null;
                if (id == null) { Log("That doesn't look like a YouTube link."); return; }
                DownloadAndSync(s, id);
            });
            DockPanel.SetDock(dl, Dock.Right); dl.Margin = new Thickness(8, 0, 0, 0);
            linkRow.Children.Add(dl); linkRow.Children.Add(link);
            A(Ui.Row("Or paste a YouTube link", linkRow));

            A(Ui.H2("Activity"));
            _log.Clear();
            A(_log);
            A(Ui.Hz(Ui.Btn("Stop", () => _busy?.Cancel())));
        }

        void Reopen() { var s = _cur; _cur = null; Open(s); UpdateCount(); }

        void UpdateClock()
        {
            if (_playerTime == null) return;
            var d = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan : TimeSpan.Zero;
            _playerTime.Text = $"{_player.Position:m\\:ss\\.f} / {d:m\\:ss}";
        }

        FrameworkElement ResultCard(Song s, SearchResult r)
        {
            var card = new Border { Background = Ui.Res("Panel2"), CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Margin = new Thickness(0, 8, 0, 0) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var thumb = new Image { Source = Ui.LoadUrl(r.Thumb, 256), Width = 120, Height = 68, Stretch = Stretch.UniformToFill, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Watch on YouTube" };
            thumb.MouseLeftButtonUp += (o, e) => OpenUrl(r.Url);
            g.Children.Add(thumb);
            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = r.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = r.Info + $" (song {s.LengthText})", Style = Ui.St("DimText") });
            var pillColor = r.Confidence == "Strong" ? Color.FromRgb(31, 111, 58) : r.Confidence == "Likely" ? Color.FromRgb(122, 101, 18) : Color.FromRgb(111, 31, 31);
            info.Children.Add(Ui.Hz(new Border { Background = new SolidColorBrush(pillColor), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 4, 8, 0), Child = new TextBlock { Text = r.Confidence + " match", FontSize = 11 } },
                new Button { Content = "Use this video", Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 3, 10, 3) }.Also(b => b.Click += (o, e) => DownloadAndSync(s, r.Id))));
            Grid.SetColumn(info, 1);
            g.Children.Add(info);
            card.Child = g;
            return card;
        }

        void DownloadAndSync(Song s, string id) => RunBusy(async ct =>
        {
            StopPlayer();
            Log($"Downloading https://www.youtube.com/watch?v={id} …");
            if (!await VideoTools.Download(s, id, Log, ct)) { Log("The download failed. Try again in a moment, or pick another video."); return; }
            Log("Downloaded.");
            await VideoTools.Fill(s, Log, ct);
            await VideoTools.Sync(s, Log, ct);
            var keep = _log.Text;
            Reopen();
            _log.Text = keep; _log.ScrollToEnd();
        });

        void PickFile(Song s)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Videos|*.mp4;*.webm;*.mkv;*.avi;*.mov", Title = "Choose a background video for " + s.Name };
            if (dlg.ShowDialog() != true) return;
            StopPlayer();
            VideoTools.UseLocalFile(s, dlg.FileName);
            RunBusy(async ct => { await VideoTools.Fill(s, Log, ct); await VideoTools.Sync(s, Log, ct); Reopen(); });
        }

        async void RunBusy(Func<CancellationToken, Task> work)
        {
            if (_busy != null) { Log("Still working on the last step. Press Stop to cancel it."); return; }
            if (!VideoTools.ToolsPresent(out var missing)) { Log($"{missing} is missing. Open the Setup page to get it."); return; }
            _busy = new CancellationTokenSource();
            try { await work(_busy.Token); }
            catch (OperationCanceledException) { Log("Stopped."); }
            catch (Exception e) { Log("Error: " + e.Message); }
            finally { _busy = null; UpdateCount(); }
        }

        static void OpenUrl(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

        // ---- batch fetcher -------------------------------------------------------------------------------------

        void BuildBatchPanel()
        {
            _batchLevel = new ComboBox { ItemsSource = new[] { "Strong matches only", "Strong and likely matches" }, SelectedIndex = 0, Width = 210 };
            _batchStatus = new TextBlock { Style = Ui.St("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 700 };
            _batchStart = Ui.Btn("Start", () => _ = RunBatch(), primary: true);
            _batchStop = Ui.Btn("Stop", () => _batchCts?.Cancel()); _batchStop.IsEnabled = false;
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = "Fetch missing videos", FontWeight = FontWeights.SemiBold });
            p.Children.Add(Ui.Dim("Searches YouTube for each song without a video, downloads the best official music video (720p, no sound) into the song's folder, zooms 4:3 videos to fill the screen and lines it up. Songs with no good match keep the random GH Live backgrounds."));
            p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { _batchLevel, new FrameworkElement { Width = 10 }, _batchStart, _batchStop, _batchStatus } });
            _batchPanel = new Border { Background = Ui.Res("Panel2"), Padding = new Thickness(16), Margin = new Thickness(24, 0, 24, 14), CornerRadius = new CornerRadius(6), Visibility = Visibility.Collapsed, Child = p };
        }

        void ToggleBatch() => _batchPanel.Visibility = _batchPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        async Task RunBatch()
        {
            if (!VideoTools.ToolsPresent(out var missing)) { _batchStatus.Text = $"{missing} is missing. Open the Setup page to get it."; return; }
            var todo = _songs.Where(s => s.VideoFile == null).ToList();
            if (todo.Count == 0) { _batchStatus.Text = "Every song already has a video."; return; }
            bool likely = _batchLevel.SelectedIndex == 1;
            _batchCts = new CancellationTokenSource(); var ct = _batchCts.Token;
            _batchStart.IsEnabled = false; _batchStop.IsEnabled = true;
            int done = 0, got = 0, skipped = 0, failed = 0;
            void Status(string extra = "") => Dispatcher.BeginInvoke(() => _batchStatus.Text = $"{done} of {todo.Count} checked · {got} downloaded · {skipped} no good match · {failed} failed {extra}");
            Status();
            var queue = new Queue<Song>(todo);
            async Task Worker()
            {
                while (true)
                {
                    Song s;
                    lock (queue) { if (queue.Count == 0 || ct.IsCancellationRequested) return; s = queue.Dequeue(); }
                    try
                    {
                        var res = await VideoTools.Search(VideoTools.DefaultQuery(s), 5, s, ct);
                        var best = res.OrderByDescending(r => r.Score).FirstOrDefault();
                        if (best == null || !(best.Confidence == "Strong" || (likely && best.Confidence == "Likely"))) Interlocked.Increment(ref skipped);
                        else if (await VideoTools.Download(s, best.Id, null, ct)) { Interlocked.Increment(ref got); await VideoTools.Fill(s, null, ct); await VideoTools.Sync(s, null, ct); }
                        else Interlocked.Increment(ref failed);
                    }
                    catch (OperationCanceledException) { return; }
                    catch { Interlocked.Increment(ref failed); }
                    Interlocked.Increment(ref done);
                    Status($"· now: {s.Artist} - {s.Name}");
                }
            }
            try { await Task.WhenAll(Worker(), Worker()); } catch { }
            _batchStart.IsEnabled = true; _batchStop.IsEnabled = false;
            Status(ct.IsCancellationRequested ? "· stopped" : "· finished");
            _view?.Refresh(); UpdateCount();
            _batchCts = null;
        }
    }

    static class Ext
    {
        public static T Also<T>(this T t, Action<T> a) { a(t); return t; }
    }
}
