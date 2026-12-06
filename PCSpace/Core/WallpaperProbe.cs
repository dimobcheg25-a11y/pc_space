using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PCSpace.Core;

/// <summary>
/// Tells how bright the desktop wallpaper is under a given screen area, so the widget can pick
/// readable text colors when its background is see-through. Works with the usual Windows modes
/// (fill, fit, stretch, center, tile, span) on the primary screen; elsewhere it uses the whole picture.
/// </summary>
public static class WallpaperProbe
{
    private const int Size = 200; // the wallpaper is analysed at a small size: fast and precise enough
    private static string? _key;
    private static byte[]? _pixels;
    private static int _w, _h;

    /// <summary>Average brightness 0..1 under <paramref name="area"/> (in device-independent pixels), or null if unknown.</summary>
    public static double? Brightness(Rect area)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            string path = k?.GetValue("WallPaper") as string ?? "";
            string style = k?.GetValue("WallpaperStyle") as string ?? "10";
            bool tile = (k?.GetValue("TileWallpaper") as string) == "1";
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (!File.Exists(path)) return SolidColorBrightness();
            if (!Load(path)) return null;

            double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
            var screen = new Rect(0, 0, sw, sh);
            if (tile || !screen.IntersectsWith(area)) return Average(0, 0, _w, _h);

            // where the picture is drawn on the screen, in screen units
            double iw = _w, ih = _h, scale;
            Rect drawn;
            switch (style)
            {
                case "2": drawn = screen; break;                                   // stretch
                case "6": scale = Math.Min(sw / iw, sh / ih); drawn = Centered(iw * scale, ih * scale, sw, sh); break; // fit
                case "0": return Average(0, 0, _w, _h);                            // center: size unknown at this scale
                default: scale = Math.Max(sw / iw, sh / ih); drawn = Centered(iw * scale, ih * scale, sw, sh); break;  // fill, span
            }
            area.Intersect(drawn);
            if (area.IsEmpty) return Average(0, 0, _w, _h);
            int x0 = (int)((area.Left - drawn.Left) / drawn.Width * _w), y0 = (int)((area.Top - drawn.Top) / drawn.Height * _h);
            int x1 = (int)Math.Ceiling((area.Right - drawn.Left) / drawn.Width * _w), y1 = (int)Math.Ceiling((area.Bottom - drawn.Top) / drawn.Height * _h);
            return Average(x0, y0, x1, y1);
        }
        catch { return null; }
    }

    private static Rect Centered(double w, double h, double sw, double sh) => new((sw - w) / 2, (sh - h) / 2, w, h);

    private static bool Load(string path)
    {
        var fi = new FileInfo(path);
        string key = path + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
        if (key == _key && _pixels != null) return true;
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;   // don't keep the file locked
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bi.DecodePixelWidth = Size;
        bi.UriSource = new Uri(path);
        bi.EndInit();
        var conv = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
        _w = conv.PixelWidth; _h = conv.PixelHeight;
        _pixels = new byte[_w * _h * 4];
        conv.CopyPixels(_pixels, _w * 4, 0);
        _key = key;
        return true;
    }

    private static double? Average(int x0, int y0, int x1, int y1)
    {
        if (_pixels == null) return null;
        x0 = Math.Clamp(x0, 0, _w - 1); y0 = Math.Clamp(y0, 0, _h - 1);
        x1 = Math.Clamp(x1, x0 + 1, _w); y1 = Math.Clamp(y1, y0 + 1, _h);
        double sum = 0; int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * _w + x) * 4;
                sum += (0.0722 * _pixels[i] + 0.7152 * _pixels[i + 1] + 0.2126 * _pixels[i + 2]) / 255; // B, G, R
                n++;
            }
        return n > 0 ? sum / n : null;
    }

    /// <summary>No picture: Windows shows a solid background color.</summary>
    private static double? SolidColorBrightness()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
        var parts = (k?.GetValue("Background") as string)?.Split(' ');
        if (parts is not { Length: 3 }) return null;
        double r = double.Parse(parts[0]), g = double.Parse(parts[1]), b = double.Parse(parts[2]);
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
    }
}
