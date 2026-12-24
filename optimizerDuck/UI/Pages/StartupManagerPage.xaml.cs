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
    }

    public StartupManagerViewModel ViewModel { get; }

    private void OnAppSwitchAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        // WPF redirects a press on the disabled switch to its nearest enabled parent.
        if (e.OriginalSource == sender)
            e.Handled = true;
    }
}
