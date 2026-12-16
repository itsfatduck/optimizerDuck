using System.Windows.Controls;
using System.Windows.Media;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages;

public partial class ScheduledTasksPage : INavigableView<ScheduledTasksViewModel>
{
    public ScheduledTasksPage(ScheduledTasksViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        // Recycled rows can be detached when their command bindings first resolve.
        Resources[nameof(ScheduledTasksViewModel)] = viewModel;
        InitializeComponent();
        VirtualizingStackPanel.AddCleanUpVirtualizedItemHandler(TaskList, KeepCacheEdgeRow);
    }

    public ScheduledTasksViewModel ViewModel { get; }

    internal static void KeepCacheEdgeRow(object sender, CleanUpVirtualizedItemEventArgs e)
    {
        if (
            e.UIElement is not { IsArrangeValid: true } row
            || VisualTreeHelper.GetParent(row) is not VirtualizingStackPanel panel
        )
            return;

        // WPF estimates the next cache from the previous row count. With variable heights
        // it can recycle the row crossing the lower edge and immediately recreate it.
        var cache = VirtualizingPanel.GetCacheLength((ItemsControl)sender);
        var edge = panel.ViewportHeight * (1 + cache.CacheAfterViewport);
        var top = VisualTreeHelper.GetOffset(row).Y;
        if (top < edge && top + row.RenderSize.Height >= edge)
            e.Cancel = true;
    }
}
