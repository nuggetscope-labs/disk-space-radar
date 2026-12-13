using System;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace DiskRadar
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WIN32_FIND_DATAW
    {
        public uint dwFileAttributes;
        public FILETIME ftCreationTime;
        public FILETIME ftLastAccessTime;
        public FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0; // reparse tag when the reparse-point attribute is set
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
    }

    /// <summary>Win32 directory listing: much faster than .NET's, and works with paths over 260 characters.</summary>
    internal static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileExW(string lpFileName, int fInfoLevelId, out WIN32_FIND_DATAW lpFindFileData,
                                                     int fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll")]
        public static extern bool FindClose(IntPtr hFindFile);

        public static readonly IntPtr Invalid = new IntPtr(-1);
        public const int FindExInfoBasic = 1;
        public const int FindExSearchNameMatch = 0;
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        public const uint ATTR_DIRECTORY = 0x10;
        public const uint ATTR_REPARSE = 0x400;
        public const uint ATTR_OFFLINE = 0x1000;
        public const uint ATTR_RECALL_ON_OPEN = 0x40000;
        public const uint ATTR_RECALL_ON_DATA_ACCESS = 0x400000;
        public const uint CLOUD_ONLY = ATTR_OFFLINE | ATTR_RECALL_ON_OPEN | ATTR_RECALL_ON_DATA_ACCESS;

        public const uint TAG_MOUNT_POINT = 0xA0000003; // junctions such as "Application Data"
        public const uint TAG_SYMLINK = 0xA000000C;

        public static string LongPath(string path)
        {
            if (path.StartsWith(@"\\?\")) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public static string Combine(string dir, string name)
        {
            return dir.EndsWith(@"\") ? dir + name : dir + @"\" + name;
        }

        public static long Size(ref WIN32_FIND_DATAW d)
        {
            return ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
        }

        public static DateTime ToLocal(FILETIME ft)
        {
            long v = ((long)(uint)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;
            try { return DateTime.FromFileTimeUtc(v).ToLocalTime(); } catch { return DateTime.MinValue; }
        }

        /// <summary>A link to another folder (junction or symbolic link): skipped so nothing is counted twice.</summary>
        public static bool IsFolderLink(ref WIN32_FIND_DATAW d)
        {
            return (d.dwFileAttributes & ATTR_REPARSE) != 0 && (d.dwReserved0 == TAG_MOUNT_POINT || d.dwReserved0 == TAG_SYMLINK);
        }
    }
}
