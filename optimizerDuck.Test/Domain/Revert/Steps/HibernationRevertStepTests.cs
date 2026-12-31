using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Dialogs;

namespace optimizerDuck.Test.Domain.Revert.Steps;

public class HibernationRevertStepTests
{
    [Fact]
    public void ToData_And_FromData_RoundTripBothKnownStates()
    {
        foreach (var present in new[] { true, false })
        {
            var original = new HibernationRevertStep { WasPresent = present };

            var restored = HibernationRevertStep.FromData(original.ToData());

            Assert.Equal(present, restored.WasPresent);
        }
    }

    [Fact]
    public void FromData_PayloadWrittenBeforeTheChange_KeepsItsBoolean()
    {
        var payload = JsonNode.Parse("""{ "WasPresent": true }""")!.AsObject();

        Assert.True(HibernationRevertStep.FromData(payload).WasPresent);
    }

    [Fact]
    public void FromData_MissingOrNullState_MeansUnknown()
    {
        Assert.Null(HibernationRevertStep.FromData(new JsonObject()).WasPresent);
        Assert.Null(
            HibernationRevertStep
                .FromData(new JsonObject { [nameof(HibernationRevertStep.WasPresent)] = null })
                .WasPresent
        );
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"WasPresent":null}""")]
    public async Task LegacyUnknownUndo_FailsWithAnExplanationAndKeepsTheBackup(string data)
    {
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Shared.RevertDirectory);
        var path = Path.Combine(Shared.RevertDirectory, $"{id}.json");
        var json = $$$"""
            {"SchemaVersion":1,"OptimizationId":"{{{id}}}","Steps":[{"Index":1,"Type":"Hibernation","Data":{{{data}}}}]}
            """;
        await File.WriteAllTextAsync(path, json, token);
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        )
        {
            StepReaders = new Dictionary<string, Func<JsonObject, IRevertStep>>
            {
                ["Hibernation"] = payload => new NonMutatingUndo(
                    HibernationRevertStep.FromData(payload)
                ),
            },
        };

        var result = await manager.RevertAsync(new MockOptimization(id), cancellationToken: token);

        Assert.False(result.Success);
        Assert.False(result.ModifiedSystem);
        var failure = Assert.Single(result.FailedSteps!);
        Assert.Equal(Loc.Instance["Revert.Hibernation.Description.Unknown"], failure.Error);
        var saved = await RevertManager.GetRevertDataAsync(id);
        Assert.NotNull(saved);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(data), Assert.Single(saved.Steps)!.Data));
    }

    [Theory]
    [InlineData(true, true, true, true, true, false)]
    [InlineData(true, null, true, true, false, false)]
    [InlineData(true, false, true, true, true, true)]
    [InlineData(false, true, true, false, true, true)]
    [InlineData(true, false, true, false, false, false)]
    [InlineData(true, false, true, null, false, false)]
    [InlineData(true, false, false, true, false, true)]
    public void Restore_RequiresKnownTargetStateAndReportsObservedMutation(
        bool target,
        bool? before,
        bool nativeSuccess,
        bool? after,
        bool succeeds,
        bool confirmsMutation
    )
    {
        var state = before;
        var writes = 0;
        var step = new HibernationRevertStep { WasPresent = target };
        var context = TestShell.Context();
        bool Restore() =>
            step.Restore(
                context,
                NullLogger.Instance,
                () => state,
                present =>
                {
                    Assert.Equal(target, present);
                    writes++;
                    state = after;
                    return new(nativeSuccess, nativeSuccess ? 0u : 0xC0000061u);
                }
            );

        if (succeeds)
            Assert.True(Restore());
        else
            Assert.Throws<StepExecutionException>(() => Restore());
        Assert.Equal(before.HasValue && before != target ? 1 : 0, writes);
        Assert.Equal(confirmsMutation, context.Changes.HasConfirmedMutation);
        var result = new RevertResult();
        result.RecordAttempt(context.Changes, 1, succeeds);
        if (succeeds && confirmsMutation)
        {
            var stepRecord = Assert.Single(result.RestoredSteps);
            var detail = Assert.IsType<HibernationDetail>(ChangeDetailCodec.Decode(stepRecord));
            Assert.Equal(before, detail.PreviousPresent);
            Assert.Equal(after, detail.NewPresent);
            var row = new ChangeRecordStepViewModel(stepRecord, ChangeRecordOperation.Revert);
            Assert.Equal(Loc.Instance["Revert.Hibernation.Description"], row.OperationLabel);
        }
        else
            Assert.Empty(result.RestoredSteps);
    }

    private sealed class NonMutatingUndo(HibernationRevertStep step) : IRevertStep
    {
        public string Type => step.Type;
        public string Description => step.Description;

        public JsonObject ToData() => step.ToData();

        public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
            Task.FromResult(
                step.Restore(
                    context,
                    logger,
                    () =>
                        throw new InvalidOperationException(
                            "An unknown backup must not read live state."
                        ),
                    _ =>
                        throw new InvalidOperationException(
                            "An unknown backup must not write live state."
                        )
                )
            );
    }
}
