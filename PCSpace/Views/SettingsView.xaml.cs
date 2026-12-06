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
        BuildThemeTiles();
    }

    // ---------- App theme ----------
    private void BuildThemeTiles()
    {
        var ids = new[] { ThemeManager.SystemId }.Concat(ThemeManager.Palettes.Select(p => p.Id));
        foreach (var id in ids)
        {
            var preview = id == ThemeManager.SystemId
                ? SplitPreview(ThemeManager.Palettes[0], ThemeManager.Palettes[3])
                : Preview(ThemeManager.Palettes.First(p => p.Id == id), 92);
            var label = new TextBlock { FontSize = 12, Margin = new Thickness(2, 7, 0, 1), HorizontalAlignment = HorizontalAlignment.Center };
            label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding($"[Theme_{id}]") { Source = Loc.Instance });
            label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var rb = new RadioButton
            {
                GroupName = "apptheme", Tag = id, Style = (Style)Resources["ThemeTile"],
                Content = new StackPanel { Children = { preview, label } },
            };
            rb.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,
                new System.Windows.Data.Binding($"[Theme_{id}]") { Source = Loc.Instance });
            rb.Checked += AppTheme_Checked;
            ThemeTiles.Children.Add(rb);
        }
    }

    /// <summary>A tiny picture of the app window in the given colors.</summary>
    private static FrameworkElement Preview(AppPalette p, double width)
    {
        static System.Windows.Media.Brush B(System.Windows.Media.Color c) => new System.Windows.Media.SolidColorBrush(c);
        var g = new Grid { Width = width, Height = 66 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width * 0.28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new Border { Background = B(p.Surface), BorderBrush = B(p.Border), BorderThickness = new Thickness(0, 0, 1, 0) };
        var sideItems = new StackPanel { Margin = new Thickness(5, 8, 5, 0) };
        sideItems.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(2), Background = B(p.Accent), Margin = new Thickness(0, 0, 0, 5) });
        for (int i = 0; i < 3; i++)
            sideItems.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B(p.TextFaint), Margin = new Thickness(0, 0, 4, 5), Opacity = 0.7 });
        side.Child = sideItems;
        g.Children.Add(side);
        var card = new Border
        {
            Background = B(p.Surface), BorderBrush = B(p.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Margin = new Thickness(6, 8, 6, 8), Padding = new Thickness(5),
        };
        var lines = new StackPanel();
        lines.Children.Add(new Border { Height = 5, Width = 30, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = B(p.Text), Margin = new Thickness(0, 0, 0, 5) });
        lines.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B(p.TextDim), Margin = new Thickness(0, 0, 8, 6), Opacity = 0.8 });
        var bar = new Grid { Height = 5 };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = B(p.Surface3) });
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = B(p.Accent), Width = 26, HorizontalAlignment = HorizontalAlignment.Left });
        lines.Children.Add(bar);
        card.Child = lines;
        Grid.SetColumn(card, 1);
        g.Children.Add(card);
        return new Border { Background = B(p.Bg), CornerRadius = new CornerRadius(7), Child = g, ClipToBounds = true,
                            BorderBrush = B(p.Border), BorderThickness = new Thickness(1) };
    }

    private static FrameworkElement SplitPreview(AppPalette dark, AppPalette light)
    {
        var g = new Grid { Width = 92, Height = 68 };
        var left = Preview(dark, 92);
        var right = Preview(light, 92);
        right.Clip = new System.Windows.Media.RectangleGeometry(new Rect(46, 0, 46, 68));
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    private void AppTheme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string id }) return;
        St.AppTheme = id;
        AppSettings.Save();
        ThemeManager.Apply(id);
    }

    public async void OnShown()
    {
        _loading = true;
        (Loc.Instance.IsUk ? LUk : LEn).IsChecked = true;
        foreach (RadioButton rb in ThemeTiles.Children) rb.IsChecked = (string)rb.Tag == (St.AppTheme ?? ThemeManager.SystemId);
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
        ShowExcluded();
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

    // ---------- Skipped folders ----------
    private void ShowExcluded()
    {
        ExcludedList.ItemsSource = St.ExcludedPaths.ToList();
        ExcludedEmpty.Visibility = St.ExcludedPaths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveExcluded(string message)
    {
        St.ExcludedPaths = St.ExcludedPaths.Select(Scanner.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AppSettings.Save();
        ShowExcluded();
        SavedText.Text = message;
    }

    private void AddExcluded_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("ChooseFolder"), Multiselect = true };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        St.ExcludedPaths.AddRange(dlg.FolderNames);
        SaveExcluded(Loc.T("ExcludedSaved"));
    }

    private void RemoveExcluded_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        St.ExcludedPaths.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        SaveExcluded(Loc.T("ExcludedSaved"));
    }
}
