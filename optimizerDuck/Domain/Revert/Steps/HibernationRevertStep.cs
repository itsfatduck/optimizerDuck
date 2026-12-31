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
///     Restores the hibernation file state captured before it was removed, through the documented
///     power information callback instead of a <c>powercfg /h</c> shell command.
/// </summary>
public class HibernationRevertStep : IRevertStep
{
    /// <summary>
    ///     Gets or sets whether the hibernation file existed before the change. Null means the
    ///     state could not be read, so there is nothing to restore and a revert leaves the
    ///     system alone instead of guessing and creating a multi gigabyte file.
    /// </summary>
    public bool? WasPresent { get; set; }

    /// <summary>Whether the state could not be read when the change was applied.</summary>
    public bool StateUnknown => WasPresent is null;

    /// <inheritdoc />
    public string Type => "Hibernation";

    /// <inheritdoc />
    public string Description =>
        StateUnknown
            ? Loc.Instance["Revert.Hibernation.Description.Unknown"]
            : Loc.Instance["Revert.Hibernation.Description"];

    /// <inheritdoc />
    public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
        Task.FromResult(
            Restore(
                context,
                logger,
                HibernationService.IsHibernationFilePresent,
                HibernationService.SetHibernationFile
            )
        );

    internal bool Restore(
        RevertContext context,
        ILogger logger,
        Func<bool?> read,
        Func<bool, HibernationService.HibernationChangeResult> write
    )
    {
        // Legacy backup: keep the failed entry rather than guessing or consuming it.
        if (WasPresent is not { } present)
            throw new StepExecutionException(Description, null);

        var (before, after, request) = HibernationService.ChangeTo(present, read, write);
        if (request is not null && after == present)
            context.RecordRestore(
                ServiceStrings.HibernationName,
                "Restore hibernation file state",
                request.Succeeded
                    ? new HibernationDetail { PreviousPresent = before, NewPresent = after }
                    : null
            );

        if (request is { Succeeded: false })
        {
            var status = $"0x{request.NativeStatus:X8}";
            logger.LogWarning("[HIBERNATION][REVERT][FAIL] NTSTATUS {Status}", status);
            throw new StepExecutionException(
                Loc.Instance["Revert.Hibernation.Error.RestoreFailed", status],
                request.ExceptionText
            );
        }

        if (after != present)
            throw new StepExecutionException(
                Loc.Instance["Revert.Error.StepFailed"],
                before is null
                    ? ServiceStrings.HibernationErrorReadFailed
                    : ServiceStrings.HibernationErrorVerifyFailed
            );

        return true;
    }

    /// <inheritdoc />
    public JsonObject ToData()
    {
        return new JsonObject
        {
            [nameof(WasPresent)] = WasPresent is { } present ? JsonValue.Create(present) : null,
        };
    }

    /// <summary>
    ///     Deserializes a <see cref="HibernationRevertStep" /> from JSON data. Files written
    ///     before this change always carry a boolean; a missing or null value means the state was
    ///     not known, which restores nothing.
    /// </summary>
    public static HibernationRevertStep FromData(JsonObject data)
    {
        var token = data[nameof(WasPresent)];
        return new HibernationRevertStep
        {
            WasPresent = JsonNodeHelpers.TryGetBool(token, out var present) ? present : null,
        };
    }
}
