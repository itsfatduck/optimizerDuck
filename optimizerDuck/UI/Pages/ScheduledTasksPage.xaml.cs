using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages;

public partial class ScheduledTasksPage : INavigableView<ScheduledTasksViewModel>
{
    // Cap speculative work, even if the scan is slow. The panel still decides
    // how many rows to realize from the actual viewport and item heights.
    private const int MaxPreparedRows = 6;

    private DispatcherOperation? _nextPreparation;
    private Queue<ContentPresenter>? _preparedRows;

    public ScheduledTasksPage(ScheduledTasksViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        // Recycled rows can be detached when their command bindings first resolve.
        Resources[nameof(ScheduledTasksViewModel)] = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        VirtualizingStackPanel.AddCleanUpVirtualizedItemHandler(TaskList, KeepCacheEdgeRow);
    }

    public ScheduledTasksViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnLoadingChanged;
        UpdatePreparation();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnLoadingChanged;
        CancelPreparation();
    }

    private void CancelPreparation()
    {
        _nextPreparation?.Abort();
        _nextPreparation = null;
        _preparedRows = null;
    }

    private void OnLoadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.IsLoading) or nameof(ViewModel.IsLoadingMore))
            UpdatePreparation();
    }

    private void UpdatePreparation()
    {
        if (ViewModel.IsLoading || ViewModel.IsLoadingMore)
        {
            if (_preparedRows is not null)
                return;

            _preparedRows = new Queue<ContentPresenter>();
            _nextPreparation = Dispatcher.InvokeAsync(PrepareNext, DispatcherPriority.Background);
            return;
        }

        var rows = _preparedRows;
        CancelPreparation();
        if (rows is { Count: > 0 } && TaskList.HasItems)
            TaskList.UsePreparedRows(rows);
    }

    private void PrepareNext()
    {
        if (_preparedRows is null || !IsLoaded)
            return;

        if (!ViewModel.HasData && TaskContent.Visibility == Visibility.Collapsed)
        {
            // Measure the filters after the first loading frame, without exposing them to input.
            TaskContent.SetCurrentValue(VisibilityProperty, Visibility.Hidden);
        }
        else
        {
            // One disconnected template per dispatcher turn. No model or command
            // parameter is assigned until the generator requests a container.
            _preparedRows.Enqueue(TaskList.PrepareRow());
        }

        if (_preparedRows.Count < MaxPreparedRows)
            _nextPreparation = Dispatcher.InvokeAsync(PrepareNext, DispatcherPriority.Background);
    }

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
