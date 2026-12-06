using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCSpace.Controls;
using PCSpace.Core;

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
            else Select(n);
        };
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
        if (cur == null)
        {
            Items.ItemsSource = null;
            return;
        }

        CurName.Text = cur.Parent == null ? cur.Name.TrimEnd('\\') : cur.Name;
        CurPath.Text = cur.FullPath;
        StatSize.Text = Fmt.Size(cur.Size);
        StatFiles.Text = Fmt.Count(cur.Files);
        StatDirs.Text = Fmt.Count(cur.Dirs);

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
