using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public partial class LargestView : UserControl
{
    private bool _dirty = true;
    private int _months;
    private CancellationTokenSource? _cts;

    public LargestView()
    {
        InitializeComponent();
        AppState.I.TreeChanged += () => { _dirty = true; if (IsVisible) Compute(); };
    }

    public void MarkDirty() => _dirty = true;

    public void OnShown()
    {
        if (_dirty) Compute();
    }

    public void Relocalize()
    {
        _dirty = true;
        if (IsVisible) Compute();
    }

    private void Age_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string t }) _months = int.Parse(t);
        _dirty = true;
        if (IsLoaded && IsVisible) Compute();
    }

    private async void Compute()
    {
        _dirty = false;
        var cur = AppState.I.Current;
        if (cur == null) { List.ItemsSource = null; return; }
        ScopeText.Text = Loc.F("ScopeIn", cur.FullPath);

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Busy.Visibility = Visibility.Visible;
        DateTime? older = _months > 0 ? DateTime.Now.AddMonths(-_months) : null;
        try
        {
            var files = await Task.Run(() => TreeQueries.Largest(cur, 300, older, null, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            List.ItemsSource = files.Select(f => new NodeVM(f, cur.Size, null, true)).ToList();
            long sum = files.Sum(f => f.Size);
            TotalText.Text = Loc.F("TopFilesTotal", Fmt.Count(files.Count), Fmt.Size(sum));
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (cts == _cts) Busy.Visibility = Visibility.Collapsed;
        }
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e) => ListHelpers.DoubleClick(List);
    private void List_KeyDown(object sender, KeyEventArgs e) => ListHelpers.KeyDown(List, e);
    private void List_RightClick(object sender, MouseButtonEventArgs e) => ListHelpers.RightClick(List, e);
}
