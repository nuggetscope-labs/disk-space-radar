using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiskRadar;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]

// Renders Disk Space Radar to PNG files off-screen (not shipped). Usage: UiShot.exe <pathToScan> <outDir>
class UiShot
{
    [STAThread]
    static void Main(string[] args)
    {
        string scan = args[0], outDir = args[1];
        Directory.CreateDirectory(outDir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Install();
        var win = new MainWindow(null) { ShowActivated = false, Left = -6000, Top = -6000, WindowStartupLocation = WindowStartupLocation.Manual };
        win.Show();
        var t = typeof(MainWindow);
        var fResult = t.GetField("_result", BindingFlags.NonPublic | BindingFlags.Instance);
        var fTab = t.GetField("_tab", BindingFlags.NonPublic | BindingFlags.Instance);
        var fCurrent = t.GetField("_current", BindingFlags.NonPublic | BindingFlags.Instance);
        var mRender = t.GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var mScan = t.GetMethod("StartScan", BindingFlags.NonPublic | BindingFlags.Instance);

        int step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (s, e) =>
        {
            switch (step)
            {
                case 0: Snap(win, Path.Combine(outDir, "0-start.png")); mScan.Invoke(win, new object[] { scan }); step++; break;
                case 1: Snap(win, Path.Combine(outDir, "1-scanning.png")); step++; break;
                case 2: if (fResult.GetValue(win) != null) step++; break;
                case 3: Snap(win, Path.Combine(outDir, "2-folders.png")); step++; break;
                case 4:
                    var root = (DirNode)fCurrent.GetValue(win);
                    if (root.Children.Count > 0) { fCurrent.SetValue(win, root.Children[0]); mRender.Invoke(win, null); }
                    step++; break;
                case 5: Snap(win, Path.Combine(outDir, "3-drilldown.png")); step++; break;
                case 6: fTab.SetValue(win, "Largest files"); mRender.Invoke(win, null); step++; break;
                case 7: Snap(win, Path.Combine(outDir, "4-largest.png")); fTab.SetValue(win, "File types"); mRender.Invoke(win, null); step++; break;
                case 8: Snap(win, Path.Combine(outDir, "5-types.png")); step++; break;
                default: timer.Stop(); win.Close(); app.Shutdown(); break;
            }
        };
        timer.Start();
        app.Run();
    }

    /// <summary>Privacy for published screenshots: only C: and D: cards stay, with a generic label
    /// instead of the real volume name (which can be a computer name or an email address).</summary>
    static void HideDriveNames(Window w)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var cloud = typeof(MainWindow).GetField("_navCloud", flags);
        if (cloud != null) ((UIElement)cloud.GetValue(w)).Visibility = Visibility.Collapsed;   // cloud drive names can be email addresses
        var field = typeof(MainWindow).GetField("_navDrives", flags);
        if (field == null) return;
        var drives = (System.Windows.Controls.Panel)field.GetValue(w);
        for (int i = drives.Children.Count - 1; i >= 0; i--)
        {
            var card = drives.Children[i];
            var name = FindDriveName(card);
            if (name == null) continue;
            char letter = name.Text[0];
            if (letter != 'C' && letter != 'D') drives.Children.RemoveAt(i);
            else name.Text = letter + ":   Local Disk";
        }
    }

    static System.Windows.Controls.TextBlock FindDriveName(object node)
    {
        var tb = node as System.Windows.Controls.TextBlock;
        if (tb != null && System.Text.RegularExpressions.Regex.IsMatch(tb.Text ?? "", @"^[A-Z]:\s{3}")) return tb;
        var dep = node as DependencyObject;
        if (dep == null) return null;
        foreach (var child in LogicalTreeHelper.GetChildren(dep))
        {
            var found = FindDriveName(child);
            if (found != null) return found;
        }
        return null;
    }

    static void Snap(Window w, string path)
    {
        HideDriveNames(w);
        w.UpdateLayout();
        var el = (FrameworkElement)w.Content;
        var rtb = new RenderTargetBitmap((int)el.ActualWidth + 48, (int)el.ActualHeight + 18, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
        {
            dc.DrawRectangle(Theme.WindowBg, null, new Rect(0, 0, el.ActualWidth + 48, el.ActualHeight + 18));
        }
        rtb.Render(bg);
        rtb.Render(w);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(path)) enc.Save(fs);
        Console.WriteLine("saved " + path);
    }
}
