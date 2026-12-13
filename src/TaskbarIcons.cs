using System;
using System.Threading;
using System.Windows.Automation;

namespace DiskRadar
{
    /// <summary>
    /// Watches where the taskbar's own buttons are (Start, Search, pinned and running apps) so the widget
    /// can stay in the free space beside them. Reads the taskbar through UI Automation on a background
    /// thread every 1.5 seconds; it takes well under 100 ms.
    /// </summary>
    public static class TaskbarIcons
    {
        private static readonly object Gate = new object();
        private static int _left = int.MinValue, _right = int.MinValue;
        private static Thread _thread;

        /// <summary>Screen pixels taken by the taskbar buttons, or false if not known (yet).</summary>
        public static bool TryGetOccupied(out int left, out int right)
        {
            lock (Gate) { left = _left; right = _right; }
            return left != int.MinValue && right > left;
        }

        public static void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop) { IsBackground = true, Name = "Taskbar icons" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        private static void Loop()
        {
            while (true)
            {
                try { Read(); } catch { lock (Gate) { _left = _right = int.MinValue; } }
                Thread.Sleep(1500);
            }
        }

        private static void Read()
        {
            var tb = AutomationElement.RootElement.FindFirst(TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            if (tb == null) { lock (Gate) { _left = _right = int.MinValue; } return; }
            var buttons = tb.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            double l = double.MaxValue, r = double.MinValue;
            foreach (AutomationElement b in buttons)
            {
                string cls = b.Current.ClassName ?? "";
                // the tray area (clock, volume...) has its own place; only count the app side of the taskbar
                if (cls.StartsWith("SystemTray", StringComparison.Ordinal)) continue;
                if (!(cls == "ToggleButton" || cls.StartsWith("Taskbar.", StringComparison.Ordinal))) continue;
                var rc = b.Current.BoundingRectangle;
                if (rc.IsEmpty || rc.Width <= 0) continue;
                l = Math.Min(l, rc.Left); r = Math.Max(r, rc.Right);
            }
            lock (Gate)
            {
                if (r > l) { _left = (int)l; _right = (int)Math.Ceiling(r); }
                else { _left = _right = int.MinValue; }
            }
        }
    }
}
