using System.Diagnostics;

namespace PCSpace.Core;

/// <summary>Shared state of the analyzer window: the scanned tree and the folder being viewed.</summary>
public sealed class AppState
{
    public static AppState I { get; } = new();

    public FsNode? Root { get; private set; }
    public FsNode? Current { get; private set; }
    public DriveSnapshot? RootDrive { get; private set; }
    public bool IsScanning { get; private set; }
    public ScanProgress? Progress { get; private set; }
    public TimeSpan LastDuration { get; private set; }
    public string? LastError { get; private set; }
    public string? ScanPath { get; private set; }

    private DriveSnapshot? _scanDrive;
    private ScanStat? _previous;

    public enum EstimateKind { None, Previous, Drive, Folders }

    /// <summary>Duration of the previous scan of the same folder, or 0 if unknown.</summary>
    public double PreviousSeconds => _previous?.Seconds ?? 0;

    /// <summary>Estimated share of the running scan that is done (0..0.99) and how it was estimated.</summary>
    public (double fraction, EstimateKind kind, long expectedFiles, long expectedBytes) Estimate()
    {
        var p = Progress;
        if (p == null || !IsScanning) return (0, EstimateKind.None, 0, 0);
        long files = Interlocked.Read(ref p.Files), bytes = Interlocked.Read(ref p.Bytes);
        if (_previous is { Files: > 1000 } prev)
            return (Math.Min(0.99, (double)files / prev.Files), EstimateKind.Previous, prev.Files, prev.Bytes);
        if (_scanDrive is { Used: > 0 } d)
            return (Math.Min(0.99, (double)bytes / d.Used), EstimateKind.Drive, 0, d.Used);
        long total = Interlocked.Read(ref p.TopTotal), done = Interlocked.Read(ref p.TopDone);
        if (total > 1) return (Math.Min(0.99, (double)done / total), EstimateKind.Folders, 0, 0);
        return (0, EstimateKind.None, 0, 0);
    }

    private CancellationTokenSource? _cts;

    public event Action? ScanStarted;
    public event Action? ScanFinished;
    public event Action? CurrentChanged;
    public event Action? TreeChanged;

    public async Task ScanAsync(string path)
    {
        if (IsScanning) Cancel();
        _cts = new CancellationTokenSource();
        var cts = _cts;
        IsScanning = true;
        LastError = null;
        Progress = new ScanProgress();
        ScanPath = Scanner.Normalize(path);
        var drive = DriveService.ForPath(path);
        _scanDrive = drive != null && string.Equals(drive.Root, ScanPath.Length == 2 ? ScanPath + "\\" : ScanPath, StringComparison.OrdinalIgnoreCase) ? drive : null;
        AppSettings.Current.LastScans.TryGetValue(ScanPath, out _previous);
        ScanStarted?.Invoke();

        var sw = Stopwatch.StartNew();
        try
        {
            bool fast = drive == null || DriveService.IsFast(drive.Media);
            var tree = await Scanner.ScanAsync(path, AppSettings.Current.ExcludedPaths, fast, Progress, cts.Token);
            if (cts.IsCancellationRequested) return;
            Root = tree;
            Current = tree;
            RootDrive = drive != null && string.Equals(drive.Root, tree.Name, StringComparison.OrdinalIgnoreCase) ? drive : null;
            LastDuration = sw.Elapsed;
            RememberTotals(tree, sw.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LastError = ex.Message; }
        finally
        {
            if (cts == _cts)
            {
                IsScanning = false;
                ScanFinished?.Invoke();
                CurrentChanged?.Invoke();
            }
        }
    }

    /// <summary>Stores file counts of the scanned folder and its big subfolders to estimate future scans.</summary>
    private static void RememberTotals(FsNode tree, double seconds)
    {
        var map = AppSettings.Current.LastScans;
        void Put(FsNode n) => map[Scanner.Normalize(n.FullPath)] = new ScanStat { Files = n.Files, Bytes = n.Size };
        Put(tree);
        map[Scanner.Normalize(tree.FullPath)].Seconds = Math.Round(seconds, 1);
        foreach (var c in tree.Children ?? Array.Empty<FsNode>())
        {
            if (!c.IsDir || c.Files < 5000) continue;
            Put(c);
            foreach (var g in c.Children ?? Array.Empty<FsNode>())
                if (g.IsDir && g.Files >= 5000) Put(g);
        }
        // keep the settings file small
        if (map.Count > 300)
            foreach (var k in map.OrderBy(kv => kv.Value.Files).Take(map.Count - 300).Select(kv => kv.Key).ToList())
                map.Remove(k);
        AppSettings.Save();
    }

    public void Cancel() => _cts?.Cancel();

    public void Navigate(FsNode node)
    {
        if (Root == null || !node.IsDir) return;
        Current = node;
        CurrentChanged?.Invoke();
    }

    public void Up()
    {
        if (Current?.Parent != null) Navigate(Current.Parent);
    }

    /// <summary>Called after an item was removed from the tree.</summary>
    public void NotifyRemoved(FsNode removed)
    {
        if (Current != null && (Current == removed || removed.IsAncestorOf(Current)))
            Current = Root;
        TreeChanged?.Invoke();
        CurrentChanged?.Invoke();
    }

    public void Clear()
    {
        Cancel();
        Root = null;
        Current = null;
        RootDrive = null;
        IsScanning = false;
        ScanStarted = null;
        ScanFinished = null;
        CurrentChanged = null;
        TreeChanged = null;
    }
}
