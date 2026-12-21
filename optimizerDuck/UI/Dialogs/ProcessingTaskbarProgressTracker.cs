using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui.Controls;
using Wpf.Ui.TaskBar;

namespace optimizerDuck.UI.Dialogs;

/// <summary>
///     Synchronizes a processing dialog's <see cref="ProcessingViewModel" /> progress with the
///     host window's taskbar progress indicator, clearing it when the dialog closes or unloads.
/// </summary>
internal sealed class ProcessingTaskbarProgressTracker
{
    private readonly FrameworkElement _owner;
    private readonly Action<Window, TaskBarProgressState, int, int> _publish;
    private Window? _trackedWindow;
    private ContentDialog? _hostDialog;

    /// <summary>True once the run is over, so a late report cannot put the bar back.</summary>
    private bool _detached;

    public ProcessingTaskbarProgressTracker(FrameworkElement owner)
        : this(owner, Publish) { }

    internal ProcessingTaskbarProgressTracker(
        FrameworkElement owner,
        Action<Window, TaskBarProgressState, int, int> publish
    )
    {
        ArgumentNullException.ThrowIfNull(owner);

        _owner = owner;
        _publish = publish;
        _owner.DataContextChanged += OnDataContextChanged;
        _owner.Loaded += OnLoaded;
        _owner.Unloaded += OnUnloaded;

        if (_owner.DataContext is INotifyPropertyChanged viewModel)
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Hiding a ContentDialog does not reliably unload its content, so drop the bar when the
        // host dialog closes rather than waiting for Unloaded.
        _detached = false;
        _hostDialog = FindHostDialog(_owner);
        if (_hostDialog is not null)
            _hostDialog.Closed += OnHostDialogClosed;

        ApplyToTaskbar();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Detach();
    }

    private void OnHostDialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        Detach();
    }

    /// <summary>Release the current window once, even if both Closed and Unloaded fire.</summary>
    private void Detach()
    {
        _detached = true;
        if (_hostDialog is not null)
        {
            _hostDialog.Closed -= OnHostDialogClosed;
            _hostDialog = null;
        }

        if (_trackedWindow is { } window)
        {
            _trackedWindow = null;
            _publish(window, TaskBarProgressState.None, 0, 0);
        }
    }

    private static ContentDialog? FindHostDialog(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is ContentDialog dialog)
                return dialog;
            node = node is Visual ? VisualTreeHelper.GetParent(node) : null;
        }

        return null;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged oldViewModel)
            oldViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        if (e.NewValue is INotifyPropertyChanged newViewModel)
            newViewModel.PropertyChanged += OnViewModelPropertyChanged;

        ApplyToTaskbar();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName
            is nameof(ProcessingViewModel.IsIndeterminate)
                or nameof(ProcessingViewModel.Value)
                or nameof(ProcessingViewModel.Total)
        )
        {
            ApplyToTaskbar();
        }
    }

    private void ApplyToTaskbar()
    {
        var dispatcher = _owner.Dispatcher;
        if (!dispatcher.CheckAccess())
        {
            _ = dispatcher.InvokeAsync(ApplyToTaskbar);
            return;
        }

        // Closed can arrive while the view is still loaded.
        if (_detached || !_owner.IsLoaded)
            return;

        if (_owner.DataContext is not ProcessingViewModel viewModel)
            return;

        var window = _trackedWindow ??= Window.GetWindow(_owner);
        if (window is null)
            return;

        var (state, current, total) = ProcessingDialog.MapProgress(
            viewModel.IsIndeterminate,
            viewModel.Value,
            viewModel.Total
        );

        _publish(window, state, current, total);
    }

    private static void Publish(Window window, TaskBarProgressState state, int current, int total)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        if (state == TaskBarProgressState.Normal)
            _ = TaskBarProgress.SetValue(handle, state, current, total);
        else
            _ = TaskBarProgress.SetState(handle, state);
    }
}
