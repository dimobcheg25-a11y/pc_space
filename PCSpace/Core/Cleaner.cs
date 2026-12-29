using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using PCSpace.Localization;

namespace PCSpace.Core;

/// <summary>A folder (or file mask) that holds only disposable data.</summary>
public sealed record CleanTarget(string Root, string Pattern = "*", bool Recursive = true, bool UseMinAge = false, string? GuardProcess = null);

public sealed class CleanCategory : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required string Glyph { get; init; }
    public bool Advanced { get; init; }
    public bool IsRecycleBin { get; init; }
    public required Func<IEnumerable<CleanTarget>> Targets { get; init; }

    public string Title => Loc.T("Clean_" + Id);
    public string Description => Loc.T("Clean_" + Id + "_Desc");

    private bool _isChecked;
    public bool IsChecked { get => _isChecked; set { _isChecked = value; OnChanged(); } }

    private long _bytes = -1;
    public long FoundBytes { get => _bytes; set { _bytes = value; OnChanged(); OnChanged(nameof(FoundText)); } }
    public long FoundFiles { get; set; }
    public string FoundText => _bytes < 0 ? "—" : Fmt.Size(_bytes);

    private string _status = "";
    public string Status { get => _status; set { _status = value; OnChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    public void RefreshTexts() { OnChanged(nameof(Title)); OnChanged(nameof(Description)); OnChanged(nameof(FoundText)); }
}

public sealed record CleanResult(long Freed, long Deleted, long Skipped, List<string> BusyApps);

/// <summary>
/// Cleans only well-known cache/temp locations. Every path is re-checked to be strictly inside its
/// category root, reparse points are never followed, read-only/system files and files in use are skipped.
/// </summary>
public static class Cleaner
{
    public static bool IsAdmin
    {
        get
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }

    private static string L => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string R => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string W => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string PD => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static string U => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static List<CleanCategory> CreateCategories() => new()
    {
        new() { Id = "UserTemp", Glyph = "", IsChecked = true, Targets = () => new[] { new CleanTarget(Path.GetTempPath(), UseMinAge: true) } },
        new() { Id = "WinTemp", Glyph = "", IsChecked = true, Targets = () => new[] { new CleanTarget(Path.Combine(W, "Temp"), UseMinAge: true) } },
        new() { Id = "Browser", Glyph = "", IsChecked = true, Targets = BrowserTargets },
        new() { Id = "Dumps", Glyph = "", IsChecked = true, Targets = () => new[]
        {
            new CleanTarget(Path.Combine(L, "CrashDumps")),
            new CleanTarget(Path.Combine(L, "Microsoft", "Windows", "WER", "ReportArchive")),
            new CleanTarget(Path.Combine(L, "Microsoft", "Windows", "WER", "ReportQueue")),
            new CleanTarget(Path.Combine(PD, "Microsoft", "Windows", "WER", "ReportArchive")),
            new CleanTarget(Path.Combine(PD, "Microsoft", "Windows", "WER", "ReportQueue")),
            new CleanTarget(Path.Combine(W, "Minidump"), "*.dmp"),
            new CleanTarget(Path.Combine(W, "LiveKernelReports"), "*.dmp"),
        }},
        new() { Id = "Thumbs", Glyph = "", Targets = () => new[]
        {
            new CleanTarget(Path.Combine(L, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db", false),
            new CleanTarget(Path.Combine(L, "Microsoft", "Windows", "Explorer"), "iconcache_*.db", false),
        }},
        new() { Id = "Shaders", Glyph = "", Targets = () => new[]
        {
            new CleanTarget(Path.Combine(L, "D3DSCache")),
            new CleanTarget(Path.Combine(L, "NVIDIA", "DXCache")),
            new CleanTarget(Path.Combine(L, "NVIDIA", "GLCache")),
            new CleanTarget(Path.Combine(L, "AMD", "DxCache")),
            new CleanTarget(Path.Combine(L, "AMD", "GLCache")),
            new CleanTarget(Path.Combine(L, "Intel", "ShaderCache")),
        }},
        new() { Id = "DevCache", Glyph = "", Advanced = true, Targets = () => new[]
        {
            new CleanTarget(Path.Combine(L, "npm-cache")),
            new CleanTarget(Path.Combine(L, "pip", "cache")),
            new CleanTarget(Path.Combine(L, "Yarn", "Cache")),
            new CleanTarget(Path.Combine(L, "NuGet", "v3-cache")),
            new CleanTarget(Path.Combine(L, "NuGet", "plugins-cache")),
        }},
        new() { Id = "Recycle", Glyph = "", IsRecycleBin = true, Targets = Array.Empty<CleanTarget> },
    };

    private static IEnumerable<CleanTarget> BrowserTargets()
    {
        var chromium = new (string dir, string proc)[]
        {
            (Path.Combine(L, "Google", "Chrome", "User Data"), "chrome"),
            (Path.Combine(L, "Microsoft", "Edge", "User Data"), "msedge"),
            (Path.Combine(L, "BraveSoftware", "Brave-Browser", "User Data"), "brave"),
            (Path.Combine(L, "Vivaldi", "User Data"), "vivaldi"),
            (Path.Combine(L, "Opera Software", "Opera Stable"), "opera"),
            (Path.Combine(L, "Opera Software", "Opera GX Stable"), "opera"),
        };
        foreach (var (dir, proc) in chromium)
        {
            if (!Directory.Exists(dir)) continue;
            yield return new CleanTarget(Path.Combine(dir, "ShaderCache"), GuardProcess: proc);
            yield return new CleanTarget(Path.Combine(dir, "GrShaderCache"), GuardProcess: proc);
            var profiles = new List<string> { dir };
            try
            {
                profiles.AddRange(Directory.EnumerateDirectories(dir).Where(p =>
                {
                    var n = Path.GetFileName(p);
                    return n == "Default" || n.StartsWith("Profile ") || n == "Guest Profile";
                }));
            }
            catch { }
            foreach (var p in profiles)
            {
                yield return new CleanTarget(Path.Combine(p, "Cache"), GuardProcess: proc);
                yield return new CleanTarget(Path.Combine(p, "Code Cache"), GuardProcess: proc);
                yield return new CleanTarget(Path.Combine(p, "GPUCache"), GuardProcess: proc);
            }
        }

        string ff = Path.Combine(L, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff))
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(ff); } catch { dirs = Array.Empty<string>(); }
            foreach (var p in dirs)
                yield return new CleanTarget(Path.Combine(p, "cache2"), GuardProcess: "firefox");
        }
    }

    private static readonly EnumerationOptions FileEnum = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint, // never walk into junctions/symlinks
        MatchType = MatchType.Win32,
        ReturnSpecialDirectories = false,
    };

    private static bool IsRunning(string? proc)
    {
        if (proc == null) return false;
        try { return Process.GetProcessesByName(proc).Length > 0; } catch { return false; }
    }

    private static IEnumerable<FileInfo> EnumerateTarget(CleanTarget t, TimeSpan minAge, CancellationToken ct)
    {
        if (!Directory.Exists(t.Root)) yield break;
        // Root itself must not be a link
        try { if ((File.GetAttributes(t.Root) & FileAttributes.ReparsePoint) != 0) yield break; } catch { yield break; }

        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = FileEnum.IgnoreInaccessible,
            AttributesToSkip = FileEnum.AttributesToSkip,
            MatchType = FileEnum.MatchType,
            RecurseSubdirectories = t.Recursive,
        };
        DateTime cutoff = DateTime.UtcNow - (t.UseMinAge ? minAge : TimeSpan.Zero);
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(t.Root, t.Pattern, opts); }
        catch { yield break; }

        using var e = files.GetEnumerator();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            FileInfo? fi = null;
            try
            {
                if (!e.MoveNext()) break;
                fi = new FileInfo(e.Current);
                if (t.UseMinAge && fi.LastWriteTimeUtc > cutoff) fi = null;
            }
            catch (OperationCanceledException) { throw; }
            catch { fi = null; }
            if (fi != null) yield return fi;
        }
    }

    public static (long bytes, long files, bool busy) Analyze(CleanCategory cat, TimeSpan minAge, CancellationToken ct)
    {
        if (cat.IsRecycleBin)
        {
            var info = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO>() };
            return Native.SHQueryRecycleBinW(null, ref info) == 0 ? (info.i64Size, info.i64NumItems, false) : (0, 0, false);
        }

        long bytes = 0, files = 0; bool busy = false;
        foreach (var t in cat.Targets())
        {
            if (IsRunning(t.GuardProcess)) { busy = true; continue; }
            var (b, n) = Measure(t, minAge, ct);
            bytes += b; files += n;
        }
        return (bytes, files, busy);
    }

    private readonly record struct Item(string? Dir, long Size);

    /// <summary>
    /// Adds up the files <see cref="EnumerateTarget"/> would return. Sizes and dates come from the folder listing
    /// itself (no extra request per file) and folders of one level are listed in parallel: Temp can hold a huge
    /// number of small files.
    /// </summary>
    private static (long bytes, long files) Measure(CleanTarget t, TimeSpan minAge, CancellationToken ct)
    {
        if (!Directory.Exists(t.Root)) return (0, 0);
        try { if ((File.GetAttributes(t.Root) & FileAttributes.ReparsePoint) != 0) return (0, 0); } catch { return (0, 0); }

        DateTimeOffset cutoff = DateTimeOffset.UtcNow - minAge;
        string pattern = FileSystemName.TranslateWin32Expression(t.Pattern);
        long bytes = 0, files = 0;
        var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8), CancellationToken = ct };

        var level = new List<string> { t.Root };
        while (level.Count > 0)
        {
            var next = new ConcurrentBag<string>();
            Parallel.ForEach(level, po, dir =>
            {
                long b = 0, n = 0;
                try
                {
                    var items = new FileSystemEnumerable<Item>(dir,
                        (ref FileSystemEntry e) => e.IsDirectory ? new Item(e.ToFullPath(), 0) : new Item(null, e.Length), FileEnum)
                    {
                        ShouldIncludePredicate = (ref FileSystemEntry e) => e.IsDirectory
                            ? t.Recursive
                            : FileSystemName.MatchesWin32Expression(pattern, e.FileName) && (!t.UseMinAge || e.LastWriteTimeUtc <= cutoff),
                    };
                    foreach (var i in items)
                    {
                        if (i.Dir != null) next.Add(i.Dir);
                        else { b += i.Size; n++; }
                    }
                }
                catch { /* no access or deleted meanwhile: keep what was listed */ }
                Interlocked.Add(ref bytes, b);
                Interlocked.Add(ref files, n);
            });
            level = next.ToList();
        }
        return (bytes, files);
    }

    public static CleanResult Clean(CleanCategory cat, TimeSpan minAge, IntPtr hwnd, CancellationToken ct)
    {
        var busyApps = new List<string>();
        if (cat.IsRecycleBin)
        {
            var (b, n, _) = Analyze(cat, minAge, ct);
            // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND — the app already asked the user
            int r = Native.SHEmptyRecycleBinW(hwnd, null, 0x7);
            return r == 0 ? new CleanResult(b, n, 0, busyApps) : new CleanResult(0, 0, n, busyApps);
        }

        long freed = 0, deleted = 0, skipped = 0;
        foreach (var t in cat.Targets())
        {
            if (IsRunning(t.GuardProcess))
            {
                if (t.GuardProcess != null && !busyApps.Contains(t.GuardProcess)) busyApps.Add(t.GuardProcess);
                continue;
            }

            var list = EnumerateTarget(t, minAge, ct).ToList();
            foreach (var fi in list)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (!SafetyGuard.IsStrictlyInside(fi.FullName, t.Root)) { skipped++; continue; }
                    var attr = fi.Attributes;
                    if ((attr & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) { skipped++; continue; }
                    long len = fi.Length;
                    fi.Delete();
                    freed += len;
                    deleted++;
                }
                catch { skipped++; }
            }

            if (t.Recursive) RemoveEmptyDirs(t.Root, t.UseMinAge ? minAge : TimeSpan.Zero);
        }
        return new CleanResult(freed, deleted, skipped, busyApps);
    }

    private static void RemoveEmptyDirs(string root, TimeSpan minAge)
    {
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var dirs = Directory.EnumerateDirectories(root, "*", opts).OrderByDescending(d => d.Length).ToList();
            DateTime cutoff = DateTime.UtcNow - minAge;
            foreach (var d in dirs)
            {
                try
                {
                    if (!SafetyGuard.IsStrictlyInside(d, root)) continue;
                    var di = new DirectoryInfo(d);
                    if (di.LastWriteTimeUtc > cutoff) continue;
                    if (di.EnumerateFileSystemInfos().Any()) continue;
                    di.Delete(false);
                }
                catch { }
            }
        }
        catch { }
    }
}
