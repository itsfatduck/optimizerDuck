using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using static optimizerDuck.UI.ViewModels.Optimizer.OptimizationCategoryViewModel;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class OptimizationRetryTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ResolveApplyNotification_PartialApply_ReportsRemainingFailures(int remaining)
    {
        var result = new OptimizationResult
        {
            Status = OptimizationSuccessResult.PartialSuccess,
            Message = Loc.Instance["Optimization.Apply.Error.FailedWithSteps", "Item", 2],
            FailedSteps = [new(), new()],
        };

        var notification = ResolveApplyNotification("Item", result, remaining);

        Assert.Equal(
            remaining == 0
                ? OperationNotificationState.Success
                : OperationNotificationState.Partial,
            notification.State
        );
        Assert.Equal(
            remaining == 0
                ? Loc.Instance["Optimization.Apply.Success", "Item"]
                : Loc.Instance["Optimization.Apply.Error.FailedWithSteps", "Item", 1],
            notification.Message
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ResolveRevertNotification_FailedRevert_ReportsRemainingFailures(int remaining)
    {
        var result = new RevertResult
        {
            AllStepsFailed = true,
            Message = Loc.Instance["Optimization.Revert.Error.Failed", "Item"],
            FailedSteps = [new(), new()],
        };

        var notification = ResolveRevertNotification("Item", result, remaining);

        Assert.Equal(
            remaining == 0
                ? OperationNotificationState.Success
                : OperationNotificationState.Partial,
            notification.State
        );
        Assert.Equal(
            remaining == 0
                ? Loc.Instance["Optimization.Revert.Success", "Item"]
                : Loc.Instance["Optimization.Revert.Error.FailedWithSteps", "Item", 1],
            notification.Message
        );
    }

    [Fact]
    public void ResolveRevertNotification_RetryDeclined_PreservesOriginalFailure()
    {
        var result = new RevertResult
        {
            AllStepsFailed = true,
            Message = Loc.Instance["Optimization.Revert.Error.Failed", "Item"],
            FailedSteps = [new()],
        };

        var notification = ResolveRevertNotification("Item", result, remaining: 1);

        Assert.Equal(OperationNotificationState.Failed, notification.State);
        Assert.Equal(result.Message, notification.Message);
    }

    [Fact]
    public void ResolveApplyNotification_InterruptedApply_PreservesCancellationAfterRetry()
    {
        var result = new OptimizationResult
        {
            Status = OptimizationSuccessResult.PartialSuccess,
            Exception = new OperationCanceledException(),
            Message = Loc.Instance["Common.OperationCancelled"],
            FailedSteps = [new()],
        };

        var notification = ResolveApplyNotification("Item", result, remaining: 0);

        Assert.Equal(OperationNotificationState.Partial, notification.State);
        Assert.Equal(result.Message, notification.Message);
    }
}
