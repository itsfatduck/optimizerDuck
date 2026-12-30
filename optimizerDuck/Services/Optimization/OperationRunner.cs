using System.IO;
using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Services.Optimization;

/// <summary>
///     Runs the lifecycle every system-changing run takes: it invokes the work, classifies the
///     outcome from the recorded steps, writes the record, and persists revert data when asked.
/// </summary>
public class OperationRunner(
    RevertManager revertManager,
    SystemInfoService systemInfoService,
    StreamService streamService,
    ShellService shellService,
    PowerPlanService powerPlanService,
    ILogger<OperationRunner> logger
)
{
    private readonly ILogger _logger = logger;

    /// <summary>Executes one run and writes what it did to the record store.</summary>
    /// <param name="request">The run to execute.</param>
    /// <param name="progress">The progress reporter the run writes to.</param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>The classified outcome of the run.</returns>
    public async Task<OptimizationResult> RunAsync(
        OperationRequest request,
        IProgress<ProcessingProgress> progress,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);

        bool entered = false;
        try
        {
            using var operation = OperationLifetime.Shared.Enter(cancellationToken);
            cancellationToken = operation.Token;
            return await RevertSubjectLock
                .RunAsync(
                    request.Subject.Id,
                    () =>
                    {
                        entered = true;
                        return RunAndRecordAsync(request, progress, cancellationToken);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
            when (cancellationToken.IsCancellationRequested
                || ex.CancellationToken.IsCancellationRequested
            )
        {
            return new OptimizationResult
            {
                Status = OptimizationSuccessResult.Failed,
                Message = Loc.Instance["Common.OperationCancelled"],
                Exception = ex,
            };
        }
        catch (Exception ex) when (!entered && ex is IOException or UnauthorizedAccessException)
        {
            var changes = new ChangeSet();
            RecordRunFailure(changes, request, ex);
            _logger.LogError(ex, "Failed to lock subject {Id} for apply", request.Subject.Id);
            return new OptimizationResult
            {
                Status = OptimizationSuccessResult.Failed,
                Message = Loc.Instance["Optimization.Apply.Error.Failed", request.DisplayName],
                Exception = ex,
                FailedSteps = [.. changes.FailedSteps],
            };
        }
    }

    private async Task<OptimizationResult> RunAndRecordAsync(
        OperationRequest request,
        IProgress<ProcessingProgress> progress,
        CancellationToken cancellationToken
    )
    {
        var changes = new ChangeSet();
        var result = await RunCoreAsync(request, changes, progress, cancellationToken)
            .ConfigureAwait(false);

        // Best effort, after the result is decided: the record must never change what a run
        // reports about the machine.
        ChangeRecordStore.TryWrite(
            ChangeRecord.From(
                changes,
                request.Subject,
                result.Status.ToString(),
                request.SelectedOptions
            ),
            _logger
        );

        return result with
        {
            ModifiedSystem = changes.HasConfirmedMutation,
        };
    }

    private async Task<OptimizationResult> RunCoreAsync(
        OperationRequest request,
        ChangeSet changes,
        IProgress<ProcessingProgress> progress,
        CancellationToken cancellationToken
    )
    {
        _logger.LogInformation(
            "Starting run of {Name} ({Key}) with ID {Id}",
            request.Subject.LogName,
            request.Subject.Key,
            request.Subject.Id
        );

        progress.Report(
            new ProcessingProgress
            {
                Message = Loc.Instance["Optimization.Apply.Processing"],
                IsIndeterminate = true,
            }
        );

        string? providerError = null;
        Exception? exception = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Revert == RevertPersistence.Enabled)
                RevertManager.CheckWriteTarget(request.Subject.Id);
            var applyResult = await request
                .Work(
                    progress,
                    NewContext(
                        changes,
                        request.RunLogger,
                        request.SelectedOptions,
                        cancellationToken
                    )
                )
                .ConfigureAwait(false);

            providerError = string.IsNullOrWhiteSpace(applyResult.ErrorMessage)
                ? null
                : applyResult.ErrorMessage;
        }
        catch (OperationCanceledException ocex)
        {
            _logger.LogInformation("Operation {Name} was cancelled", request.Subject.LogName);
            exception = ocex;
        }
        catch (Exception ex)
        {
            exception = ex;
            RecordRunFailure(changes, request, ex);
        }

        ReportUncompensatedChanges(changes, request);

        if (changes.OptionBatch is null && request.SelectedOptions is { Count: > 0 } selections)
            changes.OptionBatch = new(
                Guid.NewGuid(),
                new Dictionary<string, string>(selections, StringComparer.Ordinal)
            );

        // Persist before the result, so a persistence failure lands as a failed step.
        bool saved = await TrySaveRevertDataAsync(changes, request).ConfigureAwait(false);

        var failedSteps = changes
            .FailedSteps.OrderBy(s => s.Index)
            .Select(s =>
                s with
                {
                    OptionBatch = changes.OptionBatch ?? s.OptionBatch,
                    Retry = saved ? s.Retry : null,
                }
            )
            .ToList();

        if (exception == null && providerError == null && failedSteps.Count == 0)
        {
            progress.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance["Optimization.Apply.Completed"],
                    IsIndeterminate = false,
                    Value = 1,
                    Total = 1,
                }
            );
        }

        if (exception != null)
        {
            return new OptimizationResult
            {
                Status = changes.ModifiedSystem
                    ? OptimizationSuccessResult.PartialSuccess
                    : OptimizationSuccessResult.Failed,
                Message =
                    exception is OperationCanceledException
                        ? Loc.Instance["Common.OperationCancelled"]
                        : Loc.Instance["Optimization.Apply.Error.Failed", request.DisplayName],
                Exception = exception,
                FailedSteps = failedSteps,
            };
        }

        if (providerError != null)
        {
            _logger.LogWarning(
                "Provider error in run {OptimizationKey}: {ProviderError}",
                request.Subject.Key,
                providerError
            );

            var message =
                failedSteps.Count > 0
                    ? Loc.Instance[
                        "Optimization.Apply.Error.FailedWithSteps",
                        request.DisplayName,
                        failedSteps.Count
                    ]
                    : providerError;

            return new OptimizationResult
            {
                Status = changes.ModifiedSystem
                    ? OptimizationSuccessResult.PartialSuccess
                    : OptimizationSuccessResult.Failed,
                Message = message,
                FailedSteps = failedSteps,
            };
        }

        // Every step failed and none carries compensation, so nothing changed: a total failure. A
        // failed step that recorded what it changed falls through to partial success below.
        if (failedSteps.Count > 0 && !changes.ModifiedSystem)
        {
            return new OptimizationResult
            {
                Status = OptimizationSuccessResult.Failed,
                Message = Loc.Instance["Optimization.Apply.Error.Failed", request.DisplayName],
                FailedSteps = failedSteps,
            };
        }

        // Nothing to do: no step modified the system, because there was nothing to change or
        // every step was a skip. An irreversible step counts as modifying it.
        if (!changes.ModifiedSystem)
        {
            var steps = changes.Changes;
            if (steps.Count == 0)
                _logger.LogWarning(
                    "Run {OptimizationKey} recorded no step at all; the provider may have returned without recording",
                    request.Subject.Key
                );

            _logger.LogInformation(
                "Run {OptimizationKey} changed nothing, reporting nothing to do",
                request.Subject.Key
            );
            return new OptimizationResult
            {
                Status = OptimizationSuccessResult.NothingToDo,
                Message = steps.Any(step => step.Kind == ChangeKind.Refused)
                    ? Loc.Instance["Optimizer.Details.Step.Refused"]
                    : Loc.Instance["Optimization.Apply.NothingToDo", request.DisplayName],
                FailedSteps = failedSteps,
            };
        }

        var failedCount = failedSteps.Count;
        return new OptimizationResult
        {
            Status =
                failedCount == 0
                    ? OptimizationSuccessResult.Success
                    : OptimizationSuccessResult.PartialSuccess,
            Message =
                failedCount == 0
                    ? Loc.Instance["Optimization.Apply.Success", request.DisplayName]
                    : Loc.Instance[
                        "Optimization.Apply.Error.FailedWithSteps",
                        request.DisplayName,
                        failedCount
                    ],
            FailedSteps = failedSteps,
        };
    }

    private OptimizationContext NewContext(
        ChangeSet changes,
        ILogger runLogger,
        IReadOnlyDictionary<string, string>? selectedOptions,
        CancellationToken cancellationToken
    )
    {
        return new OptimizationContext
        {
            Changes = changes,
            Logger = runLogger,
            CancellationToken = cancellationToken,
            Snapshot = systemInfoService.Snapshot,
            StreamService = streamService,
            Shell = shellService,
            PowerPlans = powerPlanService,
            Options = selectedOptions ?? OptimizationContext.EmptyOptions,
        };
    }

    /// <summary>
    ///     Reports every step that claims the system was modified while carrying no compensation,
    ///     which is a provider defect.
    /// </summary>
    private void ReportUncompensatedChanges(ChangeSet changes, OperationRequest request)
    {
        foreach (var defect in changes.UncompensatedChanges)
            request.RunLogger.LogWarning(
                "Recorded change {Step} for {Name} carries no revert data, so undo does not cover it",
                defect.Name,
                request.Subject.Key
            );
    }

    private async Task<bool> TrySaveRevertDataAsync(ChangeSet changes, OperationRequest request)
    {
        if (request.Revert != RevertPersistence.Enabled || !changes.DidApplyAnything)
            return true;

        try
        {
            await revertManager
                .SaveRevertDataAsync(
                    changes,
                    request.Subject.Id,
                    request.Subject.Key,
                    // CancellationToken.None: persist partial work even when the run was cancelled.
                    CancellationToken.None
                )
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save revert data for {Name}", request.Subject.Key);
            RecordRunFailure(changes, request, ex);
            return false;
        }
    }

    /// <summary>
    ///     Records a failure of the run itself as a step, named for the user and described by the
    ///     run's English key, which is what the log reads.
    /// </summary>
    private static void RecordRunFailure(
        ChangeSet changes,
        OperationRequest request,
        Exception exception
    )
    {
        changes.Add(
            request.DisplayName,
            request.Subject.Key,
            false,
            null,
            exception.Message,
            exception.ToString()
        );
    }
}
