using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.Managers;

public class RevertManagerTests
{
    [Fact]
    public async Task IsAppliedAsync_And_GetRevertDataAsync_HandleMissingFile()
    {
        var id = Guid.NewGuid();

        var isApplied = await RevertManager.IsAppliedAsync(id);
        var data = await RevertManager.GetRevertDataAsync(id);

        Assert.False(isApplied);
        Assert.Null(data);
    }

    [Fact]
    public async Task GetRevertDataAsync_ReadsValidPayload()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        var payload = new RevertData
        {
            OptimizationId = id,
            OptimizationName = "TestOptimization",
            AppliedAt = DateTime.UtcNow,
            Steps = Array.Empty<RevertStepData?>(),
        };

        try
        {
            var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData);
            await File.WriteAllTextAsync(path, json, cancellationToken);

            var data = await RevertManager.GetRevertDataAsync(id);

            Assert.NotNull(data);
            Assert.Equal(id, data!.OptimizationId);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task IsAppliedAsync_WithInvalidJson_CountsAsApplied()
    {
        // A file that exists but cannot be parsed still counts as applied: treating it as
        // untouched would invite a fresh apply over the only copy of the backup.
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            await File.WriteAllTextAsync(path, "{ invalid json }", cancellationToken);

            var isApplied = await RevertManager.IsAppliedAsync(id);

            Assert.True(isApplied);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Shared.RevertDirectory, id + ".json*"))
                File.Delete(file);
        }
    }

    [Fact]
    public async Task RevertAsync_WithInvalidJson_ReturnsFailure()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            await File.WriteAllTextAsync(path, "{ invalid json }", cancellationToken);

            var manager = new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            );
            var op = new MockOptimization(id);
            var result = await manager.RevertAsync(
                op,
                cancellationToken: TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task RevertAsync_WithPartialStepFailures_ReturnsFailure_And_KeepsRemainingFailedStepsInFile()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        var payload = new RevertData
        {
            OptimizationId = id,
            OptimizationName = "TestOptimization",
            AppliedAt = DateTime.UtcNow,
            Steps = new RevertStepData?[]
            {
                new()
                {
                    Index = 1,
                    Type = RetryableTestRevertStep.StepType,
                    Data = new RetryableTestRevertStep().ToData(),
                },
                new()
                {
                    Index = 2,
                    Type = "Shell",
                    Data = new ShellRevertStep
                    {
                        ShellType = ShellType.CMD,
                        Command = "exit 1",
                    }.ToData(),
                },
            },
        };

        try
        {
            var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData);
            await File.WriteAllTextAsync(path, json, cancellationToken);

            var manager = new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            );
            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
            Assert.False(result.ModifiedSystem);
            Assert.True(File.Exists(path));
            var failedStep = Assert.Single(result.FailedSteps);
            Assert.Equal(2, failedStep.Index);
            Assert.NotNull(failedStep.Retry);

            var updatedData = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(updatedData);
            Assert.Null(updatedData!.Steps[0]);
            Assert.NotNull(updatedData.Steps[1]);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task RevertAsync_WithAllStepFailures_LeavesFileForAnotherAttempt()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        var payload = new RevertData
        {
            OptimizationId = id,
            OptimizationName = "TestOptimization",
            AppliedAt = DateTime.UtcNow,
            Steps = new RevertStepData?[]
            {
                new()
                {
                    Index = 1,
                    Type = "Shell",
                    Data = new ShellRevertStep
                    {
                        ShellType = ShellType.CMD,
                        Command = "exit 1",
                    }.ToData(),
                },
            },
        };

        try
        {
            var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData);
            await File.WriteAllTextAsync(path, json, cancellationToken);

            var manager = new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            );
            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
            Assert.True(result.AllStepsFailed);
            Assert.True(File.Exists(path));
            var failedStep = Assert.Single(result.FailedSteps);
            Assert.NotNull(failedStep.Retry);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task RevertAsync_WithPartialFailures_RetryingFailedStep_RemovesStepFromRevertData()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        var payload = new RevertData
        {
            OptimizationId = id,
            OptimizationName = "TestOptimization",
            AppliedAt = DateTime.UtcNow,
            Steps = new RevertStepData?[]
            {
                new()
                {
                    Index = 1,
                    Type = "Shell",
                    Data = new ShellRevertStep
                    {
                        ShellType = ShellType.CMD,
                        Command = "exit 0",
                    }.ToData(),
                },
                new()
                {
                    Index = 2,
                    Type = RetryableTestRevertStep.StepType,
                    Data = new RetryableTestRevertStep
                    {
                        StepId = Guid.NewGuid().ToString("N"),
                        RemainingFailures = 1,
                    }.ToData(),
                },
            },
        };

        try
        {
            var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData);
            await File.WriteAllTextAsync(path, json, cancellationToken);

            var manager = new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            );
            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
            Assert.True(File.Exists(path));

            var failedStep = Assert.Single(result.FailedSteps);
            Assert.NotNull(failedStep.Retry);
            Assert.True((await failedStep.Retry!(new OpCall { Logger = NullLogger.Instance })).Ok);

            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveRevertDataAsync_SecondSave_AppendsWithoutLosingFirstSave()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

        var first = new ChangeSet();
        first.Add("Test", "First", true, new RetryableTestRevertStep { StepId = "first" });

        var second = new ChangeSet();
        second.Add("Test", "Second", true, new RetryableTestRevertStep { StepId = "second" });

        try
        {
            await manager.SaveRevertDataAsync(
                first,
                id,
                "Test",
                TestContext.Current.CancellationToken
            );
            await manager.SaveRevertDataAsync(
                second,
                id,
                "Test",
                TestContext.Current.CancellationToken
            );

            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            Assert.Equal(2, data!.Steps.Length);
            string?[] ids = data
                .Steps.Where(s => s != null)
                .Select(s => s!.Data[nameof(RetryableTestRevertStep.StepId)]?.ToString())
                .ToArray();
            Assert.Equal(new string?[] { "first", "second" }, ids);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveRevertDataAsync_DuplicatePayload_BothEntriesPersist()
    {
        // Two identical executions both persist: dropping one would lose revert coverage.
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

        var changes = new ChangeSet();
        changes.Add("One", "One", true, new RetryableTestRevertStep { StepId = "same" });
        changes.Add("Two", "Two", true, new RetryableTestRevertStep { StepId = "same" });

        try
        {
            await manager.SaveRevertDataAsync(
                changes,
                id,
                "Test",
                TestContext.Current.CancellationToken
            );

            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            Assert.Equal(2, data!.Steps.Length);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task RevertAsync_UnknownStepType_FailsLoudlyAndKeepsFile()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        Directory.CreateDirectory(Shared.RevertDirectory);
        var cancellationToken = TestContext.Current.CancellationToken;

        var payload = new RevertData
        {
            OptimizationId = id,
            OptimizationName = "TestOptimization",
            AppliedAt = DateTime.UtcNow,
            Steps =
            [
                new RevertStepData
                {
                    Index = 1,
                    Type = "NoSuchStepType",
                    Data = new JsonObject { ["foo"] = "bar" },
                },
            ],
        };

        try
        {
            await File.WriteAllTextAsync(
                path,
                JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData),
                cancellationToken
            );

            var manager = new RevertManager(
                NullLogger<RevertManager>.Instance,
                TestShell.New(),
                new PowerPlanService(NullLogger<PowerPlanService>.Instance),
                TimeProvider.System
            );
            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: TestContext.Current.CancellationToken
            );

            Assert.False(result.Success);
            Assert.Single(result.FailedSteps);
            Assert.Contains("NoSuchStepType", result.FailedSteps[0].Error);
            // The unloadable entry is kept for a future version, not deleted.
            Assert.True(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void RemoveOrphanedTempFiles_DeletesTmpKeepsJson()
    {
        Directory.CreateDirectory(Shared.RevertDirectory);
        var tmp = Path.Combine(Shared.RevertDirectory, Guid.NewGuid() + ".json.tmp");
        var json = Path.Combine(Shared.RevertDirectory, Guid.NewGuid() + ".json");

        try
        {
            File.WriteAllText(tmp, "{}");
            File.WriteAllText(json, "{}");

            RevertManager.RemoveOrphanedTempFiles(NullLogger.Instance);

            Assert.False(File.Exists(tmp));
            Assert.True(File.Exists(json));
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
            if (File.Exists(json))
                File.Delete(json);
        }
    }

    [Fact]
    public async Task LoadAsync_PathTraversalSiblingDirectory_ReturnsNull()
    {
        var siblingDir = Shared.RevertDirectory.TrimEnd(Path.DirectorySeparatorChar) + "Sibling";
        Directory.CreateDirectory(siblingDir);
        var siblingFile = Path.Combine(siblingDir, $"{Guid.NewGuid()}.json");
        var cancellationToken = TestContext.Current.CancellationToken;

        try
        {
            var payload = new RevertData
            {
                OptimizationId = Guid.NewGuid(),
                OptimizationName = "Test",
                AppliedAt = DateTime.UtcNow,
                Steps = [],
            };
            await File.WriteAllTextAsync(
                siblingFile,
                JsonSerializer.Serialize(payload, AppJsonContext.Default.RevertData),
                cancellationToken
            );

            var loadMethod = typeof(RevertManager).GetMethod(
                "LoadAsync",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
            );
            Assert.NotNull(loadMethod);

            var task = (Task<RevertData?>)loadMethod!.Invoke(null, [siblingFile, null])!;
            var result = await task;

            Assert.Null(result);
        }
        finally
        {
            if (File.Exists(siblingFile))
                File.Delete(siblingFile);
            if (Directory.Exists(siblingDir))
                Directory.Delete(siblingDir);
        }
    }

    [Fact]
    public void BuildStepRegistry_DoesNotThrowOnCorruptedStepOrTypesWithoutDefaultConstructor()
    {
        var buildMethod = typeof(RevertManager).GetMethod(
            "BuildStepRegistry",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
        );
        Assert.NotNull(buildMethod);

        var registry =
            (Dictionary<string, Func<JsonObject, IRevertStep>>)buildMethod!.Invoke(null, null)!;
        Assert.NotNull(registry);
        Assert.True(registry.ContainsKey("Registry"));
        Assert.True(registry.ContainsKey("Service"));
        Assert.True(registry.ContainsKey("ScheduledTask"));
        Assert.True(registry.ContainsKey("Shell"));
    }
}

public class MockOptimization(Guid id) : StubOptimization
{
    public override Guid Id => id;
    public override string OptimizationKey => "TestOptimization";
    public override string Name => "TestOptimization";
    public override string ShortDescription => "Mock description";

    public override Task<ApplyResult> ApplyAsync(
        IProgress<ProcessingProgress> progress,
        OptimizationContext context
    )
    {
        return Task.FromResult(ApplyResult.True());
    }
}

/// <summary>
///     Pins that the writer keeps only steps carrying compensation: a change recorded without one
///     produces no file, and the run that recorded it is the place the defect is reported.
/// </summary>
public class RevertManagerChangeGuardTests
{
    [Fact]
    public async Task SaveRevertDataAsync_ChangeWithoutCompensation_WritesNoFile()
    {
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var changes = new ChangeSet();
        changes.Add("Registry", "wrote a value", true, null);

        try
        {
            await manager.SaveRevertDataAsync(
                changes,
                id,
                "GuardTestOptimization",
                TestContext.Current.CancellationToken
            );

            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}

/// <summary>
///     Pins what a cancelled revert leaves behind and that two writes for one item keep every step
///     they were given.
/// </summary>
public class RevertCancellationAndConcurrencyTests
{
    private static RevertManager NewManager() =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

    private static void Cleanup(Guid id)
    {
        foreach (var file in Directory.GetFiles(Shared.RevertDirectory, id + ".json*"))
            File.Delete(file);
    }

    [Fact]
    public async Task RevertAsync_CancelledAfterTheFirstStep_KeepsOnlyTheUnfinishedEntry()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            var changes = new ChangeSet();
            changes.Add("Registry", "wrote the first value", true, new MockRevertStep());
            var key = $@"Software\TestOptimizerDuck{id:N}";
            using (var fixture = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key))
                fixture.SetValue("Value", 1);
            changes.Add(
                "Registry",
                "wrote the second value",
                true,
                new RegistryRevertStep
                {
                    Action = RevertAction.NoPreviousValue,
                    Path = $@"HKCU\{key}",
                    Name = "Value",
                }
            );
            await NewManager()
                .SaveRevertDataAsync(changes, id, "CancellationTest", cancellationToken);

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken
            );
            // The first report cancels after the token check, so the first step still runs.
            var progress = new CancellingProgress(cancellation);

            await Assert.ThrowsAsync<RevertCancelledAfterMutationException>(() =>
                NewManager().RevertAsync(new MockOptimization(id), progress, cancellation.Token)
            );

            var kept = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(kept);
            Assert.Equal(1, Assert.Single(kept!.Steps, s => s != null)!.Index);

            // Running it again from a live token finishes the job and removes the file.
            var result = await NewManager()
                .RevertAsync(new MockOptimization(id), null, cancellationToken);

            Assert.True(result.Success);
            Assert.False(File.Exists(path));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(
                $@"Software\TestOptimizerDuck{id:N}",
                false
            );
            Cleanup(id);
        }
    }

    [Fact]
    public async Task SaveRevertDataAsync_TwoRunsAtOnce_KeepEveryStepWithItsOwnIndex()
    {
        var id = Guid.NewGuid();
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            var first = new ChangeSet();
            first.Add("Registry", "wrote the first value", true, new MockRevertStep());
            var second = new ChangeSet();
            second.Add("Registry", "wrote the second value", true, new MockRevertStep());

            var manager = NewManager();
            await Task.WhenAll(
                manager.SaveRevertDataAsync(first, id, "ConcurrencyTest", cancellationToken),
                manager.SaveRevertDataAsync(second, id, "ConcurrencyTest", cancellationToken)
            );

            var data = await RevertManager.GetRevertDataAsync(id);

            Assert.NotNull(data);
            var steps = data!.Steps.Where(s => s != null).Select(s => s!).ToList();
            Assert.Equal(2, steps.Count);
            Assert.Equal(2, steps.Select(s => s.Index).Distinct().Count());
            Assert.Equal([1, 2], steps.Select(s => s.Index).Order());
        }
        finally
        {
            Cleanup(id);
        }
    }

    private sealed class CancellingProgress(CancellationTokenSource cancellation)
        : IProgress<ProcessingProgress>
    {
        public void Report(ProcessingProgress value) => cancellation.Cancel();
    }
}

