using System.Windows.Input;

namespace optimizerDuck.UI.Dialogs;

public partial class OptimizationResultDialog
{
    public OptimizationResultDialog()
    {
        InitializeComponent();
    }

    private void PreventRetryFromErrorDetail(object sender, KeyEventArgs e)
    {
        if (
            e.Key == Key.Enter
            || e.SystemKey == Key.Enter
            || e.ImeProcessedKey == Key.Enter
            || e.DeadCharProcessedKey == Key.Enter
        )
            e.Handled = true;
    }
}
