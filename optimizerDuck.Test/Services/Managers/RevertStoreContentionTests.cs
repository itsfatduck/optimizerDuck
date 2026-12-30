using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Infrastructure;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.Managers;

public class RevertStoreContentionTests
{
    private const string ParentRootVariable = "OPTIMIZERDUCK_TEST_PARENT_ROOT_ID";
    private const string SubjectVariable = "OPTIMIZERDUCK_TEST_SUBJECT_ID";

    private static RevertManager Manager() =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

    [Fact]
    public async Task TwoProcesses_ContendForOneSubjectAndPreserveBothRecords()
    {
        var token = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var root = TestAppDataFixture.RootPath;
        var start = new ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "optimizerDuck.Test.exe")
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add(
            typeof(RevertStoreContentionTests).FullName + "." + nameof(ChildProcessWriter)
        );
        start.Environment[ParentRootVariable] = Path.GetFileName(root)[
            "optimizerDuck.Test-".Length..
        ];
        start.Environment[SubjectVariable] = id.ToString("N");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var child = new Process { StartInfo = start };
        var started = false;
        Task<string>? output = null;
        Task<string>? errors = null;
        try
        {
            await Manager()
                .AppendRevertStepAsync(
                    id,
                    "Test",
                    new RetryableTestRevertStep { StepId = "original" },
                    token
                );
            var failed = new Change
            {
                Name = "Test",
                Description = "Parent retry",
                Ok = false,
                Index = 1,
                Retry = async call =>
                {
                    started = child.Start();
                    Assert.True(started);
                    output = child.StandardOutput.ReadToEndAsync(deadline.Token);
                    errors = child.StandardError.ReadToEndAsync(deadline.Token);
                    while (!File.Exists(Path.Combine(root, id + ".contended")))
                    {
                        Assert.False(child.HasExited, "Child exited before observing contention.");
                        await Task.Delay(20, deadline.Token);
                    }
                    call.Changes.Add(
                        "Test",
                        "Parent retry",
                        true,
                        new RetryableTestRevertStep { StepId = "parent" }
                    );
                    return OpResult.Success();
                },
            };
            var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [failed],
                false,
                NullLogger.Instance,
                Manager(),
                id,
                "Test"
            );
            Assert.Empty(retry.FailedSteps);

