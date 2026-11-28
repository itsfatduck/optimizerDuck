using System.Windows.Controls;
using Wpf.Ui.TaskBar;

namespace optimizerDuck.UI.Dialogs;

public partial class ProcessingDialog : UserControl
{
    private readonly ProcessingTaskbarProgressTracker _taskbarTracker;

    public ProcessingDialog()
    {
        InitializeComponent();
        _taskbarTracker = new ProcessingTaskbarProgressTracker(this);
    }

    /// <summary>
    ///     Maps dialog progress to a taskbar indicator state. A run that reached its total maps to
    ///     <see cref="TaskBarProgressState.None" />, so a finished bar cannot stay behind.
    /// </summary>
    internal static (TaskBarProgressState State, int Current, int Total) MapProgress(
        bool isIndeterminate,
        int value,
        int total
    )
    {
        if (isIndeterminate || total <= 0)
            return (TaskBarProgressState.Indeterminate, 0, 0);

        var current = Math.Clamp(value, 0, total);
        return current >= total
            ? (TaskBarProgressState.None, 0, 0)
            : (TaskBarProgressState.Normal, current, total);
    }
}
