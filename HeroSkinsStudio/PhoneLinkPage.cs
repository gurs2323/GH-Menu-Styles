using System.Collections.Generic;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeroSkinsStudio
{
    /// <summary>"Phone": turns on the phone companion and shows its QR code. Anyone on the same Wi-Fi who scans it
    /// can search for songs on their phone and add them to the game; their requests and progress show here.</summary>
    sealed class PhoneLinkPage : UserControl, IPage
    {
        readonly Image _qr = new() { Width = 300, Height = 300, Stretch = Stretch.Uniform };
        readonly Border _qrFrame;
        readonly TextBlock _state = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        readonly TextBox _url = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, Width = 380, HorizontalAlignment = HorizontalAlignment.Left };
        readonly Button _toggle, _newKey, _copy;
        readonly CheckBox _auto = new() { Content = "Turn on when Studio opens", Margin = new Thickness(0, 12, 0, 0) };
        readonly DataGrid _jobs = new() { IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column, MinHeight = 160 };
        readonly TextBox _log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 11.5 };
        readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(700) };
        bool _jobsDirty;

        public PhoneLinkPage()
        {
            var grid = new Grid { Margin = new Thickness(24, 20, 24, 20) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // left: QR and controls
            var left = new StackPanel { Width = 420, Margin = new Thickness(0, 0, 28, 0) };
            left.Children.Add(Ui.H1("Phone"));
            left.Children.Add(new TextBlock { Text = "Let people add songs from their phones: they scan this code with the camera, search for a song and tap Add. Phones must be on the same Wi-Fi as this PC.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("Dim"), Margin = new Thickness(0, 6, 0, 16) });
            left.Children.Add(_state);
            _qrFrame = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, Child = _qr, Visibility = Visibility.Collapsed };
            left.Children.Add(_qrFrame);
            left.Children.Add(new FrameworkElement { Height = 12 });
            _copy = Ui.Btn("Copy", () => { try { Clipboard.SetText(_url.Text); } catch { } });
            _copy.Margin = new Thickness(8, 0, 0, 0);
            left.Children.Add(Ui.Hz(_url, _copy));
            _toggle = Ui.Btn("Turn on", Toggle, primary: true);
            _newKey = Ui.Btn("New QR code", NewKey);
            _newKey.Margin = new Thickness(8, 0, 0, 0);
            _newKey.ToolTip = "Makes a new code. Phones that scanned the old one can no longer add songs.";
            var buttons = Ui.Hz(_toggle, _newKey); buttons.Margin = new Thickness(0, 12, 0, 0);
            left.Children.Add(buttons);
            left.Children.Add(_auto);
            left.Children.Add(Ui.Dim("Songs go where Get songs saves them, with the group the person picks. A music video is looked for when the chart has none. Studio can be minimized, but must stay open."));
            left.Children.Add(Ui.Dim("The first time, Windows may ask whether Studio can use the network: allow it on private networks."));
            foreach (var t in left.Children.OfType<TextBlock>().Where(t => t.Style == Ui.St("DimText"))) { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 10, 0, 0); }
            grid.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            // right: requests and activity
            var right = new DockPanel();
            var h = Ui.H2("Requests from phones"); DockPanel.SetDock(h, Dock.Top); right.Children.Add(h);
            var logPanel = new StackPanel();
            logPanel.Children.Add(Ui.H2("Activity"));
            logPanel.Children.Add(_log);
            DockPanel.SetDock(logPanel, Dock.Bottom); right.Children.Add(logPanel);
            _jobs.Columns.Add(new DataGridTextColumn { Header = "Time", Binding = new Binding("When") { StringFormat = "HH:mm" }, Width = 50 });
            _jobs.Columns.Add(new DataGridTextColumn { Header = "Song", Binding = new Binding(nameof(PhoneJob.Title)), Width = new DataGridLength(1.4, DataGridLengthUnitType.Star) });
            _jobs.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding(nameof(PhoneJob.Group)), Width = new DataGridLength(0.6, DataGridLengthUnitType.Star) });
            _jobs.Columns.Add(new DataGridTextColumn { Header = "From", Binding = new Binding(nameof(PhoneJob.From)), Width = new DataGridLength(0.5, DataGridLengthUnitType.Star) });
            _jobs.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding(nameof(PhoneJob.Message)), Width = new DataGridLength(1.6, DataGridLengthUnitType.Star) });
            right.Children.Add(_jobs);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            Content = grid;

            _auto.IsChecked = Library.Prefs().GetValueOrDefault("phoneAuto") == "1";
            _auto.Checked += (s, e) => Library.SavePref("phoneAuto", "1");
            _auto.Unchecked += (s, e) => Library.SavePref("phoneAuto", "0");
            PhoneServer.Log += line => Dispatcher.BeginInvoke(() => { _log.AppendText(line + "\n"); _log.ScrollToEnd(); });
            PhoneServer.JobsChanged += () => _jobsDirty = true;
            _refresh.Tick += (s, e) => { if (_jobsDirty) { _jobsDirty = false; _jobs.ItemsSource = PhoneServer.Jobs.OrderByDescending(j => j.Id).ToList(); } };
            _refresh.Start();
            UpdateState();
        }

        public void Shown() => UpdateState();

        /// <summary>Starts the phone link at Studio start-up when the user asked for that.</summary>
        public static async void AutoStart()
        {
            if (Library.Prefs().GetValueOrDefault("phoneAuto") != "1") return;
            try { await PhoneServer.Start(); } catch { }
        }

        async void Toggle()
        {
            _toggle.IsEnabled = false;
            try
            {
                if (PhoneServer.Running) await PhoneServer.Stop();
                else await PhoneServer.Start();
            }
            catch (Exception e) { _state.Text = "Couldn't turn it on: " + e.Message; _state.Foreground = Brushes.IndianRed; _toggle.IsEnabled = true; return; }
            _toggle.IsEnabled = true;
            UpdateState();
        }

        async void NewKey()
        {
            bool was = PhoneServer.Running;
            if (was) await PhoneServer.Stop();
            PhoneServer.NewKey();
            if (was) { try { await PhoneServer.Start(); } catch (Exception e) { _state.Text = "Couldn't turn it back on: " + e.Message; } }
            UpdateState();
        }

        void UpdateState()
        {
            bool on = PhoneServer.Running;
            _toggle.Content = on ? "Turn off" : "Turn on";
            _newKey.IsEnabled = on;
            _copy.IsEnabled = on;
            _state.Foreground = on ? Brushes.MediumSeaGreen : Ui.Res("Dim");
            if (!on)
            {
                _state.Text = "Off. Turn it on to show the QR code.";
                _qrFrame.Visibility = Visibility.Collapsed;
                _url.Text = "";
                return;
            }
            _state.Text = PhoneServer.Address == "127.0.0.1"
                ? "On, but this PC doesn't seem to be on a network, so phones can't reach it."
                : "On. Scan with a phone's camera:";
            _qr.Source = QrCode.Encode(PhoneServer.Url).ToImage(8);
            RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);
            _qrFrame.Visibility = Visibility.Visible;
            _url.Text = PhoneServer.Url;
            _jobsDirty = true;
        }
    }
}
