using PCSpace.Localization;

namespace PCSpace.Core;

public enum SafetyLevel { Ok, Warn, Block }

public readonly record struct SafetyVerdict(SafetyLevel Level, string Reason)
{
    public static readonly SafetyVerdict Ok = new(SafetyLevel.Ok, "");
}

/// <summary>
/// Decides whether a path may be moved to the Recycle Bin from inside the app.
/// System folders, program folders, drive roots, user profile roots and credential folders are blocked;
/// application data is allowed only after an explicit warning.
/// </summary>
public static class SafetyGuard
{
    private static readonly string Windows = Env(Environment.SpecialFolder.Windows);
    private static readonly string ProgramFiles = Env(Environment.SpecialFolder.ProgramFiles);
    private static readonly string ProgramFilesX86 = Env(Environment.SpecialFolder.ProgramFilesX86);
    private static readonly string ProgramData = Env(Environment.SpecialFolder.CommonApplicationData);
    private static readonly string Profile = Env(Environment.SpecialFolder.UserProfile);
    private static readonly string Roaming = Env(Environment.SpecialFolder.ApplicationData);
    private static readonly string Local = Env(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string AppDir = Norm(AppContext.BaseDirectory);

    // Folders that exist at the root of a drive and must never be touched
    private static readonly string[] DriveSystemFolders =
    {
        "System Volume Information", "$Recycle.Bin", "Recovery", "Boot", "EFI", "$WinREAgent", "Config.Msi",
        "$SysReset", "$Windows.~BT", "$Windows.~WS", "Windows.old", "MSOCache", "Documents and Settings",
        "$GetCurrent", "$SysReset", "OneDriveTemp", "ProgramData", "Program Files", "Program Files (x86)", "Windows",
    };

    // Files at the root of a drive managed by Windows
    private static readonly string[] DriveSystemFiles =
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "BOOTSECT.BAK",
        "DumpStack.log", "DumpStack.log.tmp",
    };

    private static string Env(Environment.SpecialFolder f)
    {
        try { return Norm(Environment.GetFolderPath(f)); } catch { return ""; }
    }

    private static string Norm(string p)
    {
        if (string.IsNullOrEmpty(p)) return "";
        try { p = Path.GetFullPath(p); } catch { }
        return p.Length > 3 ? p.TrimEnd('\\') : p;
    }

    private static bool IsUnderOrEqual(string path, string root)
    {
        if (root.Length == 0) return false;
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
        string r = root.EndsWith('\\') ? root : root + "\\";
        return path.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnder(string path, string root) =>
        !path.Equals(root, StringComparison.OrdinalIgnoreCase) && IsUnderOrEqual(path, root);

    public static SafetyVerdict Check(string rawPath)
    {
        string path = Norm(rawPath);
        string root = Path.GetPathRoot(path) ?? "";

        if (path.Length <= 3 || path.Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return Block("SafeDriveRoot");

        // Folders and files at the root of any drive
        string relToRoot = path[root.Length..];
        string first = relToRoot.Split('\\')[0];
        if (DriveSystemFolders.Any(f => f.Equals(first, StringComparison.OrdinalIgnoreCase)))
            return Block("SafeSystem");
        if (!relToRoot.Contains('\\') && DriveSystemFiles.Any(f => f.Equals(first, StringComparison.OrdinalIgnoreCase)))
            return Block("SafeSystemFile");

        foreach (var tree in new[] { Windows, ProgramFiles, ProgramFilesX86, ProgramData })
            if (IsUnderOrEqual(path, tree)) return Block("SafeSystem");

        if (IsUnderOrEqual(path, AppDir)) return Block("SafeSelf");

        // Users folder, every profile root and the user's main library folders themselves
        string usersRoot = Norm(Path.GetDirectoryName(Profile) ?? "");
        if (path.Equals(usersRoot, StringComparison.OrdinalIgnoreCase)) return Block("SafeProfile");
        if (usersRoot.Length > 0 && Path.GetDirectoryName(path)?.TrimEnd('\\').Equals(usersRoot, StringComparison.OrdinalIgnoreCase) == true)
            return Block("SafeProfile");

        var knownFolders = new List<string> { Roaming, Local, Norm(Path.Combine(Profile, "AppData")), Norm(Path.Combine(Profile, "AppData", "LocalLow")) };
        foreach (var f in new[]
                 {
                     Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                     Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Favorites,
                 })
            knownFolders.Add(Env(f));
        foreach (var name in new[] { "Downloads", "OneDrive", "Contacts", "Links", "Saved Games", "Searches", "3D Objects" })
            knownFolders.Add(Norm(Path.Combine(Profile, name)));
        knownFolders.Add(Norm(Path.GetTempPath()));
        knownFolders.Add(Norm(Path.Combine(Local, "Microsoft")));
        knownFolders.Add(Norm(Path.Combine(Roaming, "Microsoft")));
        if (knownFolders.Any(k => k.Length > 0 && path.Equals(k, StringComparison.OrdinalIgnoreCase)))
            return Block("SafeKnownFolder");

        // Credentials, keys and Store apps data
        foreach (var name in new[] { ".ssh", ".gnupg" })
            if (IsUnderOrEqual(path, Norm(Path.Combine(Profile, name)))) return Block("SafeCredentials");
        if (IsUnderOrEqual(path, Norm(Path.Combine(Local, "Packages")))) return Block("SafeStoreApps");
        if (IsUnderOrEqual(path, Norm(Path.Combine(Local, "Microsoft", "Windows")))) return Block("SafeSystem");
        if (IsUnderOrEqual(path, Norm(Path.Combine(Roaming, "Microsoft", "Windows")))) return Block("SafeSystem");

        // System attribute
        try
        {
            var attr = File.GetAttributes(path);
            if ((attr & FileAttributes.System) != 0) return Block("SafeSystemFile");
        }
        catch { }

        // Allowed, but needs an explicit acknowledgement
        if (IsUnder(path, Norm(Path.Combine(Profile, "AppData"))))
        {
            if (IsUnderOrEqual(path, Norm(Path.GetTempPath()))) return SafetyVerdict.Ok;
            return Warn("SafeWarnAppData");
        }
        if (Path.GetFileName(path).StartsWith('.') && IsUnder(path, Profile))
            return Warn("SafeWarnDotFolder");

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".exe" or ".dll" or ".sys" or ".msi")
            return Warn("SafeWarnProgram");

        return SafetyVerdict.Ok;
    }

    /// <summary>Can this file be launched as a program? We don't offer "Open" for those.</summary>
    public static bool IsExecutable(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".exe" or ".com" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".vbe" or ".js" or ".jse" or ".wsf"
            or ".msi" or ".msp" or ".scr" or ".pif" or ".lnk" or ".reg" or ".hta" or ".cpl" or ".jar" or ".appref-ms";
    }

    /// <summary>Strict containment check used by the cleaner before every deletion.</summary>
    public static bool IsStrictlyInside(string path, string root) => IsUnder(Norm(path), Norm(root));

    private static SafetyVerdict Block(string key) => new(SafetyLevel.Block, Loc.T(key));
    private static SafetyVerdict Warn(string key) => new(SafetyLevel.Warn, Loc.T(key));
}
