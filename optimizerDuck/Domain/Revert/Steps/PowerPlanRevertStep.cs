using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Revert.Steps;

/// <summary>
/// Restores the previous active power scheme and verifies that the installed
/// optimizerDuck scheme is gone unless both ids refer to the same scheme.
/// </summary>
public class PowerPlanRevertStep : IRevertStep
{
    public Guid PreviousSchemeId { get; set; }

    public Guid InstalledSchemeId { get; set; }

    /// <inheritdoc />
    public string Type => "PowerPlan";

    /// <inheritdoc />
    public string Description => Loc.Instance["Revert.PowerPlan.Description", PreviousSchemeId];

    /// <inheritdoc />
    public Task<bool> ExecuteAsync(RevertContext context, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        var powerPlans = context.PowerPlans;

        if (PreviousSchemeId == Guid.Empty && InstalledSchemeId == Guid.Empty)
            throw new StepExecutionException(
                Loc.Instance["Revert.PowerPlan.Error.NothingToDo"],
                ""
            );

        // An interrupted cleanup can be retried after the user has chosen another plan.
        var ownsPlan = InstalledSchemeId != Guid.Empty && InstalledSchemeId != PreviousSchemeId;
        var restore = PreviousSchemeId != Guid.Empty;
        if (ownsPlan && restore)
        {
            var current = powerPlans.GetActiveSchemeId();
            if (current is null)
                throw new StepExecutionException(
                    Loc.Instance["Revert.PowerPlan.Error.VerifyFailed", PreviousSchemeId],
                    null
                );
            restore = current == InstalledSchemeId;
        }
        if (restore)
        {
            var activation = powerPlans.SetActiveScheme(PreviousSchemeId, logger);
            var setActive = activation.Result;
            if (!setActive.Ok)
                throw new StepExecutionException(
                    Loc.Instance["Revert.PowerPlan.Error.RestoreFailed", setActive.Error ?? ""],
                    setActive.ErrorDetail
                );
            var active = powerPlans.GetActiveSchemeId();
            if (active is null)
                throw new StepExecutionException(
                    Loc.Instance["Revert.PowerPlan.Error.VerifyFailed", PreviousSchemeId],
                    null
                );
            if (active.Value != PreviousSchemeId)
                throw new StepExecutionException(
                    Loc.Instance[
                        "Revert.PowerPlan.Error.VerifyMismatch",
                        PreviousSchemeId,
                        active.Value
                    ],
                    null
                );
            if (activation.PreviousSchemeId is Guid previous && previous != PreviousSchemeId)
                context.RecordRestore(
                    ServiceStrings.PowerPlanName,
                    $"Restore active power plan {PreviousSchemeId}",
                    new PowerPlanActivateDetail
                    {
                        PlanName = PreviousSchemeId.ToString(),
                        PreviousPlanName = previous.ToString(),
                        NewPlanName = PreviousSchemeId.ToString(),
                    }
                );
        }

        if (ownsPlan)
        {
            var exists = powerPlans.ProbeSchemeExists(InstalledSchemeId);
            if (exists is null)
                throw CleanupFailure($"PowerEnumerate failed for {InstalledSchemeId}.");
            if (exists.Value)
            {
                var deleted = powerPlans.DeleteScheme(InstalledSchemeId, logger);
                if (!deleted.Ok)
                    throw new StepExecutionException(
                        Loc.Instance["Revert.PowerPlan.Error.DeleteFailed", deleted.Error ?? ""],
                        deleted.ErrorDetail
                    );
                var remaining = powerPlans.ProbeSchemeExists(InstalledSchemeId);
                if (remaining is not false)
                    throw CleanupFailure(
                        remaining is true
                            ? $"Power scheme {InstalledSchemeId} still exists."
                            : $"PowerEnumerate failed after deleting {InstalledSchemeId}."
                    );
                context.RecordRestore(
                    ServiceStrings.PowerPlanName,
                    $"Remove power plan {InstalledSchemeId}",
                    new PowerPlanInstallDetail { PlanName = InstalledSchemeId.ToString() }
                );
            }
        }

        return Task.FromResult(true);
    }

    private StepExecutionException CleanupFailure(string detail) =>
        new(Loc.Instance["Revert.PowerPlan.Error.DeleteFailed", InstalledSchemeId], detail);

    /// <inheritdoc />
    public JsonObject ToData()
    {
        return new JsonObject
        {
            [nameof(PreviousSchemeId)] = PreviousSchemeId.ToString(),
            [nameof(InstalledSchemeId)] = InstalledSchemeId.ToString(),
        };
    }

    public static PowerPlanRevertStep FromData(JsonNode? data)
    {
        if (data is not JsonObject obj)
            throw new StepExecutionException("Invalid PowerPlan revert data.", "");
        if (
            !Guid.TryParse(
                JsonNodeHelpers.AsString(obj[nameof(PreviousSchemeId)]),
                out var previous
            )
            || !Guid.TryParse(
                JsonNodeHelpers.AsString(obj[nameof(InstalledSchemeId)]),
                out var installed
            )
        )
            throw new StepExecutionException("Invalid PowerPlan revert data.", "");
        return new PowerPlanRevertStep
        {
            PreviousSchemeId = previous,
            InstalledSchemeId = installed,
        };
    }
}
