using System;
using System.Diagnostics;
using System.Reflection;

namespace DiskRadar
{
    /// <summary>Who made the app and where it lives. Shown in the sidebar, in Settings > About and in the file's details.</summary>
    public static class AppInfo
    {
        public const string Name = "Disk Space Radar";
        public const string Author = "NuggetScope";
        public const string AuthorUrl = "https://github.com/nuggetscope-labs";
        public const string RepoUrl = "https://github.com/nuggetscope-labs/disk-space-radar";
        public const string ReleasesUrl = RepoUrl + "/releases/latest";
        public const string Licence = "MIT";

        public static Version Version
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        }

        public static string VersionText { get { return Version.ToString(3); } }

        /// <summary>Opens a web page in the default browser. Only our own fixed addresses are passed here.</summary>
        public static void Open(string url)
        {
            if (!url.StartsWith("https://github.com/nuggetscope-labs", StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
