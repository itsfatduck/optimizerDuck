using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using Xunit;

namespace optimizerDuck.Test.Services;

public class OptimizationServiceIntegrationTests : IDisposable
{
    private class PartialFailureOptimization : StubOptimization
    {
        private int _stepCount;
        private readonly bool _shouldFail;

        public override string OptimizationKey => "PartialFailureTest";
        public override string Name => "Partial Failure Test";
        public override string ShortDescription => "Tests partial failure scenarios";

        public PartialFailureOptimization(bool shouldFail = false)
        {
            _shouldFail = shouldFail;
        }

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            context.Changes.Add("Step 1", "Step 1", true, new TestRevertStep { StepId = 1 });
            _stepCount++;

            if (_shouldFail)
            {
                context.Changes.Add("Step 2", "Step 2", false, error: "Simulated failure");
                _stepCount++;
            }

            if (!_shouldFail)
            {
                context.Changes.Add("Step 3", "Step 3", true, new TestRevertStep { StepId = 3 });
                _stepCount++;
            }

            var success = !_shouldFail;
            return Task.FromResult(
                success ? ApplyResult.True() : ApplyResult.False("Step 2 failed intentionally")
            );
        }
    }

    private class TestRevertStep : IRevertStep
    {
        public int StepId { get; init; }
        public string Type => "Test";
        public string Description => $"Revert step {StepId}";

        public Task<bool> ExecuteAsync(RevertContext _, ILogger logger)
        {
            return Task.FromResult(true);
        }

        public JsonObject ToData()
        {
            return new JsonObject { ["StepId"] = StepId };
        }
    }

    private class NothingToDoOptimization : StubOptimization
    {
        public override string OptimizationKey => "NothingToDoReportTest";
        public override string Name => "Nothing to do report test";
        public override string ShortDescription => "Records only a skip";

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            context.Changes.AddSkip("Service", "Service 'x' is already configured");
            return Task.FromResult(context.Changes.ToApplyResult());
        }
    }

    private class RegistryStepOptimization : StubOptimization
    {
        public string KeyPath { get; init; } = string.Empty;

        public override string OptimizationKey => "RegistryStepReportTest";
        public override string Name => "Registry step report test";
        public override string ShortDescription => "Writes one registry value";

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            // A real provider, so the recorded step is one the revert manager can actually run.
            RegistryService.Write(context, new RegistryItem(KeyPath, "Reported", 1));
            return Task.FromResult(context.Changes.ToApplyResult());
        }
    }

    private readonly List<Guid> _testOptimizationIds = new();

    public OptimizationServiceIntegrationTests() { }

    public void Dispose()
    {
        foreach (var id in _testOptimizationIds)
        {
            foreach (
                var path in new[]
                {
                    Path.Combine(Shared.RevertDirectory, id + ".json"),
                    ChangeRecordStore.PathFor(id),
                    ChangeRecordStore.PathFor(id) + ".tmp",
                }
            )
            {
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch { }
            }
        }
    }

    [Fact]
    public async Task ApplyAsync_WithSuccess_SavesRevertDataCorrectly()
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var revertManager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var optimizationService = new OptimizationService(
            TestRunner.New(revertManager),
            revertManager,
            loggerFactory,
            null!,
            new SystemRestoreService(NullLogger<SystemRestoreService>.Instance),
            NullLogger<OptimizationService>.Instance
        );

        var optimization = new PartialFailureOptimization(shouldFail: false);
        _testOptimizationIds.Add(optimization.Id);
        var progress = new Progress<ProcessingProgress>();

        var result = await optimizationService.ApplyAsync(
            optimization,
            progress,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(OptimizationSuccessResult.Success, result.Status);

        var revertData = await RevertManager.GetRevertDataAsync(optimization.Id);
        Assert.NotNull(revertData);
        Assert.Equal(2, revertData.Steps.Count(s => s != null));
    }

    [Fact]
    public async Task UpdateOptimizationStateAsync_WithMissingData_HandlesGracefully()
    {
        var optimizations = new IOptimization[]
        {
            new PartialFailureOptimization(shouldFail: false),
            new PartialFailureOptimization(shouldFail: true),
        };

        // These optimizations have never been applied, so no revert data exists
        await OptimizationService.UpdateOptimizationStateAsync(optimizations);

        Assert.False(optimizations[0].State.IsApplied);
        Assert.False(optimizations[1].State.IsApplied);
    }

    [Fact]
    public async Task RetryFailedStepsAsync_WithRetryableSteps_Succeeds()
    {
        var failedSteps = new List<Change>
        {
            new()
            {
                Index = 1,
                Name = "Test",
                Description = "Failed step",
                Ok = false,
                Error = "Temporary failure",
                Retry = _ => Task.FromResult(OpResult.Success()),
            },
        };

        var logger = NullLogger.Instance;
        var recoveredSteps = await OptimizationService.RetryFailedStepsAsync(
            failedSteps,
            false,
            logger,
            null
        );

        Assert.Empty(recoveredSteps);
    }

    [Fact]
    public async Task RetryFailedStepsAsync_WithNonRetryableSteps_RemainsFailed()
    {
        var failedSteps = new List<Change>
        {
            new()
            {
                Index = 1,
                Name = "Test",
                Description = "Failed step",
                Ok = false,
                Error = "Permanent failure",
                Retry = null,
            },
        };

        var logger = NullLogger.Instance;
        var remainingFailed = await OptimizationService.RetryFailedStepsAsync(
            failedSteps,
            false,
            logger,
            null
        );

        Assert.Single(remainingFailed);
    }

    [Fact]
    public async Task ApplyAsync_WritesAReportOfWhatItDid()
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var revertManager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var optimizationService = new OptimizationService(
            TestRunner.New(revertManager),
            revertManager,
            loggerFactory,
            null!,
            new SystemRestoreService(NullLogger<SystemRestoreService>.Instance),
            NullLogger<OptimizationService>.Instance
        );
        var optimization = new PartialFailureOptimization(shouldFail: false);
        _testOptimizationIds.Add(optimization.Id);

        var result = await optimizationService.ApplyAsync(
            optimization,
            new Progress<ProcessingProgress>(),
            TestContext.Current.CancellationToken
        );

        var record = ChangeRecordStore.TryRead(optimization.Id);
        Assert.NotNull(record);
        Assert.Equal(result.Status.ToString(), record.Outcome);
        Assert.Equal(2, record.ChangedCount);
        Assert.Equal(0, record.FailedCount);
    }

    [Fact]
    public async Task ApplyAsync_NothingToDo_WritesAReportWithoutRevertData()
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var revertManager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var optimizationService = new OptimizationService(
            TestRunner.New(revertManager),
            revertManager,
            loggerFactory,
            null!,
            new SystemRestoreService(NullLogger<SystemRestoreService>.Instance),
            NullLogger<OptimizationService>.Instance
        );
        var optimization = new NothingToDoOptimization();
        _testOptimizationIds.Add(optimization.Id);

        var result = await optimizationService.ApplyAsync(
            optimization,
            new Progress<ProcessingProgress>(),
            TestContext.Current.CancellationToken
        );

        // Nothing changed, so there is nothing to undo, but the run is still recorded.
        Assert.Equal(OptimizationSuccessResult.NothingToDo, result.Status);
        Assert.Null(await RevertManager.GetRevertDataAsync(optimization.Id));
        var record = ChangeRecordStore.TryRead(optimization.Id);
        Assert.NotNull(record);
        Assert.Single(record.Steps);
        Assert.Equal(ChangeKind.Skip, record.Steps[0].Kind);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RevertAsync_RecordsEachRestoredValueInOrder(bool reapply, bool retry)
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var revertManager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var optimizationService = new OptimizationService(
            TestRunner.New(revertManager),
            revertManager,
            loggerFactory,
            null!,
            new SystemRestoreService(NullLogger<SystemRestoreService>.Instance),
            NullLogger<OptimizationService>.Instance
        );
        var key = $@"HKCU\Software\TestOptimizerDuckReport_{Guid.NewGuid():N}";
        var optimization = new RegistryStepOptimization { KeyPath = key };
        _testOptimizationIds.Add(optimization.Id);

        var call = new OpCall { Logger = NullLogger.Instance };
        var options = new Dictionary<string, string> { ["Mode"] = "FastStartupOnly" };
        var token = TestContext.Current.CancellationToken;
        try
        {
            if (retry)
                await revertManager.AppendRevertStepAsync(
                    optimization.Id,
                    optimization.Name,
                    new RetryableTestRevertStep { RemainingFailures = 1 },
                    token
                );
            if (reapply)
                Assert.True(RegistryService.Write(call, new RegistryItem(key, "Reported", 2)).Ok);
            await optimizationService.ApplyAsync(
                optimization,
                new Progress<ProcessingProgress>(),
                options,
                token
            );
            Assert.Equal(
                ChangeRecordOperation.Apply,
                ChangeRecordStore.TryRead(optimization.Id)?.Operation
            );

            if (reapply)
            {
                Assert.True(RegistryService.Write(call, new RegistryItem(key, "Reported", 3)).Ok);
                await optimizationService.ApplyAsync(
                    optimization,
                    new Progress<ProcessingProgress>(),
                    options,
                    token
                );
            }
            var revert = await optimizationService.RevertAsync(
                optimization,
                new Progress<ProcessingProgress>(),
                TestContext.Current.CancellationToken
            );

            if (retry)
            {
                Assert.False(revert.Success);
                var retried = await OptimizationService.RetryRevertStepsAsync(
                    optimization,
                    revert,
                    revert.FailedSteps,
                    NullLogger.Instance,
                    new Progress<ProcessingProgress>()
                );
                Assert.Empty(retried.FailedSteps);
                Assert.Single(retried.RecoveredSteps);
            }
            else
                Assert.True(revert.Success, revert.Message);
            var record = ChangeRecordStore.TryRead(optimization.Id);
            Assert.NotNull(record);
            Assert.Equal(ChangeRecordOperation.Revert, record.Operation);
            Assert.NotNull(record.RevertedAt);
            var desktop = SystemInfo.Unknown with
            {
                Windows = SystemInfo.Unknown.Windows with { DeviceKind = DeviceKind.Desktop },
            };
            var startup = new PowerManagement.DisableHibernateAndFastStartup
            {
                OwnerType = typeof(PowerManagement),
            };
            Assert.Equal(
                "FastStartupOnly",
                Assert.Single(startup.GetOptions(desktop, record.SelectedOptions)).DefaultValue
            );
            Assert.Equal(reapply ? 2 : 1, record.ChangedCount);
            Assert.Equal(
                reapply ? 2 : 0,
                RegistryService.Read<int>(new RegistryItem(key, "Reported"))
            );
            if (reapply)
            {
                Assert.Collection(
                    record.Steps,
                    first => Assert.Equal(("1", "3"), (first.PreviousValue, first.NewValue)),
                    last => Assert.Equal(("3", "2"), (last.PreviousValue, last.NewValue))
                );
            }
        }
        finally
        {
            RegistryService.DeleteSubKeyTree(
                new OpCall { Logger = NullLogger.Instance },
                new RegistryItem(key)
            );
        }
    }
}
