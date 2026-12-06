using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public partial class SearchView : UserControl
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private CancellationTokenSource? _cts;
    private int _kind;
    private long _minSize;
    private bool _dirty;

    public SearchView()
    {
        InitializeComponent();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Run(); };
        AppState.I.TreeChanged += () => { if (IsVisible) Run(); else _dirty = true; };
        UpdateSizeLabels();
    }

    public void MarkDirty() => _dirty = true;

    public void OnShown()
    {
        var root = AppState.I.Root;
        ScopeText.Text = root != null ? Loc.F("SearchScope", root.FullPath) : "";
        if (_dirty) { _dirty = false; Run(); }
    }

    public void Relocalize()
    {
        UpdateSizeLabels();
        _dirty = true;
        if (IsVisible) OnShown();
    }

    private void UpdateSizeLabels()
    {
        Size10.Content = "> " + Fmt.Size(10L << 20);
        Size100.Content = "> " + Fmt.Size(100L << 20);
        Size1G.Content = "> " + Fmt.Size(1L << 30);
    }

    public void FocusBox() => Dispatcher.BeginInvoke(() => { Query.Focus(); Query.SelectAll(); }, DispatcherPriority.Input);

    private void Query_TextChanged(object sender, TextChangedEventArgs e) { _debounce.Stop(); _debounce.Start(); }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string t }) _kind = int.Parse(t);
        if (IsLoaded) Run();
    }

    private void Size_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string t }) _minSize = long.Parse(t) << 20;
        if (IsLoaded) Run();
    }

    private async void Run()
    {
        var root = AppState.I.Root;
        string q = Query.Text;
        _cts?.Cancel();
        if (root == null || (q.Trim().Length == 0 && _minSize == 0))
        {
            List.ItemsSource = null;
            CountText.Text = "";
            Hint.Visibility = Visibility.Visible;
            return;
        }
        Hint.Visibility = Visibility.Collapsed;
        var cts = _cts = new CancellationTokenSource();
        int kind = _kind; long min = _minSize;
        try
        {
            var found = await Task.Run(() => TreeQueries.Search(root, q, min, kind, 1000, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            List.ItemsSource = found.Select(n => new NodeVM(n, root.Size, null, true)).ToList();
            CountText.Text = found.Count >= 1000 ? Loc.T("SearchTooMany") : Loc.F("SearchFound", Fmt.Count(found.Count));
        }
        catch (OperationCanceledException) { }
        catch (ArgumentException) { CountText.Text = ""; }
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e) => ListHelpers.DoubleClick(List);
    private void List_KeyDown(object sender, KeyEventArgs e) => ListHelpers.KeyDown(List, e);
    private void List_RightClick(object sender, MouseButtonEventArgs e) => ListHelpers.RightClick(List, e);
}
