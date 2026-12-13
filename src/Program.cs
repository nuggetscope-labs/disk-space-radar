using System;
using System.Threading;
using System.Windows;

namespace DiskRadar
{
    public static class Program
    {
        /// <summary>DiskRadar.exe [folder]: opens and scans that folder right away.</summary>
        [STAThread]
        public static int Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "DiskSpaceRadar.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Disk Space Radar is already open.", "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Information);
                    return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                Theme.Install();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Handled = true;
                };
                var win = new MainWindow(args.Length > 0 ? args[0] : null);
                return app.Run(win);
            }
        }
    }
}
