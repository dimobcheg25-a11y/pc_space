using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using PCSpace.Core;
using PCSpace.Localization;
using PCSpace.Windows;

namespace PCSpace.Views;

public partial class CleanupView : UserControl
{
    private readonly List<CleanCategory> _cats = Cleaner.CreateCategories();
    private bool _busy;
    private bool _analyzed;

    public CleanupView()
    {
        InitializeComponent();
        Cats.ItemsSource = _cats;
        AdminHint.Visibility = Cleaner.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        UpdateSummary();
    }

    private TimeSpan MinAge => TimeSpan.FromHours(Math.Max(0, AppSettings.Current.CleanMinAgeHours));

    public void OnShown()
    {
        if (!_analyzed && !_busy) Analyze_Click(this, new RoutedEventArgs());
    }

    public void Relocalize()
    {
        foreach (var c in _cats) c.RefreshTexts();
        UpdateSummary();
        ResultText.Text = "";
    }

    private void Cat_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        var selected = _cats.Where(c => c.IsChecked && c.FoundBytes > 0).ToList();
        long total = selected.Sum(c => c.FoundBytes);
        SummaryText.Text = _analyzed ? Loc.F("CleanSummary", Fmt.Size(total)) : Loc.T("CleanNotAnalyzed");
        CleanBtn.IsEnabled = !_busy && _analyzed && total > 0;
        AnalyzeBtn.IsEnabled = !_busy;
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        _analyzed = false; // the summary line says that sizes are being calculated
        ResultText.Text = "";
        UpdateSummary();
        var age = MinAge;
        // All categories at once: a big Temp folder does not hold up the others
        await Task.WhenAll(_cats.Select(async c =>
        {
            c.Status = Loc.T("Analyzing");
            var (bytes, files, busy) = await Task.Run(() =>
            {
                try { return Cleaner.Analyze(c, age, CancellationToken.None); }
                catch { return (0L, 0L, false); }
            });
            c.FoundBytes = bytes;
            c.FoundFiles = files;
            c.Status = busy ? Loc.T("CleanBrowserOpen") : "";
        }));
        _analyzed = true;
        _busy = false;
        ResultText.Text = Loc.F("CleanMinAgeNote", Loc.F("Hours", AppSettings.Current.CleanMinAgeHours));
        UpdateSummary();
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var selected = _cats.Where(c => c.IsChecked && c.FoundBytes > 0).ToList();
        if (selected.Count == 0) return;
        var owner = Window.GetWindow(this);

        string details = string.Join("\n", selected.Select(c => $"• {c.Title}: {c.FoundText}"));
        bool hasRecycle = selected.Any(c => c.IsRecycleBin);
        bool hasAdvanced = selected.Any(c => c.Advanced);
        string? warning = hasRecycle ? Loc.T("CleanWarnRecycle") : hasAdvanced ? Loc.T("CleanWarnDev") : null;
        if (!ConfirmDialog.Ask(owner, Loc.T("CleanConfirmTitle"),
                Loc.F("CleanConfirmMessage", Fmt.Size(selected.Sum(c => c.FoundBytes))),
                details, warning, requireAck: hasRecycle, confirmText: Loc.T("CleanNow"), kind: DialogKind.Warning))
            return;

        _busy = true;
        UpdateSummary();
        ResultText.Text = Loc.T("Cleaning");
        var hwnd = new WindowInteropHelper(owner).Handle;
        var age = MinAge;
        long freed = 0, deleted = 0, skipped = 0;
        var busyApps = new HashSet<string>();
        foreach (var c in selected)
        {
            c.Status = Loc.T("Cleaning");
            var r = await Task.Run(() =>
            {
                try { return Cleaner.Clean(c, age, hwnd, CancellationToken.None); }
                catch { return new CleanResult(0, 0, 0, new List<string>()); }
            });
            freed += r.Freed; deleted += r.Deleted; skipped += r.Skipped;
            foreach (var a in r.BusyApps) busyApps.Add(a);
            c.Status = r.Skipped > 0 ? Loc.F("CleanSkippedFiles", Fmt.Count(r.Skipped)) : "";
        }
        _busy = false;

        // Re-measure what is left
        foreach (var c in selected)
        {
            var status = c.Status;
            var (bytes, files, busy) = await Task.Run(() => Cleaner.Analyze(c, age, CancellationToken.None));
            c.FoundBytes = bytes; c.FoundFiles = files;
            c.Status = busy ? Loc.T("CleanBrowserOpen") : status;
        }
        UpdateSummary();
        ResultText.Text = Loc.F("CleanResult", Fmt.Size(freed), Fmt.Count(deleted)) +
                          (skipped > 0 ? " " + Loc.F("CleanResultSkipped", Fmt.Count(skipped)) : "") +
                          (busyApps.Count > 0 ? " " + Loc.T("CleanBrowserOpen") : "");
        ConfirmDialog.Info(owner, Loc.T("CleanDoneTitle"), ResultText.Text, DialogKind.Success);
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string t }) return;
        if (t.StartsWith("shell:")) FileActions.OpenFolder(t);
        else if (t == "cleanmgr")
        {
            try { Process.Start(new ProcessStartInfo("cleanmgr.exe") { UseShellExecute = true }); } catch { }
        }
        else FileActions.OpenUri(t);
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--cleanup") { UseShellExecute = true, Verb = "runas" });
            App.Instance.ExitForRestart();
        }
        catch
        {
            // user declined the UAC prompt — nothing to do
        }
    }
}
