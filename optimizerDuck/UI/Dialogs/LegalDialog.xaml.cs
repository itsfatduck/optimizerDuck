using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using optimizerDuck.UI.ViewModels.Dialogs;
using optimizerDuck.UI.Windows;

namespace optimizerDuck.UI.Dialogs
{
    public partial class LegalDialog : UserControl
    {
        public LegalDialog()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        public LegalDialog(LegalDialogViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }

        private void ShowLicenses(object sender, RoutedEventArgs e) =>
            new LicensesWindow(this).ShowDialog();

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Unloaded -= OnUnloaded;
            if (DataContext is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;

            if (DataContext is LegalDialogViewModel vm)
            {
                await vm.OnNavigatedToAsync();
                return;
            }

            // Fall back to the container when the dialog is opened without a view model.
            try
            {
                if (Application.Current is App app && app.AppHost != null)
                {
                    var vm2 = app.AppHost.Services.GetRequiredService<LegalDialogViewModel>();
                    DataContext = vm2;
                    await vm2.OnNavigatedToAsync();
                }
            }
            catch
            {
                // The designer has no application host.
            }
        }
    }
}
