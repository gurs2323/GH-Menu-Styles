using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>Getting started: shows what is ready and what isn't, and one button that installs the rest.</summary>
    sealed class SetupPage : UserControl, IPage
    {
        readonly StackPanel _steps = new();
        readonly TextBlock _headline = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14), Foreground = Ui.Res("Dim") };
        readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        readonly ProgressBar _bar = new() { Height = 6, Maximum = 100, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        readonly Button _go, _stop;
        readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(3) };
        CancellationTokenSource _busy;
        string _last;

        public SetupPage()
        {
            _go = Ui.Btn("Set everything up", () => _ = Run((l, ct) => Setup.InstallMissing(l, ct)), primary: true);
            _go.FontSize = 15; _go.Padding = new Thickness(22, 10, 22, 10);
            _stop = Ui.Btn("Stop", () => _busy?.Cancel()); _stop.Margin = new Thickness(10, 0, 0, 0); _stop.Visibility = Visibility.Collapsed;
            var body = new StackPanel { Margin = new Thickness(28, 22, 28, 30), Width = 860, HorizontalAlignment = HorizontalAlignment.Left };
            body.Children.Add(Ui.H1("Setup"));
            body.Children.Add(_headline);
            body.Children.Add(Ui.Hz(_go, _stop));
            body.Children.Add(_bar);
            body.Children.Add(_status);
            body.Children.Add(_steps);
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _poll.Tick += (s, e) => { if (_busy == null) Refresh(); };
            Loaded += (s, e) => _poll.Start();
            Unloaded += (s, e) => _poll.Stop();
        }

        public void Shown() { _last = null; Refresh(); }

        void Refresh()
        {
            bool game = Setup.GameFound, loader = game && Setup.LoaderInstalled, mod = game && Setup.ModInstalled, old = mod && Setup.ModOutdated,
                 tools = Setup.ToolsInstalled, started = game && Setup.StartedOnce, larp = game && Setup.GhlarpInstalled, themes = larp && Setup.ThemesInstalled;
            var songs = Paths.SongRoots();
            // rebuild only when something changed, so buttons don't flicker
            var now = string.Join("|", Paths.Game, game, loader, mod, old, tools, started, larp, themes, string.Join(";", songs), _busy != null);
            if (now == _last) return;
            _last = now;

            bool all = game && loader && mod && !old && tools && larp && themes;
            _headline.Text = !game ? "First, show Studio where Clone Hero is."
                : !all ? "One click gets the rest ready. Anything you already have, such as GHLarp, is kept: Studio only adds what is missing. The downloads come from each tool's official page."
                : !started ? "Almost done: start Clone Hero once so the mod can finish installing."
                : "Everything is ready. Press F6 and F7 in Clone Hero to switch styles.";
            _go.Content = old && loader && tools && larp && themes ? "Update the mod" : "Set everything up";
            _go.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
            _go.IsEnabled = game && _busy == null;

            _steps.Children.Clear();
            _steps.Children.Add(new Border { Height = 12 });
            Step(game, "Clone Hero", game ? Paths.Game : "Not found. Pick the folder that has \"Clone Hero.exe\" in it. If you don't have the game yet, get it from clonehero.net.",
                Ui.Btn(game ? "Change…" : "Pick the folder…", PickGame, primary: !game), game ? null : Ui.Btn("Get Clone Hero", () => Open(Setup.GamePage)));
            Step(loader, "Mod loader (BepInEx)", loader ? "Installed." : "Lets Clone Hero run mods. 33 MB download.");
            Step(mod && !old, "The Hero Skins mod", !mod ? "Included in Studio, nothing to download." : old ? "Installed, but this Studio has a different version." : "Installed.");
            Step(tools, "Music and video tools (yt-dlp, ffmpeg)", tools ? "Installed. If YouTube searches or downloads stop working, update yt-dlp." : "For music videos and making songs. About 140 MB download.",
                tools ? Ui.Btn("Update yt-dlp", () => _ = Run((l, ct) => Setup.UpdateYtDlp(l, ct))) : null);
            Step(larp && themes, "Highway and gameplay HUD (GHLarp)", larp && themes ? "Installed. Each menu style gets its matching highway and HUD." : larp ? "GHLarp is installed. The Rock Band 4 and Guitar Hero Live themes still need drawing, which takes a few seconds."
                : "A separate mod by arceuss, from its own GitHub page. Studio then draws the Rock Band 4 and Guitar Hero Live themes for it. About 80 MB download.",
                Ui.Btn("About GHLarp", () => Open(Setup.GhlarpPage)));
            Step(started, "First start", started ? "Done." : "The first start takes a few minutes while the mod loader prepares the game. Let it finish: the window may look frozen.",
                loader && mod && !started ? Ui.Btn("Start Clone Hero", StartGame, primary: all) : null);
            Step(songs.Count > 0, "Song folder", songs.Count > 0 ? string.Join("\n", songs) : "Set everything up makes one for you. Already have songs? Add their folder in Clone Hero, under Settings.");
        }

        void Step(bool done, string title, string text, params Button[] buttons)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = done ? "\u2713" : "\u25CB", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = done ? Brushes.MediumSeaGreen : Ui.Res("Dim"), VerticalAlignment = VerticalAlignment.Center, ToolTip = done ? "Ready" : "Not ready yet" });
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            t.Children.Add(new TextBlock { Text = text, Style = Ui.St("DimText"), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(t, 1); g.Children.Add(t);
            var b = Ui.Hz(); b.VerticalAlignment = VerticalAlignment.Center;
            foreach (var x in (buttons ?? Array.Empty<Button>()).Where(x => x != null)) { x.Margin = new Thickness(10, 0, 0, 0); x.IsEnabled = _busy == null; b.Children.Add(x); }
            Grid.SetColumn(b, 2); g.Children.Add(b);
            _steps.Children.Add(new Border { Background = Ui.Res("Panel2"), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8), Child = g });
        }

        async Task Run(Func<Action<string>, CancellationToken, Task> work)
        {
            if (_busy != null) return;
            _busy = new CancellationTokenSource();
            _stop.Visibility = Visibility.Visible; _status.Text = ""; _last = null; Refresh();
            void Log(string l) => Dispatcher.BeginInvoke(() =>
            {
                if (l.StartsWith("[download]")) { _bar.Visibility = Visibility.Visible; if (int.TryParse(l[10..].Trim().TrimEnd('%'), out var p)) _bar.Value = p; }
                else { _bar.Value = 0; _bar.Visibility = Visibility.Collapsed; _status.Text = l; }
            });
            string end;
            try { await work(Log, _busy.Token); end = "Done."; }
            catch (OperationCanceledException) when (_busy.IsCancellationRequested) { end = "Stopped. Click the button again to carry on."; }
            catch (System.Net.Http.HttpRequestException) { end = "Couldn't reach the download page. Check the internet connection and try again."; }
            catch (Exception e) { end = e.Message; }
            _busy.Dispose(); _busy = null;
            _ = Dispatcher.BeginInvoke(() => { _bar.Visibility = Visibility.Collapsed; _status.Text = end; });
            _stop.Visibility = Visibility.Collapsed; _last = null; Refresh();
        }

        void PickGame()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick Clone Hero.exe", Filter = "Clone Hero|Clone Hero.exe" };
            if (dlg.ShowDialog() != true) return;
            Paths.SetGame(Path.GetDirectoryName(dlg.FileName));
            Setup.RaiseChanged(); _last = null; Refresh();
        }

        void StartGame()
        {
            try { Setup.StartGame(); _status.Text = "Clone Hero is starting. The first time takes a few minutes."; }
            catch (Exception e) { _status.Text = "Couldn't start Clone Hero: " + e.Message; }
        }

        static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }
}