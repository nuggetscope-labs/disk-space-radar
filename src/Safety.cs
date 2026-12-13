using System;
using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace DiskRadar
{
    /// <summary>Everything that removes files goes through here: Recycle Bin only, never permanent delete,
    /// and Windows' own files are refused.</summary>
    public static class Safety
    {
        private static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

        private static readonly string[] BlockedNames =
        {
            "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log.tmp", "$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "bootmgr"
        };

        /// <summary>Why this path must not be removed, or null if it may be.</summary>
        public static string BlockedReason(string path)
        {
            if (string.IsNullOrEmpty(path)) return "No path.";
            string full = path.TrimEnd('\\');
            if (full.Length <= 2) return "A whole drive cannot be sent to the Recycle Bin.";
            if (IsUnder(full, WinDir)) return "This is part of Windows itself. Use Windows Settings > System > Storage > Temporary files to clean it safely.";
            string name = Path.GetFileName(full);
            string parent = Path.GetDirectoryName(full) ?? string.Empty;
            foreach (var b in BlockedNames)
                if (name.Equals(b, StringComparison.OrdinalIgnoreCase) && parent.Length <= 3) return "This is a Windows system file or folder that Windows manages itself.";
            return null;
        }

        /// <summary>A caution shown before removing something that apps may still need, or null.</summary>
        public static string WarningFor(string path)
        {
            if (Contains(path, @"\Program Files") || Contains(path, @"\ProgramData\"))
                return "This belongs to an installed program. To remove a program, uninstall it from Windows Settings > Apps instead, or it may stop working.";
            if (Contains(path, @"\AppData\"))
                return "This is app data. The app that made it may lose settings, sign-ins or downloads. Close that app first.";
            if (Contains(path, @"\Users\") && path.TrimEnd('\\').Split('\\').Length <= 3)
                return "This is a whole user profile folder.";
            return null;
        }

        public static string Recycle(string path, bool isDir)
        {
            string blocked = BlockedReason(path);
            if (blocked != null) return blocked;
            try
            {
                if (isDir) FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                else FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                return null;
            }
            catch (OperationCanceledException) { return "cancelled."; }
            catch (Exception ex) { return ex.Message; }
        }

        private static bool Contains(string path, string frag)
        {
            return path.IndexOf(frag, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            return path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
