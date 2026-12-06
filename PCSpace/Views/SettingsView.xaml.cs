using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public partial class SettingsView : UserControl
{
    public sealed record DriveCheck(string Letter, string Label, bool Visible);

    private bool _loading = true; // stays true until the first OnShown() filled the controls
    private static AppSettings St => AppSettings.Current;

    public SettingsView()
    {
        InitializeComponent();
        VersionText.Text = "PC Space " + (typeof(SettingsView).Assembly.GetName().Version?.ToString(3) ?? "");
    }

    public async void OnShown()
    {
        _loading = true;
        (Loc.Instance.IsUk ? LUk : LEn).IsChecked = true;
        WEnabled.IsChecked = St.WidgetEnabled;
        WAutostart.IsChecked = Autostart.IsEnabled;
        ShellMenu.IsChecked = ShellIntegration.IsEnabled;
        (St.WidgetTheme switch { "light" => ThLight, "glass" => ThGlass, _ => ThDark }).IsChecked = true;
        (St.WidgetLayer switch { "top" => LyTop, "normal" => LyNormal, _ => LyDesktop }).IsChecked = true;
        WCompact.IsChecked = St.WidgetCompact;
        WHeader.IsChecked = St.WidgetShowHeader;
        WModel.IsChecked = St.WidgetShowModel;
        WLocked.IsChecked = St.WidgetLocked;
        WOpacity.Value = St.WidgetOpacity;
        WWidth.Value = St.WidgetWidth;
        UpdateSliderTexts();
        foreach (var (rb, s) in new[] { (R10, 10), (R30, 30), (R60, 60), (R300, 300) })
        {
            rb.Content = s >= 60 ? Loc.F("Minutes", s / 60) : Loc.F("Seconds", s);
            rb.IsChecked = St.WidgetRefreshSeconds == s;
        }
        foreach (var (rb, h) in new[] { (A2, 2), (A24, 24), (A72, 72), (A168, 168) })
        {
            rb.Content = h >= 48 ? Loc.F("Days", h / 24) : Loc.F("Hours", h);
            rb.IsChecked = St.CleanMinAgeHours == h;
        }
        Excluded.Text = string.Join(Environment.NewLine, St.ExcludedPaths);
        UpdAuto.IsChecked = St.AutoUpdate;
        OnUpdateState();
        SavedText.Text = "";
        _loading = false;

        var drives = await Task.Run(DriveService.GetDrives);
        DriveChecks.ItemsSource = drives.Select(d => new DriveCheck(d.Letter,
            $"{d.Letter} {(string.IsNullOrWhiteSpace(d.Label) ? Loc.T("LocalDisk") : d.Label)}",
            !St.WidgetHiddenDrives.Contains(d.Letter, StringComparer.OrdinalIgnoreCase))).ToList();
    }

    private static void SaveAndApply()
    {
        AppSettings.Save();
        App.Instance.Widget?.ApplySettings();
    }

    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string lang }) return;
        St.Language = lang;
        AppSettings.Save();
        Loc.Instance.SetLanguage(lang);
        if (ShellIntegration.IsEnabled) ShellIntegration.Set(true, Loc.T("ShellMenuText"));
    }

    private void ShellMenu_Click(object sender, RoutedEventArgs e) =>
        ShellIntegration.Set(ShellMenu.IsChecked == true, Loc.T("ShellMenuText"));

    private void WEnabled_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.SetWidgetEnabled(WEnabled.IsChecked == true);
        App.Instance.MainWin?.UpdateWidgetSwitch();
    }

    private void WAutostart_Click(object sender, RoutedEventArgs e) => Autostart.Set(WAutostart.IsChecked == true);

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string t }) return;
        St.WidgetTheme = t;
        SaveAndApply();
    }

    private void Layer_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string t }) return;
        St.WidgetLayer = t;
        SaveAndApply();
    }

    private void WOption_Click(object sender, RoutedEventArgs e)
    {
        St.WidgetCompact = WCompact.IsChecked == true;
        St.WidgetShowHeader = WHeader.IsChecked == true;
        St.WidgetShowModel = WModel.IsChecked == true;
        St.WidgetLocked = WLocked.IsChecked == true;
        SaveAndApply();
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText == null || WidthText == null) return;
        UpdateSliderTexts();
        if (_loading) return;
        St.WidgetOpacity = Math.Round(WOpacity.Value, 2);
        St.WidgetWidth = Math.Round(WWidth.Value);
        SaveAndApply();
    }

    private void UpdateSliderTexts()
    {
        OpacityText.Text = Fmt.Percent(WOpacity.Value);
        WidthText.Text = Math.Round(WWidth.Value).ToString(Loc.Culture);
    }

    private void Refresh_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string t }) return;
        St.WidgetRefreshSeconds = int.Parse(t);
        SaveAndApply();
    }

    private void Age_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string t }) return;
        St.CleanMinAgeHours = int.Parse(t);
        AppSettings.Save();
    }

    private void DriveCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string letter } cb) return;
        St.WidgetHiddenDrives.RemoveAll(d => d.Equals(letter, StringComparison.OrdinalIgnoreCase));
        if (cb.IsChecked != true) St.WidgetHiddenDrives.Add(letter);
        SaveAndApply();
    }

    // ---------- Updates ----------
    private string? _updMessage;

    public void OnUpdateState()
    {
        UpdVersion.Text = Loc.F("UpdateCurrent", Updater.Current.ToString(3)) +
                          (St.LastUpdateCheck is { } t ? " · " + Loc.F("UpdateLastCheck", t.ToString("g", Loc.Culture)) : "");
        var u = App.Instance.AvailableUpdate;
        bool configured = Updater.Repo != null;
        UpdAuto.IsEnabled = UpdCheckBtn.IsEnabled = configured && !App.Instance.IsInstallingUpdate;
        UpdInstallBtn.Visibility = UpdNotesBtn.Visibility = u != null ? Visibility.Visible : Visibility.Collapsed;
        if (u != null)
        {
            UpdInstallBtn.Content = App.Instance.IsInstallingUpdate ? Loc.T("UpdateDownloading") : Loc.F("UpdateInstallVersion", u.Version.ToString(3));
            UpdInstallBtn.IsEnabled = !App.Instance.IsInstallingUpdate;
        }
        bool writable = !configured || Updater.IsDevBuild || Updater.CanReplaceSelf();
        UpdFolderWarn.Visibility = writable ? Visibility.Collapsed : Visibility.Visible;
        if (!writable) UpdFolderWarnText.Text = Loc.F("UpdateFolderBlocked", Updater.ExeDir);
        UpdStatus.Text = !configured ? Loc.T("UpdateNotConfigured")
            : _updMessage ?? (u != null ? Loc.F("UpdateAvailable", u.Version.ToString(3)) : "");
    }

    private void UpdAuto_Click(object sender, RoutedEventArgs e)
    {
        St.AutoUpdate = UpdAuto.IsChecked == true;
        AppSettings.Save();
    }

    private async void UpdCheck_Click(object sender, RoutedEventArgs e)
    {
        _updMessage = Loc.T("UpdateChecking");
        OnUpdateState();
        try
        {
            var u = await App.Instance.CheckForUpdateAsync();
            _updMessage = u == null ? Loc.T("UpdateUpToDate") : null;
        }
        catch (Exception ex) { _updMessage = Loc.F("UpdateCheckFailed", ex.Message); }
        OnUpdateState();
    }

    private async void UpdInstall_Click(object sender, RoutedEventArgs e)
    {
        if (App.Instance.AvailableUpdate is not { } u) return;
        var progress = new Progress<double>(f => { _updMessage = Loc.F("UpdateProgress", Fmt.Percent(f)); UpdStatus.Text = _updMessage; });
        await App.Instance.InstallUpdateAsync(Window.GetWindow(this), u, askFirst: true, progress);
        _updMessage = null;
        OnUpdateState();
    }

    private void UpdNotes_Click(object sender, RoutedEventArgs e)
    {
        if (App.Instance.AvailableUpdate is { PageUrl.Length: > 0 } u) FileActions.OpenUri(u.PageUrl);
    }

    private void SaveExcluded_Click(object sender, RoutedEventArgs e)
    {
        St.ExcludedPaths = Excluded.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Scanner.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        AppSettings.Save();
        Excluded.Text = string.Join(Environment.NewLine, St.ExcludedPaths);
        SavedText.Text = Loc.T("Saved");
    }

    private void AddExcluded_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("ChooseFolder") };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        Excluded.Text = (Excluded.Text.TrimEnd() + Environment.NewLine + dlg.FolderName).Trim();
        SaveExcluded_Click(sender, e);
    }
}
