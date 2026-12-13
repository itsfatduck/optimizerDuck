using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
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

    private sealed class CountingStep : IRevertStep
    {
        public int Calls { get; private set; }
        public string Type => "JournalTest";
        public string Description => Type;

        public JsonObject ToData() => new();

        public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
            Task.FromResult(++Calls > 1);
    }

    private static RevertManager CreateManager(CountingStep step) =>
        new(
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
        var step = new CountingStep();
        var json = $$$"""
            {"SchemaVersion":1,"OptimizationId":"{{{id}}}","Steps":[
            {"Index":1,"Type":"JournalTest","Data":{"original":1}},
            {"Index":1,"Type":"JournalTest","Data":{"original":2}}]}
            """;
        await File.WriteAllTextAsync(path, json, token);
        var result = await CreateManager(step)
            .RevertAsync(new MockOptimization(id), cancellationToken: token);

        Assert.False(result.Success);
        Assert.Equal(0, step.Calls);
        Assert.Equal(json, await File.ReadAllTextAsync(path, token));
    }
}
