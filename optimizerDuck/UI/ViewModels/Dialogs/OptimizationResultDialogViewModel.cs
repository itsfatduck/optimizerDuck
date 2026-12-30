using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Execution;

namespace optimizerDuck.UI.ViewModels.Dialogs;

public class OptimizationResultDialogViewModel : LocalizedObject
{
    public OptimizationResultDialogViewModel(
        IEnumerable<Change> failedSteps,
        ChangeRecordOperation operation = ChangeRecordOperation.Apply
    )
    {
        FailedSteps = new ObservableCollection<ChangeRecordStepViewModel>(
            failedSteps.Select(step => new ChangeRecordStepViewModel(step, operation))
        );
    }

    public ObservableCollection<ChangeRecordStepViewModel> FailedSteps { get; }

    public int FailedCount => FailedSteps.Count;
}
