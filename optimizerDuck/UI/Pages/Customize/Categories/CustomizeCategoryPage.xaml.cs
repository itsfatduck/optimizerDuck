using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.Pages.Customize;

public partial class CustomizeCategoryPage : INavigableView<CustomizeCategoryViewModel>
{
    public CustomizeCategoryPage(CustomizeCategoryViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
    }

    public CustomizeCategoryViewModel ViewModel { get; }

    private void OnCardInitialized(object sender, EventArgs e)
    {
        // The unsupported-settings expander would move as more rows appear above it.
        Cards.RevealStackedRows = !ViewModel.HasUnsupportedSettings;
        Cards.Prepare((System.Windows.Controls.ContentPresenter)sender);
    }
}
