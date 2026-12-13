using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace DiskRadar
{
    public sealed class DriveUsage
    {
        public string Letter;
        public string Label;
        public long Total, Free;
        public double UsedPct { get { return Total > 0 ? 100.0 * (Total - Free) / Total : 0; } }
    }

    public sealed class AppMemory
    {
        public string Name;
        public long Bytes;
    }

    /// <summary>Live readings for the widget. Collected on a background thread once a second; read them on any thread.</summary>
    public sealed class Metrics : IDisposable
    {
        // Latest values (written by the worker, read by the UI).
        public volatile int RamPct, CpuPct;
        public long RamUsed, RamTotal;
        public double DownBps, UpBps;
        public double TempC = double.NaN;               // NaN = this PC has no readable sensor
        public volatile List<DriveUsage> Drives = new List<DriveUsage>();
        public volatile List<AppMemory> TopApps = new List<AppMemory>();

        /// <summary>Raised on the worker thread after each update.</summary>
        public event Action Updated;

        /// <summary>Set by the UI while the details panel is open, so the costlier top-apps list is only gathered when shown.</summary>
        public volatile bool WantTopApps;

        private readonly Timer _timer;
        private int _tick, _busy;
        private long _prevIdle, _prevKernel, _prevUser;
        private long _prevRx = -1, _prevTx;
        private DateTime _prevNet;
        private bool _tempFailed;

        public Metrics()
        {
            _timer = new Timer(_ => Tick(), null, 0, 1000);
        }

        public void Dispose() { _timer.Dispose(); }

        private void Tick()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;   // previous tick still running
            try
            {
                ReadRam();
                ReadCpu();
                ReadNet();
                if (_tick % 3 == 0) ReadTemp();
                if (_tick % 5 == 0) ReadDrives();
                if (WantTopApps && _tick % 2 == 0) ReadTopApps();
                _tick++;
                var h = Updated;
                if (h != null) h();
            }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        /// <summary>Re-reads drives and top apps right away (used when the panel opens).</summary>
        public void RefreshNow()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ReadDrives(); ReadTopApps(); var h = Updated; if (h != null) h(); } catch { }
            });
        }

        // ------------------------------------------------------------- readers

        private void ReadRam()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return;
            RamTotal = (long)m.ullTotalPhys;
            RamUsed = (long)(m.ullTotalPhys - m.ullAvailPhys);
            RamPct = (int)Math.Round(100.0 * RamUsed / RamTotal);
        }

        private void ReadCpu()
        {
            long idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return;
            if (_prevKernel != 0)
            {
                long di = idle - _prevIdle, dk = kernel - _prevKernel, du = user - _prevUser;
                long total = dk + du;   // kernel time includes idle time
                if (total > 0) CpuPct = (int)Math.Max(0, Math.Min(100, Math.Round(100.0 * (total - di) / total)));
            }
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
        }

        private void ReadNet()
        {
            long rx = 0, tx = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = nic.GetIPStatistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
                catch { }
            }
            var now = DateTime.UtcNow;
            if (_prevRx >= 0)
            {
                double dt = (now - _prevNet).TotalSeconds;
                if (dt > 0.2 && rx >= _prevRx && tx >= _prevTx)
                {
                    DownBps = (rx - _prevRx) / dt;
                    UpBps = (tx - _prevTx) / dt;
                }
            }
            _prevRx = rx; _prevTx = tx; _prevNet = now;
        }

        /// <summary>Reads the hottest ACPI thermal zone through Windows' own performance counters (no admin, no driver).</summary>
        private void ReadTemp()
        {
            if (_tempFailed) return;
            try
            {
                double best = double.NaN;
                using (var q = new ManagementObjectSearcher(@"root\CIMV2",
                    "SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
                using (var results = q.Get())
                {
                    foreach (ManagementObject o in results)
                    {
                        using (o)
                        {
                            double k = double.NaN;
                            var hp = o["HighPrecisionTemperature"];
                            if (hp != null && Convert.ToDouble(hp) > 0) k = Convert.ToDouble(hp) / 10.0;
                            else if (o["Temperature"] != null && Convert.ToDouble(o["Temperature"]) > 0) k = Convert.ToDouble(o["Temperature"]);
                            double c = k - 273.15;
                            if (c > 5 && c < 125 && (double.IsNaN(best) || c > best)) best = c;
                        }
                    }
                }
                TempC = best;
                if (double.IsNaN(best)) _tempFailed = true;
            }
            catch { _tempFailed = true; TempC = double.NaN; }
        }

        private void ReadDrives()
        {
            var list = new List<DriveUsage>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!IsLocalDisk(d)) continue;
                    string label = "";
                    try { label = d.VolumeLabel; } catch { }
                    list.Add(new DriveUsage { Letter = d.Name.Substring(0, 1).ToUpperInvariant(), Label = label, Total = d.TotalSize, Free = d.TotalFreeSpace });
                }
                catch { }
            }
            Drives = list;
        }

        private void ReadTopApps()
        {
            var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == 0 || p.Id == 4) continue;
                    string name = p.ProcessName;
                    if (name == "Idle" || name == "Memory Compression" || name == "Registry" || name == "System") continue;
                    long ws = p.WorkingSet64;
                    long cur;
                    sums.TryGetValue(name, out cur);
                    sums[name] = cur + ws;
                }
                catch { }
                finally { p.Dispose(); }
            }
            TopApps = sums.OrderByDescending(kv => kv.Value).Take(5)
                          .Select(kv => new AppMemory { Name = kv.Key, Bytes = kv.Value }).ToList();
        }

        // ------------------------------------------------------------- actions

        /// <summary>
        /// RAM Boost: asks Windows to trim the working sets of the user's own background apps.
        /// Nothing is closed and no data is lost; Windows pages memory back in when an app needs it.
        /// Returns the bytes of physical memory that became available.
        /// </summary>
        public static long BoostRam()
        {
            var before = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            GlobalMemoryStatusEx(ref before);
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4 || p.Id == self) continue;
                    IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                    if (h != IntPtr.Zero)
                    {
                        EmptyWorkingSet(h);
                        CloseHandle(h);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(300);
            var after = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            GlobalMemoryStatusEx(ref after);
            return Math.Max(0, (long)after.ullAvailPhys - (long)before.ullAvailPhys);
        }

        /// <summary>
        /// The name of another antivirus that Windows Security lists as switched on (for example McAfee or Norton),
        /// or null. When one is running, Windows turns Defender's real-time protection off on purpose.
        /// </summary>
        public static string OtherAntivirus()
        {
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
                using (var results = q.Get())
                {
                    foreach (ManagementObject o in results)
                        using (o)
                        {
                            string name = Convert.ToString(o["displayName"]);
                            if (string.IsNullOrEmpty(name) || name.IndexOf("Windows Defender", StringComparison.OrdinalIgnoreCase) >= 0
                                || name.IndexOf("Microsoft Defender", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            uint state = Convert.ToUInt32(o["productState"]);
                            if (((state >> 12) & 0xF) == 1) return name;   // scanner switched on
                        }
                }
            }
            catch { }
            return null;
        }

        /// <summary>Real-time protection state: true/false, or null when Windows Security can't be read.</summary>
        public static bool? DefenderRealtimeOn()
        {
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT RealTimeProtectionEnabled FROM MSFT_MpComputerStatus"))
                using (var results = q.Get())
                {
                    foreach (ManagementObject o in results)
                        using (o) { var v = o["RealTimeProtectionEnabled"]; if (v != null) return (bool)v; }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Turns Defender real-time protection on or off. Windows asks for administrator approval.
        /// Returns false if the user declined or Windows blocked it (for example Tamper Protection).
        /// </summary>
        public static bool SetDefenderRealtime(bool on)
        {
            try
            {
                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Set-MpPreference -DisableRealtimeMonitoring $" + (on ? "false" : "true") + "\"")
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(20000);
                }
            }
            catch (Win32Exception) { return false; }   // the approval prompt was cancelled
            catch { return false; }
            for (int i = 0; i < 10; i++)
            {
                var now = DefenderRealtimeOn();
                if (now.HasValue && now.Value == on) return true;
                Thread.Sleep(300);
            }
            return false;
        }

        // ------------------------------------------------------------- formatting

        public static string Speed(double bps)
        {
            if (bps >= 1024 * 1024) return (bps / (1024 * 1024)).ToString(bps >= 10 * 1024 * 1024 ? "0" : "0.0") + "M";
            if (bps >= 10 * 1024) return (bps / 1024).ToString("0") + "K";
            return (bps / 1024).ToString("0.0") + "K";
        }

        /// <summary>The drive Windows runs from, normally "C".</summary>
        public static readonly string SystemLetter = SystemDriveLetter();

        private static string SystemDriveLetter()
        {
            try { return Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 1).ToUpperInvariant(); }
            catch { return "C"; }
        }

        /// <summary>
        /// True for a drive on the computer's own SSD or hard disk. Leaves out external USB/Thunderbolt-USB disks,
        /// SD cards, mounted disk images, and virtual drives such as Google Drive or network shares,
        /// which can all report themselves as "fixed" drives.
        /// </summary>
        public static bool IsLocalDisk(DriveInfo d)
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) return false;
                string dev = d.Name.Substring(0, 2);
                var sb = new System.Text.StringBuilder(512);
                if (QueryDosDevice(dev, sb, sb.Capacity) != 0 &&
                    !sb.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase)) return false;
                int bus; bool removable;
                if (!QueryBus(dev, out bus, out removable)) return true;   // can't tell: keep it
                if (removable) return false;
                // BusType: 4 = FireWire, 7 = USB, 12 = SD, 13 = MMC, 14 = virtual, 15 = file-backed virtual (VHD/ISO)
                return bus != 4 && bus != 7 && bus != 12 && bus != 13 && bus != 14 && bus != 15;
            }
            catch { return false; }
        }

        /// <summary>
        /// True for a drive on a real disk volume (internal or external). False for virtual drives such as
        /// Google Drive or other cloud mounts, which report themselves as fixed drives but are not on any disk.
        /// </summary>
        public static bool IsRealVolume(DriveInfo d)
        {
            try
            {
                if (d.DriveType == DriveType.Removable) return true;
                var sb = new System.Text.StringBuilder(512);
                if (QueryDosDevice(d.Name.Substring(0, 2), sb, sb.Capacity) == 0) return true;
                return sb.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        private static bool QueryBus(string dev, out int bus, out bool removable)
        {
            bus = 0; removable = false;
            IntPtr h = CreateFile(@"\\.\" + dev, 0, 3 /* share read|write */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return false;
            try
            {
                var query = new byte[12];   // PropertyId 0 = StorageDeviceProperty, QueryType 0 = standard
                var buf = new byte[1024];
                int got;
                if (!DeviceIoControl(h, 0x2D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, query, query.Length, buf, buf.Length, out got, IntPtr.Zero) || got < 32) return false;
                removable = buf[10] != 0;
                bus = BitConverter.ToInt32(buf, 28);
                return true;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern uint QueryDosDevice(string device, System.Text.StringBuilder target, int max);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

        public static string Size(long bytes)
        {
            double b = bytes;
            if (b >= 1L << 40) return (b / (1L << 40)).ToString("0.0#") + " TB";
            if (b >= 1L << 30) return (b / (1L << 30)).ToString(b >= 100.0 * (1L << 30) ? "0" : "0.0") + " GB";
            if (b >= 1L << 20) return (b / (1L << 20)).ToString("0") + " MB";
            return (b / 1024).ToString("0") + " KB";
        }

        // ------------------------------------------------------------- native

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        private const uint PROCESS_SET_QUOTA = 0x0100, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr h);
    }
}
