using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    public partial class MainWindow : Window
    {
        StylesPage _styles; GameplayPage _gameplay; SettingsPage _settings; VideosPage _videos; GetSongsPage _getSongs; PhoneLinkPage _phone; MakeSongsPage _make; SetupPage _setup;

        public MainWindow()
        {
            InitializeComponent();
            Setup.MoveFromOldName();
            // opened by the game (the mod starts Studio with "--background"): stay out of the way
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--background") >= 0) { WindowState = WindowState.Minimized; ShowActivated = false; }
            WhilePlaying.WriteNote();
            // after Setup installs something, the other pages load again
            Setup.Changed += () => Dispatcher.BeginInvoke(() =>
            {
                _styles = null; _gameplay = null; _settings = null; _videos = null; _getSongs = null; _make = null;
                _ = Library.Reload();
            });
            // "--page videos|settings|gameplay|getsongs|make|phone|setup" opens that page first
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--page");
            var start = i >= 0 && i + 1 < args.Length ? args[i + 1] : "";
            var nav = start == "videos" ? NavVideos : start == "settings" ? NavSettings : start == "gameplay" ? NavGameplay : start == "getsongs" ? NavGetSongs : start == "phone" ? NavPhone : start == "make" ? NavMake
                : start == "setup" || (start == "" && !Setup.Ready) ? NavSetup : NavStyles;   // a new PC starts on Setup
            if (nav.IsChecked == true) Show(nav); else nav.IsChecked = true;

            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (s, e) => UpdateGameState();
            t.Start();
            UpdateGameState();
            PhoneLinkPage.AutoStart();
            Closed += (s, e) => { WhilePlaying.Tick(closing: true); if (PhoneServer.Running) PhoneServer.Stop().Wait(3000); };
        }

        void UpdateGameState()
        {
            bool running = Setup.GameRunning;
            WhilePlaying.Tick();
            GameState.Text = running
                ? "Clone Hero is running: styles and settings update in the game as you save."
                : "Clone Hero is not running. Changes apply the next time it starts.";
        }

        void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (Page != null) Show(sender);
        }

        void Show(object nav)
        {
            if (nav == NavStyles) Page.Content = _styles ??= new StylesPage();
            else if (nav == NavGameplay) Page.Content = _gameplay ??= new GameplayPage();
            else if (nav == NavSettings) Page.Content = _settings ??= new SettingsPage();
            else if (nav == NavVideos) Page.Content = _videos ??= new VideosPage();
            else if (nav == NavGetSongs) Page.Content = _getSongs ??= new GetSongsPage();
            else if (nav == NavMake) Page.Content = _make ??= new MakeSongsPage();
            else if (nav == NavSetup) Page.Content = _setup ??= new SetupPage();
            else if (nav == NavPhone) Page.Content = _phone ??= new PhoneLinkPage();
            if (Page.Content is IPage p) p.Shown();
        }
    }

    interface IPage { void Shown(); }
}
