using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCSpace.Controls;
using PCSpace.Core;
using PCSpace.Localization;

namespace PCSpace.Views;

public partial class OverviewView : UserControl
{
    private FsNode? _shown;

    public OverviewView()
    {
        InitializeComponent();
        Chart.SegmentClicked += n =>
        {
            if (n.IsDir && n.Children is { Length: > 0 }) AppState.I.Navigate(n);
            else ShowInFolder(n);
        };
        Chart.HoverChanged += ShowHoverPath;
        Chart.CenterClicked += () => AppState.I.Up();
        Chart.SegmentRightClicked += (n, _) =>
        {
            var m = FileActions.BuildMenu(n, Window.GetWindow(this));
            m.PlacementTarget = Chart;
            m.IsOpen = true;
        };
        AppState.I.CurrentChanged += Refresh;
    }

    public void OnShown() { if (_shown != AppState.I.Current) Refresh(); }

    public void Refresh()
    {
        var cur = AppState.I.Current;
        bool animate = cur != _shown;
        _shown = cur;
        Chart.SetNode(cur, animate);
        ShowHoverPath(null);
        if (cur == null)
        {
            Items.ItemsSource = null;
            return;
        }

        CurName.Text = cur.Title;
        CurPath.Text = cur.FullPath;
        StatSize.Text = Fmt.Size(cur.Size);
        StatFiles.Text = Fmt.Count(cur.Files);
        StatDirs.Text = Fmt.Count(cur.Dirs);

        ShowBiggest(cur);

        var children = cur.Children ?? Array.Empty<FsNode>();
        var list = new List<NodeVM>(children.Length);
        for (int i = 0; i < children.Length; i++)
        {
            var c = children[i];
            // Same colors as the first ring of the chart
            Brush color = c.Size > 0 && cur.Size > 0 && 360.0 * c.Size / cur.Size >= 0.9
                ? UiColors.B(Sunburst.ColorFor(i))
                : NodeVM.FileBrush;
            list.Add(new NodeVM(c, cur.Size, color));
        }
        Items.ItemsSource = list;
        if (animate && list.Count > 0) Items.ScrollIntoView(list[0]);

        var drive = AppState.I.RootDrive;
        if (drive != null && cur == AppState.I.Root)
        {
            DiskBox.Visibility = Visibility.Visible;
            long scanned = Math.Min(cur.Size, drive.Used);
            long hidden = Math.Max(0, drive.Used - scanned);
            ColScanned.Width = new GridLength(Math.Max(scanned, 1), GridUnitType.Star);
            ColHidden.Width = new GridLength(Math.Max(hidden, 1), GridUnitType.Star);
            ColFree.Width = new GridLength(Math.Max(drive.Free, 1), GridUnitType.Star);
            LegScanned.Text = Fmt.Size(scanned);
            LegHidden.Text = Fmt.Size(hidden);
            LegFree.Text = Fmt.Size(drive.Free);
            OvercountNote.Visibility = cur.Size > drive.Used * 1.02 ? Visibility.Visible : Visibility.Collapsed;
        }
        else DiskBox.Visibility = Visibility.Collapsed;
    }

    /// <summary>Shows where the hovered segment is, relative to the current folder, in place of the hint.</summary>
    private void ShowHoverPath(FsNode? n)
    {
        var parts = new List<string>();
        for (var p = n; p != null && p != _shown; p = p.Parent) parts.Insert(0, p.Name);
        HoverPath.Text = string.Join("  ›  ", parts);
        Hint.Visibility = parts.Count > 0 ? Visibility.Hidden : Visibility.Visible;
    }

    private void OpenArrow_Click(object sender, MouseButtonEventArgs e)
    {
        // Handled for every click, so a double click does not also open a row of the next folder
        e.Handled = true;
        if (e.ClickCount == 1 && sender is FrameworkElement { DataContext: NodeVM vm }) AppState.I.Navigate(vm.Node);
    }

    private FsNode? _biggest;

    /// <summary>When one item deep inside takes most of the folder, names it: the rings alone do not say what it is.</summary>
    private void ShowBiggest(FsNode cur)
    {
        var n = cur;
        while (n.Children is { Length: > 0 } ch && ch[0].Size > 0 && ch[0].Size >= cur.Size * 0.8) n = ch[0];
        _biggest = n != cur && n.Parent != cur ? n : null; // a direct child is already the first row of the list
        BiggestBtn.Visibility = _biggest != null ? Visibility.Visible : Visibility.Collapsed;
        if (_biggest == null) return;
        BiggestName.Text = n.Name;
        BiggestSize.Text = Loc.F("BiggestSize", Fmt.Size(n.Size), Fmt.Percent((double)n.Size / cur.Size), cur.Title);
        BiggestBtn.ToolTip = n.FullPath;
        System.Windows.Automation.AutomationProperties.SetName(BiggestBtn, Loc.T("BiggestHere") + " " + n.Name);
    }

    private void Biggest_Click(object sender, RoutedEventArgs e) { if (_biggest != null) ShowInFolder(_biggest); }

    /// <summary>Opens the folder an item is in and selects the item there.</summary>
    private void ShowInFolder(FsNode n)
    {
        if (n.Parent != null && n.Parent != AppState.I.Current) AppState.I.Navigate(n.Parent);
        Select(n);
    }

    private void Select(FsNode n)
    {
        if (Items.ItemsSource is not List<NodeVM> list) return;
        var vm = list.FirstOrDefault(x => x.Node == n);
        if (vm == null) return;
        Items.SelectedItem = vm;
        Items.ScrollIntoView(vm);
    }

    private void Items_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Items.SelectedItem is not NodeVM vm) return;
        if (vm.Node.IsDir && vm.Node.Children is { Length: > 0 }) AppState.I.Navigate(vm.Node);
        else FileActions.Open(vm.Node);
    }

    private void Items_KeyDown(object sender, KeyEventArgs e)
    {
        if (Items.SelectedItem is not NodeVM vm) return;
        if (e.Key == Key.Enter) { Items_DoubleClick(sender, null!); e.Handled = true; }
        else if (e.Key == Key.Delete) { FileActions.Recycle(Window.GetWindow(this), vm.Node); e.Handled = true; }
    }

    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Chart.Highlight = (Items.SelectedItem as NodeVM)?.Node;

    private void Items_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Items, d) is ListBoxItem item)
        {
            item.IsSelected = true;
            if (item.DataContext is NodeVM vm)
            {
                var m = FileActions.BuildMenu(vm.Node, Window.GetWindow(this));
                m.PlacementTarget = item;
                m.IsOpen = true;
                e.Handled = true;
            }
        }
    }

    private void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: NodeVM vm }) Chart.Highlight = vm.Node;
    }

    private void Item_MouseLeave(object sender, MouseEventArgs e) =>
        Chart.Highlight = (Items.SelectedItem as NodeVM)?.Node;
}
