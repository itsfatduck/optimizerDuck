using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Domain.Revert.Steps;

public class ScheduledTaskRevertStepTests
{
    [Fact]
    public async Task ExecuteAsync_WithMissingTask_SucceedsBecauseThereIsNothingToRestore()
    {
        var context = TestShell.Context();
        var step = new ScheduledTaskRevertStep
        {
            FullPath = $@"\OptimizerDuckMissing-{Guid.NewGuid():N}",
            OriginalEnabled = true,
        };
        Assert.Equal(
            TaskEnabledState.NotFound,
            ScheduledTaskService.GetTaskEnabledState(step.FullPath)
        );

        Assert.True(await step.ExecuteAsync(context, NullLogger.Instance));
        var change = Assert.Single(context.Changes.Changes);
        Assert.Equal(ChangeKind.NotApplicable, change.Kind);
        Assert.Null(change.Revert);
        var detail = Assert.IsType<ScheduledTaskEnableDetail>(change.Detail);
        Assert.Equal(step.FullPath, detail.TaskPath);
        Assert.Equal(ScheduledTaskService.TaskReasonNotFound, detail.Reason);
    }

    [Fact]
    public void FromData_MissingOriginalEnabled_ThrowsFailClosed()
    {
        var data = new JsonObject { ["FullPath"] = @"\Test\Task" };

        var ex = Assert.Throws<StepExecutionException>(() =>
            ScheduledTaskRevertStep.FromData(data)
        );

        Assert.Contains(nameof(ScheduledTaskRevertStep.OriginalEnabled), ex.Message);
    }
}
