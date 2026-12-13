using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DiskRadar
{
    /// <summary>
    /// The "Clean up" pages: temporary files, the Recycle Bin and old downloads.
    /// Temporary files are deleted for good (that is what they are for); everything else goes to the Recycle Bin.
    /// </summary>
    public static class Cleanup
    {
        // ------------------------------------------------------------------ temporary files

        /// <summary>Your own temporary folder (%TEMP%). Windows' shared temp folder needs administrator rights, so it is left alone.</summary>
        public static string TempFolder
        {
            get { try { return Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'); } catch { return null; } }
        }

        /// <summary>Files changed in the last day are left alone: an installer or app may still be using them.</summary>
        public static readonly TimeSpan KeepRecent = TimeSpan.FromHours(24);

        public sealed class TempItem
        {
            public string Path, Name;
            public bool IsFolder;
            public long Size, Files;
            public DateTime Newest;
        }

        /// <summary>Everything directly inside the temp folder, with sizes (folders include their contents), biggest first.</summary>
        public static List<TempItem> ReadTemp(CancellationToken token)
        {
            var list = new List<TempItem>();
            string root = TempFolder;
            if (root == null || !Directory.Exists(root)) return list;
            var di = new DirectoryInfo(root);
            FileSystemInfo[] entries;
            try { entries = di.GetFileSystemInfos(); } catch { return list; }
            foreach (var e in entries)
            {
                if (token.IsCancellationRequested) break;
                var it = new TempItem { Path = e.FullName, Name = e.Name, IsFolder = e is DirectoryInfo };
                try
                {
                    if (it.IsFolder)
                    {
                        if ((e.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        Measure((DirectoryInfo)e, it, token, 0);
                    }
                    else { it.Size = ((FileInfo)e).Length; it.Files = 1; it.Newest = e.LastWriteTime; }
                }
                catch { }
                list.Add(it);
            }
            return list.OrderByDescending(x => x.Size).ToList();
        }

        private static void Measure(DirectoryInfo d, TempItem it, CancellationToken token, int depth)
        {
            if (token.IsCancellationRequested || depth > 40) return;
            if (d.LastWriteTime > it.Newest) it.Newest = d.LastWriteTime;
            try
            {
                foreach (var f in d.EnumerateFiles())
                {
                    try { it.Size += f.Length; it.Files++; if (f.LastWriteTime > it.Newest) it.Newest = f.LastWriteTime; } catch { }
                }
                foreach (var s in d.EnumerateDirectories())
                    if ((s.Attributes & FileAttributes.ReparsePoint) == 0) Measure(s, it, token, depth + 1);
            }
            catch { }
        }

        /// <summary>
        /// Deletes temporary files older than a day. Files in use are skipped, folder links are never followed,
        /// and nothing outside the temp folder is touched. Returns bytes freed, files deleted and files skipped.
        /// </summary>
        public static void CleanTemp(CancellationToken token, out long freed, out int deleted, out int skipped)
        {
            freed = 0; deleted = 0; skipped = 0;
            string root = TempFolder;
            if (root == null || !Directory.Exists(root) || root.Length < 8) return;   // never a drive root
            DateTime cutoff = DateTime.Now - KeepRecent;
            CleanDir(new DirectoryInfo(root), root, cutoff, token, ref freed, ref deleted, ref skipped, 0);
        }

        private static void CleanDir(DirectoryInfo d, string root, DateTime cutoff, CancellationToken token, ref long freed, ref int deleted, ref int skipped, int depth)
        {
            if (token.IsCancellationRequested || depth > 40) return;
            if (!d.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
            FileInfo[] files; DirectoryInfo[] dirs;
            try { files = d.GetFiles(); dirs = d.GetDirectories(); } catch { skipped++; return; }
            foreach (var f in files)
            {
                if (token.IsCancellationRequested) return;
                try
                {
                    if (f.LastWriteTime > cutoff || f.CreationTime > cutoff) { skipped++; continue; }
                    long len = f.Length;
                    if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly;
                    f.Delete();
                    freed += len; deleted++;
                }
                catch { skipped++; }   // in use or protected: leave it
            }
            foreach (var s in dirs)
            {
                if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue;   // never follow links out of temp
                CleanDir(s, root, cutoff, token, ref freed, ref deleted, ref skipped, depth + 1);
                try { if (!s.EnumerateFileSystemInfos().Any() && s.LastWriteTime <= cutoff) s.Delete(); } catch { }
            }
        }

        // ------------------------------------------------------------------ Recycle Bin

        public sealed class BinInfo { public string Drive; public long Size, Items; }

        /// <summary>What the Recycle Bin holds on each drive.</summary>
        public static List<BinInfo> ReadRecycleBin()
        {
            var list = new List<BinInfo>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    var q = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                    if (SHQueryRecycleBin(d.RootDirectory.FullName, ref q) != 0) continue;
                    if (q.i64NumItems > 0 || q.i64Size > 0)
                        list.Add(new BinInfo { Drive = d.Name.TrimEnd('\\'), Size = q.i64Size, Items = q.i64NumItems });
                }
                catch { }
            }
            return list.OrderByDescending(b => b.Size).ToList();
        }

        /// <summary>Empties the Recycle Bin on every drive. Permanent: the caller asks first.</summary>
        public static bool EmptyRecycleBin()
        {
            const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOSOUND = 0x4;
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOSOUND);
            return hr == 0 || hr == unchecked((int)0x8000FFFF);   // E_UNEXPECTED: it was already empty
        }

        public static void OpenRecycleBin()
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "shell:RecycleBinFolder"); } catch { }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        // ------------------------------------------------------------------ old downloads

        public const int OldMonths = 6;

        /// <summary>The user's Downloads folder (wherever they moved it).</summary>
        public static string DownloadsFolder
        {
            get
            {
                IntPtr p;
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) == 0)
                {
                    try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        /// <summary>
        /// Files in Downloads (and its sub-folders) downloaded or last changed more than six months ago, biggest first.
        /// The "last opened" date is not used: search indexers and antivirus reset it, and copying files resets "created".
        /// </summary>
        public static List<FileEntry> OldDownloads(CancellationToken token, out long totalFiles)
        {
            totalFiles = 0;
            var list = new List<FileEntry>();
            string root = DownloadsFolder;
            if (root == null || !Directory.Exists(root)) return list;
            DateTime cutoff = DateTime.Now.AddMonths(-OldMonths);
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0 && !token.IsCancellationRequested)
            {
                var d = stack.Pop();
                try
                {
                    foreach (var f in d.EnumerateFiles())
                    {
                        totalFiles++;
                        try
                        {
                            if ((f.Attributes & (FileAttributes)0x400000) != 0) continue;   // online-only cloud file
                            DateTime used = f.LastWriteTime;   // the download or last-edit date; kept when files are copied to a new PC
                            if (used > cutoff) continue;
                            list.Add(new FileEntry { Path = f.FullName, Name = f.Name, Folder = f.DirectoryName, Ext = f.Extension.ToLowerInvariant(), Size = f.Length, Modified = used });
                        }
                        catch { }
                    }
                    foreach (var s in d.EnumerateDirectories())
                        if ((s.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(s);
                }
                catch { }
            }
            return list.OrderByDescending(f => f.Size).ToList();
        }


        [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
    }
}
