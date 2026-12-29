using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using PCSpace.Core;
using PCSpace.Localization;
using PCSpace.Views;

namespace PCSpace.Windows;

public sealed class QuickItem
{
    public required string Key { get; init; }
    public required string Glyph { get; init; }
    public required string Path { get; init; }
    public bool IsFolder { get; init; } = true;
    public string Title => Loc.T(Key);
    public Visibility ScanVisibility => IsFolder ? Visibility.Visible : Visibility.Collapsed;
}

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _drivesTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private string? _lastScanPath;
    private bool _langInit;

    private AppState S => AppState.I;

    public MainWindow()
    {
        InitializeComponent();

        S.ScanStarted += OnScanStarted;
        S.ScanFinished += OnScanFinished;
        S.CurrentChanged += OnCurrentChanged;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        ThemeManager.Changed += OnThemeChanged;

        _progressTimer.Tick += (_, _) => UpdateProgress();
        _drivesTimer.Tick += (_, _) => RefreshDrives();
        _drivesTimer.Start();

        _langInit = true;
        (Loc.Instance.IsUk ? LangUk : LangEn).IsChecked = true;
        _langInit = false;

        AdminBadge.Visibility = Cleaner.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        StateChanged += (_, _) => UpdateMaxState();
        AllowDrop = true;
        Drop += OnDrop;
        PreviewKeyDown += OnKey;

        App.Instance.UpdateStateChanged += OnUpdateState;
        OnUpdateState();
        RefreshDrives();
        RefreshQuick();
        UpdateWidgetSwitch();
        UpdateView();
        UpdateStatus();
    }

    protected override void OnClosed(EventArgs e)
    {
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        App.Instance.UpdateStateChanged -= OnUpdateState;
        _progressTimer.Stop();
        _drivesTimer.Stop();
        ThemeManager.Changed -= OnThemeChanged;
        base.OnClosed(e);
    }

    // ---------- Drives & quick access ----------
    private void OnThemeChanged()
    {
        BuildCrumbs();
        RefreshDrives();
    }

    private async void RefreshDrives()
    {
        var drives = await Task.Run(DriveService.GetDrives);
        var vms = drives.Select(d => new DriveVM(d)).ToList();
        DrivesList.ItemsSource = vms;
        DriveTiles.ItemsSource = vms;
    }

    private void RefreshQuick()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        QuickList.ItemsSource = new List<QuickItem>
        {
            new() { Key = "QDownloads", Glyph = "", Path = System.IO.Path.Combine(profile, "Downloads") },
            new() { Key = "QDesktop", Glyph = "", Path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) },
            new() { Key = "QDocuments", Glyph = "", Path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
            new() { Key = "QVideos", Glyph = "", Path = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) },
            new() { Key = "QTemp", Glyph = "", Path = System.IO.Path.GetTempPath().TrimEnd('\\') },
            new() { Key = "QAppData", Glyph = "", Path = System.IO.Path.Combine(profile, "AppData") },
            new() { Key = "QRecycle", Glyph = "", Path = "shell:RecycleBinFolder", IsFolder = false },
            new() { Key = "QStorage", Glyph = "", Path = "ms-settings:storagesense", IsFolder = false },
            new() { Key = "QApps", Glyph = "", Path = "ms-settings:appsfeatures", IsFolder = false },
        };
    }

    private void Drive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string root }) StartScan(root);
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: QuickItem q }) return;
        if (q.IsFolder) FileActions.OpenFolder(q.Path);
        else if (q.Path.StartsWith("shell:")) FileActions.OpenFolder(q.Path);
        else FileActions.OpenUri(q.Path);
    }

    private void QuickScan_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: QuickItem q } && q.IsFolder) StartScan(q.Path);
    }

    private void ScanFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("ChooseFolder") };
        if (dlg.ShowDialog(this) == true) StartScan(dlg.FolderName);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths && Directory.Exists(paths[0]))
            StartScan(paths[0]);
    }

    // ---------- Scanning ----------
    public void StartScan(string path)
    {
        if (!Directory.Exists(path)) return;
        _lastScanPath = path;
        if (NavCleanup.IsChecked == true || NavSettings.IsChecked == true) NavOverview.IsChecked = true;
        _ = S.ScanAsync(path);
    }

    private void OnScanStarted()
    {
        ErrorText.Text = "";
        ScanTitle.Text = Loc.F("ScanningPath", S.ScanPath ?? "");
        ScanOverlay.Visibility = Visibility.Visible;
        SpinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        ResetEstimate();
        _progressTimer.Start();
        UpdateProgress();
        UpdateView();
    }

    private void OnScanFinished()
    {
        _progressTimer.Stop();
        SpinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        ScanOverlay.Visibility = Visibility.Collapsed;
        if (S.LastError != null) ErrorText.Text = S.LastError;
        Largest.MarkDirty(); Types.MarkDirty(); Search.MarkDirty();
        RefreshDrives();
        UpdateView();
        UpdateStatus();
    }

    private void UpdateProgress()
    {
        var p = S.Progress;
        if (p == null) return;
        ScanPath.Text = p.Current;
        ScanFiles.Text = Fmt.Count(Interlocked.Read(ref p.Files));
        ScanDirs.Text = Fmt.Count(Interlocked.Read(ref p.Dirs));
        ScanBytes.Text = Fmt.Size(Interlocked.Read(ref p.Bytes));
        UpdateEstimate(p);
    }

    // ---------- Progress estimate & time left ----------
    private DateTime _scanStart;
    private double? _etaShown;        // seconds left as last displayed
    private DateTime _etaShownAt;

    private void ResetEstimate()
    {
        _scanStart = DateTime.UtcNow;
        _etaShown = null;
        ScanBar.Value = 0;
        PercentText.Text = "";
        EtaText.Text = "";
        EstimateNote.Text = "";
    }

    private void UpdateEstimate(ScanProgress p)
    {
        var (f, kind, expFiles, expBytes) = S.Estimate();
        var now = DateTime.UtcNow;
        double elapsed = (now - _scanStart).TotalSeconds;

        EstimateNote.Text = kind switch
        {
            AppState.EstimateKind.Previous => Loc.F("EstPrevious", Fmt.Count(Interlocked.Read(ref p.Files)), Fmt.Count(expFiles)),
            AppState.EstimateKind.Drive => Loc.F("EstDrive", Fmt.Size(Interlocked.Read(ref p.Bytes)), Fmt.Size(expBytes)),
            AppState.EstimateKind.Folders => Loc.F("EstFolders", Fmt.Count(Interlocked.Read(ref p.TopDone)), Fmt.Count(Interlocked.Read(ref p.TopTotal))),
            _ => Loc.T("EstUnknown"),
        };
        bool known = kind != AppState.EstimateKind.None;
        ScanBar.Visibility = PercentText.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        if (!known) { EtaText.Text = Loc.F("Elapsed", Fmt.Duration(TimeSpan.FromSeconds(elapsed))); return; }

        ScanBar.Value = f;
        PercentText.Text = Fmt.Percent(f);

        if (kind != AppState.EstimateKind.Previous)
        {
            EtaText.Text = Loc.F("Elapsed", Fmt.Duration(TimeSpan.FromSeconds(elapsed)));
            return;
        }

        // Scanning speed is very uneven (thousands of tiny files fly by, big folders crawl), so the
        // estimate uses the average speed of the whole scan, blended early on with how long the
        // previous scan took, and the shown value counts down smoothly instead of following every swing.
        double? raw = f > 0.005 ? elapsed * (1 - f) / f : null;
        double prev = S.PreviousSeconds;
        if (prev > 0)
        {
            double prior = Math.Max(0, prev - elapsed);
            double w = Math.Clamp(f * 1.5, 0, 1);   // trust the current speed more as the scan goes on
            raw = raw == null ? prior : w * raw.Value + (1 - w) * prior;
        }

        if (raw == null || elapsed < 3)
        {
            EtaText.Text = Loc.T("EtaEstimating");
            return;
        }
        if (_etaShown == null) _etaShown = raw;
        else
        {
            double dt = (now - _etaShownAt).TotalSeconds;
            double countdown = Math.Max(0, _etaShown.Value - dt);
            // move towards the new estimate by ~4% per tick (time constant ≈ 3 s)
            _etaShown = countdown + (raw.Value - countdown) * 0.04;
        }
        _etaShownAt = now;
        EtaText.Text = Loc.F("EtaLeft", Fmt.Remaining(RoundEta(_etaShown.Value)));
    }

    /// <summary>Coarser steps for longer waits: nobody needs "4 min 17 s".</summary>
    private static double RoundEta(double s)
    {
        double step = s >= 600 ? 60 : s >= 120 ? 15 : s >= 30 ? 5 : 1;
        return Math.Max(1, Math.Ceiling(s / step) * step);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => S.Cancel();

    private void Rescan_Click(object sender, RoutedEventArgs e)
    {
        var path = S.Root?.Name ?? _lastScanPath;
        if (path != null) StartScan(path);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => S.Up();

    private void OpenCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (S.Current != null) FileActions.OpenFolder(S.Current.FullPath);
    }

    private void OnCurrentChanged()
    {
        Largest.MarkDirty(); Types.MarkDirty();
        BuildCrumbs();
        UpdateView();
        UpdateStatus();
    }

    private void BuildCrumbs()
    {
        Crumbs.Children.Clear();
        var cur = S.Current;
        UpBtn.IsEnabled = cur?.Parent != null;
        if (cur == null) return;
        var chain = new List<FsNode>();
        for (var n = cur; n != null; n = n.Parent) chain.Insert(0, n);
        int skip = Math.Max(0, chain.Count - 6);
        if (skip > 0) Crumbs.Children.Add(new TextBlock { Text = "…", Foreground = (System.Windows.Media.Brush)FindResource("TextFaint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) });
        for (int i = skip; i < chain.Count; i++)
        {
            var node = chain[i];
            if (i > skip)
                Crumbs.Children.Add(new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 9, Foreground = (System.Windows.Media.Brush)FindResource("TextFaint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) });
            var b = new Button
            {
                Style = (Style)FindResource("GhostBtn"),
                Padding = new Thickness(8, 5, 8, 5),
                Content = new TextBlock { Text = node.Title }, // plain text: a Button would treat "_" as an access key
                ToolTip = node.FullPath,
                FontWeight = i == chain.Count - 1 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (System.Windows.Media.Brush)FindResource(i == chain.Count - 1 ? "Text" : "TextDim"),
                Tag = node,
            };
            b.Click += (_, _) => S.Navigate(node);
            Crumbs.Children.Add(b);
        }
        CrumbScroll.ScrollToRightEnd();
    }

    // ---------- Navigation between sections ----------
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        UpdateView();
    }

    private void UpdateView()
    {
        if (Overview == null) return;
        bool scanView = NavCleanup.IsChecked != true && NavSettings.IsChecked != true;
        bool hasTree = S.Root != null;

        Overview.Visibility = Vis(NavOverview.IsChecked == true);
        Largest.Visibility = Vis(NavLargest.IsChecked == true);
        Types.Visibility = Vis(NavTypes.IsChecked == true);
        Search.Visibility = Vis(NavSearch.IsChecked == true);
        Cleanup.Visibility = Vis(NavCleanup.IsChecked == true);
        SettingsPanel.Visibility = Vis(NavSettings.IsChecked == true);

        EmptyState.Visibility = Vis(scanView && !hasTree && !S.IsScanning);
        ScanOverlay.Visibility = Vis(scanView && S.IsScanning);
        Toolbar.Visibility = Vis(scanView && hasTree && !S.IsScanning);

        if (NavOverview.IsChecked == true) Overview.OnShown();
        if (NavLargest.IsChecked == true) Largest.OnShown();
        if (NavTypes.IsChecked == true) Types.OnShown();
        if (NavSearch.IsChecked == true) Search.OnShown();
        if (NavCleanup.IsChecked == true) Cleanup.OnShown();
        if (NavSettings.IsChecked == true) SettingsPanel.OnShown();
    }

    private static Visibility Vis(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateStatus()
    {
        if (S.Root == null) { StatusText.Text = Loc.T("Ready"); return; }
        long denied = 0;
        CountDenied(S.Root, ref denied, 0);
        StatusText.Text = Loc.F("StatusScanned", Fmt.Count(S.Root.Files), Fmt.Count(S.Root.Dirs), Fmt.Size(S.Root.Size), Fmt.Duration(S.LastDuration))
                          + (denied > 0 ? " " + Loc.F("StatusDenied", Fmt.Count(denied)) : "");
    }

    private static void CountDenied(FsNode n, ref long count, int depth)
    {
        if (n.AccessDenied) count++;
        if (n.Children == null || depth > 64) return;
        foreach (var c in n.Children) if (c.IsDir) CountDenied(c, ref count, depth + 1);
    }

    // ---------- Language / widget ----------
    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (_langInit || sender is not RadioButton { Tag: string lang }) return;
        AppSettings.Current.Language = lang;
        AppSettings.Save();
        Loc.Instance.SetLanguage(lang);
    }

    private void OnLanguageChanged()
    {
        _langInit = true;
        (Loc.Instance.IsUk ? LangUk : LangEn).IsChecked = true;
        _langInit = false;
        RefreshDrives();
        RefreshQuick();
        BuildCrumbs();
        UpdateStatus();
        if (S.IsScanning) ScanTitle.Text = Loc.F("ScanningPath", S.ScanPath ?? "");
        OnUpdateState();
        Overview.Refresh(); Largest.Relocalize(); Types.Relocalize(); Search.Relocalize(); Cleanup.Relocalize(); SettingsPanel.OnShown();
    }

    private void Feedback_Click(object sender, RoutedEventArgs e) => FeedbackDialog.Show(this);

    private void Widget_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.SetWidgetEnabled(!AppSettings.Current.WidgetEnabled);
        UpdateWidgetSwitch();
    }

    public void UpdateWidgetSwitch()
    {
        WidgetSwitch.IsChecked = AppSettings.Current.WidgetEnabled;
        SettingsPanel?.OnShown();
    }

    private void OnUpdateState()
    {
        var u = App.Instance.AvailableUpdate;
        UpdateBanner.Visibility = u != null ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel?.OnUpdateState();
        if (u == null) return;
        UpdateBannerText.Text = Loc.F("UpdateAvailable", u.Version.ToString(3));
        UpdateBannerBtn.IsEnabled = !App.Instance.IsInstallingUpdate;
        UpdateBannerBtn.Content = App.Instance.IsInstallingUpdate ? Loc.T("UpdateDownloading") : Loc.T("UpdateInstall");
    }

    private async void UpdateBanner_Click(object sender, RoutedEventArgs e)
    {
        if (App.Instance.AvailableUpdate is { } u) await App.Instance.InstallUpdateAsync(this, u, askFirst: true);
    }

    public void ShowSettings()
    {
        NavSettings.IsChecked = true;
    }

    public void OpenCleanup()
    {
        NavCleanup.IsChecked = true;
    }

    // ---------- Window chrome ----------
    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaxState()
    {
        bool max = WindowState == WindowState.Maximized;
        RootBorder.Padding = max ? new Thickness(7) : new Thickness(0);
        MaxBtn.Content = max ? "" : "";
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (e.Key == Key.Back || (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) { S.Up(); e.Handled = true; }
        else if (e.Key == Key.F5) { Rescan_Click(this, e); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { NavSearch.IsChecked = true; Search.FocusBox(); e.Handled = true; }
    }
}
