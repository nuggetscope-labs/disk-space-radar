using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DiskRadar
{
    public sealed class FileEntry
    {
        public string Path;
        public string Name;
        public string Folder;
        public string Ext;
        public long Size;
        public DateTime Modified;
    }

    public sealed class DirNode
    {
        public string Name;
        public string FullPath;
        public DirNode Parent;
        public List<DirNode> Children = new List<DirNode>();
        public long Size;        // everything inside, sub-folders included
        public long FileCount;   // files inside, sub-folders included
        public bool Denied;      // Windows did not let us read this folder
    }

    public sealed class CategoryTotal
    {
        public string Name;
        public long Size;
        public long Count;
    }

    public sealed class ScanResult
    {
        public DirNode Root;
        public List<FileEntry> Largest;
        public List<CategoryTotal> Categories;
        /// <summary>For each file type: its biggest files, biggest first (up to Scanner.FilesPerType).</summary>
        public Dictionary<string, List<FileEntry>> ByType;
        public long Files;
        public long Folders;
        public long CloudOnlyBytes;
        public int DeniedFolders;
        public TimeSpan Elapsed;
    }

    /// <summary>Walks a drive or folder and adds up sizes. Reads several folders at once on fast drives.</summary>
    public sealed class Scanner
    {
        public const int TopFiles = 300;
        public const int FilesPerType = 500;

        private long _files, _folders, _cloud;
        private int _denied;
        private volatile string _current = string.Empty;
        private CancellationToken _token;

        private readonly object _topLock = new object();
        private readonly List<FileEntry> _top = new List<FileEntry>();
        private long _topMin;

        private readonly ConcurrentDictionary<string, long[]> _cats = new ConcurrentDictionary<string, long[]>();
        private readonly ConcurrentDictionary<string, TopList> _byType = new ConcurrentDictionary<string, TopList>();

        /// <summary>Keeps the N biggest files seen; cheap to add to from several threads.</summary>
        private sealed class TopList
        {
            private readonly int _n;
            private readonly List<FileEntry> _items = new List<FileEntry>();
            private long _min;
            public TopList(int n) { _n = n; }
            public bool Wants(long size) { return size > Interlocked.Read(ref _min); }
            public void Add(FileEntry fe)
            {
                lock (_items)
                {
                    _items.Add(fe);
                    if (_items.Count >= _n * 2)
                    {
                        _items.Sort((x, y) => y.Size.CompareTo(x.Size));
                        _items.RemoveRange(_n, _items.Count - _n);
                        Interlocked.Exchange(ref _min, _items[_items.Count - 1].Size);
                    }
                }
            }
            public List<FileEntry> Result() { lock (_items) return _items.OrderByDescending(f => f.Size).Take(_n).ToList(); }
        }

        public long FilesSeen { get { return Interlocked.Read(ref _files); } }
        public string Current { get { return _current; } }

        public ScanResult Scan(string root, CancellationToken token)
        {
            _token = token;
            var sw = Stopwatch.StartNew();
            root = NormalizeRoot(root);
            var node = new DirNode { Name = root, FullPath = root };
            ScanDir(node, 0);

            List<FileEntry> top;
            lock (_topLock) { top = _top.OrderByDescending(f => f.Size).Take(TopFiles).ToList(); }

            return new ScanResult
            {
                Root = node,
                Largest = top,
                Categories = _cats.Select(kv => new CategoryTotal { Name = kv.Key, Size = kv.Value[0], Count = kv.Value[1] })
                                  .OrderByDescending(c => c.Size).ToList(),
                ByType = _byType.ToDictionary(kv => kv.Key, kv => kv.Value.Result()),
                Files = FilesSeen,
                Folders = Interlocked.Read(ref _folders),
                CloudOnlyBytes = Interlocked.Read(ref _cloud),
                DeniedFolders = _denied,
                Elapsed = sw.Elapsed
            };
        }

        public static string NormalizeRoot(string path)
        {
            path = System.IO.Path.GetFullPath(path);
            if (path.Length > 3) path = path.TrimEnd('\\');
            return path;
        }

        private void ScanDir(DirNode node, int depth)
        {
            if (_token.IsCancellationRequested) return;
            _current = node.FullPath;
            Interlocked.Increment(ref _folders);

            WIN32_FIND_DATAW d;
            IntPtr h = Native.FindFirstFileExW(Native.LongPath(Native.Combine(node.FullPath, "*")), Native.FindExInfoBasic, out d,
                                               Native.FindExSearchNameMatch, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == Native.Invalid)
            {
                node.Denied = true;
                Interlocked.Increment(ref _denied);
                return;
            }

            var subdirs = new List<DirNode>();
            long filesSize = 0, fileCount = 0;
            try
            {
                do
                {
                    string name = d.cFileName;
                    if (name == "." || name == "..") continue;
                    if ((d.dwFileAttributes & Native.ATTR_DIRECTORY) != 0)
                    {
                        if (Native.IsFolderLink(ref d)) continue;
                        subdirs.Add(new DirNode { Name = name, FullPath = Native.Combine(node.FullPath, name), Parent = node });
                    }
                    else
                    {
                        long size = Native.Size(ref d);
                        fileCount++;
                        // OneDrive/iCloud "online-only" files take no space on this PC.
                        if ((d.dwFileAttributes & Native.CLOUD_ONLY) != 0) { Interlocked.Add(ref _cloud, size); continue; }
                        filesSize += size;
                        OnFile(node.FullPath, name, size, ref d);
                    }
                } while (Native.FindNextFileW(h, out d));
            }
            finally
            {
                Native.FindClose(h);
            }
            Interlocked.Add(ref _files, fileCount);

            if (depth < 3 && subdirs.Count > 1)
                Parallel.ForEach(subdirs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, c => ScanDir(c, depth + 1));
            else
                foreach (var c in subdirs) ScanDir(c, depth + 1);

            long total = filesSize, count = fileCount;
            foreach (var c in subdirs) { total += c.Size; count += c.FileCount; }
            subdirs.Sort((x, y) => y.Size.CompareTo(x.Size));
            node.Children = subdirs;
            node.Size = total;
            node.FileCount = count;
        }

        private void OnFile(string dir, string name, long size, ref WIN32_FIND_DATAW d)
        {
            int dot = name.LastIndexOf('.');
            string ext = dot >= 0 ? name.Substring(dot).ToLowerInvariant() : string.Empty;

            string cat = Category(ext);
            long[] acc = _cats.GetOrAdd(cat, _ => new long[2]);
            Interlocked.Add(ref acc[0], size);
            Interlocked.Increment(ref acc[1]);

            var typeTop = _byType.GetOrAdd(cat, _ => new TopList(FilesPerType));
            bool forType = typeTop.Wants(size);
            bool isTop = size > Interlocked.Read(ref _topMin);
            if (!forType && !isTop) return;

            var fe = new FileEntry { Path = Native.Combine(dir, name), Name = name, Folder = dir, Ext = ext, Size = size, Modified = Native.ToLocal(d.ftLastWriteTime) };
            if (forType) typeTop.Add(fe);
            if (isTop)
            {
                lock (_topLock)
                {
                    _top.Add(fe);
                    if (_top.Count >= TopFiles * 2)
                    {
                        _top.Sort((x, y) => y.Size.CompareTo(x.Size));
                        _top.RemoveRange(TopFiles, _top.Count - TopFiles);
                        Interlocked.Exchange(ref _topMin, _top[_top.Count - 1].Size);
                    }
                }
            }
        }

        /// <summary>The files directly inside one folder, biggest first.</summary>
        public static List<FileEntry> ListFiles(string dir, int max)
        {
            var list = new List<FileEntry>();
            WIN32_FIND_DATAW d;
            IntPtr h = Native.FindFirstFileExW(Native.LongPath(Native.Combine(dir, "*")), Native.FindExInfoBasic, out d,
                                               Native.FindExSearchNameMatch, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == Native.Invalid) return list;
            try
            {
                do
                {
                    if ((d.dwFileAttributes & Native.ATTR_DIRECTORY) != 0) continue;
                    if ((d.dwFileAttributes & Native.CLOUD_ONLY) != 0) continue;
                    string name = d.cFileName;
                    int dot = name.LastIndexOf('.');
                    list.Add(new FileEntry
                    {
                        Path = Native.Combine(dir, name), Name = name, Folder = dir,
                        Ext = dot >= 0 ? name.Substring(dot).ToLowerInvariant() : string.Empty,
                        Size = Native.Size(ref d), Modified = Native.ToLocal(d.ftLastWriteTime)
                    });
                } while (Native.FindNextFileW(h, out d));
            }
            finally { Native.FindClose(h); }
            return list.OrderByDescending(f => f.Size).Take(max).ToList();
        }

        private static readonly Dictionary<string, string> CategoryByExt = BuildCategories();

        private static Dictionary<string, string> BuildCategories()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = (cat, exts) => { foreach (var e in exts.Split(' ')) map["." + e] = cat; };
            add("360° camera footage", "insv insp lrv");
            add("Videos", "mp4 mov mkv avi webm m4v wmv flv mts m2ts 3gp mpg mpeg");
            add("Images", "jpg jpeg png gif webp bmp heic heif tif tiff raw cr2 nef arw dng svg ico psd");
            add("Audio", "mp3 wav m4a flac aac ogg wma opus aiff");
            add("Documents", "pdf doc docx xls xlsx ppt pptx txt md csv rtf odt ods odp epub");
            add("Archives & disk images", "zip rar 7z tar gz tgz xz bz2 iso img vhd vhdx wim esd");
            add("Programs & installers", "exe msi dll sys appx msix appxbundle msixbundle apk ocx drv mui");
            add("Code & developer files", "js ts py pyc java class jar cs json xml html css map so lib obj pdb whl node lock gradle kt go rs c cpp h");
            add("3D & design", "blend fbx glb gltf stl max ma mb abc usd usdz ai indd fig");
            add("Caches, logs & temp", "tmp temp log etl dmp cache bak old");
            add("Databases", "db sqlite sqlite3 mdb accdb edb ldb");
            return map;
        }

        public static string Category(string ext)
        {
            string c;
            return CategoryByExt.TryGetValue(ext ?? string.Empty, out c) ? c : "Other files";
        }
    }
}
