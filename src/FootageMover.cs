using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DiskRadar
{
    /// <summary>Moves footage to another drive one file at a time: copy to a ".partial" file, check the copy is
    /// complete, rename it, and only then remove the original. A failure or Stop never loses a file.</summary>
    public sealed class FootageMover
    {
        private const int BufferSize = 4 * 1024 * 1024;

        private readonly List<FileEntry> _files;
        private readonly string _sourceRoot;
        private readonly string _destRoot;
        private long _done;

        public readonly List<string> Errors = new List<string>();
        public int Moved, Skipped;
        public long MovedBytes;
        public volatile bool Running;
        public volatile int FileIndex;
        public volatile string CurrentName = string.Empty;

        public long TotalBytes { get; private set; }
        public long DoneBytes { get { return Interlocked.Read(ref _done); } }
        public int FileTotal { get { return _files.Count; } }

        public FootageMover(List<FileEntry> files, string sourceRoot, string destRoot)
        {
            _files = files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            _sourceRoot = sourceRoot.TrimEnd('\\');
            _destRoot = destRoot;
            TotalBytes = _files.Sum(f => f.Size);
            Running = true;
        }

        /// <summary>Where a file ends up: the same folder names below the chosen destination.</summary>
        public string TargetFor(string sourcePath)
        {
            string rel = sourcePath.StartsWith(_sourceRoot + @"\", StringComparison.OrdinalIgnoreCase)
                ? sourcePath.Substring(_sourceRoot.Length + 1)
                : Path.GetFileName(sourcePath);
            return Path.Combine(_destRoot, rel);
        }

        public void Run(CancellationToken token)
        {
            try
            {
                for (int i = 0; i < _files.Count; i++)
                {
                    if (token.IsCancellationRequested) break;
                    var f = _files[i];
                    FileIndex = i + 1;
                    CurrentName = f.Name;
                    string target = TargetFor(f.Path);
                    string partial = target + ".partial";
                    try
                    {
                        if (!File.Exists(f.Path)) { Interlocked.Add(ref _done, f.Size); continue; }
                        if (File.Exists(target)) { Skipped++; Interlocked.Add(ref _done, f.Size); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(target));

                        long srcLen = new FileInfo(f.Path).Length;
                        CopyFile(f.Path, partial, token);
                        long copied = new FileInfo(partial).Length;
                        if (copied != srcLen) throw new IOException(string.Format("copy is incomplete ({0:N0} of {1:N0} bytes)", copied, srcLen));

                        File.Move(partial, target);
                        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(f.Path));
                        File.SetCreationTimeUtc(target, File.GetCreationTimeUtc(f.Path));
                        File.Delete(f.Path);
                        Moved++;
                        MovedBytes += srcLen;
                    }
                    catch (OperationCanceledException)
                    {
                        TryDelete(partial);
                        break;
                    }
                    catch (Exception ex)
                    {
                        TryDelete(partial);
                        Errors.Add(f.Name + ": " + ex.Message);
                    }
                }
            }
            finally
            {
                Running = false;
            }
        }

        private void CopyFile(string src, string dst, CancellationToken token)
        {
            var buffer = new byte[BufferSize];
            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
            using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.WriteThrough))
            {
                output.SetLength(input.Length); // reserves the space up front, so a full drive fails at once
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, n);
                    Interlocked.Add(ref _done, n);
                }
                output.Flush(true);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
