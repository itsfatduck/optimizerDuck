using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Services.OptimizationServices;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.Managers;

public class RevertJournalTests
{
    private static RevertManager CreateManager() =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    [InlineData("", true, true)]
    public async Task LegacyRegistryDefaultUndo_OnlyDeletesWhenV1IsUnambiguous(
        string? recordedName,
        bool hasDefault,
        bool succeeds
    )
    {
        var nativePath = $@"Software\TestOptimizerDuckRegistryV1_{Guid.NewGuid():N}";
        var target = JsonSerializer.Serialize($@"HKCU\{nativePath}");
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);
        var file = Path.Combine(Shared.RevertDirectory, $"{id}.json");
        var data = $$$"""
            {"Action":"NoPreviousValue","Path":{{{target}}},"Name":{{{JsonSerializer.Serialize(
                recordedName
            )}}},"Kind":"Unknown","CreatedSubKeys":[{{{target}}}],"Value":null}
            """;
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(nativePath))
                if (hasDefault)
                    key.SetValue("", "possibly external", RegistryValueKind.String);

            await WriteRegistryV1Async(file, id, data, token);
            var result = await CreateManager()
                .RevertAsync(new MockOptimization(id), cancellationToken: token);

            Assert.Equal(succeeds, result.Success);
            using var remaining = Registry.CurrentUser.OpenSubKey(nativePath);
            if (succeeds)
            {
                Assert.Null(remaining);
                Assert.False(File.Exists(file));
            }
            else
            {
                Assert.NotNull(remaining);
                Assert.Equal("possibly external", remaining.GetValue(""));
                Assert.Contains(
                    "Review that value manually",
                    Assert.Single(result.FailedSteps!).ErrorDetail
                );
                await AssertRegistryV1RetainedAsync(id, data);
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(nativePath, false);
        }
    }

    [Theory]
    [InlineData("\"42\"", true)]
    [InlineData("\"not a number\"", false)]
    [InlineData("[]", false)]
    public async Task LegacyRegistryDWordUndo_DoesNotCoerceBadBackupToZero(
        string savedValue,
        bool restores
    )
    {
        var nativePath = $@"Software\TestOptimizerDuckRegistryV1_{Guid.NewGuid():N}";
        var target = JsonSerializer.Serialize($@"HKCU\{nativePath}");
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);
        var file = Path.Combine(Shared.RevertDirectory, $"{id}.json");
        var data = $$$"""
            {"Action":"RestorePrevious","Path":{{{target}}},"Name":"V","Kind":"DWord","Value":{{{savedValue}}}}
            """;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(nativePath);
            key.SetValue("V", "42", RegistryValueKind.String);
            await WriteRegistryV1Async(file, id, data, token);
            var result = await CreateManager()
                .RevertAsync(new MockOptimization(id), cancellationToken: token);

            Assert.Equal(restores, result.Success);
            if (restores)
            {
                Assert.Equal(42, key.GetValue("V"));
                Assert.Equal(RegistryValueKind.DWord, key.GetValueKind("V"));
                Assert.False(File.Exists(file));
            }
            else
            {
                Assert.Equal("42", key.GetValue("V"));
                Assert.Equal(RegistryValueKind.String, key.GetValueKind("V"));
                await AssertRegistryV1RetainedAsync(id, data);
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(nativePath, false);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData(27)]
    public async Task HotkeyUndo_LeavesUnreadableFlagsAloneAndRetriesAgainstTheLatestValue(
        object? replacement
    )
    {
        using var registry = new TestRegistryKey();
        using var key = Registry.CurrentUser.CreateSubKey(registry.NativePath);
        key.SetValue("Flags", "30");
        var call = new OpCall { Logger = NullLogger.Instance };
        var flags = new RegistryItem(registry.Path, "Flags");
        Assert.True(RegistryService.WriteStringFlag(call, flags, 4, enabled: false).Ok);
        Assert.Equal("26", key.GetValue("Flags"));

        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var manager = CreateManager();
        try
        {
            await manager.SaveRevertDataAsync(call.Changes, id, "Test", token);
            if (replacement is null)
                key.DeleteValue("Flags");
            else
                key.SetValue("Flags", replacement);

            var result = await manager.RevertAsync(
                new MockOptimization(id),
                cancellationToken: token
            );
            Assert.False(result.Success);
            Assert.False(result.ModifiedSystem);
            Assert.Equal(replacement, key.GetValue("Flags"));
            Assert.True(await RevertManager.IsAppliedAsync(id));

            key.SetValue("Flags", "27");
            var retry = Assert.Single(result.FailedSteps).Retry;
            Assert.NotNull(retry);
            Assert.True((await retry(new OpCall { Logger = NullLogger.Instance })).Ok);
            Assert.Equal("31", key.GetValue("Flags"));
            Assert.False(await RevertManager.IsAppliedAsync(id));
        }
        finally
        {
            await manager.RemoveRevertDataAsync(id);
        }
    }

    private static Task WriteRegistryV1Async(
        string file,
        Guid id,
        string data,
        CancellationToken token
    ) =>
        File.WriteAllTextAsync(
            file,
            $$$"""
            {"SchemaVersion":1,"OptimizationId":"{{{id}}}","Steps":[{"Index":1,"Type":"Registry","Data":{{{data}}}}]}
            """,
            token
        );

    private static async Task AssertRegistryV1RetainedAsync(Guid id, string data)
    {
        RevertData? saved = await RevertManager.GetRevertDataAsync(id);
        Assert.NotNull(saved);
        Assert.Equal(1, saved.SchemaVersion);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(data), Assert.Single(saved.Steps)!.Data));
    }

    private sealed class CountingStep : ServiceRevertStep, IRevertStep
    {
        private readonly int _failures;
        private readonly Action? _onSuccess;
        public int Calls { get; private set; }

        public CountingStep(int failures = 1, string? target = null, Action? onSuccess = null)
        {
            _failures = failures;
            ServiceName = target ?? Guid.NewGuid().ToString("N");
            _onSuccess = onSuccess;
        }

        Task<bool> IRevertStep.ExecuteAsync(RevertContext context, ILogger logger)
        {
            if (++Calls <= _failures)
                return Task.FromResult(false);
            _onSuccess?.Invoke();
            return Task.FromResult(true);
        }
    }

    private static RevertManager CreateManager(IRevertStep step, params IRevertStep[] following)
    {
        var steps = new Queue<IRevertStep>([step, .. following]);
        return CreateManager(step.Type, _ => steps.TryDequeue(out var next) ? next : step);
    }

    private static RevertManager CreateManager(string type, Func<JsonObject, IRevertStep> read) =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        )
        {
            StepReaders = new Dictionary<string, Func<JsonObject, IRevertStep>> { [type] = read },
        };

    [Fact]
    public async Task CheckpointFailure_RemainsAfterTheNewestStepRecovers()
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var newest = new CountingStep();
        var middle = new CountingStep(0);
        var oldest = new CountingStep(0);
        var manager = CreateManager(newest, middle, oldest);
        foreach (var step in new[] { oldest, middle, newest })
            await manager.AppendRevertStepAsync(id, "journal", step, token);

        var path = Path.Combine(Shared.RevertDirectory, $"{id}.json");
        RevertResult result;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            result = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);

        Assert.True(result.CleanupFailed);
        Assert.False(result.Success);
        Assert.False(result.AllStepsFailed);
        Assert.Equal(0, oldest.Calls);
        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            result.FailedSteps,
            true,
            NullLogger.Instance
        );
        Assert.Single(retry.RecoveredSteps);
        var checkpoint = Assert.Single(retry.FailedSteps);
        Assert.Null(checkpoint.Retry);
        Assert.Equal(2, checkpoint.Index);
        Assert.Equal(1, middle.Calls);
        var data = await RevertManager.GetRevertDataAsync(id);
        Assert.Equal([1, 2], data!.Steps.OfType<RevertStepData>().Select(s => s.Index));
    }

    [Fact]
    public async Task Retry_RecoversOlderEntryWhileNewerFailureRemains()
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var newest = new CountingStep(2);
        var older = new CountingStep();
        var manager = CreateManager(newest, older);
        await manager.AppendRevertStepAsync(id, "journal", older, token);
        await manager.AppendRevertStepAsync(id, "journal", newest, token);
        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);

        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            failed.FailedSteps,
            true,
            NullLogger.Instance
        );

        Assert.Equal(1, Assert.Single(retry.RecoveredSteps).Index);
        Assert.Equal(2, Assert.Single(retry.FailedSteps).Index);
        var data = await RevertManager.GetRevertDataAsync(id);
        Assert.Equal(2, Assert.Single(data!.Steps.OfType<RevertStepData>()).Index);

        var last = await OptimizationService.RetryFailedStepsWithResultsAsync(
            retry.FailedSteps,
            true,
            NullLogger.Instance
        );
        Assert.Empty(last.FailedSteps);
        Assert.False(await RevertManager.IsAppliedAsync(id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OverlappingWrites_RestoreOriginalAfterRetryOrReload(bool reload)
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var writes = new List<string>();
        var latest = new CountingStep(1, "Example", () => writes.Add("intermediate"))
        {
            OriginalStartupType = ServiceStartupType.Manual,
        };
        var first = new CountingStep(0, "EXAMPLE", () => writes.Add("original"));
        var other = new CountingStep(0, "Example2", () => writes.Add("independent"));
        var manager = CreateManager(latest, first, other);
        await manager.AppendRevertStepAsync(id, "journal", other, token);
        await manager.AppendRevertStepAsync(id, "journal", first, token);
        await manager.AppendRevertStepAsync(id, "journal", latest, token);

        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);

        Assert.False(failed.Success);
        Assert.False(failed.AllStepsFailed);
        Assert.Equal(["independent"], writes);
        Assert.Equal([3, 2], failed.FailedSteps.Select(change => change.Index));
        var saved = await RevertManager.GetRevertDataAsync(id);
        Assert.NotNull(saved);
        Assert.Equal([2, 3], saved.Steps.OfType<RevertStepData>().Select(s => s.Index));
        var deferred = failed.FailedSteps[1].Retry;
        Assert.NotNull(deferred);
        Assert.False((await deferred(new OpCall { Logger = NullLogger.Instance })).Ok);
        Assert.Equal(0, first.Calls);

        if (reload)
        {
            var fresh = CreateManager("Service", data =>
            {
                var savedStep = ServiceRevertStep.FromData(data);
                var label = (savedStep.ServiceName, savedStep.OriginalStartupType) switch
                {
                    ("Example", ServiceStartupType.Manual) => "intermediate",
                    ("EXAMPLE", ServiceStartupType.Automatic) => "original",
                    _ => throw new InvalidOperationException("Unexpected saved operation"),
                };
                return new CountingStep(0, savedStep.ServiceName, () => writes.Add(label));
            });
            var next = await fresh.RevertAsync(new MockOptimization(id), cancellationToken: token);
            Assert.True(next.Success);
        }
        else
        {
            var next = await OptimizationService.RetryFailedStepsWithResultsAsync(
                failed.FailedSteps,
                true,
                NullLogger.Instance
            );
            Assert.Empty(next.FailedSteps);
            Assert.Equal([3, 2], next.RecoveredSteps.Select(change => change.Index));
        }

        Assert.Equal(["independent", "intermediate", "original"], writes);
        Assert.False(await RevertManager.IsAppliedAsync(id));
    }

    private sealed class UsbBatch(List<string> calls, bool fail = false)
        : UsbPowerRevertStep,
            IRevertStep
    {
        Task<bool> IRevertStep.ExecuteAsync(RevertContext context, ILogger logger)
        {
            calls.Add(string.Concat(States.Select(s => s.InstanceName)));
            var success = !fail;
            fail = false;
            return Task.FromResult(success);
        }
    }

    [Fact]
    public async Task RevertAsync_OverlappingBatchesDeferTransitively()
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var calls = new List<string>();
        var x = new UsbBatch(calls, true) { States = [new() { InstanceName = "X" }] };
        var both = new UsbBatch(calls)
        {
            States = [new() { InstanceName = "X" }, new() { InstanceName = "Y" }],
        };
        var y = new UsbBatch(calls) { States = [new() { InstanceName = "Y" }] };
        var manager = CreateManager(x, both, y);
        await manager.AppendRevertStepAsync(id, "journal", y, token);
        await manager.AppendRevertStepAsync(id, "journal", both, token);
        await manager.AppendRevertStepAsync(id, "journal", x, token);

        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);
        Assert.Equal([3, 2, 1], failed.FailedSteps.Select(change => change.Index));
        Assert.Equal(["X"], calls);

        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            failed.FailedSteps,
            true,
            NullLogger.Instance
        );
        Assert.Empty(retry.FailedSteps);
        Assert.Equal(["X", "X", "XY", "Y"], calls);
        Assert.False(await RevertManager.IsAppliedAsync(id));
    }

    [Fact]
    public async Task RepeatedFailure_KeepsTheOlderWritePending()
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var newest = new CountingStep(2, "same");
        var older = new CountingStep(0, "same");
        var manager = CreateManager(newest, older);
        await manager.AppendRevertStepAsync(id, "journal", older, token);
        await manager.AppendRevertStepAsync(id, "journal", newest, token);

        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);
        var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
            failed.FailedSteps,
            true,
            NullLogger.Instance
        );

        Assert.Empty(retry.RecoveredSteps);
        Assert.Equal([2, 1], retry.FailedSteps.Select(change => change.Index));
        Assert.Equal(0, older.Calls);
        var next = await OptimizationService.RetryFailedStepsWithResultsAsync(
            retry.FailedSteps,
            true,
            NullLogger.Instance
        );
        Assert.Empty(next.FailedSteps);
        Assert.Equal(1, older.Calls);
        Assert.False(await RevertManager.IsAppliedAsync(id));
    }

    [Fact]
    public void RegistryOrder_RespectsAliasesDefaultNamesAndSubtreeBoundaries()
    {
        const string key = @"HKCU\Software\Example";
        var value = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = key,
            Name = null,
        };
        var alias = new RegistryRevertStep
        {
            Action = RevertAction.NoPreviousValue,
            Path = @"HKEY_CURRENT_USER\Software\\EXAMPLE\",
            Name = "",
        };
        var named = new RegistryRevertStep
        {
            Action = RevertAction.NoPreviousValue,
            Path = key,
            Name = "Foo",
        };
        var created = new RegistryRevertStep
        {
            Action = RevertAction.CleanupCreatedKeys,
            Path = key + @"\Child",
            CreatedSubKeys = [key],
        };
        var sibling = new RegistryRevertStep { Action = RevertAction.DeleteKey, Path = key + "2" };
        Assert.True(RevertOrder.Overlaps(value, alias));
        var userAlias = new RegistryRevertStep
        {
            Action = RevertAction.NoPreviousValue,
            Path = @"HKU\S-1-5-21-1-2-3-1000\Software\Example",
            Name = "",
        };
        Assert.True(RevertOrder.Overlaps(value, userAlias));
        Assert.False(RevertOrder.Overlaps(value, named));
        Assert.True(RevertOrder.Overlaps(named, created));
        Assert.False(RevertOrder.Overlaps(created, sibling));
        Assert.True(
            RevertOrder.Overlaps(
                created,
                new RegistryRevertStep
                {
                    Action = RevertAction.RestoreKeyTree,
                    Path = key + @"\Other",
                    SubSteps = [alias],
                }
            )
        );
    }

    [Fact]
    public void PowerAndTaskOrder_UsesOnlySharedTargets()
    {
        var plan = new PowerPlanRevertStep { InstalledSchemeId = Guid.NewGuid() };
        var setting = new PowerSettingRevertStep
        {
            SchemeId = plan.InstalledSchemeId,
            SettingId = Guid.NewGuid(),
        };
        var independent = new PowerSettingRevertStep
        {
            SchemeId = plan.InstalledSchemeId,
            SettingId = Guid.NewGuid(),
        };
        Assert.True(RevertOrder.Overlaps(plan, setting));
        Assert.True(RevertOrder.Overlaps(setting, plan));
        Assert.False(RevertOrder.Overlaps(setting, independent));
        Assert.True(
            RevertOrder.Overlaps(
                new ScheduledTaskRevertStep { FullPath = @"\Example\A" },
                new ScheduledTaskRevertStep { FullPath = @"EXAMPLE\a" }
            )
        );
        Assert.True(
            RevertOrder.Overlaps(
                new ShellRevertStep { Command = "unrelated-looking" },
                new ShellRevertStep { Command = "opaque" }
            )
        );
    }

    [Fact]
    public async Task Retry_RefusesToPassANewlyAppendedEntry()
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var step = new CountingStep();
        var manager = CreateManager(step);
        await manager.AppendRevertStepAsync(id, "journal", step, token);
        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);
        await manager.AppendRevertStepAsync(id, "journal", step, token);

        var retry = Assert.Single(failed.FailedSteps).Retry!;
        Assert.False((await retry(new OpCall { Logger = NullLogger.Instance })).Ok);
        Assert.Equal(1, step.Calls);
    }

    [Fact]
    public async Task RetryFromPreviousGenerationLeavesIdenticalReplacementUntouched()
    {
        var id = Guid.NewGuid();
        var step = new CountingStep();
        var manager = CreateManager(step);
        var token = TestContext.Current.CancellationToken;
        await manager.AppendRevertStepAsync(id, "journal", step, token);
        var failed = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);
        var retry = Assert.Single(failed.FailedSteps!).Retry!;

        Assert.True(
            (await manager.RevertAsync(new MockOptimization(id), cancellationToken: token)).Success
        );
        await manager.AppendRevertStepAsync(id, "journal", step, token);
        await retry(new OpCall { Logger = NullLogger.Instance });

        Assert.Equal(2, step.Calls);
        var saved = await RevertManager.GetRevertDataAsync(id);
        Assert.Equal(1, Assert.Single(saved!.Steps)!.Index);
    }

    [Fact]
    public async Task DuplicateLegacyIndexesPreserveBothOriginalEntries()
    {
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Shared.RevertDirectory);
        var path = Path.Combine(Shared.RevertDirectory, $"{id}.json");
        var token = TestContext.Current.CancellationToken;
        var step = new CountingStep(0);
        string Serialize(int secondIndex) =>
            JsonSerializer.Serialize(
                new
                {
                    SchemaVersion = 1,
                    OptimizationId = id,
                    Steps = new[]
                    {
                        new
                        {
                            Index = 1,
                            step.Type,
                            Data = step.ToData(),
                        },
                        new
                        {
                            Index = secondIndex,
                            step.Type,
                            Data = step.ToData(),
                        },
                    },
                }
            );
        var json = Serialize(1);
        await File.WriteAllTextAsync(path, json, token);
        var result = await CreateManager(step)
            .RevertAsync(new MockOptimization(id), cancellationToken: token);

        Assert.False(result.Success);
        Assert.Equal(0, step.Calls);
        Assert.Equal(json, await File.ReadAllTextAsync(path, token));

        await File.WriteAllTextAsync(path, Serialize(2), token);
        var valid = await CreateManager(step)
            .RevertAsync(new MockOptimization(id), cancellationToken: token);
        Assert.True(valid.Success);
        Assert.Equal(2, step.Calls);
    }
}
