using PCSpace.Localization;

namespace PCSpace.Core;

public static class Fmt
{
    private static readonly string[] UnitsEn = { "B", "KB", "MB", "GB", "TB", "PB" };
    private static readonly string[] UnitsUk = { "Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ" };

    public static string Size(long bytes)
    {
        var units = Loc.Instance.IsUk ? UnitsUk : UnitsEn;
        double v = Math.Max(0, bytes);
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        string fmt = i == 0 ? "0" : v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
        return v.ToString(fmt, Loc.Culture) + " " + units[i];
    }

    public static string Count(long n) => n.ToString("N0", Loc.Culture);

    public static string Percent(double fraction)
    {
        double p = fraction * 100;
        if (p > 0 && p < 0.05) return "<" + 0.1.ToString("0.0", Loc.Culture) + "%";
        return p.ToString(p > 0 && p < 10 ? "0.0" : "0", Loc.Culture) + "%";
    }

    public static string Date(DateTime dt) => dt == DateTime.MinValue ? "—" : dt.ToString("d", Loc.Culture);

    /// <summary>Whole-second duration for "time left": "4 min", "2 min 15 s", "40 s".</summary>
    public static string Remaining(double seconds)
    {
        int s = (int)Math.Round(seconds);
        if (s < 60) return Loc.F("DurSec", s);
        return s % 60 == 0 ? Loc.F("DurMin", s / 60) : Loc.F("DurMinSec", s / 60, s % 60);
    }

    public static string Duration(TimeSpan t) =>
        t.TotalMinutes >= 1
            ? Loc.F("DurMinSec", (int)t.TotalMinutes, t.Seconds)
            : Loc.F("DurSec", t.TotalSeconds.ToString("0.0", Loc.Culture));
}
