using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DiskRadar;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]

// Headless checks of the Disk Space Radar engine (not shipped).
// Usage: EngineTest.exe <fixtureDirOnOneDrive> <destDirOnAnotherDrive> [driveToScan...]
class EngineTest
{
    static int fails = 0;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }

    static int Main(string[] args)
    {
        string fix = args[0], dest = args[1];

        // ---------- fixture: fake footage + normal files + a 300-char path
        if (Directory.Exists(fix)) RemoveTree(fix);
        if (Directory.Exists(dest)) RemoveTree(dest);
        string day1 = Path.Combine(fix, "Insta360", "2026-12-01");
        string day2 = Path.Combine(fix, "Insta360", "2026-12-02");
        Directory.CreateDirectory(day1); Directory.CreateDirectory(day2);
        Write(Path.Combine(day1, "VID_001.insv"), 3000000);
        Write(Path.Combine(day1, "VID_001.lrv"), 400000);
        Write(Path.Combine(day2, "VID_002.insv"), 5000000);
        Write(Path.Combine(day2, "IMG_003.insp"), 900000);
        Write(Path.Combine(fix, "big_installer.exe"), 7000000);
        Write(Path.Combine(fix, "notes.txt"), 1000);
        string deep = @"\\?\" + fix + string.Concat(Enumerable.Repeat(@"\" + new string('d', 60), 5));
        Directory.CreateDirectory(deep);
        File.WriteAllBytes(deep + @"\long.mp4", new byte[123456]);
        long expected = 3000000 + 400000 + 5000000 + 900000 + 7000000 + 1000 + 123456;

        var r = new Scanner().Scan(fix, CancellationToken.None);
        Check(r.Root.Size == expected, string.Format("fixture total exact ({0:N0} = {1:N0} bytes)", r.Root.Size, expected));
        Check(r.Files == 7, "file count includes the 300+ char path file (" + r.Files + ")");
        Check(r.Largest.Count > 0 && r.Largest[0].Name == "big_installer.exe", "largest file first");
        Check(r.ByType["360° camera footage"].Count == 4, "4 camera files found by type (.insv/.insp/.lrv)");
        Check(r.Categories.First(c => c.Name == "360° camera footage").Size == 9300000, "camera footage category size");
        var insta = r.Root.Children.First(c => c.Name == "Insta360");
        Check(insta.Size == 9300000 && insta.Children.Count == 2, "folder tree sizes roll up");
        Check(Scanner.ListFiles(day1, 10).Count == 2, "ListFiles lists a folder's own files");

        // ---------- safety rules
        Check(Safety.BlockedReason(@"C:\Windows\System32") != null, "Windows folder is blocked");
        Check(Safety.BlockedReason(@"C:\pagefile.sys") != null, "pagefile.sys is blocked");
        Check(Safety.BlockedReason(@"D:\") != null, "whole drive is blocked");
        Check(Safety.BlockedReason(Path.Combine(fix, "notes.txt")) == null, "normal file is allowed");
        Check(Safety.WarningFor(@"C:\Program Files\App\x.dll") != null, "Program Files gets a warning");

        // ---------- mover: copy, verify, delete original, keep folders, keep dates
        var raw = r.ByType["360° camera footage"].Where(f => f.Ext != ".lrv").ToList();
        DateTime stamp = File.GetLastWriteTimeUtc(Path.Combine(day1, "VID_001.insv"));
        // a file already at the destination must be left alone on both sides
        Directory.CreateDirectory(Path.Combine(dest, "Insta360", "2026-12-02"));
        Write(Path.Combine(dest, "Insta360", "2026-12-02", "IMG_003.insp"), 10);
        var m = new FootageMover(raw, fix, dest);
        m.Run(CancellationToken.None);
        Check(m.Moved == 2 && m.Skipped == 1 && m.Errors.Count == 0, string.Format("moved 2, skipped existing 1, errors 0 (got {0}/{1}/{2})", m.Moved, m.Skipped, m.Errors.Count));
        Check(File.Exists(Path.Combine(dest, "Insta360", "2026-12-01", "VID_001.insv")) && new FileInfo(Path.Combine(dest, "Insta360", "2026-12-01", "VID_001.insv")).Length == 3000000, "moved file present at destination, full size, same folders");
        Check(!File.Exists(Path.Combine(day1, "VID_001.insv")), "original removed only after copy");
        Check(File.Exists(Path.Combine(day2, "IMG_003.insp")) && new FileInfo(Path.Combine(dest, "Insta360", "2026-12-02", "IMG_003.insp")).Length == 10, "existing destination file not overwritten, original kept");
        Check(File.GetLastWriteTimeUtc(Path.Combine(dest, "Insta360", "2026-12-01", "VID_001.insv")) == stamp, "modified date preserved");
        Check(File.Exists(Path.Combine(day1, "VID_001.lrv")), ".lrv preview not moved");
        Check(!Directory.EnumerateFiles(dest, "*.partial", SearchOption.AllDirectories).Any(), "no .partial files left");

        // ---------- mover: Stop mid-copy loses nothing
        string big = Path.Combine(fix, "Insta360", "2026-12-03");
        Directory.CreateDirectory(big);
        Write(Path.Combine(big, "VID_BIG.insv"), 600000000);
        var bigEntry = new FileEntry { Path = Path.Combine(big, "VID_BIG.insv"), Name = "VID_BIG.insv", Ext = ".insv", Size = 600000000 };
        var cts = new CancellationTokenSource();
        var m2 = new FootageMover(new List<FileEntry> { bigEntry }, fix, dest);
        var th = new Thread(() => m2.Run(cts.Token));
        th.Start();
        while (m2.DoneBytes < 50000000 && th.IsAlive) Thread.Sleep(5);
        cts.Cancel();
        th.Join();
        Check(File.Exists(bigEntry.Path) && new FileInfo(bigEntry.Path).Length == 600000000, "Stop mid-copy: original intact");
        Check(!File.Exists(m2.TargetFor(bigEntry.Path)) && !File.Exists(m2.TargetFor(bigEntry.Path) + ".partial"), "Stop mid-copy: half copy cleaned up");
        Check(!m2.Running, "mover reports finished");

        RemoveTree(fix);
        RemoveTree(dest);

        // ---------- clean up: temporary files (in a fake temp folder, never the real one)
        string fakeTemp = Path.Combine(Path.GetDirectoryName(fix.TrimEnd('\\')), "FakeTemp");
        if (Directory.Exists(fakeTemp)) RemoveTree(fakeTemp);
        Directory.CreateDirectory(Path.Combine(fakeTemp, "OldInstaller"));
        string oldF = Path.Combine(fakeTemp, "old.tmp"), newF = Path.Combine(fakeTemp, "new.tmp"), lockedF = Path.Combine(fakeTemp, "locked.tmp");
        string oldSub = Path.Combine(fakeTemp, "OldInstaller", "setup.cab");
        foreach (var p in new[] { oldF, newF, lockedF, oldSub }) Write(p, 1000);
        var past = DateTime.Now.AddDays(-3);
        foreach (var p in new[] { oldF, lockedF, oldSub }) { File.SetCreationTime(p, past); File.SetLastWriteTime(p, past); }
        Directory.SetLastWriteTime(Path.Combine(fakeTemp, "OldInstaller"), past);
        string realTmp = Environment.GetEnvironmentVariable("TMP");
        Environment.SetEnvironmentVariable("TMP", fakeTemp);
        Check(Cleanup.TempFolder.Equals(fakeTemp, StringComparison.OrdinalIgnoreCase), "temp folder follows %TMP% (test uses a fake one)");
        var items = Cleanup.ReadTemp(CancellationToken.None);
        Check(items.Count == 4 && items.Sum(x => x.Size) == 4000, "temp folder measured (4 items, 4,000 bytes)");
        long freedT; int delT, skipT;
        using (new FileStream(lockedF, FileMode.Open, FileAccess.Read, FileShare.None))
            Cleanup.CleanTemp(CancellationToken.None, out freedT, out delT, out skipT);
        Environment.SetEnvironmentVariable("TMP", realTmp);
        Check(!File.Exists(oldF) && !File.Exists(oldSub), "old temp files deleted");
        Check(File.Exists(newF), "temp file changed in the last 24 hours kept");
        Check(File.Exists(lockedF), "temp file in use kept");
        Check(!Directory.Exists(Path.Combine(fakeTemp, "OldInstaller")), "emptied old temp folder removed");
        Check(freedT == 2000 && delT == 2 && skipT == 2, "temp clean-up counts (2 deleted, 2 kept)");
        RemoveTree(fakeTemp);

        // ---------- clean up: read-only checks on this PC
        var bins = Cleanup.ReadRecycleBin();
        Check(bins != null, "Recycle Bin can be read (" + bins.Sum(b => b.Items) + " items)");
        long seenDl;
        var oldDl = Cleanup.OldDownloads(CancellationToken.None, out seenDl);
        Check(oldDl.All(f => f.Modified < DateTime.Now.AddMonths(-Cleanup.OldMonths).AddDays(1)), "old downloads are all older than " + Cleanup.OldMonths + " months (" + oldDl.Count + " of " + seenDl + ")");

        // ---------- update check (reads GitHub's public release list)
        var up = Updates.Check();
        Console.WriteLine("INFO  update check: " + (up.Ok ? "latest release " + up.Latest + ", this build " + AppInfo.Version + ", newer: " + up.Newer : up.Error));
        Check(up.Ok, "latest release version read from GitHub");

        // ---------- real drives: speed and accuracy against Windows' own numbers
        for (int i = 2; i < args.Length; i++)
        {
            var drive = new DriveInfo(args[i]);
            long used = drive.TotalSize - drive.TotalFreeSpace;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new Scanner().Scan(args[i], CancellationToken.None);
            double pct = 100.0 * res.Root.Size / used;
            Console.WriteLine(string.Format("REAL  {0} scanned {1:N0} files / {2:N0} folders in {3:N1} s; counted {4:N1} GB of {5:N1} GB used ({6:N0}%); {7} protected folders skipped",
                args[i], res.Files, res.Folders, sw.Elapsed.TotalSeconds, res.Root.Size / 1073741824.0, used / 1073741824.0, pct, res.DeniedFolders));
            foreach (var c in res.Root.Children.Take(5)) Console.WriteLine(string.Format("      {0,8:N1} GB  {1}", c.Size / 1073741824.0, c.FullPath));
            foreach (var c in res.Categories.Take(4)) Console.WriteLine(string.Format("      type  {0,8:N1} GB  {1}", c.Size / 1073741824.0, c.Name));
            foreach (var kv in res.ByType.OrderByDescending(x => x.Value.Sum(f => f.Size)).Take(3)) Console.WriteLine(string.Format("      {0}: top {1} files listed", kv.Key, kv.Value.Count));
            Check(pct > 60 && pct < 115, args[i] + " counted size is close to Windows' used space");
        }

        Console.WriteLine(fails == 0 ? "ALL CHECKS PASSED" : fails + " CHECK(S) FAILED");
        return fails;
    }

    static void RemoveTree(string dir)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c rd /s /q \"\\\\?\\" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true });
        p.WaitForExit();
    }

    static void Write(string path, int size)
    {
        using (var fs = new FileStream(path, FileMode.Create)) fs.SetLength(size);
    }
}
