using System.Text.RegularExpressions;

namespace PCSpace.Core;

public enum FileCategory { Video, Image, Audio, Archive, DiskImage, Document, Program, Game, Code, Temp, Other }

public sealed record TypeStat(string Ext, FileCategory Category, long Size, long Count);

public static class TreeQueries
{
    private static readonly Dictionary<string, FileCategory> Map = Build();

    private static Dictionary<string, FileCategory> Build()
    {
        var d = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        void Add(FileCategory c, string list) { foreach (var e in list.Split(' ')) d[e] = c; }
        Add(FileCategory.Video, "mp4 mkv avi mov wmv flv webm m4v ts m2ts mts mpg mpeg 3gp vob ogv");
        Add(FileCategory.Image, "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 cr3 nef arw dng orf psd svg ico avif");
        Add(FileCategory.Audio, "mp3 flac wav aac ogg m4a wma opus aiff ape alac mid");
        Add(FileCategory.Archive, "zip rar 7z tar gz tgz bz2 xz zst cab lz lzma");
        Add(FileCategory.DiskImage, "iso img vhd vhdx vmdk vdi qcow2 wim esd dmg");
        Add(FileCategory.Document, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp epub djvu md csv fb2 mobi");
        Add(FileCategory.Program, "exe dll msi msix appx sys bin so jar apk pyd ocx drv mui");
        Add(FileCategory.Game, "pak ucas utoc ress resource assets bundle nvph vpk bsa ba2 forge wad arc big rpf pck upk uasset umap sii cpk xnb");
        Add(FileCategory.Code, "cs js ts tsx jsx py java cpp c h hpp json xml html css scss go rs php rb kt swift sql yml yaml");
        Add(FileCategory.Temp, "log tmp temp bak old dmp etl cache crdownload part");
        return d;
    }

    public static FileCategory CategoryOf(string ext) =>
        ext.Length > 0 && Map.TryGetValue(ext, out var c) ? c : FileCategory.Other;

    private static IEnumerable<FsNode> AllFiles(FsNode root, CancellationToken ct)
    {
        var stack = new Stack<FsNode>();
        stack.Push(root);
        int n = 0;
        while (stack.Count > 0)
        {
            if ((++n & 4095) == 0) ct.ThrowIfCancellationRequested();
            var node = stack.Pop();
            if (!node.IsDir) { yield return node; continue; }
            if (node.Children == null) continue;
            foreach (var c in node.Children) stack.Push(c);
        }
    }

    private static IEnumerable<FsNode> AllNodes(FsNode root, CancellationToken ct)
    {
        var stack = new Stack<FsNode>();
        if (root.Children != null) foreach (var c in root.Children) stack.Push(c);
        int n = 0;
        while (stack.Count > 0)
        {
            if ((++n & 4095) == 0) ct.ThrowIfCancellationRequested();
            var node = stack.Pop();
            yield return node;
            if (node.Children != null) foreach (var c in node.Children) stack.Push(c);
        }
    }

    public static List<FsNode> Largest(FsNode root, int count, DateTime? olderThan, string? ext, CancellationToken ct)
    {
        long cutoff = olderThan?.ToFileTimeUtc() ?? long.MaxValue;
        var heap = new PriorityQueue<FsNode, long>();
        foreach (var f in AllFiles(root, ct))
        {
            if (f.Size <= 0) continue;
            if (olderThan != null && (f.LastWrite <= 0 || f.LastWrite > cutoff)) continue;
            if (ext != null && f.Extension != ext) continue;
            if (heap.Count < count) heap.Enqueue(f, f.Size);
            else if (f.Size > heap.Peek().Size) heap.EnqueueDequeue(f, f.Size);
        }
        var result = new List<FsNode>(heap.Count);
        while (heap.Count > 0) result.Add(heap.Dequeue());
        result.Reverse();
        return result;
    }

    public static List<TypeStat> Types(FsNode root, CancellationToken ct)
    {
        var d = new Dictionary<string, (long size, long count)>();
        foreach (var f in AllFiles(root, ct))
        {
            string e = f.Extension;
            d.TryGetValue(e, out var v);
            d[e] = (v.size + f.Size, v.count + 1);
        }
        return d.Select(kv => new TypeStat(kv.Key, CategoryOf(kv.Key), kv.Value.size, kv.Value.count))
                .OrderByDescending(t => t.Size).ToList();
    }

    public static List<FsNode> Search(FsNode root, string query, long minSize, int kind, int max, CancellationToken ct)
    {
        query = query.Trim();
        Func<string, bool> match;
        if (query.Contains('*') || query.Contains('?'))
        {
            var rx = new Regex("^" + Regex.Escape(query).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            match = rx.IsMatch;
        }
        else
        {
            match = n => n.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        var result = new List<FsNode>();
        foreach (var n in AllNodes(root, ct))
        {
            if (kind == 1 && n.IsDir) continue;
            if (kind == 2 && !n.IsDir) continue;
            if (n.Size < minSize) continue;
            if (query.Length > 0 && !match(n.Name)) continue;
            result.Add(n);
        }
        result.Sort((a, b) => b.Size.CompareTo(a.Size));
        if (result.Count > max) result.RemoveRange(max, result.Count - max);
        return result;
    }
}