            await child.WaitForExitAsync(deadline.Token);
            Assert.True(child.ExitCode == 0, (await output!) + (await errors!));
            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            Assert.Equal(
                ["original", "parent", "child"],
                data.Steps.Select(s => s!.Data["StepId"]!.ToString())
            );
            Assert.Equal([1, 2, 3], data.Steps.Select(s => s!.Index));
        }
        finally
        {
            if (started && !child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task ChildProcessWriter()
    {
        var parentRoot = Environment.GetEnvironmentVariable(ParentRootVariable);
        if (parentRoot is null)
            Assert.Skip(
                $"Run {nameof(TwoProcesses_ContendForOneSubjectAndPreserveBothRecords)} to start the child."
            );

        var rootId = Guid.ParseExact(parentRoot, "N");
        var id = Guid.ParseExact(Environment.GetEnvironmentVariable(SubjectVariable)!, "N");
        var root = Path.Combine(Path.GetTempPath(), $"optimizerDuck.Test-{rootId:N}");
        var original = Shared.RootDirectory;
        Assert.True(Directory.Exists(root));
        try
        {
            Shared.RootDirectory = root;
            var manager = Manager();
            var runner = TestRunner.New(manager);
            var calls = 0;
            var request = new OperationRequest(
                new OperationSubject(id, "Test", "Test"),
                "Test",
                NullLogger.Instance,
                RevertPersistence.Enabled,
                (_, context) =>
                {
                    calls++;
                    context.Changes.Add(
                        "Test",
                        "Child apply",
                        true,
                        new RetryableTestRevertStep { StepId = "child" }
                    );
                    return Task.FromResult(context.Changes.ToApplyResult());
                }
            );
            var progress = new Progress<ProcessingProgress>();
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken
            );
            var snapshot = await RevertManager.GetRevertDigestAsync(id);
            Assert.NotNull(snapshot);
            var clear = manager.RemoveIfUnchangedAsync(id, snapshot);
            var revert = manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: waiting.Token
            );
            var apply = runner.RunAsync(request, progress, waiting.Token);
            try
            {
                // Each call attempts the file lock synchronously before its first retry delay.
                Assert.False(revert.IsCompleted);
                Assert.False(apply.IsCompleted);
                Assert.Equal(0, calls);
            }
            finally
            {
                await waiting.CancelAsync();
            }

            var blocked = await apply;
            Assert.IsAssignableFrom<OperationCanceledException>(blocked.Exception);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => revert);
            Assert.False(clear.IsCompleted);
            Assert.Equal(0, calls);

            await File.WriteAllTextAsync(
                Path.Combine(root, id + ".contended"),
                "",
                TestContext.Current.CancellationToken
            );
            var applied = await runner.RunAsync(
                request,
                progress,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(OptimizationSuccessResult.Success, applied.Status);
            Assert.Equal(1, calls);
            Assert.False(await clear);
        }
        finally
        {
            Shared.RootDirectory = original;
        }
        await VerifyClearDuringRevertAsync(TestContext.Current.CancellationToken);
    }

    private static async Task VerifyClearDuringRevertAsync(CancellationToken cancellationToken)
    {
        Assert.Equal(TestAppDataFixture.RootPath, Shared.RootDirectory);
        Assert.Empty(RevertManager.SnapshotAppliedIds());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        )
        {
            StepReaders = new Dictionary<string, Func<JsonObject, IRevertStep>>
            {
                [RetryableTestRevertStep.StepType] = data => new ClearOverlapStep(
                    data["StepId"]!.ToString() == "block",
                    entered,
                    resume,
                    cancellationToken
                ),
            },
        };
        foreach (var id in new[] { Guid.NewGuid(), Guid.NewGuid() })
        {
            var changes = new ChangeSet();
            changes.Add("Test", "Fails", true, new RetryableTestRevertStep { StepId = "fail" });
            changes.Add("Test", "Blocks", true, new RetryableTestRevertStep { StepId = "block" });
            await manager.SaveRevertDataAsync(changes, id, "Test", cancellationToken);
        }
        var ids = RevertManager.SnapshotAppliedIds().Order().ToArray();
        var sentinelPath = Path.Combine(Shared.RevertDirectory, ids[0] + ".json");
        var revert = manager.RevertAsync(
            new MockOptimization(ids[1]),
            cancellationToken: cancellationToken
        );
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        var clear = RevertManager.ClearAllRevertDataAsync(NullLogger.Instance);
        try
        {
            // Clear snapshots every journal before deleting its first file.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            while (File.Exists(sentinelPath))
                await Task.Delay(10, deadline.Token);
            Assert.False(clear.IsCompleted);
        }
        finally
        {
            resume.TrySetResult();
        }

        Assert.False((await revert).Success);
        await clear;
        var remaining = await RevertManager.GetRevertDataAsync(ids[1]);
        Assert.NotNull(remaining);
        Assert.Equal(
            "fail",
            Assert.Single(remaining.Steps, s => s != null)!.Data["StepId"]!.ToString()
        );
    }

    private sealed class ClearOverlapStep(
        bool blocks,
        TaskCompletionSource entered,
        TaskCompletionSource resume,
        CancellationToken token
    ) : IRevertStep
    {
        public string Type => RetryableTestRevertStep.StepType;
        public string Description => Type;

        public JsonObject ToData() => new() { ["StepId"] = blocks ? "block" : "fail" };

        public async Task<bool> ExecuteAsync(RevertContext context, ILogger logger)
        {
            if (!blocks)
                return false;
            entered.SetResult();
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
            return true;
        }
    }
}
