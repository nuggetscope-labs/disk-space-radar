using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DiskRadar
{
    /// <summary>The panel that opens above the widget: RAM, processor, temperature, network, drives and the apps using most RAM.</summary>
    public sealed class DetailsWindow : Window
    {
        private readonly TrayApp _app;
        private readonly WidgetPalette _p = WidgetPalette.Current();
        private readonly StackPanel _live = new StackPanel();
        private readonly TextBlock _boostNote = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        private Button _boost;
        private IntPtr _hwnd;
        private bool _closing;

        public IntPtr Handle { get { return _hwnd; } }

        public DetailsWindow(TrayApp app)
        {
            _app = app;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Width = 344;
            SizeToContent = SizeToContent.Height;
            Left = -20000; Top = -20000;
            FontFamily = Theme.UiFont;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Title = "Disk Space Radar";

            var body = new StackPanel();

            // header
            var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = Txt("Disk Space Radar", 14, _p.Text, true);
            title.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(title);
            var scan = IconButton("", "Open the scanner");
            scan.Click += (s, e) => { _app.OpenScanner(null); Close(); };
            Grid.SetColumn(scan, 1);
            head.Children.Add(scan);
            var gear = IconButton("", "Settings");
            gear.Click += (s, e) => { _app.ShowSettings(); Close(); };
            Grid.SetColumn(gear, 2);
            head.Children.Add(gear);
            body.Children.Add(head);

            body.Children.Add(_live);

            // RAM boost
            var boostRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
            _boost = new Button
            {
                Content = "Free up RAM",
                Style = Theme.S("Ghost"),
                Background = WidgetPalette.B(Color.FromArgb(0x33, _p.Accent.R, _p.Accent.G, _p.Accent.B)),
                Foreground = WidgetPalette.B(_p.Text),
                Padding = new Thickness(12, 6, 12, 6),
                ToolTip = "Asks Windows to trim RAM held by idle apps. Nothing is closed."
            };
            _boost.Click += OnBoost;
            DockPanel.SetDock(_boost, Dock.Left);
            boostRow.Children.Add(_boost);
            _boostNote.Foreground = WidgetPalette.B(_p.Muted);
            boostRow.Children.Add(_boostNote);
            body.Children.Add(boostRow);

            Content = new Border
            {
                Background = WidgetPalette.B(_p.PanelBg),
                BorderBrush = WidgetPalette.B(_p.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 14, 16, 16),
                Child = body
            };

            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                WinApi.MakeToolWindow(_hwnd, false);
            };
            Loaded += (s, e) => { Refresh(); Dispatcher.BeginInvoke(new Action(Position), System.Windows.Threading.DispatcherPriority.Loaded); };
            Deactivated += (s, e) => { if (!_closing) Close(); };
            Closing += (s, e) => _closing = true;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
        }

        /// <summary>Places the panel just above the widget (or the tray / mouse when the widget is hidden).</summary>
        private void Position()
        {
            double sc = 1;
            try { sc = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
            int w = (int)Math.Ceiling(ActualWidth * sc), h = (int)Math.Ceiling(ActualHeight * sc);
            WinApi.RECT anchor;
            if (!_app.Widget.TryGetScreenRect(out anchor))
            {
                WinApi.POINT p;
                WinApi.GetCursorPos(out p);
                anchor = new WinApi.RECT { Left = p.X - 1, Right = p.X + 1, Top = p.Y - 1, Bottom = p.Y + 1 };
            }
            var mi = new WinApi.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinApi.MONITORINFO)) };
            var center = new WinApi.POINT { X = (anchor.Left + anchor.Right) / 2, Y = (anchor.Top + anchor.Bottom) / 2 };
            WinApi.GetMonitorInfo(WinApi.MonitorFromPoint(center, WinApi.MONITOR_DEFAULTTONEAREST), ref mi);
            var work = mi.rcWork;
            int gap = (int)(8 * sc);
            int x = anchor.Right - w;
            int y = anchor.Top - h - gap;
            if (y < work.Top) y = anchor.Bottom + gap;
            if (y + h > work.Bottom) y = work.Bottom - h - gap;
            x = Math.Max(work.Left + gap, Math.Min(x, work.Right - w - gap));
            WinApi.SetWindowPos(_hwnd, WinApi.HWND_TOPMOST, x, y, 0, 0, WinApi.SWP_NOSIZE | WinApi.SWP_SHOWWINDOW);
            Activate();
        }

        /// <summary>Rebuilds the live part from the latest readings (called once a second while open).</summary>
        public void Refresh()
        {
            var m = _app.Metrics;
            var s = _app.Settings;
            _live.Children.Clear();

            _live.Children.Add(Section("System"));
            _live.Children.Add(Row("RAM", m.RamPct + "%", Metrics.Size(m.RamUsed) + " of " + Metrics.Size(m.RamTotal), m.RamPct, _p.Accent));
            _live.Children.Add(Row("Processor", m.CpuPct + "%", null, m.CpuPct, _p.Accent));
            if (!double.IsNaN(m.TempC))
            {
                var tc = m.TempC >= 85 ? WidgetPalette.Red : m.TempC >= 70 ? WidgetPalette.Amber : _p.Text;
                _live.Children.Add(Pair("Temperature", Math.Round(m.TempC) + " °C", tc));
            }
            _live.Children.Add(Pair("Network", "↓ " + Metrics.Speed(m.DownBps) + "/s    ↑ " + Metrics.Speed(m.UpBps) + "/s", _p.Text));

            _live.Children.Add(Section("Drives"));
            foreach (var d in m.Drives)
            {
                var color = WidgetPalette.RingColor(d.Letter == Metrics.SystemLetter ? s.ColorSystem : s.ColorOther, d.UsedPct, s);
                string name = d.Letter + ":  " + (string.IsNullOrEmpty(d.Label) || Settings.HideLabels ? "Local Disk" : d.Label);
                string nugget = !s.ShowRing ? "" : d.Letter == Metrics.SystemLetter ? (m.Drives.Count > 1 ? "   ·   right nugget" : "   ·   nugget ring") : "   ·   left nugget";
                var row = Row(name, Math.Round(d.UsedPct) + "% used", Metrics.Size(d.Free) + " free of " + Metrics.Size(d.Total) + nugget, d.UsedPct, color);
                row.Cursor = Cursors.Hand;
                row.ToolTip = "Scan " + d.Letter + ": to see what fills it";
                string root = d.Letter + @":\";
                row.MouseLeftButtonUp += (s2, e2) => { _app.OpenScanner(root); Close(); };
                _live.Children.Add(row);
            }

            if (m.TopApps.Count > 0)
            {
                _live.Children.Add(Section("Apps using the most RAM"));
                foreach (var a in m.TopApps)
                    _live.Children.Add(Pair(a.Name, Metrics.Size(a.Bytes), _p.Muted, true));
            }
        }

        private void OnBoost(object sender, RoutedEventArgs e)
        {
            _boost.IsEnabled = false;
            _boostNote.Text = "Working…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                long freed = 0;
                try { freed = Metrics.BoostRam(); } catch { }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _boost.IsEnabled = true;
                    _boostNote.Text = freed > 50L * 1024 * 1024 ? Metrics.Size(freed) + " freed" : "RAM is already in good shape";
                }));
            });
        }

        // ------------------------------------------------------------------ building blocks

        private TextBlock Txt(string text, double size, Color c, bool bold)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = WidgetPalette.B(c), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        private Button IconButton(string glyph, string tip)
        {
            return new Button { Content = glyph, Style = Theme.S("IconButton"), ToolTip = tip, Foreground = WidgetPalette.B(_p.Muted), Width = 30, Height = 30, FontSize = 14 };
        }

        private UIElement Section(string text)
        {
            var t = Txt(text.ToUpperInvariant(), 10.5, _p.Faint, true);
            t.Margin = new Thickness(0, _live.Children.Count == 0 ? 0 : 14, 0, 6);
            return t;
        }

        private Grid Pair(string left, string right, Color rightColor, bool small = false)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Txt(left, small ? 12 : 12.5, small ? _p.Text : _p.Muted, false));
            var r = Txt(right, small ? 12 : 12.5, rightColor, !small);
            r.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
            return g;
        }

        private StackPanel Row(string left, string right, string sub, double pct, Color barColor)
        {
            var p = new StackPanel { Margin = new Thickness(0, 4, 0, 6), Background = Brushes.Transparent };
            p.Children.Add(Pair(left, right, _p.Text));
            var bar = new Grid { Height = 5, Margin = new Thickness(0, 4, 0, 0) };
            double f = Math.Max(0, Math.Min(100, pct));
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, f), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 100 - f), GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(2.5), Background = WidgetPalette.B(_p.Track) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = WidgetPalette.B(barColor) });
            p.Children.Add(bar);
            if (sub != null)
            {
                var t = Txt(sub, 11, _p.Faint, false);
                t.Margin = new Thickness(0, 4, 0, 0);
                p.Children.Add(t);
            }
            return p;
        }
    }
}
