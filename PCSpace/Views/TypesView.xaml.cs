using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public partial class TypesView : UserControl
{
    public sealed class ExtVM
    {
        public required TypeStat Stat { get; init; }
        public required Brush Brush { get; init; }
        public double Fraction { get; init; }
        public string ExtText => Stat.Ext.Length == 0 ? Loc.T("NoExtension") : "." + Stat.Ext;
        public string Details => $"{CategoryInfo.Name(Stat.Category)} · {Loc.F("FilesCount", Fmt.Count(Stat.Count))}";
        public string SizeText => Fmt.Size(Stat.Size);
    }

    public sealed record CatVM(string Name, Brush Brush, string SizeText);

    private bool _dirty = true;
    private CancellationTokenSource? _cts;
    private FsNode? _scope;

    public TypesView()
    {
        InitializeComponent();
        AppState.I.TreeChanged += () => { _dirty = true; if (IsVisible) Compute(); };
    }

    public void MarkDirty() => _dirty = true;
    public void OnShown() { if (_dirty) Compute(); }
    public void Relocalize() { _dirty = true; if (IsVisible) Compute(); }

    private void CatBar_SizeChanged(object sender, SizeChangedEventArgs e) =>
        CatBar.Clip = new RectangleGeometry(new Rect(0, 0, CatBar.ActualWidth, CatBar.ActualHeight), 6, 6);

    private async void Compute()
    {
        _dirty = false;
        var cur = AppState.I.Current;
        _scope = cur;
        if (cur == null) { ExtList.ItemsSource = null; return; }
        ScopeText.Text = Loc.F("ScopeIn", cur.FullPath);
        FileList.ItemsSource = null;
        FilesTitle.Text = Loc.T("PickType");

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Busy.Visibility = Visibility.Visible;
        try
        {
            var stats = await Task.Run(() => TreeQueries.Types(cur, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            long total = Math.Max(1, stats.Sum(s => s.Size));

            ExtList.ItemsSource = stats.Take(500).Select(s => new ExtVM
            {
                Stat = s,
                Brush = UiColors.B(CategoryInfo.Color(s.Category)),
                Fraction = (double)s.Size / total,
            }).ToList();

            var cats = stats.GroupBy(s => s.Category)
                .Select(g => (cat: g.Key, size: g.Sum(x => x.Size)))
                .Where(c => c.size > 0)
                .OrderByDescending(c => c.size).ToList();
            CatBar.Children.Clear();
            CatBar.ColumnDefinitions.Clear();
            int col = 0;
            foreach (var (cat, size) in cats)
            {
                CatBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(size, GridUnitType.Star) });
                var b = new Border
                {
                    Background = UiColors.B(CategoryInfo.Color(cat)),
                    ToolTip = $"{CategoryInfo.Name(cat)}: {Fmt.Size(size)} ({Fmt.Percent((double)size / total)})",
                    Margin = new Thickness(0, 0, col < cats.Count - 1 ? 1.5 : 0, 0),
                };
                Grid.SetColumn(b, col++);
                CatBar.Children.Add(b);
            }
            CatLegend.ItemsSource = cats.Select(c => new CatVM(CategoryInfo.Name(c.cat), UiColors.B(CategoryInfo.Color(c.cat)), Fmt.Size(c.size))).ToList();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (cts == _cts) Busy.Visibility = Visibility.Collapsed;
        }
    }

    private async void Ext_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExtList.SelectedItem is not ExtVM vm || _scope == null) return;
        var scope = _scope;
        FilesTitle.Text = Loc.F("TopOfType", vm.ExtText);
        var files = await Task.Run(() => TreeQueries.Largest(scope, 200, null, vm.Stat.Ext, CancellationToken.None));
        if (ExtList.SelectedItem != vm) return;
        FileList.ItemsSource = files.Select(f => new NodeVM(f, scope.Size, null, true)).ToList();
    }

    private void Files_DoubleClick(object sender, MouseButtonEventArgs e) => ListHelpers.DoubleClick(FileList);
    private void Files_KeyDown(object sender, KeyEventArgs e) => ListHelpers.KeyDown(FileList, e);
    private void Files_RightClick(object sender, MouseButtonEventArgs e) => ListHelpers.RightClick(FileList, e);
}
