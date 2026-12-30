using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Test.Services.OptimizationServices;

public class ServiceStartupQueryTests
{
    [Theory]
    [InlineData(false, ServiceStartupType.Automatic)]
    [InlineData(true, ServiceStartupType.AutomaticDelayedStart)]
    public void ResolveStartupType_Automatic_UsesTheReportedFlag(
        bool delayed,
        ServiceStartupType expected
    )
    {
        var result = ServiceProcessService.ResolveStartupType(2, () => (delayed, 0));

        Assert.Equal(expected, result.StartupType);
        Assert.Equal(0, result.Error);
        Assert.False(result.NotFound);
    }

    [Theory]
    [InlineData(3, ServiceStartupType.Manual)]
    [InlineData(4, ServiceStartupType.Disabled)]
    [InlineData(0, null)]
    [InlineData(1, null)]
    public void ResolveStartupType_NotAutomatic_DoesNotQueryTheDelayedFlag(
        int startType,
        ServiceStartupType? expected
    )
    {
        var result = ServiceProcessService.ResolveStartupType((uint)startType, () =>
            throw new InvalidOperationException()
        );

        Assert.Equal(expected, result.StartupType);
        Assert.False(result.NotFound);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1060)]
    [InlineData(1722)]
    public async Task ChangeServiceStartupType_DelayedFlagUnreadable_RetriesWithFreshState(
        int error
    )
    {
        var query = ServiceProcessService.ResolveStartupType(2, () => (null, error));
        Assert.Null(query.StartupType);
        Assert.False(query.NotFound);
        Assert.Equal(error, query.Error);

        var call = NewCall();
        var writes = 0;
        var result = ServiceProcessService.ChangeServiceStartupType(
            call,
            ServiceItem.Disable("StubService"),
            _ => query,
            (_, _) =>
            {
                writes++;
                return new(0, true);
            }
        );

        Assert.False(result.Ok);
        Assert.Equal(0, writes);
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.Equal(error, failure.NativeErrorCode);
        Assert.Null(failure.Revert);
        Assert.False(call.Changes.HasConfirmedMutation);

        query = ServiceProcessService.ResolveStartupType(2, () => (true, 0));
        var retry = NewCall();
        Assert.NotNull(failure.Retry);
        Assert.True((await failure.Retry(retry)).Ok);
        Assert.Equal(1, writes);
        var step = Assert.IsType<ServiceRevertStep>(Assert.Single(retry.Changes.Changes).Revert);
        Assert.Equal(ServiceStartupType.AutomaticDelayedStart, step.OriginalStartupType);
    }

    [Theory]
    [InlineData(ServiceStartupType.Manual, true)]
    [InlineData(ServiceStartupType.Automatic, false)]
    public void ChangeServiceStartupType_DelayedFlagWriteDenied_PreservesTheOriginalType(
        ServiceStartupType original,
        bool changed
    )
    {
        var call = NewCall();

        var result = ServiceProcessService.ChangeServiceStartupType(
            call,
            new ServiceItem("StubService", ServiceStartupType.AutomaticDelayedStart),
            _ => new(original),
            (_, _) => new(5, StartTypeWritten: true)
        );

        Assert.False(result.Ok);
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.Equal(5, failure.NativeErrorCode);
        var revert = Assert.IsType<ServiceRevertStep>(failure.Revert);
        Assert.Equal(original, revert.OriginalStartupType);
        Assert.Null(Assert.IsType<ServiceStartupDetail>(failure.Detail).NewStartupType);
        Assert.Equal(changed, call.Changes.HasConfirmedMutation);
    }

    [Fact]
    public void ChangeServiceStartupType_DelayedFlagThrewWithoutWin32Error_RecordsFailure()
    {
        var call = NewCall();

        var result = ServiceProcessService.ChangeServiceStartupType(
            call,
            new ServiceItem("StubService", ServiceStartupType.Automatic),
            _ => new(ServiceStartupType.Disabled),
            (_, _) => new(0, true, "Interop failed")
        );

        Assert.False(result.Ok);
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.Contains("Interop failed", failure.ErrorDetail);
        Assert.Null(failure.NativeErrorCode);
        Assert.NotNull(failure.Revert);
        Assert.True(call.Changes.HasConfirmedMutation);
    }

    [Fact]
    public void ChangeServiceStartupType_DeniedBeforeWrite_RecordsRefusal()
    {
        var call = NewCall();

        var result = ServiceProcessService.ChangeServiceStartupType(
            call,
            ServiceItem.Disable("StubService"),
            _ => new(ServiceStartupType.Manual),
            (_, _) => new(5, StartTypeWritten: false)
        );

        Assert.True(result.Ok);
        var refusal = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.Refused, refusal.Kind);
        Assert.Null(refusal.Revert);
        Assert.False(call.Changes.HasConfirmedMutation);
    }

    private static OpCall NewCall() => new() { Logger = NullLogger.Instance };
}
