using System.Collections.Concurrent;

namespace PCSpace.Core;

public enum MediaKind { Unknown, Ssd, NvmeSsd, Hdd, Usb, Removable, Network, Optical, Ram, Virtual }

public sealed record DriveSnapshot(string Root, string Label, string Format, long Total, long Free, MediaKind Media, string? Model)
{
    public string Letter => Root.TrimEnd('\\');
    public long Used => Total - Free;
    public double UsedFraction => Total <= 0 ? 0 : (double)Used / Total;
}

public static class DriveService
{
    private static readonly ConcurrentDictionary<string, (MediaKind kind, string? model)> Cache = new();

    public static List<DriveSnapshot> GetDrives()
    {
        var list = new List<DriveSnapshot>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                long total = d.TotalSize;
                if (total <= 0) continue;
                var (kind, model) = Cache.GetOrAdd(d.Name + "|" + total, _ => Detect(d));
                list.Add(new DriveSnapshot(d.Name, d.VolumeLabel ?? "", d.DriveFormat ?? "", total, d.TotalFreeSpace, kind, model));
            }
            catch
            {
                // drive disappeared or is not accessible — just skip it
            }
        }
        return list;
    }

    public static DriveSnapshot? ForPath(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "";
            return GetDrives().FirstOrDefault(d => string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    private static (MediaKind, string?) Detect(DriveInfo d)
    {
        switch (d.DriveType)
        {
            case DriveType.Network: return (MediaKind.Network, null);
            case DriveType.CDRom: return (MediaKind.Optical, null);
            case DriveType.Ram: return (MediaKind.Ram, null);
        }

        char letter = d.Name[0];
        if (!char.IsLetter(letter)) return (MediaKind.Unknown, null);

        int bus; bool? seek; string? model;
        try { (bus, seek, model) = Native.QueryStorage(letter); }
        catch { return (d.DriveType == DriveType.Removable ? MediaKind.Removable : MediaKind.Unknown, null); }

        const int BusUsb = 7, BusVirtual = 14, BusFileBackedVirtual = 15, BusNvme = 17;
        if (bus == BusUsb) return (MediaKind.Usb, model);
        if (bus is BusVirtual or BusFileBackedVirtual) return (MediaKind.Virtual, model);
        if (seek == false) return (bus == BusNvme ? MediaKind.NvmeSsd : MediaKind.Ssd, model);
        if (seek == true) return (MediaKind.Hdd, model);
        if (bus == BusNvme) return (MediaKind.NvmeSsd, model);
        if (d.DriveType == DriveType.Removable) return (MediaKind.Removable, model);
        return (MediaKind.Unknown, model);
    }

    public static bool IsFast(MediaKind k) => k is MediaKind.Ssd or MediaKind.NvmeSsd or MediaKind.Ram;
}
