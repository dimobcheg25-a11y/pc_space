using System.Windows;
using System.Windows.Media;
using PCSpace.Controls;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public static class UiColors
{
    public static SolidColorBrush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Normal drive fill follows the accent of the app theme.</summary>
    public static SolidColorBrush Ok => B(ThemeManager.Current.Accent);
    public static readonly SolidColorBrush Mid = B("#F59E0B");
    public static readonly SolidColorBrush High = B("#F43F5E");

    public static SolidColorBrush ForUsage(double f) => f >= 0.9 ? High : f >= 0.75 ? Mid : Ok;

    public static (string text, SolidColorBrush fg, SolidColorBrush bg) Media(MediaKind k, bool darkBackground)
    {
        (string key, string hex) = k switch
        {
            MediaKind.NvmeSsd => ("MediaNvme", "#A78BFA"),
            MediaKind.Ssd => ("MediaSsd", "#2DD4BF"),
            MediaKind.Hdd => ("MediaHdd", "#F59E0B"),
            MediaKind.Usb => ("MediaUsb", "#60A5FA"),
            MediaKind.Removable => ("MediaRemovable", "#60A5FA"),
            MediaKind.Network => ("MediaNetwork", "#94A3B8"),
            MediaKind.Optical => ("MediaOptical", "#94A3B8"),
            MediaKind.Ram => ("MediaRam", "#F472B6"),
            MediaKind.Virtual => ("MediaVirtual", "#94A3B8"),
            _ => ("MediaUnknown", "#94A3B8"),
        };
        var c = (Color)ColorConverter.ConvertFromString(hex);
        // pastel badge text is hard to read on light backgrounds: use a darker shade there
        if (!darkBackground) c = Color.FromRgb((byte)(c.R * 0.62), (byte)(c.G * 0.62), (byte)(c.B * 0.62));
        return (Loc.T(key), B(c), B(Color.FromArgb(0x24, c.R, c.G, c.B)));
    }

    public static string Glyph(MediaKind k) => k switch
    {
        MediaKind.Usb or MediaKind.Removable => "",
        MediaKind.Network => "",
        MediaKind.Optical => "",
        _ => "",
    };
}

public sealed class DriveVM
{
    public DriveVM(DriveSnapshot d) : this(d, ThemeManager.IsDark) { }

    public DriveVM(DriveSnapshot d, bool darkBackground)
    {
        Drive = d;
        var (text, fg, bg) = UiColors.Media(d.Media, darkBackground);
        MediaText = text; MediaBrush = fg; MediaBg = bg;
        BarBrush = UiColors.ForUsage(d.UsedFraction);
    }

    public DriveSnapshot Drive { get; }
    public string Root => Drive.Root;
    public string Letter => Drive.Letter;
    public string LetterOnly => Drive.Letter.TrimEnd(':');
    public string Title => string.IsNullOrWhiteSpace(Drive.Label) ? Loc.T("LocalDisk") : Drive.Label;
    public string FullTitle => $"{Title} ({Drive.Letter})";
    public string MediaText { get; }
    public Brush MediaBrush { get; }
    public Brush MediaBg { get; }
    public Brush BarBrush { get; }
    public string Glyph => UiColors.Glyph(Drive.Media);
    public double UsedFraction => Drive.UsedFraction;
    public string PercentText => Fmt.Percent(Drive.UsedFraction);
    public string FreeText => Loc.F("FreeOf", Fmt.Size(Drive.Free), Fmt.Size(Drive.Total));
    public string UsedText => Loc.F("UsedOf", Fmt.Size(Drive.Used), Fmt.Size(Drive.Total));
    public string Model => Drive.Model ?? "";
    public string Tooltip => $"{FullTitle}\n{MediaText} · {Drive.Format}{(Drive.Model != null ? "\n" + Drive.Model : "")}\n{UsedText}";
    public Visibility ModelVisibility { get; set; } = Visibility.Collapsed;
}

/// <summary>A row in the lists of files and folders.</summary>
public sealed class NodeVM
{
    public NodeVM(FsNode node, long parentSize, Brush? color = null, bool showPath = false)
    {
        Node = node;
        Fraction = parentSize > 0 ? (double)node.Size / parentSize : 0;
        Color = color ?? (node.IsDir ? FolderBrush : FileBrush);
        ShowPath = showPath;
    }

    public static readonly Brush FolderBrush = UiColors.B("#F5B94A");
    public static readonly Brush FileBrush = UiColors.B("#98A2B3");

    public FsNode Node { get; }
    public string Name => Node.Name;
    public bool ShowPath { get; }
    public string Path => ShowPath ? (Node.Parent?.FullPath ?? "") : "";
    public Visibility PathVisibility => ShowPath ? Visibility.Visible : Visibility.Collapsed;
    public string SizeText => Fmt.Size(Node.Size);
    public double Fraction { get; }
    public string PercentText => Fmt.Percent(Fraction);
    public Brush Color { get; }
    public string DateText => Fmt.Date(Node.LastWriteTime);
    public string Glyph => Node.IsLink ? "" : Node.IsDir ? "" : Node.IsCloud ? "" : "";
    public string Note =>
        Node.IsLink ? Loc.T("NoteLink") :
        Node.Excluded ? Loc.T("NoteExcluded") :
        Node.AccessDenied ? Loc.T("NoteDenied") :
        Node.IsCloud ? Loc.T("NoteCloud") : "";
    public Visibility OpenArrowVisibility => Node.IsDir && Node.Children is { Length: > 0 } ? Visibility.Visible : Visibility.Hidden;
    public Visibility NoteVisibility => Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}

public static class CategoryInfo
{
    public static Color Color(FileCategory c) => c switch
    {
        FileCategory.Video => Sunburst.Palette[4],
        FileCategory.Image => Sunburst.Palette[1],
        FileCategory.Audio => Sunburst.Palette[6],
        FileCategory.Archive => Sunburst.Palette[2],
        FileCategory.DiskImage => Sunburst.Palette[9],
        FileCategory.Document => Sunburst.Palette[3],
        FileCategory.Program => Sunburst.Palette[0],
        FileCategory.Game => System.Windows.Media.Color.FromRgb(0x84, 0xCC, 0x16),
        FileCategory.Code => Sunburst.Palette[5],
        FileCategory.Temp => Sunburst.Palette[8],
        _ => System.Windows.Media.Color.FromRgb(0x6B, 0x72, 0x80),
    };

    public static string Name(FileCategory c) => Loc.T("Cat" + c);
}
