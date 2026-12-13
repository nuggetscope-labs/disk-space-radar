using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DiskRadar
{
    /// <summary>Settings for the widget: placement, what it shows, drive rings and colours, warnings, start-up and Windows Security.</summary>
    public sealed class SettingsWindow : Window
    {
        private readonly TrayApp _app;
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(28, 22, 28, 28) };
        private TextBlock _defState;
        private Button _defButton;

        private Settings S { get { return _app.Settings; } }

        public SettingsWindow(TrayApp app)
        {
            _app = app;
            Title = "Disk Space Radar settings";
            Width = 580; Height = Math.Min(780, SystemParameters.WorkArea.Height * 0.94); MinWidth = 480; MinHeight = 420;
            Theme.ApplyChrome(this);
            Foreground = Theme.Text;
            FontFamily = Theme.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Build();
            Loaded += (s, e) => RefreshDefender();
        }

        private void Changed()
        {
            _app.SettingsChanged();
        }

        private void Build()
        {
            _body.Children.Clear();
            _body.Children.Add(T("Settings", 22, Theme.Text, true));
            _body.Children.Add(Muted("Changes apply right away."));

            // ---- widget placement
            Heading("Widget");
            var modes = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
            AddMode(modes, "In the taskbar", Settings.ModeTaskbar);
            AddMode(modes, "Floating", Settings.ModeFloating);
            AddMode(modes, "Hidden", Settings.ModeOff);
            _body.Children.Add(modes);
            _body.Children.Add(Muted("Floating, it starts just above the clock; drag it anywhere on the desktop."));

            _body.Children.Add(Sub("Place in the taskbar"));
            var ends = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
            AddChoice(ends, "Right, next to the tray icons", S.TaskbarAnchor == Settings.AnchorRight, () => { S.TaskbarAnchor = Settings.AnchorRight; S.TaskbarOffset = 0; });
            AddChoice(ends, "Left end of the taskbar", S.TaskbarAnchor == Settings.AnchorLeft, () => { S.TaskbarAnchor = Settings.AnchorLeft; S.TaskbarOffset = 0; });
            _body.Children.Add(ends);
            _body.Children.Add(Muted(Settings.TaskbarCentred
                ? "Your taskbar icons are centred, so either end has free space. Drag the widget sideways to fine-tune where it sits."
                : "Your taskbar icons are on the left, so the widget stays next to the tray icons until you centre them (Windows Settings > Personalisation > Taskbar > Taskbar behaviours). Drag it sideways to fine-tune where it sits."));
            var reset = new Button { Content = "Reset position", Style = Theme.S("Subtle"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            reset.Click += (s, e) => { S.TaskbarOffset = 0; S.FloatX = int.MinValue; S.FloatY = int.MinValue; Changed(); };
            _body.Children.Add(reset);

            _body.Children.Add(Sub("Text size"));
            var sizes = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            AddChoice(sizes, "Small", S.TextSize == Settings.TextSmall, () => S.TextSize = Settings.TextSmall);
            AddChoice(sizes, "Medium", S.TextSize == Settings.TextMedium, () => S.TextSize = Settings.TextMedium);
            AddChoice(sizes, "Large", S.TextSize == Settings.TextLarge, () => S.TextSize = Settings.TextLarge);
            _body.Children.Add(sizes);

            // ---- what it shows
            Heading("Show on the widget");
            Toggle("RAM", S.ShowRam, v => S.ShowRam = v);
            Toggle("Processor (CPU)", S.ShowCpu, v => S.ShowCpu = v);
            bool hasTemp = !double.IsNaN(_app.Metrics.TempC);
            var temp = Toggle(hasTemp ? "Temperature" : "Temperature (no readable sensor on this PC)", S.ShowTemp, v => S.ShowTemp = v);
            temp.IsEnabled = hasTemp;
            Toggle("Download speed", S.ShowNet, v => S.ShowNet = v);

            // ---- rings
            Heading("Drive ring");
            _body.Children.Add(Muted("The widget's border is split in two. Each half fills from the top middle (empty) to the bottom middle (full), showing used space. Only drives inside this computer count; external and cloud drives are left out."));
            Toggle("Show the drive ring", S.ShowRing, v => S.ShowRing = v);
            var drives = _app.Metrics.Drives;
            var sys = drives.FirstOrDefault(x => x.Letter == Metrics.SystemLetter);
            var others = drives.Where(x => x.Letter != Metrics.SystemLetter).ToList();
            string sysText = (others.Count > 0 ? "Right half:  " : "Whole ring:  ") + Metrics.SystemLetter + ":  (Windows)" +
                             (sys == null ? "" : "  ·  " + Math.Round(sys.UsedPct) + "% used");
            _body.Children.Add(ColorRow(sysText, () => S.ColorSystem, v => S.ColorSystem = v));
            if (others.Count > 0)
            {
                long tot = others.Sum(x => x.Total), free = others.Sum(x => x.Free);
                string otherText = "Left half:  " + string.Join(" + ", others.Select(x => x.Letter + ":")) +
                                   "  ·  " + Math.Round(tot > 0 ? 100.0 * (tot - free) / tot : 0) + "% used";
                _body.Children.Add(ColorRow(otherText, () => S.ColorOther, v => S.ColorOther = v));
            }
            else _body.Children.Add(Muted("This computer has one internal drive, so it uses the whole ring."));

            // ---- warnings
            Heading("Warnings");
            _body.Children.Add(Muted("A ring (and the drive's bar) changes colour when a drive gets full."));
            _body.Children.Add(Stepper("Turn amber at", () => S.WarnAt, v => { S.WarnAt = Math.Max(50, Math.Min(S.CritAt - 1, v)); }));
            _body.Children.Add(Stepper("Turn red at", () => S.CritAt, v => { S.CritAt = Math.Max(S.WarnAt + 1, Math.Min(99, v)); }));

            // ---- general
            Heading("General");
            Toggle("Start with Windows (widget only)", Settings.StartWithWindows, v => Settings.StartWithWindows = v, false);
            Toggle("Warn me when a drive is almost full (past the red level)", S.AlertFull, v => S.AlertFull = v);

            // ---- Windows Security
            Heading("Windows Security");
            _body.Children.Add(Muted("Real-time protection guards your PC against viruses. Only turn it off briefly, for example when it blocks a trusted file. Windows asks for administrator approval, and it may switch protection back on by itself."));
            var defRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            defRow.ColumnDefinitions.Add(new ColumnDefinition());
            defRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _defState = T("Real-time protection: checking…", 13, Theme.Text, false);
            _defState.VerticalAlignment = VerticalAlignment.Center;
            defRow.Children.Add(_defState);
            _defButton = new Button { Content = "…", Style = Theme.S("Subtle"), IsEnabled = false, MinWidth = 120 };
            _defButton.Click += OnDefender;
            Grid.SetColumn(_defButton, 1);
            defRow.Children.Add(_defButton);
            _body.Children.Add(defRow);
            var open = new Button { Content = "Open Windows Security", Style = Theme.S("Ghost"), Foreground = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0, 8, 0, 0) };
            open.Click += (s, e) => OpenSecurity();
            _body.Children.Add(open);

            // ---- About
            Heading("About");
            _body.Children.Add(T(AppInfo.Name + "  " + AppInfo.VersionText, 14, Theme.Text, true));
            _body.Children.Add(Muted("Made by " + AppInfo.Author + ". Free and open source under the " + AppInfo.Licence + " licence."));
            var links = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var l in new[] { new[] { "Project page", AppInfo.RepoUrl }, new[] { AppInfo.Author + " on GitHub", AppInfo.AuthorUrl } })
            {
                string url = l[1];
                var b = new Button { Content = l[0], Style = Theme.S("Ghost"), Foreground = Theme.Accent, Padding = new Thickness(0, 4, 18, 4), ToolTip = url };
                b.Click += (s, e) => AppInfo.Open(url);
                links.Children.Add(b);
            }
            _body.Children.Add(links);

            Toggle("Check for updates once a week", S.CheckUpdates, v => S.CheckUpdates = v);
            _body.Children.Add(Muted("Only asks GitHub for the latest version number. Nothing about you or this PC is sent, and nothing is downloaded unless you choose to."));
            var upRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var check = new Button { Content = "Check for updates", Style = Theme.S("Subtle"), Margin = new Thickness(0, 0, 10, 0) };
            var upState = T("", 13, Theme.TextMuted, false);
            upState.VerticalAlignment = VerticalAlignment.Center;
            var get = new Button { Content = "Download", Style = Theme.S("Primary"), Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
            get.Click += (s, e) => AppInfo.Open(AppInfo.ReleasesUrl);
            Action<Updates.Result> show = r =>
            {
                if (r == null) { upState.Text = "You have version " + AppInfo.VersionText + "."; return; }
                get.Visibility = r.Newer ? Visibility.Visible : Visibility.Collapsed;
                upState.Text = !r.Ok ? r.Error : r.Newer ? "Version " + r.Latest.ToString(3) + " is available." : "You have the latest version (" + AppInfo.VersionText + ").";
                upState.Foreground = r.Newer ? Theme.Accent : Theme.TextMuted;
            };
            check.Click += (s, e) =>
            {
                check.IsEnabled = false;
                upState.Text = "Checking…";
                _app.CheckForUpdates(true).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => { check.IsEnabled = true; show(t.Result); })));
            };
            upRow.Children.Add(check);
            upRow.Children.Add(get);
            upRow.Children.Add(upState);
            _body.Children.Add(upRow);
            show(_app.LastUpdate);
        }

        // ------------------------------------------------------------------ Defender

        private void RefreshDefender()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var on = Metrics.DefenderRealtimeOn();
                var other = Metrics.OtherAntivirus();
                Dispatcher.BeginInvoke(new Action(() => { _otherAv = other; ShowDefender(on); }));
            });
        }

        private string _otherAv;

        private void ShowDefender(bool? on)
        {
            if (on != true && _otherAv != null)
            {
                // Windows switches Defender's scanning off while another antivirus is in charge; that is normal.
                _defState.Text = "Protected by " + _otherAv + " (Windows Defender's scanning steps aside while it runs)";
                _defState.Foreground = Theme.Green;
                _defState.TextWrapping = TextWrapping.Wrap;
                _defButton.Content = "Not needed";
                _defButton.IsEnabled = false;
                return;
            }
            if (on == null)
            {
                _defState.Text = "Real-time protection: can't be read (another antivirus may be in charge)";
                _defState.Foreground = Theme.TextMuted;
                _defButton.Content = "Unavailable";
                _defButton.IsEnabled = false;
                return;
            }
            _defState.Text = "Real-time protection: " + (on.Value ? "On" : "Off");
            _defState.Foreground = on.Value ? Theme.Green : Theme.Red;
            _defButton.Content = on.Value ? "Turn off…" : "Turn on";
            _defButton.Tag = on.Value;
            _defButton.IsEnabled = true;
        }

        private void OnDefender(object sender, RoutedEventArgs e)
        {
            bool currentlyOn = _defButton.Tag is bool && (bool)_defButton.Tag;
            if (currentlyOn)
            {
                var ans = MessageBox.Show(this,
                    "Turn off real-time protection?\n\nYour PC won't be scanned for viruses until you turn it back on. Windows will ask for administrator approval.",
                    "Windows Security", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (ans != MessageBoxResult.Yes) return;
            }
            bool want = !currentlyOn;
            _defButton.IsEnabled = false;
            _defState.Text = "Real-time protection: changing…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = Metrics.SetDefenderRealtime(want);
                var now = Metrics.DefenderRealtimeOn();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ShowDefender(now);
                    if (!ok)
                    {
                        var ans = MessageBox.Show(this,
                            "Windows didn't make the change. Either the approval prompt was cancelled, or Tamper Protection blocks apps from changing it.\n\nOpen Windows Security to change it there?",
                            "Windows Security", MessageBoxButton.YesNo, MessageBoxImage.Information);
                        if (ans == MessageBoxResult.Yes) OpenSecurity();
                    }
                }));
            });
        }

        private static void OpenSecurity()
        {
            try { System.Diagnostics.Process.Start("windowsdefender://threatsettings"); } catch { }
        }

        // ------------------------------------------------------------------ building blocks

        private void AddMode(Panel host, string text, string mode)
        {
            bool sel = S.WidgetMode == mode;
            var b = new Button { Content = text, Style = Theme.S("Chip") };
            if (sel) { b.Background = Theme.AccentSoft; b.Foreground = Theme.Text; }
            b.Click += (s, e) => { _app.SetWidgetMode(mode); Build(); RefreshDefender(); };
            host.Children.Add(b);
        }

        private void AddChoice(Panel host, string text, bool selected, Action choose)
        {
            var b = new Button { Content = text, Style = Theme.S("Chip") };
            if (selected) { b.Background = Theme.AccentSoft; b.Foreground = Theme.Text; }
            b.Click += (s, e) => { choose(); Changed(); Build(); RefreshDefender(); };
            host.Children.Add(b);
        }

        private static TextBlock Sub(string text)
        {
            return new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text, Margin = new Thickness(0, 16, 0, 2) };
        }

        private UIElement ColorRow(string text, Func<string> get, Action<string> set)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(Swatch(get, set));
            var t = T(text, 13, Theme.Text, false);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(10, 0, 0, 0);
            row.Children.Add(t);
            return row;
        }

        private CheckBox Toggle(string text, bool value, Action<bool> set, bool notify = true)
        {
            var cb = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 8, 0, 0), FontSize = 13 };
            cb.Checked += (s, e) => { set(true); if (notify) Changed(); };
            cb.Unchecked += (s, e) => { set(false); if (notify) Changed(); };
            _body.Children.Add(cb);
            return cb;
        }

        private UIElement Stepper(string label, Func<int> get, Action<int> set)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = T(label, 13, Theme.Text, false);
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t);
            var box = new StackPanel { Orientation = Orientation.Horizontal };
            var value = T(get() + "% full", 13, Theme.Text, true);
            value.MinWidth = 72; value.TextAlignment = TextAlignment.Center; value.VerticalAlignment = VerticalAlignment.Center;
            var minus = new Button { Content = "−", Style = Theme.S("Subtle"), Width = 34, Padding = new Thickness(0, 5, 0, 5) };
            var plus = new Button { Content = "+", Style = Theme.S("Subtle"), Width = 34, Padding = new Thickness(0, 5, 0, 5) };
            minus.Click += (s, e) => { set(get() - 5); value.Text = get() + "% full"; Changed(); };
            plus.Click += (s, e) => { set(get() + 5); value.Text = get() + "% full"; Changed(); };
            box.Children.Add(minus); box.Children.Add(value); box.Children.Add(plus);
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            return row;
        }

        /// <summary>A colour dot; clicking it opens a palette.</summary>
        private Button Swatch(Func<string> get, Action<string> set)
        {
            var dot = new Ellipse { Width = 18, Height = 18, Fill = WidgetPalette.B(WidgetPalette.Parse(get())), Stroke = Theme.Divider, StrokeThickness = 1 };
            var b = new Button { Content = dot, Style = Theme.S("Ghost"), Padding = new Thickness(6), ToolTip = "Choose this ring's colour", VerticalAlignment = VerticalAlignment.Center };
            b.Click += (s, e) =>
            {
                var pop = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
                var grid = new WrapPanel { Width = 6 * 34 };
                foreach (var hex in Settings.Palette)
                {
                    string h = hex;
                    var c = new Button
                    {
                        Style = Theme.S("Ghost"), Padding = new Thickness(5), ToolTip = h,
                        Content = new Ellipse { Width = 22, Height = 22, Fill = WidgetPalette.B(WidgetPalette.Parse(h)), Stroke = string.Equals(h, get(), StringComparison.OrdinalIgnoreCase) ? Theme.Text : Theme.Divider, StrokeThickness = string.Equals(h, get(), StringComparison.OrdinalIgnoreCase) ? 2 : 1 }
                    };
                    c.Click += (s2, e2) => { set(h); pop.IsOpen = false; dot.Fill = WidgetPalette.B(WidgetPalette.Parse(h)); Changed(); };
                    grid.Children.Add(c);
                }
                var more = new Button { Content = "More colours…", Style = Theme.S("Ghost"), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                more.Click += (s2, e2) =>
                {
                    pop.IsOpen = false;
                    var cur = WidgetPalette.Parse(get());
                    using (var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) })
                    {
                        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        {
                            set("#" + dlg.Color.R.ToString("X2") + dlg.Color.G.ToString("X2") + dlg.Color.B.ToString("X2"));
                            dot.Fill = WidgetPalette.B(WidgetPalette.Parse(get()));
                            Changed();
                        }
                    }
                };
                var stack = new StackPanel();
                stack.Children.Add(grid);
                stack.Children.Add(more);
                pop.Child = new Border { Background = Theme.PanelBg, BorderBrush = Theme.Divider, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = stack };
                pop.IsOpen = true;
            };
            return b;
        }

        private void Heading(string text)
        {
            var t = T(text, 15, Theme.Text, true);
            t.Margin = new Thickness(0, 26, 0, 4);
            _body.Children.Add(t);
        }

        private static TextBlock Muted(string text)
        {
            return new TextBlock { Text = text, FontSize = 12.5, Foreground = Theme.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        }

        private static TextBlock T(string text, double size, Brush fg, bool bold)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = fg, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        }
    }
}
