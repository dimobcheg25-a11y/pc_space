using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PCSpace.Localization;
using PCSpace.Windows;

namespace PCSpace.Core;

public static class FileActions
{
    public static void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    public static void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    public static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    /// <summary>Opens a folder in Explorer or a document with its app. Programs/scripts are never launched.</summary>
    public static void Open(FsNode node)
    {
        string path = node.FullPath;
        if (node.IsDir) { OpenFolder(path); return; }
        if (SafetyGuard.IsExecutable(path)) { Reveal(path); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { Reveal(path); }
    }

    public static void CopyPath(string path)
    {
        try { Clipboard.SetText(path); } catch { }
    }

    public static void Properties(Window? owner, string path)
    {
        var hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
        Native.ShowProperties(hwnd, path);
    }

    /// <summary>Moves an item to the Recycle Bin after safety checks and a confirmation dialog.</summary>
    public static bool Recycle(Window? owner, FsNode node)
    {
        string path = node.FullPath;
        if (node.Parent == null)
        {
            ConfirmDialog.Info(owner, Loc.T("DelBlockedTitle"), Loc.T("SafeScanRoot"), DialogKind.Block);
            return false;
        }

        var verdict = SafetyGuard.Check(path);
        if (verdict.Level == SafetyLevel.Block)
        {
            ConfirmDialog.Info(owner, Loc.T("DelBlockedTitle"), verdict.Reason + "\n\n" + path, DialogKind.Block);
            return false;
        }

        string details = path + "\n" + Fmt.Size(node.Size) +
                         (node.IsDir ? " · " + Loc.F("FilesCount", Fmt.Count(node.Files)) : "");
        bool ok = ConfirmDialog.Ask(owner,
            Loc.T("DelTitle"),
            Loc.F("DelMessage", node.Name),
            details,
            verdict.Level == SafetyLevel.Warn ? verdict.Reason : null,
            requireAck: verdict.Level == SafetyLevel.Warn,
            confirmText: Loc.T("DelConfirm"),
            kind: DialogKind.Danger);
        if (!ok) return false;

        var hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
        Native.MoveToRecycleBin(hwnd, path, out _);

        bool stillThere = node.IsDir ? Directory.Exists(path) : File.Exists(path);
        if (stillThere)
        {
            ConfirmDialog.Info(owner, Loc.T("DelFailedTitle"), Loc.T("DelFailed") + "\n\n" + path, DialogKind.Warning);
            return false;
        }

        node.Detach();
        AppState.I.NotifyRemoved(node);
        return true;
    }

    public static ContextMenu BuildMenu(FsNode node, Window? owner)
    {
        var m = new ContextMenu();
        string path = node.FullPath;

        MenuItem Item(string key, string glyph, Action a, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = Loc.T(key),
                Icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 13 },
                IsEnabled = enabled,
            };
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
            return mi;
        }

        if (node.IsDir && node.Children is { Length: > 0 } && AppState.I.Root != null)
            Item("MenuDrill", "", () => AppState.I.Navigate(node));
        if (node.IsDir) Item("MenuOpenFolder", "", () => OpenFolder(path));
        else if (!SafetyGuard.IsExecutable(path)) Item("MenuOpenFile", "", () => Open(node));
        Item("MenuReveal", "", () => Reveal(path));
        Item("MenuCopyPath", "", () => CopyPath(path));
        Item("MenuProperties", "", () => Properties(owner, path));
        m.Items.Add(new Separator());
        var verdict = SafetyGuard.Check(path);
        var del = Item(verdict.Level == SafetyLevel.Block ? "MenuRecycleBlocked" : "MenuRecycle", "",
            () => Recycle(owner, node), node.Parent != null);
        if (verdict.Level == SafetyLevel.Block) del.ToolTip = verdict.Reason;
        return m;
    }
}
