using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services;

[CollectionDefinition(nameof(OperationShutdownTests), DisableParallelization = true)]
public sealed class OperationShutdownCollection;

[Collection(nameof(OperationShutdownTests))]
public class OperationShutdownTests
{
    private static OperationRunner Runner() =>
        TestRunner.New(
            new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            )
        );

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloseDuringBatchFinalizesOnlyChangesBeforeCancellation(bool wrote)
    {
        var subject = new OperationSubject(Guid.NewGuid(), "ShutdownTest", "Shutdown test");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = TestContext.Current.CancellationToken;
        var run = Runner()
            .RunAsync(
                new OperationRequest(
                    subject,
                    subject.Key,
                    NullLogger.Instance,
                    RevertPersistence.Enabled,
                    async (_, context) =>
                    {
                        if (wrote)
                            context.Changes.Add("Test", "First write", true, new MockRevertStep());
                        entered.SetResult();
                        await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
                        return context.Changes.ToApplyResult();
                    }
                ),
                new Progress<ProcessingProgress>(),
                token
            );

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        try
        {
            await OperationLifetime.Shared.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            var record = ChangeRecordStore.TryRead(subject.Id);
            Assert.NotNull(record);
            Assert.Equal(wrote ? 1 : 0, record.ChangedCount);
            Assert.Equal(wrote, await RevertManager.IsAppliedAsync(subject.Id));
            Assert.Equal(
                wrote ? OptimizationSuccessResult.PartialSuccess : OptimizationSuccessResult.Failed,
                (await run).Status
            );
        }
        finally
        {
            OperationLifetime.Shared.Reopen();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloseDuringUndoSerializationAwaitsHistoryEvenWhenPersistenceFails(bool fail)
    {
        var subject = new OperationSubject(Guid.NewGuid(), "ShutdownTest", "Shutdown test");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var token = TestContext.Current.CancellationToken;
        var run = Task.Run(
            () =>
                Runner()
                    .RunAsync(
                        new OperationRequest(
                            subject,
                            subject.Key,
                            NullLogger.Instance,
                            RevertPersistence.Enabled,
                            (_, context) =>
                            {
                                context.Changes.Add(
                                    "Test",
                                    "Write",
                                    true,
                                    new BlockingStep(entered, release, fail)
                                );
                                return Task.FromResult(context.Changes.ToApplyResult());
                            }
                        ),
                        new Progress<ProcessingProgress>(),
                        token
                    ),
            token
        );
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        try
        {
            var drained = OperationLifetime.Shared.StopAsync();
            Assert.False(drained.IsCompleted);
            release.Set();
            await drained.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(1, ChangeRecordStore.TryRead(subject.Id)!.ChangedCount);
            Assert.Equal(!fail, await RevertManager.IsAppliedAsync(subject.Id));
            Assert.Equal(
                fail ? OptimizationSuccessResult.PartialSuccess : OptimizationSuccessResult.Success,
                (await run).Status
            );
            await OperationLifetime.Shared.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally
        {
            release.Set();
            OperationLifetime.Shared.Reopen();
        }
    }

    private sealed class BlockingStep(
        TaskCompletionSource entered,
        ManualResetEventSlim release,
        bool fail
    ) : IRevertStep
    {
        public string Type => "ShutdownTest";
        public string Description => Type;

        public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
            Task.FromResult(true);

        public JsonObject ToData()
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException();
            if (fail)
                throw new IOException("Test serialization failure");
            return new JsonObject();
        }
    }
}
