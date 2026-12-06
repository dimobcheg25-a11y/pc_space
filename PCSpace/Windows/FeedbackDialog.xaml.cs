using System.Windows;
using System.Windows.Input;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Windows;

/// <summary>
/// Collects a bug report or an idea and opens a pre-filled GitHub issue in the browser.
/// Nothing is sent by the app itself; the user reviews and submits the issue on GitHub.
/// </summary>
public partial class FeedbackDialog : Window
{
    private FeedbackDialog()
    {
        InitializeComponent();
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox) try { DragMove(); } catch { } };
        SysInfoText.Text = SystemInfo;
        Loaded += (_, _) => TitleBox.Focus();
    }

    public static void Show(Window? owner)
    {
        if (Updater.Repo == null)
        {
            ConfirmDialog.Info(owner, Loc.T("FeedbackTitle"), Loc.T("UpdateNotConfigured"), DialogKind.Warning);
            return;
        }
        var d = new FeedbackDialog();
        if (owner is { IsVisible: true }) d.Owner = owner;
        else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        d.ShowDialog();
    }

    /// <summary>Only the app version and Windows version: no user name, paths or drive contents.</summary>
    private static string SystemInfo =>
        $"PC Space {Updater.Current.ToString(3)} · Windows {Environment.OSVersion.Version} · {(Environment.Is64BitOperatingSystem ? "x64" : "x86")} · {Loc.Instance.Lang}";

    private void Input_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        SendBtn.IsEnabled = TitleBox.Text.Trim().Length >= 3;

    private void Send_Click(object sender, RoutedEventArgs e)
    {
        string label = KindBug.IsChecked == true ? "bug" : KindIdea.IsChecked == true ? "enhancement" : "";
        string body = BodyBox.Text.Trim();
        if (SysInfoBox.IsChecked == true) body += (body.Length > 0 ? "\n\n---\n" : "") + SystemInfo;

        // Labels from a link only apply for repo collaborators, so the kind also goes into the title
        string prefix = label == "bug" ? "[Bug] " : label == "enhancement" ? "[Idea] " : "";
        string url = $"https://github.com/{Updater.Repo}/issues/new?title={Uri.EscapeDataString(prefix + TitleBox.Text.Trim())}"
                     + (label.Length > 0 ? "&labels=" + label : "");
        // Browsers and GitHub cut very long links: keep the body within a safe length
        string encoded = Uri.EscapeDataString(body);
        while (encoded.Length > 6000 && body.Length > 100)
        {
            body = body[..(body.Length * 4 / 5)] + "…";
            encoded = Uri.EscapeDataString(body);
        }
        url += "&body=" + encoded;
        FileActions.OpenUri(url);
        DialogResult = true;
    }

    private void ViewAll_Click(object sender, RoutedEventArgs e) => FileActions.OpenUri($"https://github.com/{Updater.Repo}/issues");
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
