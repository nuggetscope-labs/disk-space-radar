using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace DiskRadar
{
    public static class Program
    {
        /// <summary>
        /// DiskRadar.exe            opens the scanner (and starts the widget and tray icon)
        /// DiskRadar.exe [folder]   opens the scanner and scans that folder
        /// DiskRadar.exe --tray     starts only the widget and tray icon (used at Windows start-up)
        /// If the app is already running, the request is handed to it.
        /// </summary>
        [STAThread]
        public static int Main(string[] args)
        {
            bool trayOnly = false;
            string path = null;
            foreach (var a in args)
            {
                if (string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)) trayOnly = true;
                else if (string.Equals(a, "--hide-labels", StringComparison.OrdinalIgnoreCase)) Settings.HideLabels = true;
                else if (a.StartsWith("--", StringComparison.Ordinal)) { }   // --light / --dark are read by Theme
                else if (path == null && a.Length > 0) path = a.Trim().TrimEnd('"');
            }
            if (path != null && path.Length == 2 && path[1] == ':') path += "\\";   // "D:" from the drive menu

            Log("start " + AppInfo.VersionText + (args.Length > 0 ? "  args: " + string.Join(" ", args) : ""));
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log("CRASH " + e.ExceptionObject);

            bool first;
            using (var mutex = new Mutex(true, "DiskSpaceRadar.SingleInstance", out first))
            {
                if (!first)
                {
                    Log("already running, handing over");
                    if (trayOnly) return 0;   // already running
                    string msg = path != null && Directory.Exists(path) ? "SCAN\t" + path : "OPEN";
                    if (!TrayApp.SendToRunning(msg))
                        MessageBox.Show("Disk Space Radar is already running. Find it in the tray, next to the clock.", "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Information);
                    return 0;
                }

                // At sign-in Windows starts us before the taskbar exists; the widget needs it, so wait for it (up to 2 minutes).
                if (trayOnly)
                {
                    int waited = 0;
                    while (WinApi.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero && waited < 120) { Thread.Sleep(1000); waited++; }
                    if (waited > 0) Log("waited " + waited + " s for the taskbar");
                }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Theme.Install();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Log("error " + e.Exception);
                    MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Handled = true;
                };
                app.Exit += (s, e) => Log("exit " + e.ApplicationExitCode);
                var tray = new TrayApp();
                app.Startup += (s, e) => StartTray(tray, !trayOnly, path, 1);
                return app.Run();
            }
        }

        /// <summary>Starts the tray app; if that fails (Windows still starting up), tries again a little later.</summary>
        private static void StartTray(TrayApp tray, bool openScanner, string path, int attempt)
        {
            try
            {
                tray.Start(openScanner, path);
                Log("running" + (attempt > 1 ? " (attempt " + attempt + ")" : ""));
            }
            catch (Exception ex)
            {
                Log("start failed (attempt " + attempt + "): " + ex);
                if (attempt >= 4)
                {
                    MessageBox.Show("Disk Space Radar could not start:\n\n" + ex.Message, "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Application.Current.Shutdown(1);
                    return;
                }
                tray.Reset();
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10 * attempt) };
                t.Tick += (s, e) => { t.Stop(); StartTray(tray, openScanner, path, attempt + 1); };
                t.Start();
            }
        }

        /// <summary>A short record of starts, stops and errors in %APPDATA%\DiskSpaceRadar\startup.log.</summary>
        public static void Log(string line)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskSpaceRadar");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "startup.log");
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 200 * 1024) File.Delete(file);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            }
            catch { }
        }
    }
}
