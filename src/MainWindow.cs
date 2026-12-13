using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiskRadar
{
    public sealed class MainWindow : Window
    {
        public static readonly Brush Green = Theme.Make("#FF3DD68C");
        public static readonly Brush Amber = Theme.Make("#FFF5C26B");
        public static readonly Brush Red = Theme.Make("#FFFF6B6B");
        public static readonly Brush Purple = Theme.Make("#FFA78BFA");
        public static readonly Brush Track = Theme.Make("#FF2C2C33");

        private readonly WrapPanel _drives = new WrapPanel();
        private readonly TextBlock _crumb = new TextBlock();
        private readonly TextBlock _status = new TextBlock();
        private readonly TextBlock _info = new TextBlock();
        private readonly ProgressBar _progress = new ProgressBar();
        private readonly ListBox _list = new ListBox();
        private readonly StackPanel _tabBar = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly WrapPanel _actionBar = new WrapPanel();
        private readonly Dictionary<string, Button> _tabButtons = new Dictionary<string, Button>();
        private readonly Button _btnUp, _btnCancel, _btnRescan, _btnPick;
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };

        private ScanResult _result;
        private DirNode _current;
        private Scanner _scanner;
        private CancellationTokenSource _cts;
        private string _scanRoot;
        private string _tab = "Folders";
        private bool _scanning;
        private FootageMover _mover;
        private bool _closeWhenIdle;

        private static readonly string[] Tabs = { "Folders", "Largest files", "File types", "Insta360" };

        public MainWindow(string startPath)
        {
            Title = "Disk Space Radar";
            Width = 1140; Height = 780; MinWidth = 860; MinHeight = 560;
            Background = Theme.WindowBg;
            Foreground = Theme.Text;
            FontFamily = Theme.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new Grid { Margin = new Thickness(24, 18, 24, 0) };
            for (int i = 0; i < 6; i++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 0. Header
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(T("Disk Space Radar", 22, Theme.Text, true));
            header.Children.Add(T("See what fills your drives, and free space safely. Click a drive to scan it.", 13, Theme.TextMuted, false));
            Add(root, header, 0);

            // 1. Drive cards
            Add(root, _drives, 1);

            // 2. Toolbar: Up, current path, scan buttons
            var bar = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
            _btnUp = IconBtn("", "Up one folder (Backspace)", (s, e) => GoUp());
            _btnRescan = IconBtn("", "Scan again", (s, e) => { if (_scanRoot != null) StartScan(_scanRoot); });
            _btnPick = Btn("Scan a folder...", "Subtle", (s, e) => PickFolder());
            DockPanel.SetDock(_btnUp, Dock.Left);
            DockPanel.SetDock(_btnPick, Dock.Right);
            DockPanel.SetDock(_btnRescan, Dock.Right);
            bar.Children.Add(_btnUp);
            bar.Children.Add(_btnPick);
            bar.Children.Add(_btnRescan);
            _crumb.FontSize = 14; _crumb.Foreground = Theme.Text; _crumb.VerticalAlignment = VerticalAlignment.Center;
            _crumb.Margin = new Thickness(6, 0, 12, 0); _crumb.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(_crumb);
            Add(root, bar, 2);

            // 3. Tabs
            foreach (var t in Tabs)
            {
                string name = t;
                var b = Btn(name, "Chip", (s, e) => { _tab = name; Render(); });
                _tabButtons[name] = b;
                _tabBar.Children.Add(b);
            }
            _tabBar.Margin = new Thickness(0, 0, 0, 10);
            Add(root, _tabBar, 3);

            // 4. Info card with context-specific actions
            var infoCard = new Border { Background = Theme.CardBg, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
            var infoStack = new StackPanel();
            _info.TextWrapping = TextWrapping.Wrap; _info.FontSize = 12.5; _info.Foreground = Theme.TextMuted; _info.LineHeight = 19;
            infoStack.Children.Add(_info);
            _actionBar.Margin = new Thickness(0, 4, 0, 0);
            infoStack.Children.Add(_actionBar);
            infoCard.Child = infoStack;
            Add(root, infoCard, 4);

            // 5. Column header
            var cols = Row(null, "Name", null, -1, -1, null, null);
            cols.Opacity = 0.7; cols.IsHitTestVisible = false;
            Add(root, cols, 5);

            // 6. List
            _list.MouseDoubleClick += (s, e) => OpenSelected();
            _list.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
                else if (e.Key == Key.Back) { GoUp(); e.Handled = true; }
                else if (e.Key == Key.Delete) { RecycleSelected(); e.Handled = true; }
            };
            _list.ContextMenu = new ContextMenu();
            _list.ContextMenuOpening += (s, e) => { if (!BuildContextMenu()) e.Handled = true; };
            VirtualizingPanel.SetIsVirtualizing(_list, true);
            Add(root, _list, 6);

            // 7. Status bar
            var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 12) };
            _btnCancel = Btn("Stop", "Subtle", (s, e) => CancelWork());
            _btnCancel.Visibility = Visibility.Collapsed;
            _progress.Width = 180; _progress.Height = 4; _progress.Margin = new Thickness(12, 0, 12, 0);
            _progress.Foreground = Theme.Accent; _progress.Background = Track; _progress.BorderThickness = new Thickness(0);
            _progress.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_btnCancel, Dock.Right);
            DockPanel.SetDock(_progress, Dock.Right);
            foot.Children.Add(_btnCancel);
            foot.Children.Add(_progress);
            _status.Foreground = Theme.TextMuted; _status.FontSize = 12.5; _status.VerticalAlignment = VerticalAlignment.Center;
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            foot.Children.Add(_status);
            Add(root, foot, 7);

            Content = root;
            _tick.Tick += (s, e) => OnTick();
            Closing += OnClosing;
            Loaded += (s, e) =>
            {
                LoadDrives();
                Render();
                if (!string.IsNullOrEmpty(startPath) && Directory.Exists(startPath)) StartScan(startPath);
            };
        }

        // ------------------------------------------------------------------ drives

        private void LoadDrives()
        {
            _drives.Children.Clear();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    long total = d.TotalSize, free = d.TotalFreeSpace;
                    if (total <= 0) continue;
                    double freePct = 100.0 * free / total;
                    Brush c = freePct < 10 ? Red : freePct < 20 ? Amber : Green;
                    string state = freePct < 10 ? "Almost full" : freePct < 20 ? "Getting full" : "Healthy";

                    var card = new Border
                    {
                        Background = Theme.CardBg, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 14),
                        Margin = new Thickness(0, 0, 12, 12), Width = 300, Cursor = Cursors.Hand, ToolTip = "Click to scan " + d.Name
                    };
                    var sp = new StackPanel();
                    var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                    var pill = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 2), Background = Track, VerticalAlignment = VerticalAlignment.Center };
                    pill.Child = T(state, 11.5, c, true);
                    DockPanel.SetDock(pill, Dock.Right);
                    head.Children.Add(pill);
                    string label = string.IsNullOrEmpty(d.VolumeLabel) ? (d.DriveType == DriveType.Removable ? "USB drive" : "Local disk") : d.VolumeLabel;
                    var name = T(d.Name.TrimEnd('\\') + "   " + label, 15, Theme.Text, true);
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    head.Children.Add(name);
                    sp.Children.Add(head);
                    sp.Children.Add(Bar(1.0 - (double)free / total, c, 8));
                    var line = T(string.Format("{0} free of {1}   ·   {2:0}% free", Fmt(free), Fmt(total), freePct), 12.5, Theme.TextMuted, false);
                    line.Margin = new Thickness(0, 8, 0, 0);
                    sp.Children.Add(line);
                    card.Child = sp;
                    string rootPath = d.RootDirectory.FullName;
                    card.MouseLeftButtonUp += (s, e) => StartScan(rootPath);
                    _drives.Children.Add(card);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ scanning

        private void PickFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose a folder to scan", ShowNewFolderButton = false })
            {
                if (_scanRoot != null) dlg.SelectedPath = _current != null ? _current.FullPath : _scanRoot;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) StartScan(dlg.SelectedPath);
            }
        }

        private void StartScan(string root)
        {
            if (IsBusy) return;
            if (!Directory.Exists(root)) { _status.Text = "That folder no longer exists: " + root; return; }
            _scanRoot = Scanner.NormalizeRoot(root);
            _scanning = true;
            _cts = new CancellationTokenSource();
            _scanner = new Scanner();
            var sc = _scanner;
            var token = _cts.Token;
            string scanPath = _scanRoot;
            _result = null; _current = null;
            _crumb.Text = scanPath;
            _list.Items.Clear();
            _actionBar.Children.Clear();
            _info.Text = "Scanning " + scanPath + " ... this takes a few seconds to a minute on a full drive.";
            SetBusyUi(true, true);

            Task.Factory.StartNew(() => sc.Scan(scanPath, token), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _scanning = false;
                SetBusyUi(false, false);
                LoadDrives();
                if (t.IsFaulted) { _status.Text = "Scan failed: " + t.Exception.GetBaseException().Message; Render(); return; }
                if (token.IsCancellationRequested) { _status.Text = "Scan stopped."; Render(); return; }
                _result = t.Result;
                _current = _result.Root;
                Render();
                _status.Text = string.Format("Scanned {0:N0} files in {1:N0} folders in {2:0.0} s{3}{4}",
                    _result.Files, _result.Folders, _result.Elapsed.TotalSeconds,
                    _result.DeniedFolders > 0 ? string.Format("   ·   {0:N0} protected system folders skipped", _result.DeniedFolders) : "",
                    _result.CloudOnlyBytes > 0 ? "   ·   " + Fmt(_result.CloudOnlyBytes) + " is online-only in the cloud (uses no space here)" : "");
                if (_closeWhenIdle) Close();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private bool IsBusy { get { return _scanning || (_mover != null && _mover.Running); } }

        private void CancelWork()
        {
            if (_cts != null) _cts.Cancel();
            _btnCancel.IsEnabled = false;
            _status.Text = _mover != null && _mover.Running ? "Stopping after the current file is cleaned up..." : "Stopping...";
        }

        private void SetBusyUi(bool busy, bool indeterminate)
        {
            _progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            _progress.IsIndeterminate = indeterminate;
            _btnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            _btnCancel.IsEnabled = true;
            _btnRescan.IsEnabled = !busy;
            _btnPick.IsEnabled = !busy;
            _drives.IsEnabled = !busy;
            _actionBar.IsEnabled = !busy;
            if (busy) _tick.Start(); else _tick.Stop();
        }

        private void OnTick()
        {
            if (_scanning && _scanner != null)
            {
                _status.Text = string.Format("Scanning...  {0:N0} files so far   ·   {1}", _scanner.FilesSeen, _scanner.Current);
            }
            else if (_mover != null && _mover.Running)
            {
                _progress.IsIndeterminate = false;
                _progress.Maximum = Math.Max(1, _mover.TotalBytes);
                _progress.Value = _mover.DoneBytes;
                _status.Text = string.Format("Moving footage...  {0} of {1}   ·   file {2} of {3}: {4}",
                    Fmt(_mover.DoneBytes), Fmt(_mover.TotalBytes), _mover.FileIndex, _mover.FileTotal, _mover.CurrentName);
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_mover != null && _mover.Running)
            {
                var ans = MessageBox.Show(this, "Footage is still being moved.\n\nStop safely and close? The file being copied right now is cleaned up; files already moved stay moved, and nothing is lost.",
                                          "Disk Space Radar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                e.Cancel = true;
                if (ans == MessageBoxResult.Yes) { _closeWhenIdle = true; CancelWork(); }
            }
            else if (_scanning && _cts != null) _cts.Cancel();
        }

        // ------------------------------------------------------------------ rendering

        private void Render()
        {
            foreach (var kv in _tabButtons)
            {
                bool on = kv.Key == _tab;
                kv.Value.Background = on ? Theme.AccentSoft : Brushes.Transparent;
                kv.Value.Foreground = on ? Theme.Text : Theme.TextMuted;
            }
            _list.Items.Clear();
            _actionBar.Children.Clear();
            _btnUp.IsEnabled = _result != null && _tab == "Folders" && _current != null && _current.Parent != null;
            _btnRescan.IsEnabled = _scanRoot != null && !IsBusy;

            if (_result == null)
            {
                if (!IsBusy) _info.Text = "Click a drive above to see what is using its space, or use \"Scan a folder...\" for one folder. Nothing is changed or deleted unless you ask.";
                return;
            }
            _crumb.Text = _tab == "Folders" ? _current.FullPath : _result.Root.FullPath;

            switch (_tab)
            {
                case "Folders": RenderFolders(); break;
                case "Largest files": RenderLargest(); break;
                case "File types": RenderTypes(); break;
                case "Insta360": RenderInsta(); break;
            }
            if (_list.Items.Count > 0) _list.ScrollIntoView(_list.Items[0]);
        }

        private void RenderFolders()
        {
            var node = _current;
            _info.Text = string.Format("{0}  uses  {1}  in {2:N0} files.   Double-click a folder to look inside  ·  Backspace goes up  ·  right-click for Open, Copy path or Recycle.",
                                       node.FullPath, Fmt(node.Size), node.FileCount);
            double parent = Math.Max(1, node.Size);
            var rows = new List<KeyValuePair<long, FrameworkElement>>();
            foreach (var c in node.Children)
            {
                string sub = Files(c.FileCount) + (c.Denied ? "   ·   Windows does not allow reading this folder" : "");
                rows.Add(new KeyValuePair<long, FrameworkElement>(c.Size, Row("", c.Name, sub, c.Size, c.Size / parent, Theme.Accent, c)));
            }
            foreach (var f in Scanner.ListFiles(node.FullPath, 300))
            {
                rows.Add(new KeyValuePair<long, FrameworkElement>(f.Size, Row(Glyph(f.Ext), f.Name, Scanner.Category(f.Ext) + "   ·   " + f.Modified.ToString("d MMM yyyy"), f.Size, f.Size / parent, Purple, f)));
            }
            foreach (var r in rows.OrderByDescending(r => r.Key).Take(500)) _list.Items.Add(r.Value);
            if (_list.Items.Count == 0) _list.Items.Add(Empty("This folder is empty."));
        }

        private void RenderLargest()
        {
            _info.Text = string.Format("The {0} biggest files in {1}. Old installers, videos and disk images are usually the quickest wins. Right-click a file to open its folder or send it to the Recycle Bin.",
                                       _result.Largest.Count, _result.Root.FullPath);
            double max = _result.Largest.Count > 0 ? Math.Max(1, _result.Largest[0].Size) : 1;
            foreach (var f in _result.Largest)
                _list.Items.Add(Row(Glyph(f.Ext), f.Name, f.Folder + "   ·   " + f.Modified.ToString("d MMM yyyy"), f.Size, f.Size / max, Purple, f));
            if (_list.Items.Count == 0) _list.Items.Add(Empty("No files found."));
        }

        private void RenderTypes()
        {
            long sum = _result.Categories.Sum(c => c.Size);
            _info.Text = string.Format("What kind of files use the {0} in {1}.", Fmt(sum), _result.Root.FullPath);
            double total = Math.Max(1, sum);
            foreach (var c in _result.Categories)
                _list.Items.Add(Row(CategoryGlyph(c.Name), c.Name, Files(c.Count), c.Size, c.Size / total, CategoryBrush(c.Name), null));
        }

        private void RenderInsta()
        {
            var raw = _result.Insta.Where(f => f.Ext == ".insv" || f.Ext == ".insp").ToList();
            var prev = _result.Insta.Where(f => f.Ext == ".lrv").ToList();
            if (_result.Insta.Count == 0)
            {
                _info.Text = "No Insta360 files (.insv, .insp, .lrv) were found in " + _result.Root.FullPath + ". Scan the drive that holds your camera footage.";
                return;
            }
            long rawSize = raw.Sum(f => f.Size), prevSize = prev.Sum(f => f.Size);
            _info.Text = string.Format(
                "Raw 360 footage and photos (.insv / .insp): {0} in {1:N0} files.     Low-res preview copies (.lrv): {2} in {3:N0} files.\n" +
                "Raw files are your full-quality originals: once your videos are exported, keeping them on an external drive frees the most space. " +
                ".lrv files are small preview copies the camera makes, mainly for quick playback in the phone app.",
                Fmt(rawSize), raw.Count, Fmt(prevSize), prev.Count);

            if (raw.Count > 0)
            {
                var mv = Btn("Move raw footage to another drive...", "Primary", (s, e) => MoveRawFootage());
                mv.Margin = new Thickness(0, 6, 8, 0);
                _actionBar.Children.Add(mv);
            }
            if (prev.Count > 0)
            {
                var rc = Btn(string.Format("Send .lrv previews to Recycle Bin ({0})", Fmt(prevSize)), "Subtle", (s, e) => RecyclePreviews());
                rc.Margin = new Thickness(0, 6, 8, 0);
                _actionBar.Children.Add(rc);
            }
            double max = Math.Max(1, _result.Insta[0].Size);
            foreach (var f in _result.Insta)
                _list.Items.Add(Row(Glyph(f.Ext), f.Name, f.Folder + "   ·   " + f.Modified.ToString("d MMM yyyy, HH:mm"), f.Size, f.Size / max,
                                    f.Ext == ".lrv" ? Theme.TextMuted : Amber, f));
        }

        // ------------------------------------------------------------------ navigation and actions

        private object SelectedTag()
        {
            var fe = _list.SelectedItem as FrameworkElement;
            return fe == null ? null : fe.Tag;
        }

        private void OpenSelected()
        {
            var tag = SelectedTag();
            var node = tag as DirNode;
            if (node != null && _tab == "Folders") { _current = node; Render(); return; }
            if (node != null) { Reveal(node.FullPath, true); return; }
            var f = tag as FileEntry;
            if (f != null) Reveal(f.Path, false);
        }

        private void GoUp()
        {
            if (_tab == "Folders" && _current != null && _current.Parent != null)
            {
                var from = _current;
                _current = _current.Parent;
                Render();
                foreach (FrameworkElement item in _list.Items)
                    if (item.Tag == from) { _list.SelectedItem = item; _list.ScrollIntoView(item); break; }
            }
        }

        private bool BuildContextMenu()
        {
            var tag = SelectedTag();
            string path = tag is DirNode ? ((DirNode)tag).FullPath : tag is FileEntry ? ((FileEntry)tag).Path : null;
            if (path == null) return false;
            bool isDir = tag is DirNode;
            var menu = _list.ContextMenu;
            menu.Items.Clear();
            if (isDir && _tab == "Folders") menu.Items.Add(MenuItem("Look inside", () => OpenSelected()));
            menu.Items.Add(MenuItem(isDir ? "Open in File Explorer" : "Show in File Explorer", () => Reveal(path, isDir)));
            menu.Items.Add(MenuItem("Copy path", () => { try { Clipboard.SetText(path); _status.Text = "Copied: " + path; } catch { } }));
            menu.Items.Add(new Separator { Style = Theme.S("MenuSep") });
            menu.Items.Add(MenuItem("Send to Recycle Bin...", () => RecycleSelected()));
            return true;
        }

        private static MenuItem MenuItem(string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => a();
            return mi;
        }

        private void Reveal(string path, bool isDir)
        {
            try
            {
                if (isDir) Process.Start("explorer.exe", "\"" + path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex) { _status.Text = "Could not open File Explorer: " + ex.Message; }
        }

        private void RecycleSelected()
        {
            if (IsBusy || _result == null) return;
            var tag = SelectedTag();
            var node = tag as DirNode;
            var file = tag as FileEntry;
            if (node == null && file == null) return;
            if (node != null && node.Parent == null) return; // never the scanned drive/folder itself

            string path = node != null ? node.FullPath : file.Path;
            long size = node != null ? node.Size : file.Size;
            string warn = Safety.WarningFor(path);
            var ans = MessageBox.Show(this,
                string.Format("Send this {0} to the Recycle Bin?\n\n{1}\n{2}\n\n{3}You can restore it from the Recycle Bin. The space is freed once the Recycle Bin is emptied.",
                              node != null ? "folder" : "file", path, Fmt(size), warn == null ? "" : "⚠  " + warn + "\n\n"),
                "Disk Space Radar", MessageBoxButton.YesNo, warn == null ? MessageBoxImage.Question : MessageBoxImage.Warning, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;

            string err = Safety.Recycle(path, node != null);
            if (err != null) { _status.Text = "Not moved to the Recycle Bin: " + err; return; }
            RemoveFromResult(path, size);
            _status.Text = string.Format("Sent to the Recycle Bin: {0} ({1}). Empty the Recycle Bin to get the space back.", path, Fmt(size));
            LoadDrives();
            Render();
        }

        private void RecyclePreviews()
        {
            var prev = _result.Insta.Where(f => f.Ext == ".lrv").ToList();
            long size = prev.Sum(f => f.Size);
            var ans = MessageBox.Show(this,
                string.Format("Send {0:N0} .lrv preview files ({1}) to the Recycle Bin?\n\nYour full-quality .insv footage is not touched. You can restore the previews from the Recycle Bin; the space is freed once it is emptied.", prev.Count, Fmt(size)),
                "Disk Space Radar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;
            int ok = 0, failed = 0; long freed = 0;
            foreach (var f in prev)
            {
                if (Safety.Recycle(f.Path, false) == null) { ok++; freed += f.Size; RemoveFromResult(f.Path, f.Size); }
                else failed++;
            }
            _status.Text = string.Format("{0:N0} preview files ({1}) sent to the Recycle Bin{2}. Empty the Recycle Bin to get the space back.",
                                         ok, Fmt(freed), failed > 0 ? string.Format(", {0:N0} could not be moved", failed) : "");
            LoadDrives();
            Render();
        }

        private void MoveRawFootage()
        {
            var files = _result.Insta.Where(f => f.Ext == ".insv" || f.Ext == ".insp").ToList();
            long total = files.Sum(f => f.Size);
            string dest;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose where to move your raw Insta360 footage (for example an external drive)", ShowNewFolderButton = true })
            {
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                dest = dlg.SelectedPath;
            }

            string srcDrive = Path.GetPathRoot(_result.Root.FullPath);
            string dstDrive = Path.GetPathRoot(dest);
            if (string.Equals(srcDrive, dstDrive, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "That folder is on the same drive (" + dstDrive + "), so moving there would not free any space.\n\nChoose a folder on another drive, such as an external hard drive.",
                                "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long free = 0;
            try { free = new DriveInfo(dstDrive).AvailableFreeSpace; } catch { }
            if (free < total + 512L * 1024 * 1024)
            {
                MessageBox.Show(this, string.Format("{0} has {1} free, but the footage needs {2}.\n\nChoose a drive with more space.", dstDrive, Fmt(free), Fmt(total)),
                                "Disk Space Radar", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var ans = MessageBox.Show(this,
                string.Format("Move {0:N0} raw files ({1}) to:\n{2}\n\nEach file is copied, checked to be complete, and only then removed from {3}. " +
                              "Folder names are kept. Files that already exist at the destination are left alone.\n\nThis can take a while for large footage. Keep both drives connected.",
                              files.Count, Fmt(total), dest, srcDrive),
                "Disk Space Radar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;

            _cts = new CancellationTokenSource();
            _mover = new FootageMover(files, _result.Root.FullPath, dest);
            var mover = _mover;
            var token = _cts.Token;
            SetBusyUi(true, false);
            Task.Factory.StartNew(() => mover.Run(token), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                SetBusyUi(false, false);
                string summary = string.Format("Moved {0:N0} files ({1}) to {2}.", mover.Moved, Fmt(mover.MovedBytes), dest);
                if (mover.Skipped > 0) summary += string.Format("\n{0:N0} already existed at the destination and were left in place.", mover.Skipped);
                if (mover.Errors.Count > 0) summary += string.Format("\n{0:N0} could not be moved (the originals are untouched):\n- {1}", mover.Errors.Count, string.Join("\n- ", mover.Errors.Take(8)));
                if (token.IsCancellationRequested) summary = "Stopped. " + summary;
                _status.Text = summary.Split('\n')[0];
                if (_closeWhenIdle) { Close(); return; }
                MessageBox.Show(this, summary, "Disk Space Radar", MessageBoxButton.OK, mover.Errors.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                StartScan(_scanRoot);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Subtracts a removed item from the tree and the lists, so the view updates without a rescan.</summary>
        private void RemoveFromResult(string path, long size)
        {
            if (_result == null) return;
            _result.Largest.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || f.Path.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase));
            _result.Insta.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || f.Path.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase));

            DirNode owner = FindNode(_result.Root, path);
            if (owner != null && owner.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase) && owner.Parent != null)
            {
                owner.Parent.Children.Remove(owner);
                if (_current == owner || IsInside(_current, owner)) _current = owner.Parent;
                owner = owner.Parent;
            }
            for (var n = owner; n != null; n = n.Parent) n.Size = Math.Max(0, n.Size - size);
        }

        private static bool IsInside(DirNode node, DirNode ancestor)
        {
            for (var n = node; n != null; n = n.Parent) if (n == ancestor) return true;
            return false;
        }

        /// <summary>The deepest scanned folder that is, or contains, the path.</summary>
        private static DirNode FindNode(DirNode root, string path)
        {
            var n = root;
            while (true)
            {
                if (n.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase)) return n;
                DirNode next = null;
                foreach (var c in n.Children)
                    if (path.StartsWith(c.FullPath + @"\", StringComparison.OrdinalIgnoreCase) || path.Equals(c.FullPath, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                if (next == null) return n;
                n = next;
            }
        }

        // ------------------------------------------------------------------ building blocks

        private static void Add(Grid g, UIElement e, int row) { Grid.SetRow(e, row); g.Children.Add(e); }

        public static TextBlock T(string text, double size, Brush fg, bool bold)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = fg, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        }

        private static Button Btn(string text, string style, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Style = Theme.S(style) };
            b.Click += click;
            return b;
        }

        private static Button IconBtn(string glyph, string tip, RoutedEventHandler click)
        {
            var b = new Button { Content = glyph, Style = Theme.S("IconButton"), ToolTip = tip };
            b.Click += click;
            return b;
        }

        public static FrameworkElement Bar(double f, Brush fill, double h)
        {
            f = Math.Max(0, Math.Min(1, f));
            var g = new Grid { Height = h, VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - f, 0.0001), GridUnitType.Star) });
            var track = new Border { Background = Track, CornerRadius = new CornerRadius(h / 2) };
            Grid.SetColumnSpan(track, 2);
            g.Children.Add(track);
            if (f > 0.003) g.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(h / 2) });
            return g;
        }

        /// <summary>One list row: icon, name + detail, share bar, size, percent. size &lt; 0 draws the column header.</summary>
        private static Grid Row(string glyph, string title, string sub, long size, double frac, Brush color, object tag)
        {
            bool header = size < 0;
            var g = new Grid { Margin = new Thickness(6, header ? 0 : 5, 12, header ? 4 : 5), Tag = tag, Background = Brushes.Transparent };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            if (header)
            {
                Cell(g, T("Name", 11.5, Theme.TextFaint, true), 1, HorizontalAlignment.Left);
                Cell(g, T("Share", 11.5, Theme.TextFaint, true), 2, HorizontalAlignment.Left);
                Cell(g, T("Size", 11.5, Theme.TextFaint, true), 3, HorizontalAlignment.Right);
                Cell(g, T("%", 11.5, Theme.TextFaint, true), 4, HorizontalAlignment.Right);
                return g;
            }

            var icon = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 16, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
            Cell(g, icon, 0, HorizontalAlignment.Left);

            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            var t = T(title, 13.5, Theme.Text, false); t.TextTrimming = TextTrimming.CharacterEllipsis; t.ToolTip = title;
            names.Children.Add(t);
            if (!string.IsNullOrEmpty(sub))
            {
                var s = T(sub, 11.5, Theme.TextFaint, false); s.TextTrimming = TextTrimming.CharacterEllipsis;
                names.Children.Add(s);
            }
            Grid.SetColumn(names, 1); g.Children.Add(names);

            var bar = Bar(frac, color, 6); bar.Margin = new Thickness(0, 0, 18, 0);
            Grid.SetColumn(bar, 2); g.Children.Add(bar);
            Cell(g, T(Fmt(size), 13, Theme.Text, true), 3, HorizontalAlignment.Right);
            Cell(g, T(frac >= 0.001 ? (frac * 100).ToString("0.0") + "%" : "<0.1%", 12, Theme.TextMuted, false), 4, HorizontalAlignment.Right);
            return g;
        }

        private static void Cell(Grid g, TextBlock tb, int col, HorizontalAlignment ha)
        {
            tb.HorizontalAlignment = ha; tb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tb, col); g.Children.Add(tb);
        }

        private static FrameworkElement Empty(string text)
        {
            var t = T(text, 13, Theme.TextMuted, false);
            t.Margin = new Thickness(12);
            t.IsHitTestVisible = false;
            return t;
        }

        private static string Files(long n) { return n == 1 ? "1 file" : n.ToString("N0") + " files"; }

        public static string Fmt(long b)
        {
            double v = b;
            if (v >= 1L << 40) return (v / (1L << 40)).ToString("0.00") + " TB";
            if (v >= 1L << 30) return (v / (1L << 30)).ToString(v >= 100L * (1L << 30) ? "0" : "0.0") + " GB";
            if (v >= 1L << 20) return (v / (1L << 20)).ToString(v >= 10L * (1L << 20) ? "0" : "0.0") + " MB";
            if (v >= 1L << 10) return (v / (1L << 10)).ToString("0") + " KB";
            return b + " B";
        }

        private static string Glyph(string ext)
        {
            switch (Scanner.Category(ext))
            {
                case "Insta360 footage": case "Videos": return "";
                case "Images": return "";
                case "Audio": return "";
                case "Archives & disk images": return "";
                case "Programs & installers": return "";
                default: return "";
            }
        }

        private static string CategoryGlyph(string cat)
        {
            switch (cat)
            {
                case "Insta360 footage": case "Videos": return "";
                case "Images": return "";
                case "Audio": return "";
                case "Documents": return "";
                case "Archives & disk images": return "";
                case "Programs & installers": return "";
                case "Code & developer files": return "";
                case "3D & design": return "";
                case "Caches, logs & temp": return "";
                case "Databases": return "";
                default: return "";
            }
        }

        private static Brush CategoryBrush(string cat)
        {
            switch (cat)
            {
                case "Insta360 footage": return Amber;
                case "Videos": return Red;
                case "Images": return Green;
                case "Audio": return Theme.Make("#FF5EC8F2");
                case "Documents": return Theme.Accent;
                case "Programs & installers": return Purple;
                case "Caches, logs & temp": return Theme.Make("#FFF28E5E");
                default: return Theme.TextMuted;
            }
        }
    }
}
