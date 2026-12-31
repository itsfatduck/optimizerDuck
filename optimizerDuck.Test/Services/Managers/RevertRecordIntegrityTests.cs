using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Power;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.Managers;

public class RevertRecordIntegrityTests
{
    private readonly RevertManager _manager = new(
        NullLogger<RevertManager>.Instance,
        TestShell.New(),
        new PowerPlanService(NullLogger<PowerPlanService>.Instance),
        TimeProvider.System
    );

    private OptimizationService CreateService() =>
        new(
            TestRunner.New(_manager),
            _manager,
            NullLoggerFactory.Instance,
            null!,
            new SystemRestoreService(NullLogger<SystemRestoreService>.Instance),
            NullLogger<OptimizationService>.Instance
        );

    [Fact]
    public async Task RevertAndRetry_IncompleteTree_OnlyRetainTheUnreadableEntry()
    {
        var item = new MockOptimization(Guid.NewGuid());
        var token = TestContext.Current.CancellationToken;
        var tree = new RegistryRevertStep
        {
            Action = RevertAction.RestoreKeyTree,
            Path = $@"HKCU\Software\TestOptimizerDuckTree_{item.Id:N}",
        };
        await _manager.AppendRevertStepAsync(item.Id, item.Name, tree, token);
        await _manager.AppendRevertStepAsync(
            item.Id,
            item.Name,
            new RetryableTestRevertStep(),
            token
        );

        var result = await _manager.RevertAsync(item, cancellationToken: token);
        Assert.False(result.Success);
        Assert.False(result.ModifiedSystem);
        var failed = Assert.Single(result.FailedSteps);
        Assert.Equal("Registry", failed.Name);
        Assert.NotNull(failed.Retry);

        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            result.FailedSteps,
            true,
            NullLogger.Instance
        );
        Assert.Empty(retry.RecoveredSteps);
        Assert.Single(retry.FailedSteps);
        Assert.False(retry.ModifiedSystem);
        var saved = await RevertManager.GetRevertDataAsync(item.Id);
        Assert.NotNull(saved);
        var remaining = Assert.Single(saved.Steps.OfType<RevertStepData>());
        Assert.Equal(1, remaining.Index);
        Assert.True(JsonNode.DeepEquals(tree.ToData(), remaining.Data));
    }

    private sealed class UnverifiedWrite : IRevertStep
    {
        private int _attempts;

        public string Type => nameof(UnverifiedWrite);

        public string Description => "Restore service configuration";

        public JsonObject ToData() => new();

        public Task<bool> ExecuteAsync(RevertContext context, ILogger logger)
        {
            context.Changes.Add(Type, Description, true);
            if (++_attempts == 1)
                throw new InvalidOperationException("Could not verify the service configuration");
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task RevertAndRetry_OnlyReportTheVerifiedAttempt()
    {
        var step = new UnverifiedWrite();
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        )
        {
            StepReaders = new Dictionary<string, Func<JsonObject, IRevertStep>>
            {
                [step.Type] = _ => step,
            },
        };
        var item = new MockOptimization(Guid.NewGuid());
        var token = TestContext.Current.CancellationToken;
        await manager.AppendRevertStepAsync(item.Id, item.Name, step, token);

        var result = await manager.RevertAsync(item, cancellationToken: token);
        Assert.True(result.ModifiedSystem);
        Assert.Single(result.FailedSteps);
        Assert.Empty(result.RestoredSteps);

        var retry = await OptimizationService.RetryRevertStepsAsync(
            item,
            result,
            result.FailedSteps,
            NullLogger.Instance,
            new Progress<ProcessingProgress>()
        );
        Assert.Empty(retry.FailedSteps);
        var record = Assert.Single(
            Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(item.Id)).Steps
        );
        Assert.Equal(2, record.Attempt);
        Assert.True(record.RecordedDuringRevert);
    }

    [Theory]
    [InlineData(10u, 20u, true)]
    [InlineData(10u, 11u, false)]
    [InlineData(10u, null, false)]
    public void PowerSettingHistory_RequiresBothReadbacks(uint ac, uint? dc, bool verified)
    {
        var step = new PowerSettingRevertStep
        {
            SettingId = Guid.NewGuid(),
            PreviousAcValue = 10,
            PreviousDcValue = 20,
        };
        var write = new SettingWriteResult(OpResult.Success(), 5, 11);
        var context = TestShell.Context();
        if (verified)
            step.VerifyRestore(context, write, ac, dc);
        else
            Assert.Throws<StepExecutionException>(() => step.VerifyRestore(context, write, ac, dc));

        var result = new RevertResult();
        result.RecordAttempt(context.Changes, 1, verified);
        Assert.True(result.ModifiedSystem);
        if (!verified)
        {
            Assert.Empty(result.RestoredSteps);
            return;
        }
        var record = Assert.Single(result.RestoredSteps);
        Assert.Equal(step.SettingId.ToString(), record.Target);
        Assert.Equal("AC 5 / DC 11", record.PreviousValue);
        Assert.Equal("AC 10 / DC 20", record.NewValue);
    }

    [Fact]
    public async Task MisfiledJournal_DoesNotExecuteStepsForAnotherSubject()
    {
        var source = new MockOptimization(Guid.NewGuid());
        var target = new MockOptimization(Guid.NewGuid());
        var token = TestContext.Current.CancellationToken;
        await _manager.AppendRevertStepAsync(
            source.Id,
            source.Name,
            new RetryableTestRevertStep(),
            token
        );
        var path = Path.Combine(Shared.RevertDirectory, $"{target.Id}.json");
        File.Copy(Path.Combine(Shared.RevertDirectory, $"{source.Id}.json"), path);
        var original = await File.ReadAllBytesAsync(path, token);

        Assert.Null(await RevertManager.GetRevertDataAsync(target.Id));
        var result = await _manager.RevertAsync(target, cancellationToken: token);
        Assert.False(result.Success);
        Assert.False(result.ModifiedSystem);
        Assert.Equal(original, await File.ReadAllBytesAsync(path, token));
        Assert.NotNull(await RevertManager.GetRevertDataAsync(source.Id));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    public async Task MalformedHistory_AllowsRefreshAndSuccessfulRevert(string steps)
    {
        var item = new MockOptimization(Guid.NewGuid());
        var sibling = new MockOptimization(Guid.NewGuid());
        var token = TestContext.Current.CancellationToken;
        await _manager.AppendRevertStepAsync(
            item.Id,
            item.Name,
            new RetryableTestRevertStep(),
            token
        );
        ChangeRecordStore.TryWrite(new ChangeRecord { Id = sibling.Id });
        await File.WriteAllTextAsync(
            ChangeRecordStore.PathFor(item.Id),
            $$"""{"Id":"{{item.Id}}","Steps":{{steps}} }""",
            token
        );

        await OptimizationService.UpdateOptimizationStateAsync(item, sibling);
        Assert.True(item.State.HasRevertData);
        Assert.True(item.State.IsUnverified);
        Assert.True(item.State.IsUndoSelected);
        Assert.False(item.State.IsApplied);
        Assert.Empty(item.State.AppliedSummary);
        Assert.NotEmpty(sibling.State.AppliedSummary);

        var result = await CreateService().RevertAsync(item, cancellationToken: token);
        Assert.True(result.Success, result.Message);
        Assert.False(await RevertManager.IsAppliedAsync(item.Id));
        Assert.Equal(ChangeRecordOperation.Revert, ChangeRecordStore.TryRead(item.Id)?.Operation);
    }

    [Fact]
    public async Task MisfiledHistory_RetryAndRevertLeaveTheOtherReportUntouched()
    {
        var item = new MockOptimization(Guid.NewGuid());
        var other = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var failed = new Change
        {
            Index = 1,
            Name = "Test",
            Retry = _ => Task.FromResult(OpResult.Success()),
        };
        ChangeRecordStore.TryWrite(
            new ChangeRecord { Id = other, Steps = [ChangeRecord.StepOf(failed)] }
        );
        var otherPath = ChangeRecordStore.PathFor(other);
        var original = await File.ReadAllBytesAsync(otherPath, token);
        File.Copy(otherPath, ChangeRecordStore.PathFor(item.Id));

        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            [failed],
            false,
            NullLogger.Instance,
            optimizationId: item.Id
        );
        Assert.Single(retry.RecoveredSteps);
        Assert.Equal(original, await File.ReadAllBytesAsync(otherPath, token));

        await _manager.AppendRevertStepAsync(
            item.Id,
            item.Name,
            new RetryableTestRevertStep(),
            token
        );
        var result = await CreateService().RevertAsync(item, cancellationToken: token);
        Assert.True(result.Success, result.Message);
        Assert.Equal(ChangeRecordOperation.Revert, ChangeRecordStore.TryRead(item.Id)?.Operation);
        Assert.Equal(original, await File.ReadAllBytesAsync(otherPath, token));
    }
}
