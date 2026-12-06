using System.Text.Json;
using Microsoft.Win32;

namespace PCSpace.Core;

public sealed class ScanStat
{
    public long Files { get; set; }
    public long Bytes { get; set; }
    /// <summary>How long the scan of this folder took (only for the folder that was scanned itself).</summary>
    public double Seconds { get; set; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "";

    // Widget
    public bool WidgetEnabled { get; set; } = true;
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public string AppTheme { get; set; } = "system";       // system | graphite | midnight | black | light | sand | sky
    public string WidgetTheme { get; set; } = "dark";      // dark | light | glass
    public string WidgetLayer { get; set; } = "desktop";   // desktop | normal | top
    public double WidgetOpacity { get; set; } = 0.92;
    public double WidgetWidth { get; set; } = 300;
    public bool WidgetCompact { get; set; }
    public bool WidgetShowModel { get; set; }
    public bool WidgetShowHeader { get; set; } = true;
    public bool WidgetLocked { get; set; }
    public int WidgetRefreshSeconds { get; set; } = 30;
    public List<string> WidgetHiddenDrives { get; set; } = new();

    // Scanning / cleaning
    public List<string> ExcludedPaths { get; set; } = new();
    public int CleanMinAgeHours { get; set; } = 24;
    /// <summary>Totals of previous scans (key: folder path) — used to estimate progress of the next scan.</summary>
    public Dictionary<string, ScanStat> LastScans { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Updates
    public bool AutoUpdate { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }

    private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCSpace");
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");
    public static string DataDir => Dir;

    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            Current = new AppSettings();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>Start the desktop widget with Windows (per-user, HKCU Run key).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PCSpaceWidget";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(ValueName) is string;
            }
            catch { return false; }
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) k.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --widget");
            else k.DeleteValue(ValueName, false);
        }
        catch { }
    }
}

/// <summary>"Analyze with PC Space" in the Explorer context menu of folders and drives (per-user).</summary>
public static class ShellIntegration
{
    private static readonly string[] Keys =
    {
        @"Software\Classes\Directory\shell\PCSpace",
        @"Software\Classes\Drive\shell\PCSpace",
    };

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Keys[0] + @"\command");
                return k?.GetValue(null) is string;
            }
            catch { return false; }
        }
    }

    public static void Set(bool enabled, string menuText)
    {
        foreach (var key in Keys)
        {
            try
            {
                if (!enabled) { Registry.CurrentUser.DeleteSubKeyTree(key, false); continue; }
                using var k = Registry.CurrentUser.CreateSubKey(key);
                k.SetValue(null, menuText);
                k.SetValue("Icon", $"\"{Environment.ProcessPath}\",0");
                using var c = Registry.CurrentUser.CreateSubKey(key + @"\command");
                c.SetValue(null, $"\"{Environment.ProcessPath}\" --scan \"%1\"");
            }
            catch { }
        }
    }
}
