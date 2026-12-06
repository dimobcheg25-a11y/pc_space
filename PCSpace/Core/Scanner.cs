using System.Collections.Concurrent;

namespace PCSpace.Core;

public sealed class ScanProgress
{
    public long Files;
    public long Dirs;
    public long Bytes;
    public long Errors;
    public long TopTotal;   // subfolders of the scanned folder
    public long TopDone;    // ...of which completely scanned
    public volatile string Current = "";
}

/// <summary>
/// Read-only folder size scanner. It only lists directory entries (names, sizes, dates);
/// it never opens or reads files, never follows junctions/symlinks and skips excluded paths.
/// Folders are listed by a pool of worker threads sharing one work stack, so deep trees are
/// scanned in parallel too; totals are rolled up bottom-up as soon as a folder's subfolders are done.
/// </summary>
public sealed class Scanner
{
    private readonly record struct Work(FsNode Node, string Path, int Depth);

    private readonly HashSet<string> _excluded;
    private readonly CancellationToken _ct;
    private readonly ScanProgress _p;
    private readonly int _threads;
    private readonly ConcurrentStack<Work> _stack = new();
    private readonly SemaphoreSlim _available = new(0);
    private readonly ConcurrentDictionary<FsNode, int> _pending = new();
    private long _outstanding;
    private FsNode? _root;

    private Scanner(IEnumerable<string> excluded, bool fastDisk, ScanProgress p, CancellationToken ct)
    {
        _excluded = new HashSet<string>(
            excluded.Where(e => !string.IsNullOrWhiteSpace(e)).Select(Normalize),
            StringComparer.OrdinalIgnoreCase);
        _ct = ct;
        _p = p;
        _threads = fastDisk ? Math.Clamp(Environment.ProcessorCount, 4, 16) : 3;
    }

    public static string Normalize(string path)
    {
        path = path.Trim().Trim('"');
        if (path.Length == 2 && path[1] == ':') path += "\\";
        try { path = Path.GetFullPath(path); } catch { }
        if (path.Length > 3) path = path.TrimEnd('\\');
        return path;
    }

