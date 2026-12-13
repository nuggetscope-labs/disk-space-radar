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

            bool first;
            using (var mutex = new Mutex(true, "DiskSpaceRadar.SingleInstance", out first))
            {
                if (!first)
                {
                    if (trayOnly) return 0;   // already running
                    string msg = path != null && Directory.Exists(path) ? "SCAN\t" + path : "OPEN";
                    if (!TrayApp.SendToRunning(msg))
                        MessageBox.Show("Disk Space Radar is already running. Find it in the tray, next to the clock.", "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Information);
                    return 0;
                }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Theme.Install();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Handled = true;
                };
                var tray = new TrayApp();
                app.Startup += (s, e) => tray.Start(!trayOnly, path);
                return app.Run();
            }
        }
    }
}
