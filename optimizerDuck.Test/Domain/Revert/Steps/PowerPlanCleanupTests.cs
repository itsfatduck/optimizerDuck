using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Power;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Dialogs;

namespace optimizerDuck.Test.Domain.Revert.Steps;

public class PowerPlanCleanupTests
{
    private const uint NoMoreItems = 259;
    private readonly Guid _previous = Guid.NewGuid();
    private readonly Guid _installed = Guid.NewGuid();

    [Fact]
    public void ProbeSchemeExists_FindsActiveAndConfirmsMissingScheme()
    {
        var plans = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        var active = plans.GetActiveSchemeId();
        Assert.NotNull(active);
        Assert.True(plans.ProbeSchemeExists(active.Value));
        Assert.False(plans.ProbeSchemeExists(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleanupAfterReload_PreservesNewChoice(bool installed)
    {
        var original = NewStep();
        var failed = new Plans(_installed, (5, Guid.Empty));
        var context = TestShell.Context() with { PowerPlans = failed };

        await Assert.ThrowsAsync<StepExecutionException>(() =>
            original.ExecuteAsync(context, context.Logger)
        );
        Assert.Equal(_previous, failed.GetActiveSchemeId());

        var selected = Guid.NewGuid();
        var current = new Plans(selected);
        if (installed)
            current.Reads.Enqueue((0, _installed));
        current.Reads.Enqueue((NoMoreItems, Guid.Empty));
        var retry = TestShell.Context() with { PowerPlans = current };
        var restored = PowerPlanRevertStep.FromData(original.ToData());
        Assert.True(await restored.ExecuteAsync(retry, retry.Logger));
        Assert.Empty(current.Activations);
        Assert.Equal(selected, current.GetActiveSchemeId());
        Assert.Equal(installed, current.Deletions.Contains(_installed));
        Assert.Empty(current.Reads);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(234)]
    [InlineData(2)]
    public async Task ExecuteAsync_EnumerationInterrupted_LeavesCleanupForRetry(int error)
    {
        var plans = new Plans(_installed, (0, _previous), ((uint)error, Guid.Empty));
        var context = TestShell.Context() with { PowerPlans = plans };
        var step = NewStep();

        await Assert.ThrowsAsync<StepExecutionException>(() =>
            step.ExecuteAsync(context, context.Logger)
        );

        Assert.Equal(_previous, plans.GetActiveSchemeId());
        Assert.Equal(_previous, Assert.Single(plans.Activations));
        Assert.Empty(plans.Deletions);
        Assert.Single(context.Changes.Changes);

        plans.Reads.Enqueue((0, _installed));
        plans.Reads.Enqueue((0, _previous));
        plans.Reads.Enqueue((NoMoreItems, Guid.Empty));
        var retry = TestShell.Context() with { PowerPlans = plans };
        Assert.True(await step.ExecuteAsync(retry, retry.Logger));
        Assert.Single(plans.Activations);
        Assert.Equal(_installed, Assert.Single(plans.Deletions));
        Assert.Single(retry.Changes.Changes);
        Assert.Empty(plans.Reads);

        var history = new RevertResult();
        history.RecordAttempt(context.Changes, 1, verified: false);
        history.RecordAttempt(retry.Changes, 2, verified: true);
        Assert.Equal(2, history.RestoredSteps.Count);
        Assert.Equal(1, history.RestoredSteps[0].Attempt);
        Assert.Equal(_previous.ToString(), history.RestoredSteps[0].NewValue);
        Assert.Equal(2, history.RestoredSteps[1].Attempt);
        Assert.Equal(_installed.ToString(), history.RestoredSteps[1].Target);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_DeleteUnverified_RetryAcceptsConfirmedAbsence(bool stillPresent)
    {
        var plans = new Plans(
            _previous,
            (0, _installed),
            stillPresent ? (0u, _installed) : (5u, Guid.Empty)
        );
        var context = TestShell.Context() with { PowerPlans = plans };
        var step = NewStep();

        await Assert.ThrowsAsync<StepExecutionException>(() =>
            step.ExecuteAsync(context, context.Logger)
        );

        Assert.Empty(plans.Activations);
        Assert.Equal(_installed, Assert.Single(plans.Deletions));
        Assert.Empty(plans.Reads);

        plans.Reads.Enqueue((0, _previous));
        plans.Reads.Enqueue((NoMoreItems, Guid.Empty));
        var retry = TestShell.Context() with { PowerPlans = plans };
        Assert.True(await step.ExecuteAsync(retry, retry.Logger));
        Assert.Empty(plans.Activations);
        Assert.Single(plans.Deletions);
        Assert.False(retry.Changes.HasConfirmedMutation);
    }

    [Fact]
    public async Task ExecuteAsync_InstalledSchemeAlreadyAbsent_RequiresCompletedEnumeration()
    {
        var plans = new Plans(_previous, (0, _previous), (NoMoreItems, Guid.Empty));
        var context = TestShell.Context() with { PowerPlans = plans };

        Assert.True(await NewStep().ExecuteAsync(context, context.Logger));

        Assert.Empty(plans.Deletions);
        Assert.Empty(plans.Reads);
        Assert.False(context.Changes.HasConfirmedMutation);
    }

    [Fact]
    public async Task ExecuteAsync_SameScheme_NeverDeletesTheRestoredPlan()
    {
        var plans = new Plans(_previous, (0, _previous));
        var context = TestShell.Context() with { PowerPlans = plans };
        var step = NewStep();
        step.InstalledSchemeId = _previous;

        Assert.True(await step.ExecuteAsync(context, context.Logger));

        Assert.Empty(plans.Deletions);
        Assert.Single(plans.Reads);
        Assert.False(context.Changes.HasConfirmedMutation);
    }

    [Fact]
    public async Task ExecuteAsync_OrphanedImport_DeletesByIdAndVerifiesAbsence()
    {
        var plans = new Plans(_previous, (0, _installed), (NoMoreItems, Guid.Empty));
        var context = TestShell.Context() with { PowerPlans = plans };
        var step = NewStep();
        step.PreviousSchemeId = Guid.Empty;

        Assert.True(await step.ExecuteAsync(context, context.Logger));

        Assert.Empty(plans.Activations);
        Assert.Equal(_installed, Assert.Single(plans.Deletions));
        Assert.Empty(plans.Reads);
        Assert.True(context.Changes.HasConfirmedMutation);
    }

    [Fact]
    public async Task VerifiedRestoration_ReportsActivationAndCleanupSeparately()
    {
        var plans = new Plans(_installed, (0, _installed), (NoMoreItems, Guid.Empty));
        var context = TestShell.Context() with { PowerPlans = plans };
        var outcome = new RevertResult();

        var verified = await NewStep().ExecuteAsync(context, context.Logger);
        outcome.RecordAttempt(context.Changes, 1, verified);

        Assert.True(verified);
        Assert.True(outcome.ModifiedSystem);
        Assert.Equal(2, outcome.RestoredSteps.Count);
        var activation = outcome.RestoredSteps[0];
        Assert.Equal(_installed.ToString(), activation.PreviousValue);
        Assert.Equal(_previous.ToString(), activation.NewValue);
        var activationRow = new ChangeRecordStepViewModel(activation, ChangeRecordOperation.Revert);
        Assert.Contains(_previous.ToString(), activationRow.OperationLabel);
        Assert.Contains(activationRow.Fields, field => field.Value == _installed.ToString());
        Assert.DoesNotContain(activationRow.Fields, field => field.Value == _previous.ToString());
        var cleanup = outcome.RestoredSteps[1];
        Assert.Equal(_installed.ToString(), cleanup.Target);
        var row = new ChangeRecordStepViewModel(cleanup, ChangeRecordOperation.Revert);
        Assert.DoesNotContain(row.Fields, field => field.Value == _installed.ToString());
        Assert.Equal(
            Loc.Instance["Optimizer.Details.Op.PowerPlanUninstall", _installed.ToString()],
            row.OperationLabel
        );
    }

    private PowerPlanRevertStep NewStep() =>
        new() { PreviousSchemeId = _previous, InstalledSchemeId = _installed };

    private sealed class Plans(Guid active, params (uint Error, Guid Id)[] reads)
        : PowerPlanService(NullLogger<PowerPlanService>.Instance)
    {
        public Queue<(uint Error, Guid Id)> Reads { get; } = new(reads);
        public List<Guid> Activations { get; } = [];
        public List<Guid> Deletions { get; } = [];

        public override Guid? GetActiveSchemeId() => active;

        public override ActivationResult SetActiveScheme(Guid schemeId, ILogger? logger = null)
        {
            var previous = active;
            if (schemeId != active)
            {
                Activations.Add(schemeId);
                active = schemeId;
            }
            return new(OpResult.Success(), previous);
        }

        internal override (uint Error, Guid Id) ReadPowerGuid(
            uint access,
            Guid? schemeId,
            Guid? subgroupId,
            uint index
        ) => Reads.Dequeue();

        public override OpResult DeleteScheme(Guid schemeId, ILogger? logger = null)
        {
            Deletions.Add(schemeId);
            return OpResult.Success();
        }
    }
}
