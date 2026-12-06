using System.Windows;
using System.Windows.Input;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Windows;

/// <summary>Feedback form: the message is sent straight from the app (see <see cref="Feedback"/>).</summary>
public partial class FeedbackDialog : Window
{
    private bool _sending;

    private FeedbackDialog()
    {
        InitializeComponent();
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox)
                try { DragMove(); } catch { }
        };
        SysInfoText.Text = SystemInfo;
        Loaded += (_, _) => BodyBox.Focus();
    }

    public static void Show(Window? owner)
    {
        if (!Feedback.IsConfigured)
        {
            ConfirmDialog.Info(owner, Loc.T("FeedbackTitle"), Loc.T("FeedbackNotConfigured"), DialogKind.Warning);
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
        SendBtn.IsEnabled = !_sending && BodyBox.Text.Trim().Length >= 5;

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_sending) return;
        if (Feedback.CooldownLeft > 0)
        {
            ShowError(Loc.F("FeedbackWait", Feedback.CooldownLeft));
            return;
        }
        string kind = KindBug.IsChecked == true ? "Bug" : KindIdea.IsChecked == true ? "Idea" : "Other";
        _sending = true;
        SendBtn.IsEnabled = false;
        SendBtn.Content = Loc.T("FeedbackSending");
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await Feedback.SendAsync(kind, BodyBox.Text.Trim(), ContactBox.Text.Trim(),
                SysInfoBox.IsChecked == true ? SystemInfo : "");
            FormPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;
        }
        catch
        {
            // keep the text so nothing is lost; the user can try again
            ShowError(Loc.T("FeedbackFailed"));
        }
        finally
        {
            _sending = false;
            SendBtn.Content = Loc.T("FeedbackSend");
            SendBtn.IsEnabled = BodyBox.Text.Trim().Length >= 5;
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
