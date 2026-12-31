using optimizerDuck.Domain.Execution;

namespace optimizerDuck.Domain.Revert;

/// <summary>
///     Represents the result of a revert operation, including success status,
///     a human-readable message, and details about any steps that failed.
/// </summary>
public class RevertResult : IMutationResult
{
    private readonly List<ChangeRecordStep> _restoredSteps = [];
    private bool _modifiedSystem;

    internal IReadOnlyList<ChangeRecordStep> RestoredSteps => _restoredSteps;

    internal void RecordAttempt(ChangeSet changes, int attempt, bool verified)
    {
        _modifiedSystem |= changes.HasConfirmedMutation;

        foreach (var change in changes.SuccessfulSteps)
        {
            // A composite step can verify one restore before a later one fails.
            var confirmed = change.Kind switch
            {
                ChangeKind.Change => verified,
                ChangeKind.Irreversible => change.Detail is not null,
                _ => false,
            };
            if (!confirmed)
                continue;

            _restoredSteps.Add(
                ChangeRecord.StepOf(change) with
                {
                    Index = _restoredSteps.Count + 1,
                    Attempt = attempt,
                    Kind = ChangeKind.Change,
                    RecordedDuringRevert = true,
                }
            );
        }
    }

    /// <inheritdoc />
    public bool ModifiedSystem
    {
        get => _modifiedSystem;
        init => _modifiedSystem = value;
    }

    /// <summary>
    ///     Gets or sets a value that indicates whether the revert was fully successful.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    ///     Gets or sets a human-readable message describing the result.
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the list of steps that failed during the revert operation.
    /// </summary>
    public List<Change> FailedSteps { get; set; } = [];

    /// <summary>
    ///     Gets or sets a value that indicates whether the revert failed completely
    ///     (that is, all individual steps failed).
    /// </summary>
    public bool AllStepsFailed { get; set; }

    /// <summary>
    ///     Gets or sets a value that indicates whether the steps ran but the revert data could
    ///     not be cleaned up, for example because the file lock timed out. The leftover file is
    ///     retried on the next revert.
    /// </summary>
    public bool CleanupFailed { get; set; }
}

/// <summary>Cancellation arrived after a restore step had already changed the system.</summary>
internal sealed class RevertCancelledAfterMutationException(CancellationToken token)
    : OperationCanceledException(token);
