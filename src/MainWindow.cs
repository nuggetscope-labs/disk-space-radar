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
        public static readonly Brush Green = Theme.Green;
        public static readonly Brush Amber = Theme.Amber;
        public static readonly Brush Red = Theme.Red;
        public static readonly Brush Purple = Theme.Purple;
        public static readonly Brush Track = Theme.Track;

        /// <summary>Opens the app's settings window (set by the tray app).</summary>
        public static Action OpenSettings;

        private readonly StackPanel _navDrives = new StackPanel();
        private readonly TextBlock _title = new TextBlock();
        private readonly TextBlock _subtitle = new TextBlock();
        private readonly WrapPanel _crumbs = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _crumb = new TextBlock();   // plain path, kept for status messages while scanning
        private readonly TextBlock _status = new TextBlock();
        private readonly TextBlock _info = new TextBlock();
        private readonly ProgressBar _progress = new ProgressBar();
        private readonly ListBox _list = new ListBox();
        private readonly StackPanel _tabBar = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly WrapPanel _actionBar = new WrapPanel();
        private readonly Dictionary<string, Button> _tabButtons = new Dictionary<string, Button>();
        private readonly Button _btnUp, _btnCancel, _btnRescan, _btnPick;
        private readonly FrameworkElement _work, _empty;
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

        private static readonly string[] Tabs = { "Folders", "Largest files", "File types" };

        // File types: the type whose files are listed (null = the list of types)
        private string _typeFilter;
        // Clean up pages: "temp", "bin" or "downloads" (null = the scan views)
        private string _page;
        private object _pageData;
        private bool _pageLoading;
        private readonly StackPanel _navCloud = new StackPanel();
        private readonly TextBlock _navCloudHead = new TextBlock();
        private readonly Dictionary<string, Button> _navPages = new Dictionary<string, Button>();
        private FrameworkElement _crumbBar;

        public MainWindow(string startPath)
        {
            Title = "Disk Space Radar";
            // Fit the screen: never taller or wider than the work area, so the title bar is always reachable.
            var wa = SystemParameters.WorkArea;
            Width = Math.Min(1180, wa.Width * 0.94); Height = Math.Min(800, wa.Height * 0.94);
            MinWidth = Math.Min(900, Width); MinHeight = Math.Min(560, Height);
            Foreground = Theme.Text;
            FontFamily = Theme.UiFont;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.ApplyChrome(this);

            var shell = new Grid();
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---- Left: navigation (drives, scan a folder, settings) on the window backdrop
            var nav = new DockPanel { Margin = new Thickness(10, 8, 10, 10) };
            var navBottom = new StackPanel();
            DockPanel.SetDock(navBottom, Dock.Bottom);
            navBottom.Children.Add(NavItem("", "Settings", () => { if (OpenSettings != null) OpenSettings(); }));
            nav.Children.Add(navBottom);

            var navTop = new StackPanel();
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 0, 18) };
            var logo = AppIcon(22);
            if (logo != null) { logo.Margin = new Thickness(0, 0, 10, 0); brand.Children.Add(logo); }
            var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            brandText.Children.Add(T(AppInfo.Name, 14, Theme.Text, true));
            var by = new Button
            {
                Content = "by " + AppInfo.Author, Style = Theme.S("Ghost"), Foreground = Theme.TextFaint, FontSize = 11,
                Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand,
                ToolTip = AppInfo.AuthorUrl
            };
            by.Click += (s, e) => AppInfo.Open(AppInfo.RepoUrl);
            brandText.Children.Add(by);
            brand.Children.Add(brandText);
            navTop.Children.Add(brand);
            var dh = T("DRIVES", 11, Theme.TextFaint, true);
            dh.Margin = new Thickness(12, 0, 0, 6);
            navTop.Children.Add(dh);
            navTop.Children.Add(_navDrives);
            _btnPick = NavItem("", "Scan a folder…", () => PickFolder());
            navTop.Children.Add(_btnPick);
            _navCloudHead.Text = "CLOUD DRIVES"; _navCloudHead.FontSize = 11; _navCloudHead.Foreground = Theme.TextFaint; _navCloudHead.FontWeight = FontWeights.SemiBold;
            _navCloudHead.Margin = new Thickness(12, 16, 0, 6);
            navTop.Children.Add(_navCloudHead);
            navTop.Children.Add(_navCloud);
            var ch = T("CLEAN UP", 11, Theme.TextFaint, true);
            ch.Margin = new Thickness(12, 16, 0, 6);
            navTop.Children.Add(ch);
            foreach (var p in new[] { new[] { "temp", "\uE7C3", "Temporary files" }, new[] { "bin", "\uE74D", "Recycle Bin" }, new[] { "downloads", "\uE896", "Old downloads" } })
            {
                string id = p[0];
                var b = NavItem(p[1], p[2], () => OpenPage(id));
                _navPages[id] = b;
                navTop.Children.Add(b);
            }
            var oh = T("ORGANISE", 11, Theme.TextFaint, true);
            oh.Margin = new Thickness(12, 16, 0, 6);
            navTop.Children.Add(oh);
            var sortNav = NavItem("", "Auto-sort Downloads", () => OpenPage("autosort"));
            _navPages["autosort"] = sortNav;
            navTop.Children.Add(sortNav);
            var navScroll = new ScrollViewer { Content = navTop, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            nav.Children.Add(navScroll);
            shell.Children.Add(nav);

            // ---- Right: the content layer (rounded top-left corner, like Windows 11 Settings)
            var layer = new Border
            {
                Background = Theme.LayerBg, BorderBrush = Theme.Stroke, BorderThickness = new Thickness(1, 1, 0, 0),
                CornerRadius = new CornerRadius(8, 0, 0, 0)
            };
            Grid.SetColumn(layer, 1);
            shell.Children.Add(layer);

            var root = new Grid { Margin = new Thickness(32, 24, 28, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // 0 title
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // 1 work area / empty state
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // 2 status
            layer.Child = root;

            // 0. Title + scan again
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            _btnRescan = Btn("Scan again", "Subtle", (s, e) => { if (_page != null) OpenPage(_page); else if (_scanRoot != null) StartScan(_scanRoot); });
            _btnRescan.Content = IconText("", "Scan again");
            _btnRescan.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(_btnRescan, Dock.Right);
            head.Children.Add(_btnRescan);
            var titles = new StackPanel();
            _title.FontFamily = Theme.DisplayFont; _title.FontSize = 28; _title.FontWeight = FontWeights.SemiBold; _title.Foreground = Theme.Text;
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            _subtitle.FontSize = 13; _subtitle.Foreground = Theme.TextMuted; _subtitle.Margin = new Thickness(0, 2, 0, 0);
            _subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            titles.Children.Add(_title);
            titles.Children.Add(_subtitle);
            head.Children.Add(titles);
            Grid.SetRow(head, 0); root.Children.Add(head);

            // 1a. Work area: breadcrumb, tabs, info card, list card
            var work = new Grid();
            for (int i = 0; i < 3; i++) work.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            work.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            _btnUp = IconBtn("", "Up one folder (Backspace)", (s, e) => GoUp());
            _btnUp.Margin = new Thickness(-6, 0, 4, 0);
            DockPanel.SetDock(_btnUp, Dock.Left);
            bar.Children.Add(_btnUp);
            bar.Children.Add(_crumbs);
            Add(work, bar, 0);
            _crumbBar = bar;

            foreach (var t in Tabs)
            {
                string name = t;
                var b = TabButton(name);
                b.Click += (s, e) => { _tab = name; _typeFilter = null; Render(); };
                _tabButtons[name] = b;
                _tabBar.Children.Add(b);
            }
            _tabBar.Margin = new Thickness(-4, 0, 0, 12);
            Add(work, _tabBar, 1);

            var infoCard = Card(new Thickness(16, 12, 16, 12));
            infoCard.Margin = new Thickness(0, 0, 0, 12);
            var infoRow = new DockPanel();
            var infoIcon = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 16, Foreground = Theme.Accent, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(infoIcon, Dock.Left);
            infoRow.Children.Add(infoIcon);
            var infoStack = new StackPanel();
            _info.TextWrapping = TextWrapping.Wrap; _info.FontSize = 13; _info.Foreground = Theme.TextMuted; _info.LineHeight = 20;
            infoStack.Children.Add(_info);
            _actionBar.Margin = new Thickness(0, 4, 0, 0);
            infoStack.Children.Add(_actionBar);
            infoRow.Children.Add(infoStack);
            infoCard.Child = infoRow;
            Add(work, infoCard, 2);

            var listCard = Card(new Thickness(0, 8, 0, 4));
            var listGrid = new Grid();
            listGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            listGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var cols = Row(null, "Name", null, -1, -1, null, null);
            cols.IsHitTestVisible = false;
            cols.Margin = new Thickness(10, 0, 16, 6);
            listGrid.Children.Add(cols);
            _list.MouseDoubleClick += (s, e) => OpenSelected();
            _list.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
                else if (e.Key == Key.Back) { GoUp(); e.Handled = true; }
                else if (e.Key == Key.Delete) { RecycleSelected(); e.Handled = true; }
            };
            _list.SelectionMode = SelectionMode.Extended;   // Ctrl / Shift to pick several files
            _list.ContextMenu = new ContextMenu();
            _list.ContextMenuOpening += (s, e) => { if (!BuildContextMenu()) e.Handled = true; };
            VirtualizingPanel.SetIsVirtualizing(_list, true);
            Grid.SetRow(_list, 1); listGrid.Children.Add(_list);
            listCard.Child = listGrid;
            Add(work, listCard, 3);
            _work = work;
            Grid.SetRow(work, 1); root.Children.Add(work);

            // 1b. Empty state, shown before the first scan
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 60) };
            var big = AppIcon(96);
            if (big != null) { big.HorizontalAlignment = HorizontalAlignment.Center; big.Margin = new Thickness(0, 0, 0, 20); empty.Children.Add(big); }
            var e1 = T("Pick a drive to see what is using its space", 20, Theme.Text, true);
            e1.FontFamily = Theme.DisplayFont; e1.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(e1);
            var e2 = T("Choose a drive on the left, or scan a single folder. Nothing is changed or deleted unless you ask.", 13, Theme.TextMuted, false);
            e2.HorizontalAlignment = HorizontalAlignment.Center; e2.Margin = new Thickness(0, 6, 0, 18);
            empty.Children.Add(e2);
            var pick = Btn("Scan a folder…", "Primary", (s, e) => PickFolder());
            pick.HorizontalAlignment = HorizontalAlignment.Center; pick.Padding = new Thickness(18, 8, 18, 8);
            empty.Children.Add(pick);
            _empty = empty;
            Grid.SetRow(empty, 1); root.Children.Add(empty);

            // 2. Status bar
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 14) };
            _btnCancel = Btn("Stop", "Subtle", (s, e) => CancelWork());
            _btnCancel.Visibility = Visibility.Collapsed;
            _progress.Width = 180; _progress.Height = 3; _progress.Margin = new Thickness(12, 0, 12, 0);
            _progress.Foreground = Theme.Accent; _progress.Background = Track; _progress.BorderThickness = new Thickness(0);
            _progress.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_btnCancel, Dock.Right);
            DockPanel.SetDock(_progress, Dock.Right);
            foot.Children.Add(_btnCancel);
            foot.Children.Add(_progress);
            _status.Foreground = Theme.TextMuted; _status.FontSize = 12; _status.VerticalAlignment = VerticalAlignment.Center;
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            foot.Children.Add(_status);
            Grid.SetRow(foot, 2); root.Children.Add(foot);

            Content = shell;
            _tick.Tick += (s, e) => OnTick();
            Closing += OnClosing;
            Loaded += (s, e) =>
            {
                LoadDrives();
                Render();
                if (!string.IsNullOrEmpty(startPath) && Directory.Exists(startPath)) StartScan(startPath);
            };
        }

        // ------------------------------------------------------------------ drives (left navigation)

        private void LoadDrives()
        {
            _navDrives.Children.Clear();
            _navCloud.Children.Clear();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable && d.DriveType != DriveType.Network)) continue;
                    // Internal and external drives go under "Drives"; virtual drives such as Google Drive under "Cloud drives".
                    bool cloud = d.DriveType == DriveType.Network || !Metrics.IsRealVolume(d);
                    long total = d.TotalSize, free = d.TotalFreeSpace;
                    if (total <= 0) continue;
                    double freePct = 100.0 * free / total;
                    Brush c = freePct < 10 ? Red : freePct < 20 ? Amber : Theme.Accent;
                    string state = freePct < 10 ? "Almost full" : freePct < 20 ? "Getting full" : "Healthy";
                    string rootPath = d.RootDirectory.FullName;
                    bool removable = !cloud && (d.DriveType == DriveType.Removable || !Metrics.IsLocalDisk(d));
                    string label = DriveLabel(d, cloud);

                    var g = new Grid { Margin = new Thickness(12, 8, 12, 9) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var icon = new TextBlock { Text = removable ? "" : "", FontFamily = Theme.IconFont, FontSize = 16, Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
                    g.Children.Add(icon);
                    var sp = new StackPanel();
                    var name = new TextBlock { FontSize = 13, Foreground = Theme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
                    name.Inlines.Add(new System.Windows.Documents.Run(d.Name.TrimEnd('\\') + "  ") { FontWeight = FontWeights.SemiBold });
                    name.Inlines.Add(new System.Windows.Documents.Run(label) { Foreground = Theme.TextMuted });
                    sp.Children.Add(name);
                    var bar = Bar(1.0 - (double)free / total, c, 4);
                    bar.Margin = new Thickness(0, 7, 0, 5);
                    sp.Children.Add(bar);
                    sp.Children.Add(T(Fmt(free) + " free of " + Fmt(total), 11.5, Theme.TextFaint, false));
                    Grid.SetColumn(sp, 1); g.Children.Add(sp);

                    var item = new Button { Style = Theme.S("Nav"), Content = g, Tag = rootPath, ToolTip = state + " · " + Math.Round(freePct) + "% free · click to scan" };
                    item.Click += (s, e) => { _page = null; StartScan(rootPath); };
                    if (cloud)
                    {
                        icon.Text = "\uE753";   // cloud
                        item.ToolTip = "Cloud drive · files kept online-only use no space on this PC · click to scan";
                        _navCloud.Children.Add(item);
                    }
                    else
                    {
                        if (removable) item.ToolTip = "External drive · " + item.ToolTip;
                        _navDrives.Children.Add(item);
                    }
                }
                catch { }
            }
            _navCloudHead.Visibility = _navCloud.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            MarkSelectedDrive();
        }

        /// <summary>Shows the selection pill on the drive or clean-up page being looked at.</summary>
        private void MarkSelectedDrive()
        {
            string root = _scanRoot == null || _page != null ? null : Path.GetPathRoot(_scanRoot);
            var all = _navDrives.Children.OfType<Button>().Concat(_navCloud.Children.OfType<Button>()).Concat(_navPages.Values);
            foreach (Button b in all)
            {
                bool on = b.Tag is string
                    ? root != null && string.Equals((string)b.Tag, root, StringComparison.OrdinalIgnoreCase)
                      && string.Equals(_scanRoot.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    : _page != null && _navPages.ContainsKey(_page) && _navPages[_page] == b;
                b.Background = on ? Theme.CardHover : Brushes.Transparent;
                var g = b.Content as Grid;
                if (g == null) continue;   // clean-up items: the highlight is enough
                var pill = g.Children.OfType<Border>().FirstOrDefault(x => "pill".Equals(x.Tag));
                if (pill == null)
                {
                    pill = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(1.5), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 0, 0, 0), Tag = "pill" };
                    g.Children.Add(pill);
                }
                pill.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            }
        }

        private static string DriveLabel(DriveInfo d, bool cloud = false)
        {
            string label = "";
            try { label = Settings.HideLabels ? "" : d.VolumeLabel; } catch { }
            if (!string.IsNullOrEmpty(label)) return label;
            if (cloud) return "Cloud drive";
            return d.DriveType == DriveType.Removable || !Metrics.IsLocalDisk(d) ? "External drive" : "Local Disk";
        }

        /// <summary>Title for a scanned place: the drive's name for a drive, the folder's name for a folder.</summary>
        private static string PlaceTitle(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                if (string.Equals(path.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return root.TrimEnd('\\') + "  " + DriveLabel(new DriveInfo(root));
                return Path.GetFileName(path.TrimEnd('\\'));
            }
            catch { return path; }
        }

        private void RenderHeader()
        {
            if (_page != null) { RenderPageHeader(); return; }
            if (_scanRoot == null)
            {
                _title.Text = "Welcome";
                _subtitle.Text = "See what fills your drives, and free up space safely.";
                return;
            }
            _title.Text = PlaceTitle(_scanRoot);
            try
            {
                string root = Path.GetPathRoot(_scanRoot);
                var d = new DriveInfo(root);
                long used = d.TotalSize - d.TotalFreeSpace;
                bool isDrive = string.Equals(_scanRoot.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                _subtitle.Text = (isDrive ? "" : "Folder on " + root.TrimEnd('\\') + "   ·   ") + "Drive: " + Fmt(used) + " used   ·   " + Fmt(d.TotalFreeSpace) + " free of " + Fmt(d.TotalSize) +
                                 (_result != null ? "   ·   this scan: " + Fmt(_result.Root.Size) : "");
            }
            catch { _subtitle.Text = _scanRoot; }
        }

        /// <summary>Clickable path from the scanned place down to the folder being shown.</summary>
        private void RenderCrumbs()
        {
            _crumbs.Children.Clear();
            if (_result == null || _page != null) return;
            var chain = new List<DirNode>();
            for (var n = _tab == "Folders" ? _current : _result.Root; n != null; n = n.Parent) chain.Insert(0, n);
            bool typed = _tab == "File types" && _typeFilter != null;
            for (int i = 0; i < chain.Count; i++)
            {
                var node = chain[i];
                bool last = i == chain.Count - 1 && !typed;
                string text = i == 0 ? node.FullPath.TrimEnd('\\') : node.Name;
                if (i > 0)
                    _crumbs.Children.Add(new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 10, Foreground = Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 1, 2, 0) });
                var b = new Button { Style = Theme.S("Ghost"), Padding = new Thickness(6, 4, 6, 4), FontSize = 14 };
                b.Content = new TextBlock { Text = text, FontWeight = last ? FontWeights.SemiBold : FontWeights.Normal, Foreground = last ? Theme.Text : Theme.TextMuted, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
                if (last) b.IsHitTestVisible = false;
                else if (typed) b.Click += (s, e) => GoUp();
                else b.Click += (s, e) => { _tab = "Folders"; _current = node; Render(); };
                _crumbs.Children.Add(b);
            }
            if (typed)
            {
                _crumbs.Children.Add(new TextBlock { Text = "\uE76C", FontFamily = Theme.IconFont, FontSize = 10, Foreground = Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 1, 2, 0) });
                _crumbs.Children.Add(new TextBlock { Text = _typeFilter, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 4, 6, 4) });
            }
        }

        private Button NavItem(string glyph, string text, Action click)
        {
            var b = new Button { Style = Theme.S("Nav") };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 9, 12, 9) };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 16, Foreground = Theme.TextMuted, Width = 30, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = sp;
            b.Click += (s, e) => click();
            return b;
        }

        private static FrameworkElement IconText(string glyph, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 13, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        /// <summary>A tab in the Windows 11 selector-bar style: text with an accent underline when selected.</summary>
        private static Button TabButton(string text)
        {
            var b = new Button { Style = Theme.S("Ghost"), Padding = new Thickness(10, 6, 10, 0), Margin = new Thickness(0, 0, 4, 0) };
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = text, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
            var line = new Border { Height = 3, Width = 16, CornerRadius = new CornerRadius(1.5), Background = Theme.Accent, Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetRow(line, 1); g.Children.Add(line);
            b.Content = g;
            return b;
        }

        private static void SetTab(Button b, bool on)
        {
            var g = (Grid)b.Content;
            var t = (TextBlock)g.Children[0];
            t.Foreground = on ? Theme.Text : Theme.TextMuted;
            t.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            g.Children[1].Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }

        private static Border Card(Thickness padding)
        {
            return new Border { Background = Theme.CardBg, BorderBrush = Theme.Stroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = padding };
        }

        /// <summary>The app's own icon, drawn from the exe at the given size (DIPs).</summary>
        private static Image AppIcon(int size)
        {
            try
            {
                var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("DiskRadar.ico");
                if (s == null) return null;
                var dec = new System.Windows.Media.Imaging.IconBitmapDecoder(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                int want = (int)(size * 2);   // enough pixels for high-DPI screens
                var frames = dec.Frames.OrderBy(f => f.PixelWidth).ToList();
                var src = frames.FirstOrDefault(f => f.PixelWidth >= want) ?? frames.Last();
                var img = new Image { Source = src, Width = size, Height = size };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
            catch { return null; }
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

        /// <summary>Scans a folder or drive asked for from outside (widget, tray, Explorer menu). Ignored while busy.</summary>
        public void ScanPath(string root)
        {
            if (IsBusy) { _status.Text = "Finish or stop the current task first, then scan " + root; return; }
            StartScan(root);
        }

        private void StartScan(string root)
        {
            if (IsBusy) return;
            if (!Directory.Exists(root)) { _status.Text = "That folder no longer exists: " + root; return; }
            _scanRoot = Scanner.NormalizeRoot(root);
            _page = null; _pageData = null; _typeFilter = null;
            _scanning = true;
            _cts = new CancellationTokenSource();
            _scanner = new Scanner();
            var sc = _scanner;
            var token = _cts.Token;
            string scanPath = _scanRoot;
            _result = null; _current = null;
            _crumb.Text = scanPath;
            Render();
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

        private bool IsBusy { get { return _scanning || _pageLoading || (_mover != null && _mover.Running); } }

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
            _navDrives.IsEnabled = !busy;
            _navCloud.IsEnabled = !busy;
            foreach (var b in _navPages.Values) b.IsEnabled = !busy;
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
                _status.Text = string.Format("Moving files...  {0} of {1}   ·   file {2} of {3}: {4}",
                    Fmt(_mover.DoneBytes), Fmt(_mover.TotalBytes), _mover.FileIndex, _mover.FileTotal, _mover.CurrentName);
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_mover != null && _mover.Running)
            {
                var ans = MessageBox.Show(this, "Files are still being moved.\n\nStop safely and close? The file being copied right now is cleaned up; files already moved stay moved, and nothing is lost.",
                                          "Disk Space Radar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                e.Cancel = true;
                if (ans == MessageBoxResult.Yes) { _closeWhenIdle = true; CancelWork(); }
            }
            else if ((_scanning || _pageLoading) && _cts != null) _cts.Cancel();
        }

        // ------------------------------------------------------------------ rendering

        private void Render()
        {
            foreach (var kv in _tabButtons) SetTab(kv.Value, kv.Key == _tab && _page == null);
            bool started = _scanRoot != null || _page != null;
            _work.Visibility = started ? Visibility.Visible : Visibility.Collapsed;
            _empty.Visibility = started ? Visibility.Collapsed : Visibility.Visible;
            _tabBar.Visibility = _page == null ? Visibility.Visible : Visibility.Collapsed;
            _crumbBar.Visibility = _page == null ? Visibility.Visible : Visibility.Collapsed;
            _btnRescan.Visibility = started ? Visibility.Visible : Visibility.Collapsed;
            RenderHeader();
            RenderCrumbs();
            MarkSelectedDrive();
            _list.Items.Clear();
            _actionBar.Children.Clear();
            _btnUp.IsEnabled = _result != null && _page == null &&
                               ((_tab == "Folders" && _current != null && _current.Parent != null) || (_tab == "File types" && _typeFilter != null));
            _btnRescan.IsEnabled = started && !IsBusy;

            if (_page != null) { RenderPage(); return; }
            if (_result == null)
            {
                if (!IsBusy) _info.Text = "Click a drive on the left to see what is using its space, or use \"Scan a folder...\" for one folder. Nothing is changed or deleted unless you ask.";
                return;
            }

            switch (_tab)
            {
                case "Folders": RenderFolders(); break;
                case "Largest files": RenderLargest(); break;
                case "File types": if (_typeFilter != null) RenderTypeFiles(); else RenderTypes(); break;
            }
            if (_list.Items.Count > 0) _list.ScrollIntoView(_list.Items[0]);
        }

        private void RenderFolders()
        {
            var node = _current;
            _info.Text = string.Format("{0} uses {1} in {2:N0} files.   Double-click a folder to look inside  ·  Backspace goes up  ·  right-click for Open, Copy path or Recycle.",
                                       node.Parent == null ? "This folder" : "“" + node.Name + "”", Fmt(node.Size), node.FileCount);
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
            _info.Text = string.Format("The {0} biggest files in {1}. Old installers, videos and disk images are usually the quickest wins. Select files (Ctrl or Shift to pick several), then move them or send them to the Recycle Bin.",
                                       _result.Largest.Count, _result.Root.FullPath);
            if (_result.Largest.Count > 0) AddFileActions();
            double max = _result.Largest.Count > 0 ? Math.Max(1, _result.Largest[0].Size) : 1;
            foreach (var f in _result.Largest)
                _list.Items.Add(Row(Glyph(f.Ext), f.Name, f.Folder + "   ·   " + f.Modified.ToString("d MMM yyyy"), f.Size, f.Size / max, Purple, f));
            if (_list.Items.Count == 0) _list.Items.Add(Empty("No files found."));
        }

        private void RenderTypes()
        {
            long sum = _result.Categories.Sum(c => c.Size);
            _info.Text = string.Format("What kind of files use the {0} in {1}. Click a type to see its biggest files and decide what to keep.", Fmt(sum), _result.Root.FullPath);
            double total = Math.Max(1, sum);
            foreach (var c in _result.Categories)
            {
                var cat = c;
                var row = Row(CategoryGlyph(c.Name), c.Name, Files(c.Count) + "   ·   click to see them", c.Size, c.Size / total, CategoryBrush(c.Name), c);
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (s, e) => { if (Keyboard.Modifiers == ModifierKeys.None) ShowType(cat.Name); };
                _list.Items.Add(row);
            }
        }

        private void ShowType(string name) { _tab = "File types"; _typeFilter = name; Render(); }

        /// <summary>The biggest files of one type, ready to keep, move or recycle.</summary>
        private void RenderTypeFiles()
        {
            List<FileEntry> files;
            if (!_result.ByType.TryGetValue(_typeFilter, out files)) files = new List<FileEntry>();
            var cat = _result.Categories.FirstOrDefault(c => c.Name == _typeFilter);
            long count = cat != null ? cat.Count : files.Count, size = cat != null ? cat.Size : files.Sum(f => f.Size);
            _info.Text = string.Format("{0}: {1} in {2}.{3} Select files (Ctrl or Shift to pick several), then move them to another drive or send them to the Recycle Bin. Double-click shows a file in File Explorer.",
                                       _typeFilter, Fmt(size), Files(count), count > files.Count ? string.Format(" Showing the {0:N0} biggest.", files.Count) : "");
            if (files.Count > 0) AddFileActions();
            double max = files.Count > 0 ? Math.Max(1, files[0].Size) : 1;
            var brush = CategoryBrush(_typeFilter);
            if (brush == Theme.TextMuted) brush = Purple;
            foreach (var f in files)
                _list.Items.Add(Row(Glyph(f.Ext), f.Name, f.Folder + "   ·   " + f.Modified.ToString("d MMM yyyy"), f.Size, f.Size / max, brush, f));
            if (_list.Items.Count == 0) _list.Items.Add(Empty("No files of this type."));
        }

        private void AddFileActions()
        {
            var mv = Btn("Move selected to another drive…", "Subtle", (s, e) => MoveSelected());
            mv.Margin = new Thickness(0, 8, 8, 0);
            _actionBar.Children.Add(mv);
            var rc = Btn("Send selected to Recycle Bin…", "Subtle", (s, e) => RecycleSelected());
            rc.Margin = new Thickness(0, 8, 8, 0);
            _actionBar.Children.Add(rc);
        }

        // ------------------------------------------------------------------ clean up pages

        private void OpenPage(string page, string doneMessage = null)
        {
            if (IsBusy) return;
            _page = page; _pageData = null; _pageLoading = true;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            Render();
            SetBusyUi(true, true);
            _status.Text = page == "bin" ? "Checking the Recycle Bin…" : page == "temp" ? "Measuring temporary files…" : "Looking through Downloads…";
            string sortFolder = AutoSort.Folder(S);
            int sortDays = S.AutoSortDays;
            Task.Factory.StartNew<object>(() =>
            {
                if (page == "temp") return Cleanup.ReadTemp(token);
                if (page == "bin") return Cleanup.ReadRecycleBin();
                if (page == "autosort") return AutoSort.Plan(sortFolder, sortDays);
                long seen;
                return Cleanup.OldDownloads(token, out seen);
            }, TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _pageLoading = false;
                SetBusyUi(false, false);
                if (_closeWhenIdle) { Close(); return; }
                if (_page != page) return;
                _pageData = t.IsFaulted || token.IsCancellationRequested ? null : t.Result;
                _status.Text = t.IsFaulted ? "Could not read it: " + t.Exception.GetBaseException().Message : doneMessage ?? "";
                Render();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void RenderPageHeader()
        {
            switch (_page)
            {
                case "temp":
                    _title.Text = "Temporary files";
                    var temp = _pageData as List<Cleanup.TempItem>;
                    _subtitle.Text = "Your temp folder (%TEMP%)" + (temp == null ? "" : "   ·   " + Fmt(temp.Sum(x => x.Size)) + " in " + Files(temp.Sum(x => x.Files)));
                    break;
                case "bin":
                    _title.Text = "Recycle Bin";
                    var bin = _pageData as List<Cleanup.BinInfo>;
                    _subtitle.Text = bin == null ? "Files you deleted, waiting to be emptied" : bin.Count == 0 ? "Empty" : Fmt(bin.Sum(b => b.Size)) + " in " + Items(bin.Sum(b => b.Items));
                    break;
                case "autosort":
                    _title.Text = "Auto-sort Downloads";
                    var plan = _pageData as List<AutoSort.Item>;
                    _subtitle.Text = AutoSort.Folder(S) + (plan == null ? "" : "   ·   " + (plan.Count == 0 ? "nothing to sort" : Files(plan.Count) + " ready to sort (" + Fmt(plan.Sum(i => i.File.Size)) + ")"));
                    break;
                default:
                    _title.Text = "Old downloads";
                    var dl = _pageData as List<FileEntry>;
                    _subtitle.Text = "Files in Downloads older than " + Cleanup.OldMonths + " months" + (dl == null ? "" : "   ·   " + Fmt(dl.Sum(f => f.Size)) + " in " + Files(dl.Count));
                    break;
            }
        }

        private static string Items(long n) { return n == 1 ? "1 item" : n.ToString("N0") + " items"; }

        private void RenderPage()
        {
            if (_pageLoading) { _info.Text = "Checking…"; return; }
            if (_pageData == null) { _info.Text = "This could not be read. Try \"Scan again\"."; return; }
            if (_page == "temp") RenderTemp();
            else if (_page == "bin") RenderBin();
            else if (_page == "autosort") RenderAutoSort();
            else RenderDownloads();
        }

        // ------------------------------------------------------------------ auto-sort Downloads

        private Settings _ownSettings;

        /// <summary>The app's settings (or, without the tray app, a copy read from disk).</summary>
        private Settings S
        {
            get { return TrayApp.Current != null ? TrayApp.Current.Settings : (_ownSettings ?? (_ownSettings = Settings.Load())); }
        }

        private void SaveS()
        {
            if (TrayApp.Current != null) TrayApp.Current.SaveSettingsSoon(); else S.Save();
        }

        /// <summary>Opens a sidebar page asked for from outside (a notification).</summary>
        public void ShowPage(string page)
        {
            if (IsBusy) { _status.Text = "Finish or stop the current task first."; return; }
            OpenPage(page);
        }

        private void RenderAutoSort()
        {
            var plan = (List<AutoSort.Item>)_pageData;
            var s = S;
            string days = s.AutoSortDays == 1 ? "1 day" : s.AutoSortDays + " days";
            string last = s.AutoSortLastRun > 0 ? new DateTime(s.AutoSortLastRun, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy, HH:mm") : "never";
            _info.Text = "Keeps this folder tidy. New downloads stay where they are for " + days + ", then move into folders by type: " +
                         "Videos, Images, Audio, Programs, Compressed, Scripts & Misc and Other inside this folder, and documents to Documents\\Downloads-Docs. " +
                         "Files in sub-folders and downloads still in progress are left alone. Nothing is deleted or replaced: if a name is taken, both files are kept. " +
                         "Undo puts the last sort back.\n" +
                         (s.AutoSortOn ? "Daily sorting is on: once a day while Disk Space Radar is running. Last sorted: " + last + "."
                                       : "Daily sorting is off. Turn it on to sort once a day, or sort now by hand.");

            var sort = Btn(plan.Count > 0 ? "Sort now (" + Files(plan.Count) + ")" : "Nothing to sort", "Primary", (o, e) => SortNow(plan));
            sort.Margin = new Thickness(0, 8, 8, 0);
            sort.IsEnabled = plan.Count > 0;
            _actionBar.Children.Add(sort);

            var daily = Btn(s.AutoSortOn ? "Turn off daily sorting" : "Turn on daily sorting", "Subtle", (o, e) =>
            {
                S.AutoSortOn = !S.AutoSortOn;
                if (S.AutoSortOn) S.AutoSortLastRun = 0;   // first daily sort within the next hour or so
                SaveS();
                Render();
            });
            daily.Margin = new Thickness(0, 8, 8, 0);
            _actionBar.Children.Add(daily);

            Button wait = null;
            wait = Btn("Keep new files " + days + "  ▾", "Subtle", (o, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = wait, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                foreach (int d in AutoSort.DayChoices)
                {
                    int n = d;
                    menu.Items.Add(MenuItem((n == S.AutoSortDays ? "✓  " : "     ") + (n == 1 ? "1 day" : n + " days"), () =>
                    {
                        S.AutoSortDays = n;
                        SaveS();
                        OpenPage("autosort");
                    }));
                }
                menu.IsOpen = true;
            });
            wait.Margin = new Thickness(0, 8, 8, 0);
            wait.ToolTip = "How long a new download stays at the top of the folder before it is sorted";
            _actionBar.Children.Add(wait);

            var folder = Btn("Change folder…", "Subtle", (o, e) => ChooseSortFolder());
            folder.Margin = new Thickness(0, 8, 8, 0);
            _actionBar.Children.Add(folder);

            var undo = Btn("Undo last sort", "Subtle", (o, e) => UndoSort());
            undo.Margin = new Thickness(0, 8, 8, 0);
            undo.IsEnabled = AutoSort.CanUndo;
            _actionBar.Children.Add(undo);

            double max = Math.Max(1, plan.Sum(i => i.File.Size));   // share of everything waiting to be sorted
            string root = AutoSort.Folder(s);
            foreach (var it in plan.Take(1000))
            {
                string to = it.Group == AutoSort.DocsGroup ? "Documents\\Downloads-Docs" : Path.GetFileName(root.TrimEnd('\\')) + "\\" + it.Group;
                _list.Items.Add(Row(Glyph(it.File.Ext), it.File.Name, "→  " + to + "   ·   " + it.File.Modified.ToString("d MMM yyyy"),
                                    it.File.Size, it.File.Size / max, Theme.Accent, it.File));
            }
            if (plan.Count == 0)
                _list.Items.Add(Empty(Directory.Exists(root) ? "Nothing to sort. Files newer than " + days + " stay where they are." : "This folder was not found. Choose another with \"Change folder…\"."));
        }

        private void ChooseSortFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose the downloads folder to keep tidy", ShowNewFolderButton = false, SelectedPath = AutoSort.Folder(S) })
            {
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                string p = dlg.SelectedPath;
                string root = Path.GetPathRoot(p) ?? "";
                if (p.TrimEnd('\\').Length <= root.TrimEnd('\\').Length ||
                    p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) ||
                    p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "Choose a downloads folder, not a whole drive or a Windows folder.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                S.AutoSortFolder = string.Equals(p.TrimEnd('\\'), (Cleanup.DownloadsFolder ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : p;
                SaveS();
                OpenPage("autosort");
            }
        }

        private void SortNow(List<AutoSort.Item> plan)
        {
            if (IsBusy || plan.Count == 0) return;
            string folder = AutoSort.Folder(S);
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _pageLoading = true;
            SetBusyUi(true, true);
            _status.Text = "Sorting " + Files(plan.Count) + "…";
            Task.Factory.StartNew(() => AutoSort.Run(folder, plan, token), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _pageLoading = false;
                SetBusyUi(false, false);
                if (_closeWhenIdle) { Close(); return; }
                string msg;
                if (t.IsFaulted) msg = "Could not sort: " + t.Exception.GetBaseException().Message;
                else if (t.Result == null) msg = "A sort is already running. Try again in a moment.";
                else
                {
                    var r = t.Result;
                    S.AutoSortLastRun = DateTime.UtcNow.Ticks;
                    SaveS();
                    msg = "Sorted " + Files(r.Moved) + " (" + Fmt(r.MovedBytes) + ")." +
                          (r.InUse > 0 ? " " + Files(r.InUse) + " in use, left for next time." : "") +
                          (r.Failed > 0 ? " " + r.Failed + " could not be moved: " + r.FirstError : "");
                }
                OpenPage("autosort", msg);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void UndoSort()
        {
            if (IsBusy) return;
            var ans = MessageBox.Show(this, "Put the files from the last sort back where they were?", AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;
            _pageLoading = true;
            SetBusyUi(true, true);
            _status.Text = "Putting files back…";
            Task.Factory.StartNew(() => AutoSort.Undo(), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _pageLoading = false;
                SetBusyUi(false, false);
                string msg;
                if (t.IsFaulted) msg = "Could not undo: " + t.Exception.GetBaseException().Message;
                else if (t.Result == null) msg = "A sort is running. Try again in a moment.";
                else
                {
                    var r = t.Result;
                    msg = "Put back " + Files(r.Moved) + "." + (r.InUse + r.Failed > 0 ? " " + Files(r.InUse + r.Failed) + " could not be moved back" + (r.FirstError != null ? ": " + r.FirstError : " (in use).") : "");
                }
                OpenPage("autosort", msg);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void RenderTemp()
        {
            var items = (List<Cleanup.TempItem>)_pageData;
            long total = items.Sum(x => x.Size);
            _info.Text = "Apps and installers leave temporary files here and often forget to remove them. Cleaning deletes them for good, as nothing needs them. " +
                         "To be safe it skips anything changed in the last 24 hours and anything an app is still using.";
            var clean = Btn("Clean temporary files", "Primary", (s, e) => CleanTempNow());
            clean.Margin = new Thickness(0, 8, 8, 0);
            clean.IsEnabled = total > 0;
            _actionBar.Children.Add(clean);
            double max = items.Count > 0 ? Math.Max(1, items[0].Size) : 1;
            var orange = Theme.Make("#FFF28E5E");
            foreach (var it in items.Take(300))
            {
                bool recent = it.Newest > DateTime.Now - Cleanup.KeepRecent;
                string sub = (it.IsFolder ? Files(it.Files) + "   ·   " : "") + "last changed " + it.Newest.ToString("d MMM yyyy") + (recent ? "   ·   recent, will be kept" : "");
                _list.Items.Add(Row(it.IsFolder ? "" : Glyph(Path.GetExtension(it.Name).ToLowerInvariant()), it.Name, sub, it.Size, it.Size / max, recent ? Theme.TextMuted : orange, it));
            }
            if (_list.Items.Count == 0) _list.Items.Add(Empty("Your temp folder is already empty."));
        }

        private void CleanTempNow()
        {
            var ans = MessageBox.Show(this, "Delete temporary files?\n\nThey are deleted for good, not sent to the Recycle Bin. Files changed in the last 24 hours and files in use are skipped, so open apps are not affected.",
                                      AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _pageLoading = true;
            SetBusyUi(true, true);
            _status.Text = "Cleaning temporary files…";
            long freed = 0; int deleted = 0, skipped = 0;
            Task.Factory.StartNew(() => Cleanup.CleanTemp(token, out freed, out deleted, out skipped), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _pageLoading = false;
                SetBusyUi(false, false);
                LoadDrives();
                OpenPage("temp", string.Format("Freed {0}: {1:N0} files deleted{2}.", Fmt(freed), deleted,
                                               skipped > 0 ? string.Format(", {0:N0} kept (recent or in use)", skipped) : ""));
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void RenderBin()
        {
            var bins = (List<Cleanup.BinInfo>)_pageData;
            long total = bins.Sum(b => b.Size), items = bins.Sum(b => b.Items);
            _info.Text = "Files you delete wait here until the Recycle Bin is emptied, and they keep using space until then. " +
                         "Emptying it deletes them permanently, so open it first if you want to look or restore something.";
            var empty = Btn(items > 0 ? "Empty Recycle Bin (" + Fmt(total) + ")" : "Recycle Bin is empty", "Primary", (s, e) => EmptyBinNow(items, total));
            empty.Margin = new Thickness(0, 8, 8, 0);
            empty.IsEnabled = items > 0;
            _actionBar.Children.Add(empty);
            var open = Btn("Open Recycle Bin", "Subtle", (s, e) => Cleanup.OpenRecycleBin());
            open.Margin = new Thickness(0, 8, 8, 0);
            _actionBar.Children.Add(open);
            double max = bins.Count > 0 ? Math.Max(1, bins[0].Size) : 1;
            foreach (var b in bins) _list.Items.Add(Row("", b.Drive + " drive", Items(b.Items), b.Size, b.Size / max, Theme.Accent, null));
            if (bins.Count == 0) _list.Items.Add(Empty("The Recycle Bin is empty."));
        }

        private void EmptyBinNow(long items, long size)
        {
            var ans = MessageBox.Show(this, string.Format("Permanently delete {0} ({1}) from the Recycle Bin?\n\nThis cannot be undone.", Items(items), Fmt(size)),
                                      AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;
            _pageLoading = true;
            SetBusyUi(true, true);
            _status.Text = "Emptying the Recycle Bin…";
            Task.Factory.StartNew(() => Cleanup.EmptyRecycleBin(), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                _pageLoading = false;
                SetBusyUi(false, false);
                LoadDrives();
                OpenPage("bin", !t.IsFaulted && t.Result ? "Recycle Bin emptied: " + Fmt(size) + " freed." : "Windows could not empty the Recycle Bin.");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void RenderDownloads()
        {
            var files = (List<FileEntry>)_pageData;
            _info.Text = "Files in your Downloads folder downloaded or last changed more than " + Cleanup.OldMonths + " months ago. Installers and zip files you have already used are usually safe to remove. " +
                         "Select files (Ctrl or Shift to pick several), then send them to the Recycle Bin or move them to another drive.";
            if (files.Count > 0) AddFileActions();
            string root = (Cleanup.DownloadsFolder ?? "").TrimEnd('\\');
            double max = files.Count > 0 ? Math.Max(1, files[0].Size) : 1;
            foreach (var f in files.Take(1000))
            {
                string rel = root.Length > 0 && f.Folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? "Downloads" + f.Folder.Substring(root.Length) : f.Folder;
                _list.Items.Add(Row(Glyph(f.Ext), f.Name, rel + "   ·   " + f.Modified.ToString("d MMM yyyy"), f.Size, f.Size / max, Purple, f));
            }
            if (files.Count == 0) _list.Items.Add(Empty("Nothing old in Downloads. Nice and tidy."));
        }

        // ------------------------------------------------------------------ navigation and actions

        private object SelectedTag()
        {
            var fe = _list.SelectedItem as FrameworkElement;
            return fe == null ? null : fe.Tag;
        }

        private List<object> SelectedTags()
        {
            return _list.SelectedItems.OfType<FrameworkElement>().Select(x => x.Tag).Where(t => t != null).ToList();
        }

        private void OpenSelected()
        {
            var tag = SelectedTag();
            var node = tag as DirNode;
            if (node != null && _tab == "Folders" && _page == null) { _current = node; Render(); return; }
            if (node != null) { Reveal(node.FullPath, true); return; }
            var cat = tag as CategoryTotal;
            if (cat != null) { ShowType(cat.Name); return; }
            var ti = tag as Cleanup.TempItem;
            if (ti != null) { Reveal(ti.Path, ti.IsFolder); return; }
            var f = tag as FileEntry;
            if (f != null) Reveal(f.Path, false);
        }

        private void GoUp()
        {
            if (_page != null) return;
            if (_tab == "File types" && _typeFilter != null)
            {
                string from = _typeFilter;
                _typeFilter = null;
                Render();
                foreach (FrameworkElement item in _list.Items)
                {
                    var c = item.Tag as CategoryTotal;
                    if (c != null && c.Name == from) { _list.SelectedItem = item; _list.ScrollIntoView(item); break; }
                }
                return;
            }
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
            var tags = SelectedTags();
            if (tags.Count == 0) return false;
            var menu = _list.ContextMenu;
            menu.Items.Clear();
            var files = tags.OfType<FileEntry>().ToList();
            if (tags.Count > 1)
            {
                if (files.Count == 0) return false;
                menu.Items.Add(MenuItem(string.Format("Move {0:N0} files to another drive...", files.Count), () => MoveSelected()));
                menu.Items.Add(new Separator { Style = Theme.S("MenuSep") });
                menu.Items.Add(MenuItem(string.Format("Send {0:N0} files to Recycle Bin...", files.Count), () => RecycleSelected()));
                return true;
            }
            var tag = tags[0];
            var ti = tag as Cleanup.TempItem;
            if (ti != null) { menu.Items.Add(MenuItem(ti.IsFolder ? "Open in File Explorer" : "Show in File Explorer", () => Reveal(ti.Path, ti.IsFolder))); return true; }
            var cat = tag as CategoryTotal;
            if (cat != null) { menu.Items.Add(MenuItem("Show these files", () => ShowType(cat.Name))); return true; }
            string path = tag is DirNode ? ((DirNode)tag).FullPath : tag is FileEntry ? ((FileEntry)tag).Path : null;
            if (path == null) return false;
            bool isDir = tag is DirNode;
            if (isDir && _tab == "Folders" && _page == null) menu.Items.Add(MenuItem("Look inside", () => OpenSelected()));
            menu.Items.Add(MenuItem(isDir ? "Open in File Explorer" : "Show in File Explorer", () => Reveal(path, isDir)));
            menu.Items.Add(MenuItem("Copy path", () => { try { Clipboard.SetText(path); _status.Text = "Copied: " + path; } catch { } }));
            if (!isDir) menu.Items.Add(MenuItem("Move to another drive...", () => MoveSelected()));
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
            if (IsBusy) return;
            var tags = SelectedTags();
            var files = tags.OfType<FileEntry>().ToList();
            if (tags.Count == 0) { _status.Text = "Select one or more files first (Ctrl or Shift to pick several)."; return; }
            if (files.Count > 0 && (tags.Count > 1 || _page != null)) { RecycleFiles(files); return; }
            if (_result == null) return;
            var tag = tags[0];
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
                AppInfo.Name, MessageBoxButton.YesNo, warn == null ? MessageBoxImage.Question : MessageBoxImage.Warning, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;

            string err = Safety.Recycle(path, node != null);
            if (err != null) { _status.Text = "Not moved to the Recycle Bin: " + err; return; }
            RemoveFromResult(path, size, file != null ? file.Ext : null);
            _status.Text = string.Format("Sent to the Recycle Bin: {0} ({1}). Empty the Recycle Bin to get the space back.", path, Fmt(size));
            LoadDrives();
            Render();
        }

        private void RecycleFiles(List<FileEntry> files)
        {
            long size = files.Sum(f => f.Size);
            string warn = files.Select(f => Safety.WarningFor(f.Path)).FirstOrDefault(w => w != null);
            string names = string.Join("\n", files.Take(6).Select(f => f.Name).ToArray()) + (files.Count > 6 ? string.Format("\n… and {0:N0} more", files.Count - 6) : "");
            var ans = MessageBox.Show(this,
                string.Format("Send {0} ({1}) to the Recycle Bin?\n\n{2}\n\n{3}You can restore them from the Recycle Bin. The space is freed once the Recycle Bin is emptied.",
                              Files(files.Count), Fmt(size), names, warn == null ? "" : "⚠  Some of these: " + warn + "\n\n"),
                AppInfo.Name, MessageBoxButton.YesNo, warn == null ? MessageBoxImage.Question : MessageBoxImage.Warning, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;
            int ok = 0, failed = 0; long freed = 0; string firstErr = null;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                foreach (var f in files)
                {
                    string err = Safety.Recycle(f.Path, false);
                    if (err == null) { ok++; freed += f.Size; RemoveFromResult(f.Path, f.Size, f.Ext); RemoveFromPage(f.Path); }
                    else { failed++; if (firstErr == null) firstErr = f.Name + ": " + err; }
                }
            }
            finally { Mouse.OverrideCursor = null; }
            _status.Text = string.Format("{0} ({1}) sent to the Recycle Bin{2}. Empty the Recycle Bin to get the space back.",
                                         Files(ok), Fmt(freed), failed > 0 ? string.Format(" · {0:N0} not moved ({1})", failed, firstErr) : "");
            LoadDrives();
            Render();
        }

        private void RemoveFromPage(string path)
        {
            var list = _pageData as List<FileEntry>;
            if (list != null) list.RemoveAll(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        private void MoveSelected()
        {
            if (IsBusy) return;
            var files = SelectedTags().OfType<FileEntry>().ToList();
            if (files.Count == 0) { _status.Text = "Select one or more files first (Ctrl or Shift to pick several)."; return; }
            string root = _page == "downloads" ? Cleanup.DownloadsFolder : _result != null ? _result.Root.FullPath : Path.GetDirectoryName(files[0].Path);
            MoveFiles(files, root);
        }

        /// <summary>Moves files to another drive, keeping their folder names. Windows' and installed apps' files are refused.</summary>
        private void MoveFiles(List<FileEntry> files, string sourceRoot)
        {
            var refused = files.Where(f => Safety.BlockedReason(f.Path) != null || Safety.WarningFor(f.Path) != null).ToList();
            files = files.Except(refused).ToList();
            if (files.Count == 0)
            {
                MessageBox.Show(this, "These files belong to Windows or to an installed app, so they are not moved: the app could stop working.",
                                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long total = files.Sum(f => f.Size);
            string dest;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose where to move the files (for example an external drive)", ShowNewFolderButton = true })
            {
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                dest = dlg.SelectedPath;
            }

            string srcDrive = Path.GetPathRoot(files[0].Path);
            string dstDrive = Path.GetPathRoot(dest);
            if (string.Equals(srcDrive, dstDrive, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "That folder is on the same drive (" + dstDrive + "), so moving there would not free any space.\n\nChoose a folder on another drive, such as an external hard drive.",
                                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long free = 0;
            try { free = new DriveInfo(dstDrive).AvailableFreeSpace; } catch { }
            if (free < total + 512L * 1024 * 1024)
            {
                MessageBox.Show(this, string.Format("{0} has {1} free, but the files need {2}.\n\nChoose a drive with more space.", dstDrive, Fmt(free), Fmt(total)),
                                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var ans = MessageBox.Show(this,
                string.Format("Move {0} ({1}) to:\n{2}\n\nEach file is copied, checked to be complete, and only then removed from {3}. " +
                              "Folder names are kept. Files that already exist at the destination are left alone.{4}\n\nKeep both drives connected until it finishes.",
                              Files(files.Count), Fmt(total), dest, srcDrive,
                              refused.Count > 0 ? string.Format("\n\n{0} that belong to Windows or installed apps stay where they are.", Files(refused.Count)) : ""),
                AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ans != MessageBoxResult.Yes) return;

            _cts = new CancellationTokenSource();
            _mover = new FootageMover(files, sourceRoot, dest);
            var mover = _mover;
            var token = _cts.Token;
            string page = _page;
            SetBusyUi(true, false);
            Task.Factory.StartNew(() => mover.Run(token), TaskCreationOptions.LongRunning).ContinueWith(t =>
            {
                SetBusyUi(false, false);
                string summary = string.Format("Moved {0} ({1}) to {2}.", Files(mover.Moved), Fmt(mover.MovedBytes), dest);
                if (mover.Skipped > 0) summary += string.Format("\n{0:N0} already existed at the destination and were left in place.", mover.Skipped);
                if (mover.Errors.Count > 0) summary += string.Format("\n{0:N0} could not be moved (the originals are untouched):\n- {1}", mover.Errors.Count, string.Join("\n- ", mover.Errors.Take(8)));
                if (token.IsCancellationRequested) summary = "Stopped. " + summary;
                _status.Text = summary.Split('\n')[0];
                if (_closeWhenIdle) { Close(); return; }
                MessageBox.Show(this, summary, AppInfo.Name, MessageBoxButton.OK, mover.Errors.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                LoadDrives();
                if (page != null) OpenPage(page, summary.Split('\n')[0]);
                else if (_scanRoot != null) StartScan(_scanRoot);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Subtracts a removed item from the tree and the lists, so the view updates without a rescan.</summary>
        private void RemoveFromResult(string path, long size, string ext = null)
        {
            if (_result == null) return;
            Predicate<FileEntry> gone = f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || f.Path.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase);
            _result.Largest.RemoveAll(gone);
            foreach (var l in _result.ByType.Values) l.RemoveAll(gone);
            if (ext != null)
            {
                var cat = _result.Categories.FirstOrDefault(c => c.Name == Scanner.Category(ext));
                if (cat != null) { cat.Size = Math.Max(0, cat.Size - size); cat.Count = Math.Max(0, cat.Count - 1); }
            }
            if (!Safety.IsUnder(path, _result.Root.FullPath)) return;   // e.g. an old download outside the scanned place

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
                case "360° camera footage": case "Videos": return "";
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
                case "360° camera footage": case "Videos": return "";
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
                case "360° camera footage": return Amber;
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
