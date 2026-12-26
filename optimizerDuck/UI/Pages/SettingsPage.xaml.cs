using System.Windows;
using optimizerDuck.UI.ViewModels.Pages;
using optimizerDuck.UI.Windows;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages;

public partial class SettingsPage : INavigableView<SettingsViewModel>
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    private void ShowLicenses(object sender, RoutedEventArgs e) =>
        new LicensesWindow(this).ShowDialog();
}
