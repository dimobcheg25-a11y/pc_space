namespace PCSpace.Core;

/// <summary>One file or folder of a scanned tree. Only metadata is stored — file contents are never read.</summary>
public sealed class FsNode
{
    public string Name = "";
    public FsNode? Parent;
    public FsNode[]? Children;   // sorted by size, descending
    public long Size;            // bytes (cloud-only placeholders count as 0)
    public long Files;           // files inside (recursive); 1 for a file
    public long Dirs;            // folders inside (recursive)
    public long LastWrite;       // FILETIME (UTC)
    public bool IsDir;
    public bool IsLink;          // junction / symlink: not followed
    public bool IsCloud;         // OneDrive online-only file etc.
    public bool IsHardLinkCopy;  // another name of a file already counted elsewhere (hard link): its bytes count once
    public bool Excluded;        // skipped by user settings
    public bool AccessDenied;    // could not be listed

    public string FullPath
    {
        get
        {
            if (Parent == null) return Name;
            var parts = new Stack<string>();
            for (var n = this; n != null; n = n.Parent) parts.Push(n.Name);
            string path = parts.Pop();
            while (parts.Count > 0) path = Path.Join(path, parts.Pop());
            return path;
        }
    }

    /// <summary>Short name for headings: the scanned folder itself is stored with its full path.</summary>
    public string Title
    {
        get
        {
            if (Parent != null) return Name;
            string p = Name.TrimEnd('\\'), last = Path.GetFileName(p);
            return last.Length > 0 ? last : p;
        }
    }

    public string Extension
    {
        get
        {
            if (IsDir) return "";
            int i = Name.LastIndexOf('.');
            return i <= 0 || i == Name.Length - 1 ? "" : Name[(i + 1)..].ToLowerInvariant();
        }
    }

    public DateTime LastWriteTime => LastWrite <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(LastWrite).ToLocalTime();

    public bool IsAncestorOf(FsNode other)
    {
        for (var n = other.Parent; n != null; n = n.Parent)
            if (n == this) return true;
        return false;
    }

    /// <summary>Removes this node from the tree and updates totals of all ancestors.</summary>
    public void Detach()
    {
        var p = Parent;
        if (p?.Children == null) return;
        p.Children = p.Children.Where(c => c != this).ToArray();
        long files = IsDir ? Files : 1;
        long dirs = IsDir ? 1 + Dirs : 0;
        for (var a = p; a != null; a = a.Parent)
        {
            a.Size -= Size;
            a.Files -= files;
            a.Dirs -= dirs;
            if (a.Parent?.Children is { } siblings)
                Array.Sort(siblings, (x, y) => y.Size.CompareTo(x.Size));
        }
        Parent = null;
    }
}
