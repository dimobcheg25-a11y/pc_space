using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PCSpace.Localization;

namespace PCSpace.Windows;

public enum DialogKind { Info, Warning, Danger, Block, Success }

public partial class ConfirmDialog : Window
{
    private bool _requireAck;

    private ConfirmDialog()
    {
        InitializeComponent();
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };
    }

    private static ConfirmDialog Create(Window? owner, string title, string message, string? details, string? warning, DialogKind kind)
    {
        var d = new ConfirmDialog();
        if (owner is { IsVisible: true }) d.Owner = owner;
        else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        d.TitleText.Text = title;
        d.MessageText.Text = message;
        d.MessageText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        d.DetailsText.Text = details ?? "";
        d.DetailsBox.Visibility = string.IsNullOrEmpty(details) ? Visibility.Collapsed : Visibility.Visible;
        d.WarnText.Text = warning ?? "";
        d.WarnBox.Visibility = string.IsNullOrEmpty(warning) ? Visibility.Collapsed : Visibility.Visible;

        (string glyph, Color color) = kind switch
        {
            DialogKind.Warning => ("", Color.FromRgb(0xF5, 0x9E, 0x0B)),
            DialogKind.Danger => ("", Color.FromRgb(0xF4, 0x3F, 0x5E)),
            DialogKind.Block => ("", Color.FromRgb(0xF4, 0x3F, 0x5E)),
            DialogKind.Success => ("", Color.FromRgb(0x2D, 0xD4, 0xBF)),
            _ => ("", Color.FromRgb(0x8B, 0x5C, 0xF6)),
        };
        d.IconText.Text = glyph;
        d.IconText.Foreground = new SolidColorBrush(color);
        d.IconBox.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        if (kind == DialogKind.Danger) d.OkBtn.Style = (Style)Application.Current.Resources["DangerBtn"];
        return d;
    }

    public static bool Ask(Window? owner, string title, string message, string? details = null, string? warning = null,
        bool requireAck = false, string? confirmText = null, DialogKind kind = DialogKind.Info)
    {
        var d = Create(owner, title, message, details, warning, kind);
        d._requireAck = requireAck;
        d.AckBox.Visibility = requireAck ? Visibility.Visible : Visibility.Collapsed;
        d.OkBtn.Content = confirmText ?? Loc.T("Ok");
        d.OkBtn.IsEnabled = !requireAck;
        // Destructive actions: the safe button gets the keyboard focus, Enter does not confirm
        if (kind == DialogKind.Danger) { d.OkBtn.IsDefault = false; d.Loaded += (_, _) => d.CancelBtn.Focus(); }
        return d.ShowDialog() == true;
    }

    public static void Info(Window? owner, string title, string message, DialogKind kind = DialogKind.Info, string? details = null)
    {
        var d = Create(owner, title, message, details, null, kind);
        d.AckBox.Visibility = Visibility.Collapsed;
        d.CancelBtn.Visibility = Visibility.Collapsed;
        d.OkBtn.Content = Loc.T("Ok");
        d.ShowDialog();
    }

    private void Ack_Changed(object sender, RoutedEventArgs e) => OkBtn.IsEnabled = !_requireAck || AckBox.IsChecked == true;
    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
