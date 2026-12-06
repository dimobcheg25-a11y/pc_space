using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PCSpace.Core;
using PCSpace.Localization;
using PCSpace.Views;

namespace PCSpace.Windows;

public partial class WidgetWindow : Window
{
    private readonly DispatcherTimer _timer = new();
    private IntPtr _hwnd;
    private List<DriveSnapshot> _drives = new();
    private static AppSettings St => AppSettings.Current;

    public WidgetWindow()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
        ThemeManager.Changed += Render;   // drive bars use the app accent
        Closed += (_, _) => ThemeManager.Changed -= Render;
        SourceInitialized += OnSourceInitialized;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        MouseRightButtonUp += (_, e) => { ShowMenu(); e.Handled = true; };
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) App.Instance.ShowMain(); };
        Activated += (_, _) => SendToBottomIfNeeded();
        Deactivated += (_, _) => SendToBottomIfNeeded();
        Closed += (_, _) => { _timer.Stop(); Loc.Instance.LanguageChanged -= OnLanguageChanged; };
        ApplySettings();
        PlaceInitially();
        Refresh();
    }

    private void OnLanguageChanged() => Render();

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        // Hide from Alt+Tab
        long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        ex = (ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        ApplyLayer();
    }

    // ---------- Settings ----------
    public void ApplySettings()
    {
        Width = Math.Clamp(St.WidgetWidth, 200, 600) + 24; // + shadow margin
        Header.Visibility = St.WidgetShowHeader ? Visibility.Visible : Visibility.Collapsed;
        List.ItemTemplate = (DataTemplate)Resources[St.WidgetCompact ? "CompactTpl" : "FullTpl"];
        Card.Padding = St.WidgetCompact ? new Thickness(14, 10, 14, 10) : new Thickness(16, 12, 16, 10);
        Cursor = St.WidgetLocked ? Cursors.Arrow : Cursors.SizeAll;

        double a = Math.Clamp(St.WidgetOpacity, 0.3, 1);
        Color bg, border, text, dim, track;
        switch (St.WidgetTheme)
        {
            case "light":
                bg = Color.FromRgb(0xFB, 0xFB, 0xFD); border = Color.FromArgb(0x1F, 0, 0, 0);
                text = Color.FromRgb(0x11, 0x18, 0x27); dim = Color.FromRgb(0x6B, 0x72, 0x80); track = Color.FromArgb(0x14, 0, 0, 0);
                Shadow.Opacity = 0.18;
                break;
            case "glass":
                bg = Color.FromRgb(0x0B, 0x0D, 0x12); border = Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF);
                text = Color.FromRgb(0xFF, 0xFF, 0xFF); dim = Color.FromRgb(0xC8, 0xCF, 0xDA); track = Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF);
                a *= 0.55;
                Shadow.Opacity = 0.15;
                break;
            default:
                bg = Color.FromRgb(0x16, 0x19, 0x20); border = Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF);
                text = Color.FromRgb(0xF2, 0xF4, 0xF8); dim = Color.FromRgb(0x9A, 0xA3, 0xB2); track = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
                Shadow.Opacity = 0.35;
                break;
        }
        Card.Background = new SolidColorBrush(Color.FromArgb((byte)(a * 255), bg.R, bg.G, bg.B));
        Card.BorderBrush = new SolidColorBrush(border);
        Resources["WText"] = new SolidColorBrush(text);
        Resources["WDim"] = new SolidColorBrush(dim);
        Resources["WTrack"] = new SolidColorBrush(track);

        _timer.Interval = TimeSpan.FromSeconds(Math.Clamp(St.WidgetRefreshSeconds, 5, 3600));
        _timer.Start();
        ApplyLayer();
        Render();
    }

    private void ApplyLayer()
    {
        Topmost = St.WidgetLayer == "top";
        if (_hwnd == IntPtr.Zero) return;
        // "Desktop" layer: owned by the desktop window, so it stays visible on Win+D and sits below normal windows
        IntPtr owner = St.WidgetLayer == "desktop" ? Native.FindWindowW("Progman", null) : IntPtr.Zero;
        Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, owner);
        SendToBottomIfNeeded();
    }

    private void SendToBottomIfNeeded()
    {
        if (_hwnd == IntPtr.Zero || St.WidgetLayer != "desktop") return;
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void PlaceInitially()
    {
        var wa = SystemParameters.WorkArea;
        double left = St.WidgetLeft ?? wa.Right - Width - 12;
        double top = St.WidgetTop ?? wa.Top + 12;
        // Keep it on a visible screen
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        if (left < vl - Width / 2 || left > vl + vw - 60 || top < vt - 20 || top > vt + vh - 60)
        {
            left = wa.Right - Width - 12;
            top = wa.Top + 12;
        }
        Left = left;
        Top = top;
    }

    // ---------- Data ----------
    public async void Refresh()
    {
        try
        {
            _drives = await Task.Run(DriveService.GetDrives);
            Render();
        }
        catch { }
    }

    private void Render()
    {
        var visible = _drives.Where(d => !St.WidgetHiddenDrives.Contains(d.Letter, StringComparer.OrdinalIgnoreCase)).ToList();
        List.ItemsSource = visible.Select(d => new DriveVM(d, St.WidgetTheme != "light")
        {
            ModelVisibility = St.WidgetShowModel && !string.IsNullOrEmpty(d.Model) ? Visibility.Visible : Visibility.Collapsed,
        }).ToList();
        HeaderText.Text = Loc.T("WidgetTitle");
        long free = visible.Sum(d => d.Free), total = visible.Sum(d => d.Total);
        TotalText.Text = total > 0 ? Loc.F("FreeOf", Fmt.Size(free), Fmt.Size(total)) : "";
    }

    // ---------- Interaction ----------
    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1 || St.WidgetLocked) return;
        try { DragMove(); } catch { return; }
        St.WidgetLeft = Left;
        St.WidgetTop = Top;
        AppSettings.Save();
        SendToBottomIfNeeded();
    }

    private void ShowMenu()
    {
        var m = new ContextMenu();
        var iconFont = (FontFamily)Application.Current.Resources["Icons"];

        MenuItem Add(ItemsControl parent, string header, Action? click = null, string? glyph = null, bool? check = null)
        {
            var mi = new MenuItem { Header = header };
            if (glyph != null) mi.Icon = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 13 };
            if (check != null) mi.IsChecked = check.Value;
            if (click != null) mi.Click += (_, _) => click();
            parent.Items.Add(mi);
            return mi;
        }

        void Set(Action change) { change(); AppSettings.Save(); ApplySettings(); App.Instance.MainWin?.UpdateWidgetSwitch(); }

        Add(m, Loc.T("OpenApp"), () => App.Instance.ShowMain(), "");
        Add(m, Loc.T("Refresh"), Refresh, "");
        m.Items.Add(new Separator());

        Add(m, Loc.T("WidgetCompact"), () => Set(() => St.WidgetCompact = !St.WidgetCompact), check: St.WidgetCompact);
        Add(m, Loc.T("WidgetHeader"), () => Set(() => St.WidgetShowHeader = !St.WidgetShowHeader), check: St.WidgetShowHeader);
        Add(m, Loc.T("WidgetLock"), () => Set(() => St.WidgetLocked = !St.WidgetLocked), check: St.WidgetLocked);

        var theme = Add(m, Loc.T("WidgetTheme"));
        foreach (var (key, val) in new[] { ("ThemeDark", "dark"), ("ThemeLight", "light"), ("ThemeGlass", "glass") })
            Add(theme, Loc.T(key), () => Set(() => St.WidgetTheme = val), check: St.WidgetTheme == val);

        var layer = Add(m, Loc.T("WidgetLayer"));
        foreach (var (key, val) in new[] { ("LayerDesktop", "desktop"), ("LayerNormal", "normal"), ("LayerTop", "top") })
            Add(layer, Loc.T(key), () => Set(() => St.WidgetLayer = val), check: St.WidgetLayer == val);

        var drives = Add(m, Loc.T("WidgetDrives"));
        foreach (var d in _drives)
        {
            string letter = d.Letter;
            bool shown = !St.WidgetHiddenDrives.Contains(letter, StringComparer.OrdinalIgnoreCase);
            Add(drives, $"{letter} {(string.IsNullOrWhiteSpace(d.Label) ? Loc.T("LocalDisk") : d.Label)}", () => Set(() =>
            {
                St.WidgetHiddenDrives.RemoveAll(x => x.Equals(letter, StringComparison.OrdinalIgnoreCase));
                if (shown) St.WidgetHiddenDrives.Add(letter);
            }), check: shown);
        }

        m.Items.Add(new Separator());
        Add(m, Loc.T("WidgetSettings"), () => { App.Instance.ShowMain(); App.Instance.MainWin?.ShowSettings(); }, "");
        Add(m, Loc.T("WidgetHide"), () => { App.Instance.SetWidgetEnabled(false); App.Instance.MainWin?.UpdateWidgetSwitch(); }, "");

        m.PlacementTarget = this;
        m.IsOpen = true;
    }
}
