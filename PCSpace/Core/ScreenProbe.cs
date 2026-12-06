using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCSpace.Core;

/// <summary>
/// Measures how bright the screen is behind a window: whatever is really there (other windows,
/// the wallpaper, desktop icons), on any monitor. The window hides itself from screen capture for
/// a moment so it doesn't measure its own pixels; it stays visible on the screen all the time.
/// </summary>
public static class ScreenProbe
{
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    private struct RECT { public int L, T, R, B; }

    private const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

    /// <summary>Average brightness 0..1 of the screen behind <paramref name="hwnd"/> (inset by <paramref name="inset"/> px), or null.</summary>
    public static async Task<double?> BrightnessBehindAsync(IntPtr hwnd, int inset)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
        int x = r.L + inset, y = r.T + inset, w = r.R - r.L - 2 * inset, h = r.B - r.T - 2 * inset;
        if (w < 8 || h < 8) return null;

        // Only measure if we can leave ourselves out of the picture; otherwise the result would be our own card
        if (!SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)) return null;
        try
        {
            await Task.Delay(120);   // the change is applied by the compositor on the next frames
            if (!GetWindowDisplayAffinity(hwnd, out var aff) || aff != WDA_EXCLUDEFROMCAPTURE) return null;
            return Capture(x, y, w, h);
        }
        finally { SetWindowDisplayAffinity(hwnd, WDA_NONE); }
    }

    private static double? Capture(int x, int y, int w, int h)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, w, h);
            old = SelectObject(mem, bmp);
            if (!BitBlt(mem, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT)) return null;
            SelectObject(mem, old); old = IntPtr.Zero;
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            var px = new byte[w * h * 4];
            conv.CopyPixels(px, w * 4, 0);
            double sum = 0; int n = 0;
            int step = Math.Max(1, (int)Math.Sqrt(w * h / 4000.0));   // ~4000 samples are plenty
            for (int yy = 0; yy < h; yy += step)
                for (int xx = 0; xx < w; xx += step)
                {
                    int i = (yy * w + xx) * 4;
                    sum += (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / 255;
                    n++;
                }
            return n > 0 ? sum / n : null;
        }
        catch { return null; }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
