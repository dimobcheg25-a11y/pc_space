using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using PCSpace.Core;
using PCSpace.Localization;
using PCSpace.Windows;

namespace PCSpace;

public partial class App : Application
{
    public static App Instance => (App)Current;

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    public MainWindow? MainWin { get; private set; }
    public WidgetWindow? Widget { get; private set; }

    // Dev builds (bin\...) run beside the installed copy instead of handing over to it
    private static string InstanceKey => "PCSpace." + Environment.UserName + (Updater.IsDevBuild ? ".Dev" : "");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        bool widgetOnly = e.Args.Contains("--widget");
        bool openCleanup = e.Args.Contains("--cleanup");
        bool updated = e.Args.Contains("--updated");
        int si = Array.IndexOf(e.Args, "--scan");
        string? scanPath = si >= 0 && si + 1 < e.Args.Length ? Scanner.Normalize(e.Args[si + 1]) : null;

        _mutex = new Mutex(true, InstanceKey + ".Mutex", out bool created);
        if (!created && (openCleanup || updated))
        {
            // Restarted (as administrator or after an update): wait for the previous instance to exit
            try { created = _mutex.WaitOne(TimeSpan.FromSeconds(8)); }
            catch (AbandonedMutexException) { created = true; }
        }
        if (!created)
        {
            // Already running: hand over the folder to scan (if any) and ask that instance to show its window
            if (scanPath != null)
            {
                try { Directory.CreateDirectory(AppSettings.DataDir); File.WriteAllText(PendingScanFile, scanPath); } catch { }
            }
            try { EventWaitHandle.OpenExisting(InstanceKey + ".Show").Set(); } catch { }
            _mutex = null;
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceKey + ".Show");
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(OnShowRequested);
        }) { IsBackground = true };
        listener.Start();
        if (scanPath != null) widgetOnly = false;

        AppSettings.Load();
        ThemeManager.Apply(AppSettings.Current.AppTheme);
        string lang = AppSettings.Current.Language;
        if (lang != "uk" && lang != "en")
            lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "uk" or "ru" or "be" ? "uk" : "en";
        Loc.Instance.SetLanguage(lang);

        Updater.CleanupLeftovers();
        StartUpdateChecks();

        if (AppSettings.Current.WidgetEnabled) ShowWidget();
        if (!widgetOnly)
        {
            ShowMain();
            if (openCleanup) MainWin?.Dispatcher.BeginInvoke(() => MainWin?.OpenCleanup());
            if (scanPath != null) MainWin?.Dispatcher.BeginInvoke(() => MainWin?.StartScan(scanPath));
        }
        else if (Widget == null) Shutdown();
    }

    // ---------- Updates ----------
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    public UpdateInfo? AvailableUpdate { get; private set; }
    public event Action? UpdateStateChanged;
    public bool IsInstallingUpdate { get; private set; }

    private void StartUpdateChecks()
    {
        _updateTimer.Tick += (_, _) => _ = AutoCheckAsync();
        _updateTimer.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        first.Tick += (_, _) => { first.Stop(); _ = AutoCheckAsync(); };
        first.Start();
    }

    private async Task AutoCheckAsync()
    {
        if (!AppSettings.Current.AutoUpdate || Updater.Repo == null || Updater.IsDevBuild || IsInstallingUpdate) return;
        try
        {
            await CheckForUpdateAsync();
            // Nobody is looking at the main window: update quietly, the widget comes back by itself
            if (AvailableUpdate != null && MainWin == null) await InstallUpdateAsync(null, AvailableUpdate, askFirst: false);
        }
        catch { /* offline or GitHub unavailable: try again later */ }
    }

    /// <summary>Asks GitHub for a newer release. Throws on network errors.</summary>
    public async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        var info = await Updater.CheckAsync();
        AppSettings.Current.LastUpdateCheck = DateTime.Now;
        AppSettings.Save();
        AvailableUpdate = info;
        UpdateStateChanged?.Invoke();
        return info;
    }

    public async Task<bool> InstallUpdateAsync(Window? owner, UpdateInfo info, bool askFirst, IProgress<double>? progress = null)
    {
        if (IsInstallingUpdate) return false;
        if (askFirst)
        {
            string notes = info.Notes.Length > 1200 ? info.Notes[..1200] + "…" : info.Notes;
            if (!ConfirmDialog.Ask(owner, Loc.F("UpdateConfirmTitle", info.Version.ToString(3)),
                    Loc.T("UpdateConfirmMessage"), string.IsNullOrWhiteSpace(notes) ? null : notes,
                    confirmText: Loc.T("UpdateInstall"), kind: DialogKind.Info))
                return false;
        }
        IsInstallingUpdate = true;
        UpdateStateChanged?.Invoke();
        try
        {
            string file = await Updater.DownloadAsync(info, progress);
            Updater.InstallAndRestart(file, widgetOnly: MainWin == null);
            return true;
        }
        catch (Exception ex)
        {
            IsInstallingUpdate = false;
            UpdateStateChanged?.Invoke();
            if (askFirst)
                ConfirmDialog.Info(owner, Loc.T("UpdateFailedTitle"),
                    ex is UnauthorizedAccessException ? Loc.T("UpdateNoWriteAccess") : ex.Message, DialogKind.Warning);
            return false;
        }
    }

    private static string PendingScanFile => Path.Combine(AppSettings.DataDir, "pending-scan.txt");

    private void OnShowRequested()
    {
        ShowMain();
        try
        {
            if (!File.Exists(PendingScanFile)) return;
            string path = File.ReadAllText(PendingScanFile).Trim();
            File.Delete(PendingScanFile);
            if (path.Length > 0) MainWin?.StartScan(path);
        }
        catch { }
    }

    public void ShowMain()
    {
        if (MainWin == null)
        {
            MainWin = new MainWindow();
            MainWin.Closed += (_, _) =>
            {
                MainWin = null;
                AppState.I.Clear();
                GC.Collect();
                ExitIfIdle();
            };
            MainWin.Show();
        }
        else
        {
            if (MainWin.WindowState == WindowState.Minimized) MainWin.WindowState = WindowState.Normal;
            MainWin.Activate();
        }
    }

    public void ShowWidget()
    {
        if (Widget != null) return;
        Widget = new WidgetWindow();
        Widget.Closed += (_, _) => { Widget = null; ExitIfIdle(); };
        Widget.Show();
    }

    public void SetWidgetEnabled(bool enabled)
    {
        AppSettings.Current.WidgetEnabled = enabled;
        AppSettings.Save();
        if (enabled) ShowWidget();
        else Widget?.Close();
    }

    private void ExitIfIdle()
    {
        if (MainWin == null && Widget == null) Shutdown();
    }

    public void ExitForRestart()
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        _mutex = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(Path.Combine(AppSettings.DataDir, "error.log"), $"[{DateTime.Now:s}] {e.Exception}\n\n");
        }
        catch { }
        ConfirmDialog.Info(MainWin, Loc.T("ErrorTitle"), e.Exception.Message, DialogKind.Warning);
        e.Handled = true;
    }
}
