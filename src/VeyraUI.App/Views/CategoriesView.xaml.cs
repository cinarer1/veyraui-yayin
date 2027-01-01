using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.App.Views;

/// <summary>Only translates mouse gestures into view-model calls; every decision (confirmation, rules, errors) lives in the view model.</summary>
public partial class CategoriesView : UserControl
{
    private const string FolderFormat = "VeyraUI.Folder";
    private const string ShortcutFormat = "VeyraUI.Shortcuts";
    private Point _start;

    public CategoriesView() => InitializeComponent();

    private CategoriesViewModel? Vm => DataContext as CategoriesViewModel;

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private bool PassedDragThreshold(MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return false;
        var diff = e.GetPosition(null) - _start;
        return Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance;
    }

    // ---- drag sources ----
    private void Tree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _start = e.GetPosition(null);
    private void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _start = e.GetPosition(null);

    private void Tree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!PassedDragThreshold(e)) return;
        var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is FolderNodeViewModel f)
            DragDrop.DoDragDrop(item, new DataObject(FolderFormat, f.Id.ToString()), DragDropEffects.Move);
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!PassedDragThreshold(e) || sender is not ListBox list) return;
        var clicked = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as ShortcutItemViewModel;
        var ids = list.Items.OfType<ShortcutItemViewModel>().Where(x => x.IsSelected || x == clicked).Select(x => x.Id).Distinct().ToList();
        if (ids.Count > 0) DragDrop.DoDragDrop(list, new DataObject(ShortcutFormat, string.Join(",", ids)), DragDropEffects.Move);
    }

    // ---- drop target ----
    private void Drop_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(FolderFormat) || e.Data.GetDataPresent(ShortcutFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Tree_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } vm) return;
        var target = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject)?.DataContext as FolderNodeViewModel;
        if (e.Data.GetData(FolderFormat) is string fs && long.TryParse(fs, out var folderId))
        {
            if (target?.Id != folderId) await vm.MoveFolderAsync(folderId, target?.Id);      // dropped on empty space = move to the top level
        }
        else if (e.Data.GetData(ShortcutFormat) is string ss && target != null)
        {
            var ids = ss.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();
            await vm.DropShortcutsAsync(ids, target.Id);
        }
    }
}
