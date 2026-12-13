using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiskRadar
{
    /// <summary>
    /// The small live widget: RAM, CPU, temperature and network, wrapped in one ring per drive.
    /// In the taskbar it is attached inside the taskbar window itself (Windows 11 draws the taskbar above every
    /// "always on top" window, so that is the only way to appear on it). Floating, it is a normal top-most window.
    /// </summary>
    public sealed class WidgetWindow
    {
        private readonly TrayApp _app;
        private readonly Grid _root = new Grid { Background = Brushes.Transparent };
        private readonly DriveRings _rings = new DriveRings { IsHitTestVisible = false };
        private readonly Border _pill = new Border();
        private readonly StackPanel _row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _ramL = new TextBlock(), _ramV = new TextBlock(), _cpuL = new TextBlock(), _cpuV = new TextBlock();
        private readonly TextBlock _tempV = new TextBlock(), _netG = new TextBlock(), _netV = new TextBlock();
        private readonly StackPanel _ram, _cpu, _temp, _net;
        private readonly DispatcherTimer _placeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        private WidgetPalette _pal;

        // hosts
        private HwndSource _child;      // inside the taskbar
        private IntPtr _childParent;
        private Window _float;          // floating
        private IntPtr _floatHwnd;
        private bool _inTaskbar, _visible;
        // When the taskbar fills up with app icons: first a compact widget (RAM and CPU only), then floating just above the taskbar.
        private bool _compact, _overflow;
        private int _fullWidthPx;

        // dragging
        private bool _down, _moved;
        private WinApi.POINT _downAt;
        private int _downOffset, _downX, _downY;

        private const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;

        public WidgetWindow(TrayApp app)
        {
            _app = app;
            _root.UseLayoutRounding = true;
            _root.SnapsToDevicePixels = true;
            TextElement.SetFontFamily(_root, Theme.UiFont);
            TextOptions.SetTextFormattingMode(_root, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(_root, TextRenderingMode.ClearType);

            _ram = Metric(_ramL, _ramV, "RAM");
            _cpu = Metric(_cpuL, _cpuV, "CPU");
            _temp = new StackPanel { Orientation = Orientation.Horizontal };
            _temp.Children.Add(_tempV);
            _net = new StackPanel { Orientation = Orientation.Horizontal };
            _netG.Text = "↓";
            _netG.Margin = new Thickness(0, 0, 3, 0);
            _net.Children.Add(_netG);
            _net.Children.Add(_netV);
            _row.Children.Add(_ram);
            _row.Children.Add(_cpu);
            _row.Children.Add(_temp);
            _row.Children.Add(_net);
            foreach (var t in new[] { _ramV, _cpuV, _tempV, _netV }) { t.FontSize = 12.5; t.FontWeight = FontWeights.SemiBold; t.VerticalAlignment = VerticalAlignment.Center; }
            foreach (var t in new[] { _ramL, _cpuL, _netG }) { t.FontSize = 10.5; t.VerticalAlignment = VerticalAlignment.Center; }
            _ramV.MinWidth = 30; _cpuV.MinWidth = 30; _netV.MinWidth = 32; _tempV.MinWidth = 30;

            _pill.Child = _row;
            _root.Children.Add(_pill);
            _root.Children.Add(_rings);
            _root.Height = 40;

            ToolTipService.SetInitialShowDelay(_root, 450);
            ToolTipService.SetShowDuration(_root, 20000);
            _root.MouseLeftButtonDown += OnDown;
            _root.MouseMove += OnMove;
            _root.MouseLeftButtonUp += OnUp;
            _root.MouseRightButtonUp += (s, e) => { e.Handled = true; _app.ShowMenu(); };
            _root.SizeChanged += (s, e) => { if (_visible) Place(); };

            _placeTimer.Tick += (s, e) => Place();
            ApplyTheme();
        }

        private static double ValueSize(Settings s)
        {
            return s.TextSize == Settings.TextLarge ? 13 : s.TextSize == Settings.TextMedium ? 11.5 : 10.5;
        }

        /// <summary>Widget height in the taskbar (DIPs): a little slimmer for small text.</summary>
        private static double TaskbarHeight(Settings s, double taskbarDip)
        {
            double margin = s.TextSize == Settings.TextLarge ? 6 : s.TextSize == Settings.TextMedium ? 9 : 12;
            return Math.Max(22, Math.Round(taskbarDip - margin));
        }

        private static double FloatHeight(Settings s)
        {
            return s.TextSize == Settings.TextLarge ? 42 : s.TextSize == Settings.TextMedium ? 37 : 33;
        }

        private static StackPanel Metric(TextBlock label, TextBlock value, string text)
        {
            label.Text = text;
            label.Margin = new Thickness(0, 0, 4, 0);
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(label);
            p.Children.Add(value);
            return p;
        }

        public void Start()
        {
            ApplySettings();
            _placeTimer.Start();
        }

        public void Close()
        {
            _placeTimer.Stop();
            DetachChild();
            if (_float != null) { _float.Content = null; _float.Close(); _float = null; }
        }

        /// <summary>Re-reads colours from Windows (light/dark, accent).</summary>
        public void ApplyTheme()
        {
            _pal = WidgetPalette.Current();
            var text = WidgetPalette.B(_pal.Text);
            var faint = WidgetPalette.B(_pal.Muted);
            foreach (var t in new[] { _ramV, _cpuV, _netV, _tempV }) t.Foreground = text;
            foreach (var t in new[] { _ramL, _cpuL, _netG }) t.Foreground = faint;
            _rings.TrackColor = _pal.Track;
            ApplySettings();
        }

        /// <summary>Shows/hides metrics after a settings change, then redraws and re-places.</summary>
        public void ApplySettings()
        {
            var s = _app.Settings;
            _ram.Visibility = s.ShowRam ? Visibility.Visible : Visibility.Collapsed;
            _cpu.Visibility = s.ShowCpu ? Visibility.Visible : Visibility.Collapsed;
            _net.Visibility = s.ShowNet && !_compact ? Visibility.Visible : Visibility.Collapsed;
            _temp.Visibility = s.ShowTemp && !_compact && !double.IsNaN(_app.Metrics.TempC) ? Visibility.Visible : Visibility.Collapsed;
            double val = ValueSize(s), lab = val - 1.8;
            foreach (var t in new[] { _ramV, _cpuV, _tempV, _netV }) t.FontSize = val;
            foreach (var t in new[] { _ramL, _cpuL, _netG }) t.FontSize = lab;
            _ramV.MinWidth = _cpuV.MinWidth = val * 2.4;
            _netV.MinWidth = _tempV.MinWidth = val * 2.6;
            bool first = true;
            foreach (FrameworkElement c in _row.Children)
            {
                if (c.Visibility != Visibility.Visible) continue;
                c.Margin = new Thickness(first ? 0 : Math.Round(val * 0.8), 0, 0, 0);
                first = false;
            }
            Refresh();
            Place();
        }

        /// <summary>Updates numbers and rings from the latest readings.</summary>
        public void Refresh()
        {
            var m = _app.Metrics;
            var s = _app.Settings;
            _ramV.Text = m.RamPct + "%";
            _cpuV.Text = m.CpuPct + "%";
            _netV.Text = Metrics.Speed(m.DownBps);
            bool hasTemp = !double.IsNaN(m.TempC);
            if (hasTemp)
            {
                _tempV.Text = Math.Round(m.TempC) + "°C";
                _tempV.Foreground = WidgetPalette.B(m.TempC >= 85 ? WidgetPalette.Red : m.TempC >= 70 ? WidgetPalette.Amber : _pal.Text);
            }
            var wantTemp = s.ShowTemp && hasTemp && !_compact ?Visibility.Visible : Visibility.Collapsed;
            if (_temp.Visibility != wantTemp) { ApplySettings(); return; }

            // Ring: right half = Windows drive, left half = the other internal drives together.
            var drives = m.Drives;
            var sys = drives.FirstOrDefault(x => x.Letter == Metrics.SystemLetter);
            var others = drives.Where(x => x.Letter != Metrics.SystemLetter).ToList();
            long oTotal = others.Sum(x => x.Total), oFree = others.Sum(x => x.Free);
            double oPct = oTotal > 0 ? 100.0 * (oTotal - oFree) / oTotal : 0;
            _rings.HasRing = s.ShowRing && sys != null;
            _rings.HasLeft = others.Count > 0;
            if (sys != null)
            {
                _rings.RightFraction = sys.UsedPct / 100.0;
                _rings.RightColor = WidgetPalette.RingColor(s.ColorSystem, sys.UsedPct, s);
            }
            _rings.LeftFraction = oPct / 100.0;
            _rings.LeftColor = WidgetPalette.RingColor(s.ColorOther, oPct, s);
            _rings.TrackColor = _pal.Track;
            _rings.MarkColor = Color.FromArgb(0xB0, _pal.Text.R, _pal.Text.G, _pal.Text.B);
            _rings.Update();

            var tip = new StringBuilder("Disk Space Radar");
            if (sys != null)
                tip.Append("\n" + (others.Count > 0 ? "Right nugget" : "Nugget ring") + "  ·  " + sys.Letter + ": (Windows)  ·  " + Math.Round(sys.UsedPct) + "% used  ·  " + Metrics.Size(sys.Free) + " free of " + Metrics.Size(sys.Total));
            if (others.Count > 0)
                tip.Append("\nLeft nugget  ·  " + string.Join(" + ", others.Select(d => d.Letter + ":").ToArray()) + "  ·  " + Math.Round(oPct) + "% used  ·  " + Metrics.Size(oFree) + " free of " + Metrics.Size(oTotal));
            if (sys != null) tip.Append("\nEach nugget fills from the top (empty) to the bottom dot (full)");
            tip.Append("\nRAM " + Metrics.Size(m.RamUsed) + " of " + Metrics.Size(m.RamTotal));
            tip.Append("\n\nClick for details · right-click for options");
            string tipText = tip.ToString();
            if (!(_root.ToolTip is string) || (string)_root.ToolTip != tipText) _root.ToolTip = tipText;

            int n = _rings.HasRing ? 1 : 0;
            double h = _root.Height;
            double inset = _rings.Inset;
            double radius = Math.Max(2, h / 2 - inset);
            _pill.Margin = new Thickness(inset);
            _pill.CornerRadius = new CornerRadius(radius);
            _pill.Padding = new Thickness(Math.Max(10, radius * 0.8), 0, Math.Max(10, radius * 0.8), 0);
            _pill.Background = WidgetPalette.B(_inTaskbar ? _pal.PillBg : _pal.FloatBg);
            _pill.BorderBrush = WidgetPalette.B(_pal.Border);
            _pill.BorderThickness = new Thickness(_inTaskbar || n > 0 ? 0 : 1);
            if (!_inTaskbar && n > 0)
            {
                // Floating: a backing behind the rings so they read on any wallpaper.
                _root.Background = WidgetPalette.B(Color.FromArgb((byte)(_pal.Light ? 0xE0 : 0xD0), _pal.FloatBg.R, _pal.FloatBg.G, _pal.FloatBg.B));
                double w = Math.Max(h, _root.ActualWidth);
                _root.Clip = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
            }
            else
            {
                _root.Background = Brushes.Transparent;
                _root.Clip = null;
            }
        }

        // ------------------------------------------------------------------ placement

        internal bool TryGetScreenRect(out WinApi.RECT r)
        {
            r = new WinApi.RECT();
            IntPtr h = _inTaskbar ? (_child == null ? IntPtr.Zero : _child.Handle) : _floatHwnd;
            return _visible && h != IntPtr.Zero && WinApi.GetWindowRect(h, out r);
        }

        /// <summary>Puts the widget where it belongs. Called often; cheap.</summary>
        public void Place()
        {
            if (_down) return;   // the user is dragging
            var s = _app.Settings;
            if (s.WidgetMode == Settings.ModeOff) { HideAll(); return; }
            _overflow = false;
            if (s.WidgetMode == Settings.ModeTaskbar && PlaceInTaskbar()) return;
            if (s.WidgetMode != Settings.ModeTaskbar && _compact) SetCompact(false);
            if (WinApi.FullScreenAppActive(_floatHwnd, _app.DetailsHandle)) { HideAll(); return; }
            PlaceFloating();
        }

        private void HideAll()
        {
            if (_child != null) WinApi.ShowWindow(_child.Handle, WinApi.SW_HIDE);
            if (_float != null && _float.IsVisible) _float.Hide();
            _visible = false;
        }

        private bool PlaceInTaskbar()
        {
            IntPtr tb = WinApi.FindWindow("Shell_TrayWnd", null);
            WinApi.RECT tbR, mon, work;
            if (tb == IntPtr.Zero || !WinApi.GetWindowRect(tb, out tbR) || !WinApi.MonitorOf(tb, out mon, out work)) return false;
            bool bottom = tbR.Bottom >= mon.Bottom - 1 && tbR.Width >= mon.Width * 0.9 && tbR.Height > 0 && tbR.Height <= mon.Height / 4;
            if (!bottom) return false;   // taskbar on the side or top: float instead

            double tbScale = Math.Max(96, WinApi.GetDpiForWindow(tb)) / 96.0;
            double hDip = TaskbarHeight(_app.Settings, tbR.Height / tbScale);

            int trayLeft = tbR.Right - (int)(260 * tbScale);
            IntPtr tn = WinApi.FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
            WinApi.RECT tnR;
            if (tn != IntPtr.Zero && WinApi.GetWindowRect(tn, out tnR) && tnR.Left > tbR.Left && tnR.Left < tbR.Right) trayLeft = tnR.Left;
            int gap = (int)(6 * tbScale);
            // The left end is only free when the taskbar icons are centred; otherwise Start and the apps are there.
            bool fromLeft = _app.Settings.TaskbarAnchor == Settings.AnchorLeft && Settings.TaskbarCentred;

            // Free space: between the app icons and the tray (right), or between the taskbar edge and the icons (left).
            int freeL = tbR.Left + gap, freeR = trayLeft - gap;
            int occL, occR;
            if (TaskbarIcons.TryGetOccupied(out occL, out occR) && occR > tbR.Left && occL < trayLeft)
            {
                if (fromLeft) freeR = Math.Min(freeR, occL - gap);
                else freeL = Math.Max(freeL, occR + gap);
            }
            int room = freeR - freeL;

            // Measure before moving anything, so a widget that has to float does not flicker in and out of the taskbar.
            int w = MeasureWidthPx(hDip, tbScale);
            if (!_compact) _fullWidthPx = w;
            if (!_compact && w > room) { SetCompact(true); w = MeasureWidthPx(hDip, tbScale); }
            else if (_compact && _fullWidthPx > 0 && _fullWidthPx + (int)(8 * tbScale) <= room) { SetCompact(false); w = MeasureWidthPx(hDip, tbScale); }
            if (w > room) { _overflow = true; return false; }   // no room even when compact: float just above the taskbar

            if (Math.Abs(_root.Height - hDip) > 0.5) _root.Height = hDip;
            if (!_inTaskbar || _child == null || _childParent != tb || !WinApi.IsWindow(_child.Handle))
            {
                if (_float != null) { _float.Hide(); _float.Content = null; }
                DetachChild();
                _inTaskbar = true;
                var p = new HwndSourceParameters("DiskSpaceRadarTaskbarWidget")
                {
                    ParentWindow = tb,
                    WindowStyle = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS,
                    UsesPerPixelTransparency = true,
                    PositionX = 0, PositionY = 0,
                    Width = 10, Height = 10
                };
                try { _child = new HwndSource(p); }
                catch { _child = null; _inTaskbar = false; return false; }
                _childParent = tb;
                _child.SizeToContent = SizeToContent.WidthAndHeight;
                _child.RootVisual = _root;
                Refresh();
            }

            _root.UpdateLayout();
            w = (int)Math.Ceiling(_root.ActualWidth * tbScale);
            int h = (int)Math.Round(_root.ActualHeight * tbScale);
            int maxOffset = Math.Max(0, room - w);
            int offset = Math.Min(_app.Settings.TaskbarOffset, maxOffset);   // the saved offset is kept; only squeezed for now
            int x = fromLeft ? freeL + offset : freeR - offset - w;
            int y = tbR.Top + (tbR.Height - h) / 2;
            // child windows are positioned relative to the taskbar
            WinApi.SetWindowPos(_child.Handle, WinApi.HWND_TOP, x - tbR.Left, y - tbR.Top, 0, 0, WinApi.SWP_NOSIZE | WinApi.SWP_NOACTIVATE | WinApi.SWP_SHOWWINDOW);
            _visible = true;
            return true;
        }

        /// <summary>The widget's width in physical pixels at the given height, without moving or resizing it.</summary>
        private int MeasureWidthPx(double heightDip, double scale)
        {
            _root.Measure(new Size(double.PositiveInfinity, heightDip));
            // the pill's side padding grows with height; allow for the difference between hosts
            double extra = Math.Max(0, heightDip - _root.Height) * 0.9;
            return (int)Math.Ceiling((_root.DesiredSize.Width + extra) * scale);
        }

        private void SetCompact(bool on)
        {
            if (_compact == on) return;
            _compact = on;
            bool saved = _down; _down = true;   // Place() is skipped while _down
            try { ApplySettings(); } finally { _down = saved; }
            _root.UpdateLayout();
        }

        private void DetachChild()
        {
            if (_child == null) return;
            try { _child.RootVisual = null; _child.Dispose(); } catch { }
            _child = null;
            _childParent = IntPtr.Zero;
        }

        private void EnsureFloat()
        {
            if (_float != null) return;
            _float = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, Top = -20000, Title = "Disk Space Radar widget"
            };
            _float.SourceInitialized += (s, e) =>
            {
                _floatHwnd = new WindowInteropHelper(_float).Handle;
                WinApi.MakeToolWindow(_floatHwnd, true);
            };
        }

        private void PlaceFloating()
        {
            if (_inTaskbar || _child != null) { DetachChild(); _inTaskbar = false; }
            EnsureFloat();
            double fh = FloatHeight(_app.Settings);
            if (Math.Abs(_root.Height - fh) > 0.5) _root.Height = fh;
            if (_float.Content != _root) { _float.Content = _root; Refresh(); }
            if (!_float.IsVisible) _float.Show();
            _visible = true;
            _root.UpdateLayout();
            var s = _app.Settings;
            double sc = 1;
            try { sc = VisualTreeHelper.GetDpi(_float).DpiScaleX; } catch { }
            int w = (int)Math.Ceiling(_root.ActualWidth * sc), h = (int)Math.Round(_root.ActualHeight * sc);
            WinApi.RECT mon, work;
            int x = s.FloatX, y = s.FloatY;
            if (x == int.MinValue || y == int.MinValue || _overflow)   // pushed out of a full taskbar: just above the clock
            {
                WinApi.PrimaryMonitor(out mon, out work);
                x = work.Right - w - (int)(16 * sc);
                y = work.Bottom - h - (int)(16 * sc);
            }
            var pt = new WinApi.POINT { X = x + w / 2, Y = y + h / 2 };
            var mi = new WinApi.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinApi.MONITORINFO)) };
            if (WinApi.GetMonitorInfo(WinApi.MonitorFromPoint(pt, WinApi.MONITOR_DEFAULTTONEAREST), ref mi))
            {
                work = mi.rcWork;
                x = Math.Max(work.Left, Math.Min(x, work.Right - w));
                y = Math.Max(work.Top, Math.Min(y, work.Bottom - h));
            }
            WinApi.SetWindowPos(_floatHwnd, WinApi.HWND_TOPMOST, x, y, 0, 0, WinApi.SWP_NOSIZE | WinApi.SWP_NOACTIVATE | WinApi.SWP_SHOWWINDOW);
        }

        // ------------------------------------------------------------------ mouse

        private IntPtr CurrentHandle { get { return _inTaskbar ? (_child == null ? IntPtr.Zero : _child.Handle) : _floatHwnd; } }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            _down = true; _moved = false;
            WinApi.GetCursorPos(out _downAt);
            _downOffset = _app.Settings.TaskbarOffset;
            WinApi.RECT r;
            if (WinApi.GetWindowRect(CurrentHandle, out r)) { _downX = r.Left; _downY = r.Top; }
            _root.CaptureMouse();
            e.Handled = true;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_down) return;
            WinApi.POINT p;
            WinApi.GetCursorPos(out p);
            int dx = p.X - _downAt.X, dy = p.Y - _downAt.Y;
            if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            _moved = true;
            var s = _app.Settings;
            if (_overflow) return;   // a temporary spot: it goes back into the taskbar when there is room
            if (_inTaskbar)
            {
                // slide along the taskbar only; the offset is measured from the chosen end
                s.TaskbarOffset = Math.Max(0, s.TaskbarAnchor == Settings.AnchorLeft ? _downOffset + dx : _downOffset - dx);
                _down = false; PlaceInTaskbar(); _down = true;
            }
            else
            {
                s.FloatX = _downX + dx; s.FloatY = _downY + dy;
                WinApi.SetWindowPos(_floatHwnd, WinApi.HWND_TOPMOST, s.FloatX, s.FloatY, 0, 0, WinApi.SWP_NOSIZE | WinApi.SWP_NOACTIVATE);
            }
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_down) return;
            _down = false;
            _root.ReleaseMouseCapture();
            e.Handled = true;
            if (_moved) { _app.SaveSettingsSoon(); Place(); }
            else _app.ToggleDetails();
        }
    }
}
