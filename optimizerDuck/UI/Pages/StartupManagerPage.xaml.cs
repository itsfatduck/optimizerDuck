using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages;

public partial class StartupManagerPage : INavigableView<StartupManagerViewModel>
{
    public StartupManagerPage(StartupManagerViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
        Rows.StageEachLoad = true;
        Rows.BatchSize = 4;
    }

    public StartupManagerViewModel ViewModel { get; }

    private void OnRowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ContentPresenter { Visibility: Visibility.Collapsed } row)
            Rows.Prepare(row);
    }

    private void OnAppSwitchAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        // WPF redirects a press on the disabled switch to its nearest enabled parent.
        if (e.OriginalSource == sender)
            e.Handled = true;
    }
}
