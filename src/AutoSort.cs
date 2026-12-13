using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DiskRadar
{
    /// <summary>
    /// Keeps a Downloads folder tidy: loose files older than a few days move into folders by type
    /// (Videos, Images, Audio, Programs, Compressed, Scripts &amp; Misc, Other inside Downloads; documents to
    /// Documents\Downloads-Docs). Nothing is deleted or overwritten: a name already taken gets " (2)".
    /// Every move is written to a log, and the last sort can be undone.
    /// </summary>
    public static class AutoSort
    {
        public sealed class Item
        {
            public FileEntry File;
            public string Group;
        }

        public sealed class Result
        {
            public int Moved, InUse, Failed;
            public long MovedBytes;
            public string FirstError;
        }

        public const string DocsGroup = "Documents";
        public static readonly string[] Groups = { DocsGroup, "Videos", "Images", "Audio", "Programs", "Compressed", "Scripts & Misc", "Other" };
        public static readonly int[] DayChoices = { 1, 3, 7, 14, 30 };

        private static int _busy;   // one sort at a time (the daily run and the button)

        private static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "desktop.ini", "thumbs.db", ".ds_store" };
        // downloads still in progress
        private static readonly HashSet<string> Unfinished = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload", ".!ut", ".aria2", ".!qb", ".fdmdownload" };

        /// <summary>Set by the engine tests so the log and undo list go to a test folder.</summary>
        public static string AppDirOverride;
        private static string AppDir { get { return AppDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskSpaceRadar"); } }
        public static string LogPath { get { return Path.Combine(AppDir, "autosort-log.txt"); } }
        private static string UndoPath { get { return Path.Combine(AppDir, "autosort-last.txt"); } }

        /// <summary>The folder to keep tidy: the one chosen in the app, else Windows' Downloads folder.</summary>
        public static string Folder(Settings s)
        {
            string f = s == null ? null : s.AutoSortFolder;
            return string.IsNullOrEmpty(f) ? Cleanup.DownloadsFolder : f;
        }

        /// <summary>Set by the engine tests so documents go to a test folder.</summary>
        public static string DocsOverride;

        public static string DocsFolder
        {
            get { return DocsOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Downloads-Docs"); }
        }

        public static string GroupFor(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".pdf": case ".doc": case ".docx": case ".odt": case ".rtf": case ".xls": case ".xlsx": case ".xlsm": case ".csv":
                case ".ods": case ".ppt": case ".pptx": case ".odp": case ".epub": case ".mobi": case ".txt": case ".md": case ".pages": case ".key": case ".numbers":
                    return DocsGroup;
                case ".jpg": case ".jpeg": case ".png": case ".gif": case ".webp": case ".bmp": case ".heic": case ".heif": case ".svg": case ".ico":
                case ".tif": case ".tiff": case ".avif": case ".raw": case ".dng": case ".cr2": case ".nef": case ".arw": case ".psd":
                    return "Images";
                case ".mp4": case ".mov": case ".mkv": case ".avi": case ".webm": case ".flv": case ".wmv": case ".m4v": case ".insv": case ".insp":
                case ".mts": case ".m2ts": case ".3gp": case ".mpg": case ".mpeg": case ".ts": case ".lrv": case ".360":
                    return "Videos";
                case ".mp3": case ".wav": case ".m4a": case ".flac": case ".aac": case ".ogg": case ".wma": case ".opus": case ".aiff": case ".mid": case ".midi":
                    return "Audio";
                case ".exe": case ".msi": case ".msix": case ".msixbundle": case ".appx": case ".appxbundle": case ".apk": case ".xapk": case ".msu": case ".cab":
                    return "Programs";
                case ".zip": case ".rar": case ".7z": case ".tar": case ".gz": case ".tgz": case ".txz": case ".xz": case ".bz2": case ".zst": case ".iso": case ".img":
                    return "Compressed";
                case ".py": case ".ps1": case ".bat": case ".cmd": case ".vbs": case ".sh": case ".js": case ".json": case ".xml": case ".html": case ".htm":
                case ".css": case ".sql": case ".winmd": case ".lnk": case ".url": case ".reg": case ".ini": case ".yaml": case ".yml": case ".log":
                    return "Scripts & Misc";
                default:
                    return "Other";
            }
        }

        /// <summary>Where a group's files go.</summary>
        public static string TargetDir(string folder, string group)
        {
            return group == DocsGroup ? DocsFolder : Path.Combine(folder, group);
        }

        /// <summary>The loose files (not those in sub-folders) that would be sorted now, by group then name.</summary>
        public static List<Item> Plan(string folder, int days)
        {
            var list = new List<Item>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
            DateTime cutoff = DateTime.Now.AddDays(-Math.Max(0, days));
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
            {
                try
                {
                    if (Skip.Contains(f.Name) || Unfinished.Contains(f.Extension)) continue;
                    if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary)) != 0) continue;
                    if ((f.Attributes & (FileAttributes)0x400000) != 0) continue;   // online-only cloud file
                    if (f.LastWriteTime > cutoff) continue;                             // still new: leave it at the top
                    if (File.Exists(f.FullName + ".crdownload") || File.Exists(f.FullName + ".part")) continue;
                    string ext = f.Extension.ToLowerInvariant();
                    list.Add(new Item
                    {
                        Group = GroupFor(ext),
                        File = new FileEntry { Path = f.FullName, Name = f.Name, Folder = f.DirectoryName, Ext = ext, Size = f.Length, Modified = f.LastWriteTime }
                    });
                }
                catch { }
            }
            return list.OrderBy(i => Array.IndexOf(Groups, i.Group)).ThenBy(i => i.File.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Moves the files. Returns null when another sort is already running.</summary>
        public static Result Run(string folder, List<Item> items, CancellationToken token)
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
            var r = new Result();
            var undo = new List<string>();
            var log = new List<string>();
            try
            {
                foreach (var it in items)
                {
                    if (token.IsCancellationRequested) break;
                    string src = it.File.Path;
                    if (!File.Exists(src)) continue;
                    try
                    {
                        string dir = TargetDir(folder, it.Group);
                        Directory.CreateDirectory(dir);
                        string dst = Unique(Path.Combine(dir, it.File.Name));
                        long size = new FileInfo(src).Length;
                        SafeMove(src, dst, token);
                        r.Moved++;
                        r.MovedBytes += size;
                        undo.Add(src + "\t" + dst);
                        log.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\t" + src + "\t->\t" + dst);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (IOException ex)
                    {
                        if (InUse(ex)) r.InUse++;
                        else { r.Failed++; if (r.FirstError == null) r.FirstError = it.File.Name + ": " + ex.Message; }
                    }
                    catch (Exception ex)
                    {
                        r.Failed++;
                        if (r.FirstError == null) r.FirstError = it.File.Name + ": " + ex.Message;
                    }
                }
                if (undo.Count > 0)
                {
                    try
                    {
                        Directory.CreateDirectory(AppDir);
                        File.WriteAllLines(UndoPath, undo);
                        File.AppendAllLines(LogPath, log);
                        TrimLog();
                    }
                    catch { }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
            return r;
        }

        public static bool CanUndo { get { try { return File.Exists(UndoPath); } catch { return false; } } }

        /// <summary>Puts the files from the last sort back where they were (only those still in place). Returns null while busy.</summary>
        public static Result Undo()
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
            var r = new Result();
            var log = new List<string>();
            try
            {
                if (!File.Exists(UndoPath)) return r;
                foreach (var line in File.ReadAllLines(UndoPath))
                {
                    var p = line.Split('\t');
                    if (p.Length != 2 || !File.Exists(p[1])) continue;
                    try
                    {
                        string back = Unique(p[0]);
                        long size = new FileInfo(p[1]).Length;
                        Directory.CreateDirectory(Path.GetDirectoryName(back));
                        SafeMove(p[1], back, CancellationToken.None);
                        r.Moved++;
                        r.MovedBytes += size;
                        log.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\t" + p[1] + "\t->\t" + back + "\t(undo)");
                    }
                    catch (IOException ex)
                    {
                        if (InUse(ex)) r.InUse++;
                        else { r.Failed++; if (r.FirstError == null) r.FirstError = Path.GetFileName(p[1]) + ": " + ex.Message; }
                    }
                    catch (Exception ex)
                    {
                        r.Failed++;
                        if (r.FirstError == null) r.FirstError = Path.GetFileName(p[1]) + ": " + ex.Message;
                    }
                }
                if (r.InUse == 0 && r.Failed == 0) File.Delete(UndoPath);
                try { if (log.Count > 0) File.AppendAllLines(LogPath, log); } catch { }
            }
            catch (Exception ex)
            {
                r.Failed++;
                if (r.FirstError == null) r.FirstError = ex.Message;
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
            return r;
        }

        /// <summary>"name.ext", or "name (2).ext", "name (3).ext"… when taken.</summary>
        public static string Unique(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int i = 2; ; i++)
            {
                string c = Path.Combine(dir, stem + " (" + i + ")" + ext);
                if (!File.Exists(c) && !Directory.Exists(c)) return c;
            }
        }

        /// <summary>
        /// On the same drive a move is a rename, which cannot lose data. Across drives: copy to a ".partial" file,
        /// check its size, rename it, and only then remove the original.
        /// </summary>
        private static void SafeMove(string src, string dst, CancellationToken token)
        {
            if (string.Equals(Path.GetPathRoot(src), Path.GetPathRoot(dst), StringComparison.OrdinalIgnoreCase))
            {
                File.Move(src, dst);
                return;
            }
            string partial = dst + ".partial";
            try
            {
                const int buf = 4 * 1024 * 1024;
                var buffer = new byte[buf];
                long srcLen;
                // FileShare.Read: a file another app is still writing is refused here and tried again next time
                using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, buf, FileOptions.SequentialScan))
                using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, buf, FileOptions.WriteThrough))
                {
                    srcLen = input.Length;
                    output.SetLength(srcLen);
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                    }
                    output.Flush(true);
                }
                if (new FileInfo(partial).Length != srcLen) throw new IOException("the copy is incomplete");
                File.Move(partial, dst);
                File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(src));
                File.SetCreationTimeUtc(dst, File.GetCreationTimeUtc(src));
                File.Delete(src);
            }
            catch
            {
                try { if (File.Exists(partial)) File.Delete(partial); } catch { }
                throw;
            }
        }

        private static bool InUse(IOException ex)
        {
            int code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 0xFFFF;
            return code == 32 || code == 33;   // sharing / lock violation
        }

        private static void TrimLog()
        {
            var fi = new FileInfo(LogPath);
            if (!fi.Exists || fi.Length < 1024 * 1024) return;
            var lines = File.ReadAllLines(LogPath);
            File.WriteAllLines(LogPath, lines.Skip(lines.Length / 2));
        }
    }
}
