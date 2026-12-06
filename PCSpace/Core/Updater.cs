using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace PCSpace.Core;

public sealed record UpdateInfo(Version Version, string Tag, string Notes, string PageUrl, string DownloadUrl, long Size, string? Sha256);

/// <summary>
/// Updates from GitHub Releases of the repository set in PCSpace.csproj (UpdateRepo).
/// Only an asset named PCSpace.exe downloaded over HTTPS from that repository is accepted;
/// its size and SHA-256 (published by GitHub) are verified before the running exe is swapped.
/// </summary>
public static class Updater
{
    public const string AssetName = "PCSpace.exe";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCSpace-Updater/1.0");
        return c;
    }

    /// <summary>"owner/repo", or null when updates are not configured.</summary>
    public static string? Repo
    {
        get
        {
            var v = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "UpdateRepo")?.Value;
            return v is { Length: > 2 } && v.Contains('/') && !v.StartsWith("OWNER", StringComparison.OrdinalIgnoreCase) ? v.Trim() : null;
        }
    }

    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>Development builds (bin\Debug, bin\Release) never replace themselves automatically.</summary>
    public static bool IsDevBuild =>
        Debugger.IsAttached || (Environment.ProcessPath ?? "").Contains(@"\bin\", StringComparison.OrdinalIgnoreCase);

    public static string ExeDir => Path.GetDirectoryName(Environment.ProcessPath!)!;

    /// <summary>True if PC Space can create files next to its exe (needed to swap in a new version).</summary>
    public static bool CanReplaceSelf()
    {
        try
        {
            string probe = Path.Combine(ExeDir, $".pcspace-write-test-{Environment.ProcessId}");
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }
    private static string OldExe => Path.Combine(ExeDir, "PCSpace.old.exe");
    private static string TempFile => Path.Combine(ExeDir, "PCSpace.update.tmp");

    /// <summary>Returns the latest release if it is newer than the running version.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        var repo = Repo ?? throw new InvalidOperationException("Updates are not configured");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no releases yet
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        version = new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        if (version <= Current) return null;

        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith($"https://github.com/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) continue;
            string? sha = null;
            if (a.TryGetProperty("digest", out var d) && d.GetString() is { } digest && digest.StartsWith("sha256:"))
                sha = digest["sha256:".Length..].ToLowerInvariant();
            return new UpdateInfo(version, tag,
                root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "",
                url, a.GetProperty("size").GetInt64(), sha);
        }
        return null;
    }

    /// <summary>Downloads and verifies the new exe next to the current one.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double>? progress, CancellationToken ct = default)
    {
        string tmp = TempFile;
        using (var resp = await Http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
            var buf = new byte[81920];
            long total = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                total += n;
                if (u.Size > 0) progress?.Report((double)total / u.Size);
            }
        }

        var fi = new FileInfo(tmp);
        bool ok = fi.Length == u.Size && fi.Length > 1024;
        if (ok)
        {
            await using var fs = File.OpenRead(tmp);
            var head = new byte[2];
            ok = await fs.ReadAsync(head, ct) == 2 && head[0] == 'M' && head[1] == 'Z';
            if (ok && u.Sha256 != null)
            {
                fs.Position = 0;
                ok = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant() == u.Sha256;
            }
        }
        if (!ok)
        {
            try { File.Delete(tmp); } catch { }
            throw new InvalidDataException("The downloaded update failed verification");
        }
        return tmp;
    }

    /// <summary>Swaps the running exe with the downloaded one and starts the new version.</summary>
    public static void InstallAndRestart(string downloaded, bool widgetOnly)
    {
        string exe = Environment.ProcessPath!;
        if (File.Exists(OldExe)) File.Delete(OldExe);
        File.Move(exe, OldExe);              // a running exe can be renamed, not overwritten
        try { File.Move(downloaded, exe); }
        catch { File.Move(OldExe, exe); throw; }

        Process.Start(new ProcessStartInfo(exe, widgetOnly ? "--updated --widget" : "--updated") { UseShellExecute = false });
        App.Instance.ExitForRestart();
    }

    /// <summary>Removes leftovers of a previous update.</summary>
    public static void CleanupLeftovers()
    {
        foreach (var f in new[] { OldExe, TempFile })
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }
}
