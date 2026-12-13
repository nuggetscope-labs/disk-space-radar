using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace DiskRadar
{
    /// <summary>User settings, kept in %APPDATA%\DiskSpaceRadar\settings.ini (plain key=value lines).</summary>
    public sealed class Settings
    {
        public const string ModeTaskbar = "Taskbar", ModeFloating = "Floating", ModeOff = "Off";
        public const string AnchorRight = "Right", AnchorLeft = "Left";
        public const string TextSmall = "Small", TextMedium = "Medium", TextLarge = "Large";

        public static readonly string[] Palette =
        {
            "#4C8DFF", "#2DD4BF", "#A78BFA", "#F472B6", "#FACC15", "#34D399",
            "#FB923C", "#60A5FA", "#E879F9", "#F87171", "#94A3B8", "#FFFFFF"
        };

        /// <summary>Show "Local Disk" instead of drive names (start with --hide-labels, e.g. for screenshots). Not saved.</summary>
        public static bool HideLabels;

        public string WidgetMode = ModeTaskbar;
        public string TaskbarAnchor = AnchorRight;                  // which end of the taskbar the widget starts from
        public int TaskbarOffset;                                    // physical pixels away from that end (set by dragging)
        public int FloatX = int.MinValue, FloatY = int.MinValue;   // physical pixels; MinValue = default spot above the clock
        public string TextSize = TextSmall;
        public bool ShowRam = true, ShowCpu = true, ShowTemp = true, ShowNet = true;
        public bool ShowRing = true;
        public string ColorSystem = "#4C8DFF";   // right half: the Windows drive (C:)
        public string ColorOther = "#2DD4BF";    // left half: the laptop's other internal drives
        public int WarnAt = 80, CritAt = 90;
        public bool CheckUpdates = true;          // ask GitHub once a week whether a newer version exists
        public bool AlertFull = true;             // a Windows notification when a drive passes the red level
        public long LastUpdateCheck;              // UTC ticks
        public string SkippedVersion = "";        // "not now" for this version
        public bool AutoSortOn;                   // sort Downloads once a day (off until the user turns it on)
        public int AutoSortDays = 7;              // new downloads stay at the top this long
        public string AutoSortFolder = "";        // empty = Windows' Downloads folder
        public long AutoSortLastRun;              // UTC ticks

        private static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskSpaceRadar"); } }
        private static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }
        private const string SetupKey = @"Software\DiskSpaceRadar\Setup";

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var raw in File.ReadAllLines(FilePath))
                    {
                        int eq = raw.IndexOf('=');
                        if (eq > 0) s.Apply(raw.Substring(0, eq).Trim(), raw.Substring(eq + 1).Trim());
                    }
            }
            catch { }
            if (s.ApplySetupChoices()) s.Save();
            if (s.CritAt <= s.WarnAt) s.CritAt = Math.Min(99, s.WarnAt + 5);
            return s;
        }

        private void Apply(string k, string v)
        {
            switch (k)
            {
                case "WidgetMode": if (v == ModeTaskbar || v == ModeFloating || v == ModeOff) WidgetMode = v; break;
                case "TaskbarAnchor": if (v == AnchorRight || v == AnchorLeft) TaskbarAnchor = v; break;
                case "TaskbarOffset": TaskbarOffset = Math.Max(0, Int(v, 0)); break;
                case "FloatX": FloatX = Int(v, int.MinValue); break;
                case "FloatY": FloatY = Int(v, int.MinValue); break;
                case "TextSize": if (v == TextSmall || v == TextMedium || v == TextLarge) TextSize = v; break;
                case "ShowRam": ShowRam = v == "1"; break;
                case "ShowCpu": ShowCpu = v == "1"; break;
                case "ShowTemp": ShowTemp = v == "1"; break;
                case "ShowNet": ShowNet = v == "1"; break;
                case "ShowRing": ShowRing = v == "1"; break;
                case "ColorSystem": if (IsColor(v)) ColorSystem = v; break;
                case "ColorOther": if (IsColor(v)) ColorOther = v; break;
                case "WarnAt": WarnAt = Clamp(Int(v, 80), 50, 98); break;
                case "CritAt": CritAt = Clamp(Int(v, 90), 51, 99); break;
                case "CheckUpdates": CheckUpdates = v == "1"; break;
                case "AlertFull": AlertFull = v == "1"; break;
                case "LastUpdateCheck": long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out LastUpdateCheck); break;
                case "SkippedVersion": SkippedVersion = v; break;
                case "AutoSortOn": AutoSortOn = v == "1"; break;
                case "AutoSortDays": AutoSortDays = Clamp(Int(v, 7), 0, 365); break;
                case "AutoSortFolder": AutoSortFolder = v; break;
                case "AutoSortLastRun": long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out AutoSortLastRun); break;
            }
        }

        /// <summary>
        /// Choices made in the installer (widget place, taskbar end, text size) are left in the registry.
        /// They are applied once, on the first start after installing, then removed.
        /// </summary>
        private bool ApplySetupChoices()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(SetupKey))
                {
                    if (k == null) return false;
                    foreach (var name in new[] { "WidgetMode", "TaskbarAnchor", "TextSize" })
                    {
                        var v = k.GetValue(name) as string;
                        if (!string.IsNullOrEmpty(v)) Apply(name, v);
                    }
                }
                TaskbarOffset = 0;
                FloatX = FloatY = int.MinValue;
                Registry.CurrentUser.DeleteSubKeyTree(SetupKey, false);
                return true;
            }
            catch { return false; }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>
                {
                    "WidgetMode=" + WidgetMode,
                    "TaskbarAnchor=" + TaskbarAnchor,
                    "TaskbarOffset=" + TaskbarOffset.ToString(CultureInfo.InvariantCulture),
                    "FloatX=" + FloatX.ToString(CultureInfo.InvariantCulture),
                    "FloatY=" + FloatY.ToString(CultureInfo.InvariantCulture),
                    "TextSize=" + TextSize,
                    "ShowRam=" + B(ShowRam), "ShowCpu=" + B(ShowCpu), "ShowTemp=" + B(ShowTemp), "ShowNet=" + B(ShowNet),
                    "ShowRing=" + B(ShowRing),
                    "ColorSystem=" + ColorSystem, "ColorOther=" + ColorOther,
                    "WarnAt=" + WarnAt, "CritAt=" + CritAt,
                    "CheckUpdates=" + B(CheckUpdates), "AlertFull=" + B(AlertFull),
                    "LastUpdateCheck=" + LastUpdateCheck.ToString(CultureInfo.InvariantCulture), "SkippedVersion=" + SkippedVersion,
                    "AutoSortOn=" + B(AutoSortOn), "AutoSortDays=" + AutoSortDays, "AutoSortFolder=" + AutoSortFolder,
                    "AutoSortLastRun=" + AutoSortLastRun.ToString(CultureInfo.InvariantCulture)
                };
                string tmp = FilePath + ".tmp";
                File.WriteAllLines(tmp, lines);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch { }
        }

        // ---- Start with Windows (per user, no admin) ----
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "Disk Space Radar";

        public static bool StartWithWindows
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(RunName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --tray");
                        else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                    }
                }
                catch { }
            }
        }

        /// <summary>True when the taskbar icons are centred (the Windows 11 default), so its left end is free.</summary>
        public static bool TaskbarCentred
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                    {
                        var v = k == null ? null : k.GetValue("TaskbarAl");
                        return !(v is int) || (int)v != 0;
                    }
                }
                catch { return true; }
            }
        }

        public static bool IsColor(string v)
        {
            if (v == null || v.Length != 7 || v[0] != '#') return false;
            for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(v[i])) return false;
            return true;
        }

        private static string B(bool v) { return v ? "1" : "0"; }
        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        private static int Int(string v, int fallback)
        {
            int n;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : fallback;
        }
    }
}
