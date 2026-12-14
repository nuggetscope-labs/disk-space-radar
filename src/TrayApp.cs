using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DiskRadar
{
    /// <summary>
    /// Runs the app: tray icon, widget, details panel, settings, and the scanner window on demand.
    /// Also listens for a second launch (Start menu, "Scan with Disk Space Radar") and hands it to this instance.
    /// </summary>
    public sealed class TrayApp
    {
        public Settings Settings { get; private set; }
        public Metrics Metrics { get; private set; }
        public WidgetWindow Widget { get; private set; }
        public IntPtr DetailsHandle { get { return _details == null ? IntPtr.Zero : _details.Handle; } }

        private System.Windows.Forms.NotifyIcon _tray;
        private DetailsWindow _details;
        private SettingsWindow _settingsWin;
        private MainWindow _scanner;
        private DispatcherTimer _saveTimer;
        private int _tipTick;
        private DateTime _detailsClosedAt;
        private DispatcherTimer _updateTimer;
        private Action _balloonClick;
        private readonly System.Collections.Generic.Dictionary<string, DateTime> _fullAlerted = new System.Collections.Generic.Dictionary<string, DateTime>();

        /// <summary>The latest update check this run, or null.</summary>
        public Updates.Result LastUpdate { get; private set; }

        public static string PipeName
        {
            get { return "DiskSpaceRadar.Pipe." + System.Diagnostics.Process.GetCurrentProcess().SessionId; }
        }

        public void Start(bool openScanner, string path)
        {
            Current = this;
            Settings = Settings.Load();
            Metrics = new Metrics();
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Settings.Save(); };

            TaskbarIcons.Start();
            Widget = new WidgetWindow(this);
            Widget.Start();

            Metrics.Updated += () => Application.Current.Dispatcher.BeginInvoke(new Action(OnMetrics));
            SystemEvents.UserPreferenceChanged += OnThemeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            MainWindow.OpenSettings = ShowSettings;
            CreateTray();
            StartPipeServer();

            if (openScanner || path != null) OpenScanner(path);

            // Weekly update check: first look a minute after start, then every few hours whether a week has passed.
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _updateTimer.Tick += (s, e) =>
            {
                _updateTimer.Interval = TimeSpan.FromHours(6);
                if (Settings.CheckUpdates && DateTime.UtcNow - new DateTime(Math.Max(0, Settings.LastUpdateCheck), DateTimeKind.Utc) > TimeSpan.FromDays(7))
                    CheckForUpdates(false);
            };
            _updateTimer.Start();

            // Daily Downloads sort: look two minutes after start, then every hour whether a day has passed.
            _sortTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _sortTimer.Tick += (s, e) => { _sortTimer.Interval = TimeSpan.FromHours(1); AutoSortIfDue(); };
            _sortTimer.Start();
        }

        /// <summary>Undoes a start that failed halfway, so it can be tried again.</summary>
        public void Reset()
        {
            try { if (_updateTimer != null) _updateTimer.Stop(); } catch { }
            try { if (_sortTimer != null) _sortTimer.Stop(); } catch { }
            try { if (_saveTimer != null) _saveTimer.Stop(); } catch { }
            SystemEvents.UserPreferenceChanged -= OnThemeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            try { if (Widget != null) Widget.Close(); } catch { }
            Widget = null;
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            _tray = null;
            try { if (Metrics != null) Metrics.Dispose(); } catch { }
            Metrics = null;
        }

        private bool _pipeStarted;

        public static TrayApp Current { get; private set; }
        private DispatcherTimer _sortTimer;

        private void AutoSortIfDue()
        {
            if (!Settings.AutoSortOn) return;
            if (DateTime.UtcNow - new DateTime(Math.Max(0, Settings.AutoSortLastRun), DateTimeKind.Utc) < TimeSpan.FromHours(23)) return;
            string folder = AutoSort.Folder(Settings);
            int days = Settings.AutoSortDays;
            System.Threading.Tasks.Task.Factory.StartNew(() =>
            {
                var plan = AutoSort.Plan(folder, days);
                return plan.Count == 0 ? new AutoSort.Result() : AutoSort.Run(folder, plan, System.Threading.CancellationToken.None);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted || t.Result == null) return;   // busy or unreadable: try again in an hour
                Settings.AutoSortLastRun = DateTime.UtcNow.Ticks;
                SaveSettingsSoon();
                var r = t.Result;
                if (r.Moved > 0)
                    Notify("Downloads sorted",
                           (r.Moved == 1 ? "1 file" : r.Moved.ToString("N0") + " files") + " (" + MainWindow.Fmt(r.MovedBytes) + ") moved into folders by type. Click to see or undo.",
                           () => OpenAutoSort());
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Opens the scanner on the Auto-sort Downloads page.</summary>
        public void OpenAutoSort()
        {
            OpenScanner(null);
            if (_scanner != null) _scanner.ShowPage("autosort");
        }

        /// <summary>Asks GitHub for the latest version. A newer one is announced once (unless asked for by hand).</summary>
        public System.Threading.Tasks.Task<Updates.Result> CheckForUpdates(bool byHand)
        {
            return Updates.CheckAsync().ContinueWith(t =>
            {
                var r = t.Result;
                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    LastUpdate = r;
                    if (r.Ok) { Settings.LastUpdateCheck = DateTime.UtcNow.Ticks; SaveSettingsSoon(); }
                    if (!byHand && r.Newer && Settings.SkippedVersion != r.Latest.ToString(3))
                    {
                        Settings.SkippedVersion = r.Latest.ToString(3);   // announce each version once
                        Notify(AppInfo.Name + " " + r.Latest.ToString(3) + " is available",
                               "Click to open the download page. You have version " + AppInfo.VersionText + ".",
                               () => AppInfo.Open(AppInfo.ReleasesUrl));
                    }
                }));
                return r;
            });
        }

        /// <summary>A Windows notification from the tray icon; the click runs the action.</summary>
        private void Notify(string title, string text, Action click)
        {
            if (_tray == null) return;
            _balloonClick = click;
            _tray.ShowBalloonTip(10000, title, text, System.Windows.Forms.ToolTipIcon.None);
        }

        /// <summary>Warns once a day per drive when an internal drive passes the red level.</summary>
        private void CheckFullDrives()
        {
            if (!Settings.AlertFull) return;
            foreach (var d in Metrics.Drives)
            {
                DateTime last;
                bool seen = _fullAlerted.TryGetValue(d.Letter, out last);
                if (d.UsedPct < Settings.WarnAt) { if (seen) _fullAlerted.Remove(d.Letter); continue; }
                if (d.UsedPct < Settings.CritAt || (seen && DateTime.UtcNow - last < TimeSpan.FromHours(24))) continue;
                _fullAlerted[d.Letter] = DateTime.UtcNow;
                string root = d.Letter + @":\";
                Notify("Drive " + d.Letter + ": is almost full",
                       Math.Round(d.UsedPct) + "% used, " + Metrics.Size(d.Free) + " free. Click to see what is using the space.",
                       () => OpenScanner(root));
                break;   // one notification at a time
            }
        }

        private void OnMetrics()
        {
            Widget.Refresh();
            if (_details != null && _details.IsVisible) _details.Refresh();
            if (++_tipTick % 5 == 0 && _tray != null) _tray.Text = TrayTip();
            if (_tipTick == 20 || _tipTick % 300 == 0) CheckFullDrives();
        }

        private void OnThemeChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.VisualStyle)
                Application.Current.Dispatcher.BeginInvoke(new Action(() => Widget.ApplyTheme()));
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Widget.Place()), DispatcherPriority.Background);
        }

        // ------------------------------------------------------------------ tray icon

        private void CreateTray()
        {
            System.Drawing.Icon icon = null;
            try
            {
                // the embedded .ico has hand-tuned 16/20/24 px frames; pick the one for this screen's tray size
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("DiskRadar.ico"))
                    icon = new System.Drawing.Icon(s, System.Windows.Forms.SystemInformation.SmallIconSize);
            }
            catch { icon = System.Drawing.SystemIcons.Application; }
            _tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "Disk Space Radar", Visible = true };
            _tray.MouseUp += (s, e) =>
            {
                if (e.Button == System.Windows.Forms.MouseButtons.Left) ToggleDetails();
                else if (e.Button == System.Windows.Forms.MouseButtons.Right) ShowMenu();
            };
            _tray.MouseDoubleClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) OpenScanner(null); };
            _tray.BalloonTipClicked += (s, e) => { var a = _balloonClick; _balloonClick = null; if (a != null) a(); };
            _tray.BalloonTipClosed += (s, e) => _balloonClick = null;
        }

        private string TrayTip()
        {
            var sb = new StringBuilder("Disk Space Radar");
            foreach (var d in Metrics.Drives.Take(3)) sb.Append("\n" + d.Letter + ": " + Math.Round(d.UsedPct) + "% used, " + Metrics.Size(d.Free) + " free");
            string t = sb.ToString();
            return t.Length > 63 ? t.Substring(0, 63) : t;   // Windows limit
        }

        /// <summary>The right-click menu, shared by the tray icon and the widget.</summary>
        public void ShowMenu()
        {
            var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, FontFamily = Theme.UiFont };
            menu.Items.Add(Item("Open Disk Space Radar", () => OpenScanner(null), true));
            menu.Items.Add(Item("Show details", () => ShowDetails(), false));
            menu.Items.Add(new Separator { Style = Theme.S("MenuSep") });
            menu.Items.Add(Check("Widget in the taskbar", Settings.WidgetMode == Settings.ModeTaskbar, () => SetWidgetMode(Settings.ModeTaskbar)));
            menu.Items.Add(Check("Floating widget", Settings.WidgetMode == Settings.ModeFloating, () => SetWidgetMode(Settings.ModeFloating)));
            menu.Items.Add(Check("Hide widget", Settings.WidgetMode == Settings.ModeOff, () => SetWidgetMode(Settings.ModeOff)));
            menu.Items.Add(new Separator { Style = Theme.S("MenuSep") });
            menu.Items.Add(Item("Settings…", ShowSettings, false));
            menu.Items.Add(Item("Exit", Exit, false));

            // A menu opened from the tray or taskbar needs a window of ours in the foreground,
            // otherwise it doesn't show or doesn't close when you click elsewhere.
            if (_menuHost == null)
            {
                _menuHost = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                    Width = 1, Height = 1, Left = -32000, Top = -32000, Opacity = 0, AllowsTransparency = true,
                    Background = System.Windows.Media.Brushes.Transparent, Title = "Disk Space Radar menu"
                };
                _menuHost.SourceInitialized += (s, e) => WinApi.MakeToolWindow(new WindowInteropHelper(_menuHost).Handle, false);
            }
            _menuHost.Show();
            _menuHost.Activate();
            WinApi.SetForegroundWindow(new WindowInteropHelper(_menuHost).Handle);
            menu.PlacementTarget = _menuHost;
            menu.Closed += (s, e) => { if (_menuHost != null) _menuHost.Hide(); };
            menu.IsOpen = true;
        }

        private Window _menuHost;

        private static MenuItem Item(string text, Action act, bool bold)
        {
            var mi = new MenuItem { Header = text };
            if (bold) mi.FontWeight = FontWeights.SemiBold;
            mi.Click += (s, e) => act();
            return mi;
        }

        private static MenuItem Check(string text, bool on, Action act)
        {
            return Item((on ? "✓  " : "     ") + text, act, false);
        }

        // ------------------------------------------------------------------ windows

        public void ToggleDetails()
        {
            if (_details != null) { _details.Close(); return; }
            // a click on the tray icon right after the panel closed itself (by losing focus) should not reopen it
            if ((DateTime.UtcNow - _detailsClosedAt).TotalMilliseconds < 300) return;
            ShowDetails();
        }

        public void ShowDetails()
        {
            if (_details != null) { _details.Activate(); return; }
            Metrics.WantTopApps = true;
            Metrics.RefreshNow();
            _details = new DetailsWindow(this);
            _details.Closed += (s, e) => { _details = null; Metrics.WantTopApps = false; _detailsClosedAt = DateTime.UtcNow; };
            _details.Show();
        }

        public void ShowSettings()
        {
            if (_settingsWin != null) { Restore(_settingsWin); return; }
            _settingsWin = new SettingsWindow(this);
            _settingsWin.Closed += (s, e) => _settingsWin = null;
            _settingsWin.Show();
            _settingsWin.Activate();
        }

        public void OpenScanner(string path)
        {
            if (_scanner == null)
            {
                _scanner = new MainWindow(path);
                _scanner.Closed += (s, e) => _scanner = null;
                _scanner.Show();
            }
            else
            {
                Restore(_scanner);
                if (path != null) _scanner.ScanPath(path);
            }
            _scanner.Activate();
        }

        private static void Restore(Window w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        }

        public void SetWidgetMode(string mode)
        {
            Settings.WidgetMode = mode;
            SettingsChanged();
        }

        /// <summary>Applies and (shortly after) saves settings.</summary>
        public void SettingsChanged()
        {
            Widget.ApplySettings();
            if (_details != null) _details.Refresh();
            SaveSettingsSoon();
        }

        public void SaveSettingsSoon()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        public void Exit()
        {
            if (_scanner != null)
            {
                _scanner.Close();          // may ask to stop a footage move first
                if (_scanner != null) return;
            }
            _saveTimer.Stop();
            if (_updateTimer != null) _updateTimer.Stop();
            if (_sortTimer != null) _sortTimer.Stop();
            Settings.Save();
            SystemEvents.UserPreferenceChanged -= OnThemeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            if (_details != null) _details.Close();
            if (_settingsWin != null) _settingsWin.Close();
            Widget.Close();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Metrics.Dispose();
            Application.Current.Shutdown();
        }

        // ------------------------------------------------------------------ second launch

        private void StartPipeServer()
        {
            if (_pipeStarted) return;   // a retried start keeps the first one
            _pipeStarted = true;
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                        {
                            server.WaitForConnection();
                            using (var r = new StreamReader(server, Encoding.UTF8))
                            {
                                string line = r.ReadLine() ?? "";
                                Application.Current.Dispatcher.BeginInvoke(new Action(() => OnMessage(line)));
                            }
                        }
                    }
                    catch { Thread.Sleep(500); }
                }
            }) { IsBackground = true, Name = "DiskRadar pipe" };
            t.Start();
        }

        private void OnMessage(string line)
        {
            if (line.StartsWith("SCAN\t", StringComparison.Ordinal))
            {
                string path = line.Substring(5);
                if (Directory.Exists(path)) OpenScanner(path);
            }
            else if (line == "OPEN") OpenScanner(null);
        }

        /// <summary>Sends a request to the running instance. Returns false if it couldn't be reached.</summary>
        public static bool SendToRunning(string message)
        {
            try
            {
                using (var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    c.Connect(3000);
                    var bytes = Encoding.UTF8.GetBytes(message + "\n");
                    c.Write(bytes, 0, bytes.Length);
                    c.Flush();
                }
                return true;
            }
            catch { return false; }
        }
    }
}
