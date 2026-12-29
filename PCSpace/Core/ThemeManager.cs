using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace PCSpace.Core;

/// <summary>One color scheme of the app window (the widget has its own themes).</summary>
public sealed record AppPalette(string Id, bool Dark, Color Bg, Color Surface, Color Surface2, Color Surface3, Color Border,
    Color Text, Color TextDim, Color TextFaint, Color Accent, Color AccentHover);

/// <summary>
/// Switches the colors of the app at runtime. Every palette brush is an application resource that the
/// XAML reads with DynamicResource, so replacing the resource recolors all open windows at once.
/// </summary>
public static class ThemeManager
{
    public const string SystemId = "system";

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static readonly AppPalette[] Palettes =
    {
        // dark
        new("graphite", true, C("#0E1014"), C("#151820"), C("#1C2029"), C("#262B36"), C("#262B35"),
            C("#E9ECF2"), C("#98A2B3"), C("#7E8799"), C("#8B5CF6"), C("#9D78F8")),
        new("midnight", true, C("#0A0F1C"), C("#10172A"), C("#172036"), C("#1F2A44"), C("#1E2840"),
            C("#E6ECF7"), C("#93A1BC"), C("#7B88A0"), C("#3B82F6"), C("#60A5FA")),
        new("black", true, C("#000000"), C("#0B0B0C"), C("#141416"), C("#1E1E21"), C("#1C1C1F"),
            C("#EDEDEF"), C("#9A9AA2"), C("#7D7D84"), C("#14B8A6"), C("#2DD4BF")),
        // light
        new("light", false, C("#F3F4F7"), C("#FFFFFF"), C("#F1F2F5"), C("#E6E8EE"), C("#E2E5EB"),
            C("#161A22"), C("#5B6474"), C("#686F7D"), C("#7C3AED"), C("#8B5CF6")),
        new("sand", false, C("#F4EFE6"), C("#FFFCF6"), C("#F3EDE2"), C("#E8E0D2"), C("#E4DCCD"),
            C("#2A241D"), C("#6E6457"), C("#736A60"), C("#C2410C"), C("#EA580C")),
        new("sky", false, C("#EDF3F9"), C("#FFFFFF"), C("#EEF3F8"), C("#E0E8F1"), C("#DAE3ED"),
            C("#0F1B2D"), C("#4F6078"), C("#617085"), C("#0284C7"), C("#0EA5E9")),
    };

    public static AppPalette Current { get; private set; } = Palettes[0];
    public static bool IsDark => Current.Dark;
    public static event Action? Changed;

    private static string _selected = SystemId;
    private static bool _listening;

    /// <summary>Applies a palette id from settings ("system" follows the Windows app mode).</summary>
    public static void Apply(string? id)
    {
        _selected = string.IsNullOrEmpty(id) ? SystemId : id;
        if (_selected == SystemId && !_listening)
        {
            SystemEvents.UserPreferenceChanged += OnSystemChanged;
            _listening = true;
        }
        var p = Resolve(_selected);
        if (p == Current && Application.Current.Resources.Contains("Bg")) return;
        Current = p;
        Write(p);
        Changed?.Invoke();
    }

    public static AppPalette Resolve(string id) =>
        id == SystemId ? (WindowsUsesLightApps() ? Palettes[3] : Palettes[0])
                       : Palettes.FirstOrDefault(p => p.Id == id) ?? Palettes[0];

    private static void OnSystemChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_selected != SystemId || e.Category != UserPreferenceCategory.General) return;
        Application.Current?.Dispatcher.BeginInvoke(() => Apply(SystemId));
    }

    public static bool WindowsUsesLightApps()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    private static Color Mix(Color a, Color b, double f) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));
    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    /// <summary>All brush resources of a palette, including the derived ones.</summary>
    public static Dictionary<string, Color> ColorsOf(AppPalette p)
    {
        bool d = p.Dark;
        var warn = d ? C("#F59E0B") : C("#D97706");
        var danger = d ? C("#F43F5E") : C("#E11D48");
        return new()
        {
            ["Bg"] = p.Bg, ["Surface"] = p.Surface, ["Surface2"] = p.Surface2, ["Surface3"] = p.Surface3,
            ["BorderBrush"] = p.Border, ["Text"] = p.Text, ["TextDim"] = p.TextDim, ["TextFaint"] = p.TextFaint,
            ["Accent"] = p.Accent, ["AccentHover"] = p.AccentHover, ["AccentSoft"] = Alpha(p.Accent, d ? (byte)0x26 : (byte)0x1F),
            ["OnAccent"] = p.Id == "black" ? p.Bg : Colors.White, // white is unreadable on the teal accent
            ["Teal"] = d ? C("#2DD4BF") : C("#0D9488"),
            ["Warn"] = warn, ["WarnSoft"] = Alpha(warn, d ? (byte)0x1F : (byte)0x1A), ["WarnText"] = d ? C("#FCD34D") : C("#92400E"),
            ["Danger"] = danger, ["DangerSoft"] = Alpha(danger, d ? (byte)0x1F : (byte)0x14), ["DangerStrong"] = d ? C("#E11D48") : C("#BE123C"),
            ["Hover"] = d ? C("#1AFFFFFF") : C("#0F000000"),
            ["PopupBorder"] = Mix(p.Surface3, p.Text, d ? 0.08 : 0.06),
            ["InputBorder"] = Mix(p.Surface3, p.Text, d ? 0.12 : 0.10),
            ["Control"] = Mix(p.Surface3, p.Text, d ? 0.25 : 0.35),
            ["Thumb"] = Mix(p.Surface3, p.Text, d ? 0.08 : 0.15),
            ["ThumbHover"] = Mix(p.Surface3, p.Text, d ? 0.25 : 0.30),
            ["ThumbPress"] = Mix(p.Surface3, p.Text, d ? 0.35 : 0.42),
        };
    }

    private static void Write(AppPalette p)
    {
        var res = Application.Current.Resources;
        foreach (var (key, color) in ColorsOf(p))
        {
            var b = new SolidColorBrush(color);
            b.Freeze();
            res[key] = b;
        }
    }

    public static Brush Brush(string key) =>
        Application.Current.Resources[key] as Brush ?? Brushes.Gray;
}
