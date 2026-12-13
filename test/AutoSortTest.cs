using System;
using System.IO;
using System.Linq;
using System.Threading;
using DiskRadar;

// Headless checks of the Downloads auto-sorter (not shipped). Run in-process:
// AutoSortTest.Run(@"D:\SortTest", @"C:\...\OtherDriveTest") — the second folder must be on another drive.
public static class AutoSortTest
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }

    public static int Run(string folder, string other)
    {
        fails = 0;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        if (Directory.Exists(other)) Directory.Delete(other, true);
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(other);
        AutoSort.DocsOverride = Path.Combine(other, "Downloads-Docs");   // documents cross drives: tests the copy path
        AutoSort.AppDirOverride = Path.Combine(other, "AppData");

        DateTime old = DateTime.Now.AddDays(-10);
        Make(folder, "clip.mp4", 3000, old);
        Make(folder, "report.pdf", 2000, old);
        Make(folder, "pack.zip", 1500, old);
        Make(folder, "setup.exe", 1200, old);
        Make(folder, "photo.JPG", 800, old);
        Make(folder, "thing.xyz", 100, old);
        Make(folder, "fresh.mp4", 500, DateTime.Now);
        Make(folder, "loading.mp4.crdownload", 700, old);
        Make(folder, "desktop.ini", 10, old);
        string hidden = Make(folder, "secret.dat", 10, old);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(folder, "Project"));
        Make(Path.Combine(folder, "Project"), "inner.mp4", 400, old);
        Directory.CreateDirectory(Path.Combine(folder, "Videos"));
        Make(Path.Combine(folder, "Videos"), "clip.mp4", 999, old);     // a different file already has the name
        string locked = Make(folder, "busy.png", 300, old);

        var plan = AutoSort.Plan(folder, 7);
        var names = plan.Select(i => i.File.Name).OrderBy(n => n).ToArray();
        Check(string.Join(",", names) == "busy.png,clip.mp4,pack.zip,photo.JPG,report.pdf,setup.exe,thing.xyz",
              "plan: only old loose files (" + string.Join(", ", names) + ")");
        Check(plan.First(i => i.File.Name == "report.pdf").Group == "Documents" && plan.First(i => i.File.Name == "photo.JPG").Group == "Images" &&
              plan.First(i => i.File.Name == "pack.zip").Group == "Compressed" && plan.First(i => i.File.Name == "setup.exe").Group == "Programs" &&
              plan.First(i => i.File.Name == "thing.xyz").Group == "Other", "plan: groups by type");
        Check(AutoSort.Plan(folder, 0).Any(i => i.File.Name == "fresh.mp4"), "plan: 0 days includes today's download");

        AutoSort.Result r;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = AutoSort.Run(folder, plan, CancellationToken.None);
        Check(r.Moved == 6 && r.InUse == 1 && r.Failed == 0, string.Format("run: moved {0}, in use {1}, failed {2}", r.Moved, r.InUse, r.Failed));
        Check(File.Exists(locked), "run: a file in use stays where it is");
        Check(File.Exists(Path.Combine(folder, "Videos", "clip (2).mp4")) && new FileInfo(Path.Combine(folder, "Videos", "clip.mp4")).Length == 999,
              "run: name taken -> both kept, old one untouched");
        string doc = Path.Combine(AutoSort.DocsFolder, "report.pdf");
        Check(File.Exists(doc) && new FileInfo(doc).Length == 2000 && Math.Abs((File.GetLastWriteTime(doc) - old).TotalSeconds) < 2,
              "run: document copied to the other drive, size and date kept");
        Check(!File.Exists(Path.Combine(folder, "report.pdf")) && !File.Exists(doc + ".partial"), "run: original removed only after the copy, no .partial left");
        Check(File.Exists(Path.Combine(folder, "Images", "photo.JPG")) && File.Exists(Path.Combine(folder, "Other", "thing.xyz")) &&
              File.Exists(Path.Combine(folder, "Programs", "setup.exe")) && File.Exists(Path.Combine(folder, "Compressed", "pack.zip")), "run: files in their folders");
        Check(File.Exists(Path.Combine(folder, "fresh.mp4")) && File.Exists(Path.Combine(folder, "loading.mp4.crdownload")) &&
              File.Exists(Path.Combine(folder, "Project", "inner.mp4")) && File.Exists(hidden), "run: new, unfinished, hidden and sub-folder files left alone");
        Check(File.ReadAllLines(AutoSort.LogPath).Length == 6, "log: one line per move");
        Check(AutoSort.CanUndo, "undo available");

        var u = AutoSort.Undo();
        Check(u.Moved == 6 && u.Failed == 0, "undo: put back " + u.Moved);
        Check(File.Exists(Path.Combine(folder, "clip.mp4")) && new FileInfo(Path.Combine(folder, "clip.mp4")).Length == 3000 &&
              File.Exists(Path.Combine(folder, "report.pdf")) && File.Exists(Path.Combine(folder, "thing.xyz")), "undo: files back at their old paths");
        Check(new FileInfo(Path.Combine(folder, "Videos", "clip.mp4")).Length == 999, "undo: the file that was already there is untouched");
        Check(!AutoSort.CanUndo, "undo: nothing left to undo");
        Check(AutoSort.Plan(folder, 7).Count == 7, "plan again: the same 7 files");

        AutoSort.DocsOverride = null;
        AutoSort.AppDirOverride = null;
        Directory.Delete(folder, true);
        Directory.Delete(other, true);
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails;
    }

    static string Make(string dir, string name, int size, DateTime when)
    {
        string p = Path.Combine(dir, name);
        File.WriteAllBytes(p, new byte[size]);
        File.SetLastWriteTime(p, when);
        return p;
    }
}