/// <summary>
///     Pins how revert data survives being unreadable: the bytes are kept, the item still counts
///     as applied, and a revert says which file it could not read instead of claiming none.
/// </summary>
public class RevertIntegrityTests
{
    private static RevertManager NewManager() =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

    private static void Cleanup(Guid id)
    {
        foreach (var file in Directory.GetFiles(Shared.RevertDirectory, id + ".json*"))
            File.Delete(file);
    }

    [Fact]
    public async Task SaveRevertDataAsync_UnreadableFile_IsParkedAndKeptByteForByte()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);
        const string damaged = "{ this is not valid json }";

        try
        {
            await File.WriteAllTextAsync(path, damaged, cancellationToken);

            var changes = new ChangeSet();
            changes.Add("Registry", "wrote a value", true, new MockRevertStep());

            await NewManager().SaveRevertDataAsync(changes, id, "IntegrityTest", cancellationToken);

            var parked = Directory.GetFiles(Shared.RevertDirectory, id + ".json.unreadable-*");
            Assert.Single(parked);
            Assert.Equal(damaged, await File.ReadAllTextAsync(parked[0], cancellationToken));
            Assert.True(File.Exists(path));
            Assert.NotEqual(damaged, await File.ReadAllTextAsync(path, cancellationToken));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task SaveRevertDataAsync_SchemaFromAFutureBuild_IsParked()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            var future = JsonSerializer.Serialize(
                new RevertData
                {
                    SchemaVersion = 99,
                    OptimizationId = id,
                    OptimizationName = "Future",
                    AppliedAt = DateTime.UtcNow,
                    Steps = Array.Empty<RevertStepData?>(),
                },
                AppJsonContext.Default.RevertData
            );
            await File.WriteAllTextAsync(path, future, cancellationToken);

            var changes = new ChangeSet();
            changes.Add("Registry", "wrote a value", true, new MockRevertStep());

            await NewManager().SaveRevertDataAsync(changes, id, "IntegrityTest", cancellationToken);

            var parked = Directory.GetFiles(Shared.RevertDirectory, id + ".json.unreadable-*");
            Assert.Single(parked);
            Assert.Contains(
                "SchemaVersion",
                await File.ReadAllTextAsync(parked[0], cancellationToken)
            );
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task AppendingPastTheLastIndex_PreservesUndoOrderAndIdentity()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);
        var newest = Guid.NewGuid();
        var original = new RevertData
        {
            OptimizationId = id,
            Steps =
            [
                new()
                {
                    Index = int.MaxValue,
                    Type = "Newer",
                    EntryId = newest,
                },
                null,
                new() { Index = 5, Type = "Older" },
            ],
        };

        try
        {
            var json = JsonSerializer.Serialize(original, AppJsonContext.Default.RevertData);
            await File.WriteAllTextAsync(path, json, token);
            var step = new MockRevertStep();
            await NewManager().AppendRevertStepAsync(id, "Test", step, token);

            var saved = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(saved);
            var undo = saved
                .Steps.OfType<RevertStepData>()
                .OrderByDescending(s => s.Index)
                .ToList();
            Assert.Equal([step.Type, "Newer", "Older"], undo.Select(s => s.Type));
            Assert.Equal(newest, undo[1].EntryId);
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"Steps\":null")]
    public async Task Load_MissingOrNullStepArray_IsTreatedAsUnreadable(string steps)
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            var json =
                $"{{\"SchemaVersion\":1,\"OptimizationId\":\"{id}\","
                + $"\"OptimizationName\":\"IntegrityTest\"{steps}}}";
            await File.WriteAllTextAsync(path, json, cancellationToken);

            // The item was applied once, and this file is the only copy of what it held.
            Assert.True(await RevertManager.IsAppliedAsync(id));
            Assert.Null(await RevertManager.GetRevertDataAsync(id));

            var result = await NewManager()
                .RevertAsync(new MockOptimization(id), null, cancellationToken);

            Assert.False(result.Success);
            Assert.Contains(path, result.Message);

            var changes = new ChangeSet();
            changes.Add("Registry", "wrote a value", true, new MockRevertStep());
            await NewManager().SaveRevertDataAsync(changes, id, "IntegrityTest", cancellationToken);

            var parked = Directory.GetFiles(Shared.RevertDirectory, id + ".json.unreadable-*");
            Assert.Single(parked);
            Assert.Equal(json, await File.ReadAllTextAsync(parked[0], cancellationToken));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task IsAppliedAsync_CountsUnreadableAndParkedData()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            Assert.False(await RevertManager.IsAppliedAsync(id));

            await File.WriteAllTextAsync(path, "{ broken }", cancellationToken);
            Assert.True(await RevertManager.IsAppliedAsync(id));

            var parked = path + ".unreadable-20260101000000";
            File.Move(path, parked);
            Assert.True(await RevertManager.IsAppliedAsync(id));

            File.Delete(parked);
            Assert.False(await RevertManager.IsAppliedAsync(id));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RevertAsync_UnreadableData_NamesTheFileAndKeepsIt()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            await File.WriteAllTextAsync(path, "{ broken }", cancellationToken);

            var result = await NewManager()
                .RevertAsync(new MockOptimization(id), cancellationToken: cancellationToken);

            Assert.False(result.Success);
            // The path is substituted into the message, so this holds in every language.
            Assert.Contains(path, result.Message);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task SaveRevertDataAsync_FailedChangeWithCompensation_IsStillPersisted()
    {
        // A step refused after it had already changed something still needs its previous
        // state recorded, so the writer cannot require a success flag.
        var id = Guid.NewGuid();
        var changes = new ChangeSet();
        changes.Add(
            "Registry",
            "wrote a value, then the flag write was refused",
            false,
            new MockRevertStep(),
            "refused"
        );

        try
        {
            await NewManager()
                .SaveRevertDataAsync(
                    changes,
                    id,
                    "FailedStepTest",
                    TestContext.Current.CancellationToken
                );

            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            Assert.Single(data!.Steps, s => s != null);
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RetryFailedSteps_WhenTheCompensationCannotBePersisted_ReportsTheStepAsStillFailed()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var failed = new Change
        {
            Index = 1,
            Name = "Step",
            Description = "Step",
            Ok = false,
            Retry = call =>
            {
                call.Changes.Add("Registry", "wrote a value", true, new MockRevertStep());
                Directory.CreateDirectory(path);
                return Task.FromResult(OpResult.Success());
            },
        };

        try
        {
            var manager = NewManager();

            var result = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [failed],
                false,
                NullLogger.Instance,
                manager,
                id,
                "RetryTest"
            );

            Assert.Empty(result.RecoveredSteps);
            var stillFailed = Assert.Single(result.FailedSteps);
            Assert.False(stillFailed.Ok);
            Assert.True(result.ModifiedSystem);
            Assert.Null(stillFailed.Retry);
            Assert.False(string.IsNullOrEmpty(stillFailed.Error));
            Assert.False(File.Exists(Path.Combine(Shared.RevertDirectory, id + ".json")));
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path);
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RevertAsync_RetainsEarlierShellCommandWhenALaterOneFails()
    {
        var id = Guid.NewGuid();
        var manager = NewManager();
        var token = TestContext.Current.CancellationToken;
        try
        {
            foreach (var command in new[] { "exit 0", "exit 1" })
                await manager.AppendRevertStepAsync(
                    id,
                    "journal",
                    new ShellRevertStep { ShellType = ShellType.CMD, Command = command },
                    token
                );

            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: token
            );

            Assert.True(result.AllStepsFailed);
            Assert.Equal([2, 1], result.FailedSteps.Select(s => s.Index));
            var pending = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(pending);
            Assert.Equal(2, pending.Steps.Length);
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RetryFailedSteps_LatePersistenceFailureStopsTheBatch()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var attempted = new List<int>();
        Change Step(int index) =>
            new()
            {
                Index = index,
                Name = $"Step {index}",
                Description = "Step",
                Ok = false,
                Retry = call =>
                {
                    attempted.Add(index);
                    if (index == 1)
                        return Task.FromResult(OpResult.Fail("refused"));
                    call.Changes.Add("Registry", "wrote a value", true, new MockRevertStep());
                    Directory.CreateDirectory(path);
                    return Task.FromResult(OpResult.Success());
                },
            };

        try
        {
            var result = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [Step(1), Step(2), Step(3)],
                false,
                NullLogger.Instance,
                NewManager(),
                id,
                "RetryTest"
            );
            Assert.Equal([1, 2], attempted);
            Assert.Empty(result.RecoveredSteps);
            Assert.True(result.ModifiedSystem);
            Assert.Equal(3, result.FailedSteps.Count);
            Assert.All(result.FailedSteps, step => Assert.Null(step.Retry));
            Assert.Equal("refused", result.FailedSteps[0].Error);
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path);
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RevertAsync_KnownStepTypeWithUnreadablePayload_FailsLoudlyAndKeepsTheFile()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            // A registered type whose payload is missing its required fields: that entry must stay
            // loadable, so the rest of the file still reverts and the failure names the type.
            await File.WriteAllTextAsync(
                path,
                JsonSerializer.Serialize(
                    new RevertData
                    {
                        SchemaVersion = 1,
                        OptimizationId = id,
                        OptimizationName = "UnreadablePayloadTest",
                        AppliedAt = DateTime.UtcNow,
                        Steps = new RevertStepData?[]
                        {
                            new()
                            {
                                Index = 1,
                                Type = "Registry",
                                Data = new JsonObject(),
                            },
                            new()
                            {
                                Index = 2,
                                Type = "Shell",
                                Data = new JsonObject
                                {
                                    ["ShellType"] = "CMD",
                                    ["Command"] = "exit 0",
                                },
                            },
                        },
                    },
                    AppJsonContext.Default.RevertData
                ),
                cancellationToken
            );

            var result = await NewManager()
                .RevertAsync(new MockOptimization(id), cancellationToken: cancellationToken);

            Assert.False(result.Success);
            var failed = Assert.Single(result.FailedSteps);
            Assert.Equal("Registry", failed.Name);
            Assert.Contains("Registry", failed.Error ?? string.Empty);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RetryFailedSteps_PersistsEveryRecoveredCompensation()
    {
        var id = Guid.NewGuid();
        var failed = new Change
        {
            Index = 1,
            Name = "Step",
            Description = "Step",
            Ok = false,
            Retry = call =>
            {
                call.Changes.Add("Registry", "first", true, new MockRevertStep());
                call.Changes.Add("Registry", "second", true, new MockRevertStep());
                return Task.FromResult(OpResult.Success());
            },
        };

        try
        {
            var result = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [failed],
                false,
                NullLogger.Instance,
                NewManager(),
                id,
                "RetryTest"
            );

            Assert.Empty(result.FailedSteps);
            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            Assert.Equal(2, data!.Steps.Count(s => s != null));
        }
        finally
        {
            Cleanup(id);
        }
    }

    [Fact]
    public async Task RevertAsync_BackupCannotBeUpdated_ReturnsAResultWithAWarning()
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Shared.RevertDirectory, id + ".json");
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);

        try
        {
            await File.WriteAllTextAsync(
                path,
                JsonSerializer.Serialize(
                    new RevertData
                    {
                        SchemaVersion = 1,
                        OptimizationId = id,
                        OptimizationName = "LockTest",
                        AppliedAt = DateTime.UtcNow,
                        Steps = new RevertStepData?[]
                        {
                            new()
                            {
                                Index = 1,
                                Type = RetryableTestRevertStep.StepType,
                                Data = new RetryableTestRevertStep().ToData(),
                            },
                            new()
                            {
                                Index = 2,
                                Type = "Shell",
                                Data = new JsonObject
                                {
                                    ["ShellType"] = "CMD",
                                    ["Command"] = "exit 1",
                                },
                            },
                        },
                    },
                    AppJsonContext.Default.RevertData
                ),
                cancellationToken
            );

            using var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var manager = NewManager();

            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: cancellationToken
            );

            Assert.True(result.CleanupFailed);
            Assert.False(result.Success);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Cleanup(id);
        }
    }
}

public class RetryableTestRevertStep : IRevertStep
{
    public const string StepType = "RetryableTest";

    public string StepId { get; set; } = Guid.NewGuid().ToString("N");

    public int RemainingFailures { get; set; }

    public string Type => StepType;

    public string Description => $"Retryable test step {StepId}";

    public Task<bool> ExecuteAsync(RevertContext _, ILogger logger)
    {
        if (RemainingFailures > 0)
        {
            RemainingFailures--;
            throw new InvalidOperationException("planned test failure");
        }

        return Task.FromResult(true);
    }

    public JsonObject ToData()
    {
        return new JsonObject
        {
            [nameof(StepId)] = StepId,
            [nameof(RemainingFailures)] = RemainingFailures,
        };
    }

    public static RetryableTestRevertStep FromData(JsonNode? data)
    {
        return new RetryableTestRevertStep
        {
            StepId = JsonNodeHelpers.AsString(data?[nameof(StepId)])
                ?? Guid.NewGuid().ToString("N"),
            RemainingFailures = JsonNodeHelpers.GetInt32(data?[nameof(RemainingFailures)]),
        };
    }
}
