using System.Windows.Threading;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages;

public partial class OptimizePage : INavigableView<OptimizeViewModel>
{
    private DispatcherOperation? _pendingSelection;

    public OptimizePage(OptimizeViewModel viewModel, INavigationViewPageProvider pageProvider)
    {
        ViewModel = viewModel;
        DataContext = this;

        InitializeComponent();

        RootNavigation.SetPageProviderService(pageProvider);
        Loaded += (_, _) =>
        {
            ViewModel.OptimizationsLoaded += ScheduleSelection;
            ViewModel.LegacyTabRemoved += ScheduleSelection;
            ScheduleSelection();
        };
        Unloaded += (_, _) =>
        {
            ViewModel.OptimizationsLoaded -= ScheduleSelection;
            ViewModel.LegacyTabRemoved -= ScheduleSelection;
            _pendingSelection?.Abort();
            _pendingSelection = null;
        };
    }

    public OptimizeViewModel ViewModel { get; }

    private void ScheduleSelection()
    {
        if (_pendingSelection is not null || RootNavigation.SelectedItem is not null)
            return;

        _pendingSelection = Dispatcher.BeginInvoke(
            DispatcherPriority.ContextIdle,
            NavigateToFirstCategory
        );
    }

    private void NavigateToFirstCategory()
    {
        _pendingSelection = null;
        if (RootNavigation.IsLoaded && RootNavigation.SelectedItem is null)
        {
            var first = ViewModel.OptimizationCategories.FirstOrDefault();
            if (first?.TargetPageType != null)
                RootNavigation.Navigate(first.TargetPageType);
        }
    }
}
