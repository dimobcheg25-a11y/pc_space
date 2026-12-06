using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCSpace.Core;

namespace PCSpace.Views;

/// <summary>Common behaviour of file lists: double click, Enter, Delete and the context menu.</summary>
public static class ListHelpers
{
    public static void DoubleClick(ListBox list)
    {
        if (list.SelectedItem is not NodeVM vm) return;
        if (vm.Node.IsDir) FileActions.OpenFolder(vm.Node.FullPath);
        else FileActions.Reveal(vm.Node.FullPath);
    }

    public static void KeyDown(ListBox list, KeyEventArgs e, Action? afterDelete = null)
    {
        if (list.SelectedItem is not NodeVM vm) return;
        if (e.Key == Key.Enter) { DoubleClick(list); e.Handled = true; }
        else if (e.Key == Key.Delete)
        {
            if (FileActions.Recycle(Window.GetWindow(list), vm.Node)) afterDelete?.Invoke();
            e.Handled = true;
        }
    }

    public static void RightClick(ListBox list, MouseButtonEventArgs e, Action? afterDelete = null)
    {
        if (e.OriginalSource is not DependencyObject d || ItemsControl.ContainerFromElement(list, d) is not ListBoxItem item) return;
        item.IsSelected = true;
        if (item.DataContext is not NodeVM vm) return;
        var m = FileActions.BuildMenu(vm.Node, Window.GetWindow(list));
        if (afterDelete != null)
        {
            // Refresh the list after a successful delete
            m.Closed += (_, _) => { if (vm.Node.Parent == null && vm.Node != AppState.I.Root) afterDelete(); };
        }
        m.PlacementTarget = item;
        m.IsOpen = true;
        e.Handled = true;
    }
}