    public static Task<FsNode> ScanAsync(string root, IEnumerable<string> excluded, bool fastDisk, ScanProgress progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            root = Normalize(root);
            if (root.Length == 2 && root[1] == ':') root += "\\";
            var scanner = new Scanner(excluded, fastDisk, progress, ct);
            var node = new FsNode { Name = root, IsDir = true };
            scanner.Run(node, root);
            ct.ThrowIfCancellationRequested();
            return node;
        }, ct);
    }

    private void Run(FsNode root, string path)
    {
        _root = root;
        _outstanding = 1;
        _stack.Push(new Work(root, path, 0));
        _available.Release();

        var workers = new Thread[_threads];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = new Thread(Worker) { IsBackground = true, Name = "PCSpace scan " + i };
            workers[i].Start();
        }
        foreach (var t in workers) t.Join();
    }

    private void Worker()
    {
        while (true)
        {
            try { _available.Wait(_ct); }
            catch (OperationCanceledException) { WakeAll(); return; }

            if (Interlocked.Read(ref _outstanding) == 0) { WakeAll(); return; }
            if (!_stack.TryPop(out var w)) continue;

            try { Process(w); }
            catch { /* never let one folder kill the scan */ }

            if (Interlocked.Decrement(ref _outstanding) == 0) { WakeAll(); return; }
        }
    }

    private void WakeAll() => _available.Release(_threads);

    private static string ToLongPath(string path)
    {
        if (path.StartsWith(@"\\?\")) return path;
        if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }

    private static string Join(string dir, string name) => dir.EndsWith('\\') ? dir + name : dir + "\\" + name;

    private void Process(Work w)
    {
        var node = w.Node;
        string path = w.Path;
        _p.Current = path;

        if (_ct.IsCancellationRequested) { node.Children = Array.Empty<FsNode>(); Complete(node); return; }

        var children = new List<FsNode>();
        List<Work>? subdirs = null;

        string pattern = Join(ToLongPath(path), "*");
        IntPtr h = Native.FindFirstFileExW(pattern, Native.FindExInfoBasic, out var fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
        if (h == Native.INVALID_HANDLE_VALUE)
        {
            node.AccessDenied = true;
            node.Children = Array.Empty<FsNode>();
            Interlocked.Increment(ref _p.Errors);
            Complete(node);
            return;
        }

        try
        {
            do
            {
                string name = fd.cFileName;
                if (name == "." || name == "..") continue;
                uint attr = fd.dwFileAttributes;
                long lastWrite = ((long)fd.ftLastWriteHigh << 32) | fd.ftLastWriteLow;

                if ((attr & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                {
                    var child = new FsNode { Name = name, Parent = node, IsDir = true, LastWrite = lastWrite };
                    children.Add(child);

                    // Junctions and symbolic links point elsewhere: never follow (avoids loops and double counting).
                    if ((attr & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0 &&
                        (fd.dwReserved0 == Native.IO_REPARSE_TAG_MOUNT_POINT || fd.dwReserved0 == Native.IO_REPARSE_TAG_SYMLINK))
                    {
                        child.IsLink = true;
                        child.Children = Array.Empty<FsNode>();
                        continue;
                    }

                    string childPath = Join(path, name);
                    if (_excluded.Count > 0 && _excluded.Contains(childPath))
                    {
                        child.Excluded = true;
                        child.Children = Array.Empty<FsNode>();
                        continue;
                    }

                    if (w.Depth > 400) { child.Children = Array.Empty<FsNode>(); continue; }
                    (subdirs ??= new()).Add(new Work(child, childPath, w.Depth + 1));
                }
                else
                {
                    long size = ((long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow;
                    bool cloud = (attr & (Native.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Native.FILE_ATTRIBUTE_RECALL_ON_OPEN | Native.FILE_ATTRIBUTE_OFFLINE)) != 0;
                    children.Add(new FsNode
                    {
                        Name = name,
                        Parent = node,
                        Size = cloud ? 0 : size,
                        Files = 1,
                        IsCloud = cloud,
                        LastWrite = lastWrite,
                    });
                    Interlocked.Increment(ref _p.Files);
                    if (!cloud) Interlocked.Add(ref _p.Bytes, size);
                }
            } while (Native.FindNextFileW(h, out fd));
        }
        finally
        {
            Native.FindClose(h);
        }

        Interlocked.Increment(ref _p.Dirs);
        node.Children = children.ToArray();
        if (node == _root) Interlocked.Exchange(ref _p.TopTotal, subdirs?.Count ?? 0);

        if (subdirs == null) { Complete(node); return; }

        // Register pending subfolders before any of them can finish
        _pending[node] = subdirs.Count;
        Interlocked.Add(ref _outstanding, subdirs.Count);
        // Push in reverse so the first (alphabetical) folder is processed first
        for (int i = subdirs.Count - 1; i >= 0; i--) _stack.Push(subdirs[i]);
        _available.Release(subdirs.Count);
    }

    /// <summary>All subfolders of the node are done: roll up totals and notify the parent.</summary>
    private void Complete(FsNode node)
    {
        while (true)
        {
            var children = node.Children ?? Array.Empty<FsNode>();
            long total = 0, files = 0, dirs = 0;
            foreach (var c in children)
            {
                total += c.Size;
                if (c.IsDir) { files += c.Files; dirs += 1 + c.Dirs; }
                else files++;
            }
            node.Size = total;
            node.Files = files;
            node.Dirs = dirs;
            if (children.Length > 1) Array.Sort(children, (a, b) => b.Size.CompareTo(a.Size));

            var parent = node.Parent;
            if (parent == null) return;
            if (parent == _root) Interlocked.Increment(ref _p.TopDone);
            int left = _pending.AddOrUpdate(parent, 0, (_, v) => v - 1);
            if (left != 0) return;
            _pending.TryRemove(parent, out _);
            node = parent;
        }
    }
}
