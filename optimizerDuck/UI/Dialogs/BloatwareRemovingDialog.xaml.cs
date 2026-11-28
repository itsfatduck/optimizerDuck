using System.Windows.Controls;

namespace optimizerDuck.UI.Dialogs;

public partial class BloatwareRemovingDialog : UserControl
{
    private readonly ProcessingTaskbarProgressTracker _taskbarTracker;

    public BloatwareRemovingDialog()
    {
        InitializeComponent();
        _taskbarTracker = new ProcessingTaskbarProgressTracker(this);
    }
}
