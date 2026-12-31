using System.IO;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.UI;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.Services.Optimization;

/// <summary>
///     Applies and reverts optimizations, and owns the revert, retry and applied-state paths.
/// </summary>
public class OptimizationService(
    OperationRunner runner,
    RevertManager revertManager,
    ILoggerFactory loggerFactory,
    IContentDialogService contentDialogService,
    SystemRestoreService systemRestoreService,
    ILogger<OptimizationService> logger
)
{
    private readonly ILogger _logger = logger;
    private readonly SystemRestoreService _systemRestoreService = systemRestoreService;

    /// <summary>
    ///     True once a restore point was created or the user explicitly skipped it.
    /// </summary>
    public bool WasRequestedRestorePoint { get; set; } = false;

    /// <summary>
    ///     Creates a restore point through the System Restore subsystem, showing a processing
    ///     dialog. Enables System Protection for the system drive and retries once when Windows
    ///     reports protection as disabled.
    ///     <para>
    ///     This is a UI orchestration method: it must be awaited from the UI thread and it keeps
    ///     that thread for itself, because it shows, updates and hides a
    ///     <see cref="ContentDialog" />. Only the native calls are pushed onto the thread pool, so
    ///     a slow service call never
    ///     blocks the interface.
    ///     </para>
    /// </summary>
    /// <returns>
    ///     A <see cref="RestorePointResult"/> indicating success, failure, or frequency-limit
    ///     reached.
    /// </returns>
    public async Task<RestorePointResult> CreateRestorePointAsync()
    {
        using var operation = OperationLifetime.Shared.Enter();
        var dialogViewModel = new ProcessingViewModel();
        var dialog = new ContentDialog
        {
            Title = Loc.Instance["RestorePoint.Title"],
            Content = new ProcessingDialog { DataContext = dialogViewModel },
            IsFooterVisible = false,
        };

        var presentation = contentDialogService.ShowAsync(dialog, CancellationToken.None);

        try
        {
            // Throttle is the documented frequency setting plus the newest existing point; the
            // service fails open when that state cannot be read, exactly like the create below.
            var nowUtc = DateTime.UtcNow;
            if (await Task.Run(() => _systemRestoreService.IsWithinCreationThrottle(nowUtc)))
            {
                _logger.LogWarning("Restore point creation skipped: frequency limit reached.");
                return RestorePointResult.FrequencyLimitReached;
            }

            dialogViewModel.ProgressReporter.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance["RestorePoint.Progress.Creating"],
                    IsIndeterminate = true,
                }
            );

            if (operation.Token.IsCancellationRequested)
                return RestorePointResult.Failed;
            var first = await Task.Run(() =>
                _systemRestoreService.CreateRestorePoint(Shared.RestorePointName)
            );

            if (first.ExceptionText is not null)
                _logger.LogError("Restore point creation failed: {Message}", first.ExceptionText);

            if (first.Succeeded)
            {
                _logger.LogInformation("Restore point created successfully.");
                return RestorePointResult.Success;
            }

            if (!SystemRestoreService.IsProtectionDisabledStatus(first.NativeStatus))
            {
                _logger.LogError(
                    "Failed to create restore point: native status 0x{Status:X8}",
                    first.NativeStatus
                );
                return RestorePointResult.Failed;
            }

            _logger.LogInformation("System Protection is disabled. Enabling...");
            dialogViewModel.ProgressReporter.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance["RestorePoint.Progress.Enabling"],
                    IsIndeterminate = true,
                }
            );

            var systemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
            if (operation.Token.IsCancellationRequested)
                return RestorePointResult.Failed;
            var enable = await Task.Run(() => _systemRestoreService.EnableProtection(systemDrive));
            if (!enable.Succeeded)
            {
                _logger.LogError(
                    "Failed to enable System Protection: native status 0x{Status:X8} {Message}",
                    enable.NativeStatus,
                    enable.ExceptionText
                );
                return RestorePointResult.Failed;
            }

            dialogViewModel.ProgressReporter.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance["RestorePoint.Progress.Retrying"],
                    IsIndeterminate = true,
                }
            );

            if (operation.Token.IsCancellationRequested)
                return RestorePointResult.Failed;
            var retry = await Task.Run(() =>
                _systemRestoreService.CreateRestorePoint(Shared.RestorePointName)
            );

            if (retry.ExceptionText is not null)
                _logger.LogError("Restore point creation failed: {Message}", retry.ExceptionText);

            if (retry.Succeeded)
            {
                _logger.LogInformation("Restore point created successfully.");
                return RestorePointResult.Success;
            }

            _logger.LogError(
                "Failed to create restore point after enabling System Protection: native status 0x{Status:X8}",
                retry.NativeStatus
            );
            return RestorePointResult.Failed;
        }
        finally
        {
            dialog.Hide();
            await presentation;
        }
    }

    /// <summary>
    ///     Applies the specified optimization, captures revert steps into an execution scope, and
    ///     persists revert data on any successful steps.
    /// </summary>
    /// <param name="optimization">The optimization to apply.</param>
    /// <param name="progress">An <see cref="IProgress{T}"/> to report application progress.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    ///     An <see cref="OptimizationResult"/> describing the outcome, including partial-success or
    ///     failure details.
    /// </returns>
    public Task<OptimizationResult> ApplyAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress> progress,
        CancellationToken cancellationToken = default
    ) => ApplyAsync(optimization, progress, null, cancellationToken);

    /// <summary>
    ///     Applies the specified optimization with user-selected options, captures revert steps
    ///     into an execution scope, and persists revert data on any successful steps.
    /// </summary>
    public Task<OptimizationResult> ApplyAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress> progress,
        IReadOnlyDictionary<string, string>? selectedOptions,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(optimization);

        return runner.RunAsync(
            new OperationRequest(
                new OperationSubject(
                    optimization.Id,
                    optimization.OptimizationKey,
                    optimization.LogName()
                ),
                optimization.Name,
                loggerFactory.CreateLogger(optimization.GetType()),
                RevertPersistence.Enabled,
                optimization.ApplyAsync,
                selectedOptions
            ),
            progress,
            cancellationToken
        );
    }

    /// <summary>
    ///     Removes stale revert data when an optimization has drifted externally and the user
    ///     chooses to clear the stale record instead of reverting remaining steps.
    /// </summary>
    public async Task ClearStaleRevertDataAsync(IOptimization optimization, SystemInfo snapshot)
    {
        ArgumentNullException.ThrowIfNull(optimization);

        var expected = await RevertManager
            .GetRevertDigestAsync(optimization.Id)
            .ConfigureAwait(false);
        await ClearStaleRevertDataAsync(optimization, snapshot, expected).ConfigureAwait(false);
    }

    internal async Task ClearStaleRevertDataAsync(
        IOptimization optimization,
        SystemInfo snapshot,
        byte[]? expected
    )
    {
        using var operation = OperationLifetime.Shared.Enter();
        await RevertSubjectLock
            .RunAsync(
                optimization.Id,
                async () =>
                {
                    if (
                        expected is not null
                        && await ProbeEffectiveTargetAsync(
                                optimization,
                                snapshot,
                                await RevertManager
                                    .GetRevertDataAsync(optimization.Id)
                                    .ConfigureAwait(false),
                                hasRevert: true,
                                operation.Token
                            )
                            .ConfigureAwait(false) == false
                    )
                    {
                        await revertManager
                            .RemoveIfUnchangedAsync(optimization.Id, expected)
                            .ConfigureAwait(false);
                    }
                    await UpdateOptimizationStateAsync(snapshot, optimization)
                        .ConfigureAwait(false);
                },
                operation.Token
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Reverts the specified optimization using stored revert data from a previous apply
    ///     operation.
    /// </summary>
    /// <param name="optimization">The optimization to revert.</param>
    /// <param name="progress">
    ///     An optional <see cref="IProgress{T}"/> to report revert progress.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="RevertResult"/> describing the outcome.</returns>
    public async Task<RevertResult> RevertAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        using var operation = OperationLifetime.Shared.Enter(cancellationToken);
        return await RevertSubjectLock
            .RunAsync(
                optimization.Id,
                () => RevertAndRecordAsync(optimization, progress, operation.Token),
                operation.Token
            )
            .ConfigureAwait(false);
    }

    private async Task<RevertResult> RevertAndRecordAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        _logger.LogInformation(
            "Starting revert of {Name} ({Key}) with ID {Id}",
            optimization.LogName(),
            optimization.OptimizationKey,
            optimization.Id
        );

        progress?.Report(
            new ProcessingProgress
            {
                Message = Loc.Instance["Optimization.Revert.Reverting"],
                IsIndeterminate = true,
            }
        );
        var result = await revertManager
            .RevertAsync(optimization, progress, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(
            new ProcessingProgress
            {
                Message = result.Message,
                IsIndeterminate = false,
                Value = 1,
                Total = 1,
            }
        );

        if (result.Success)
            RecordRevert(optimization, result, _logger);

        return result;
    }

    private static void RecordRevert(
        IOptimization optimization,
        RevertResult revert,
        ILogger logger
    )
    {
        var previous = ChangeRecordStore.TryRead(optimization.Id, logger);
        var now = DateTime.Now;
        var record = new ChangeRecord
        {
            Id = optimization.Id,
            OptimizationKey = optimization.OptimizationKey,
            LogName = optimization.LogName(),
            AppliedAt = previous?.AppliedAt ?? now,
            SelectedOptions = previous?.SelectedOptions,
            RevertedAt = now,
            AppVersion = Shared.FileVersion,
            WindowsVersion = Environment.OSVersion.Version.ToString(),
            Operation = ChangeRecordOperation.Revert,
            Outcome = nameof(OptimizationSuccessResult.Success),
            Steps = revert.RestoredSteps,
        };
        ChangeRecordStore.TryWrite(record, logger);
    }

    internal static async Task<RetryFailedStepsResult> RetryRevertStepsAsync(
        IOptimization optimization,
        RevertResult revert,
        IReadOnlyList<Change> failedSteps,
        ILogger logger,
        IProgress<ProcessingProgress> progress
    )
    {
        using var operation = OperationLifetime.Shared.Enter();
        return await RevertSubjectLock
            .RunAsync(
                optimization.Id,
                async () =>
                {
                    var result = await RetryAndRecordAsync(
                            failedSteps,
                            true,
                            logger,
                            null,
                            null,
                            null,
                            progress,
                            revert,
                            operation.Token
                        )
                        .ConfigureAwait(false);
                    if (
                        result.RecoveredSteps.Count > 0
                        && result.FailedSteps.Count == 0
                        && !await RevertManager
                            .IsAppliedAsync(optimization.Id)
                            .ConfigureAwait(false)
                    )
                        RecordRevert(optimization, revert, logger);
                    return result;
                },
                operation.Token
            )
            .ConfigureAwait(false);
    }

    private static async Task<bool?> ProbeTargetAsync(
        IOptimization optimization,
        SystemInfo snapshot,
        IReadOnlyDictionary<string, string>? options,
        CancellationToken cancellationToken
    )
    {
        if (snapshot.IsUnknown)
            return null;
        try
        {
            return await optimization
                .IsSystemAtTargetAsync(snapshot, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool?> ProbeEffectiveTargetAsync(
        IOptimization optimization,
        SystemInfo snapshot,
        RevertData? revertData,
        bool hasRevert,
        CancellationToken cancellationToken
    )
    {
        if (optimization is not IConfigurableOptimization || !hasRevert)
            return await ProbeTargetAsync(optimization, snapshot, null, cancellationToken)
                .ConfigureAwait(false);

        if (snapshot.IsUnknown || revertData?.Steps is not { Length: > 0 } steps)
            return null;

        // Reapply does not undo older requests. Each batch with surviving undo entries
        // contributes its requested target, including a partially applied batch.
        var batches = new Dictionary<Guid, IReadOnlyDictionary<string, string>>();
        foreach (var step in steps)
        {
            if (step is null)
                continue;
            if (step.OptionBatch is not { Options.Count: > 0 } batch || batch.Id == Guid.Empty)
                return null; // A v1 entry without options is still undoable, not verifiable.
            batches.TryAdd(batch.Id, batch.Options);
        }

        bool? matches = batches.Count > 0 ? true : null;
        foreach (var options in batches.Values)
        {
            var batchMatches = await ProbeTargetAsync(
                    optimization,
                    snapshot,
                    options,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (batchMatches == false)
                return false;
            if (batchMatches is null)
                matches = null;
        }
        return matches;
    }

    /// <summary>
    ///     Updates the applied state of the specified optimizations using revert files on disk
    ///     combined with live system state probes when a snapshot is available.
    /// </summary>
    public static Task UpdateOptimizationStateAsync(params IOptimization[] optimizations) =>
        UpdateOptimizationStateAsync(SystemInfo.Unknown, optimizations);

    /// <summary>
    ///     Updates the applied state of the specified optimizations using revert files on disk
    ///     combined with live system state probes.
    /// </summary>
    public static async Task UpdateOptimizationStateAsync(
        SystemInfo snapshot,
        params IOptimization[] optimizations
    )
    {
        if (optimizations.Length == 0)
            return;

        var reads = Array.ConvertAll(optimizations, opt => opt.State.BeginRead());
        var results = new OptimizationState.ProbeResult[optimizations.Length];
        var appliedIds =
            optimizations.Length > 1 ? await Task.Run(RevertManager.SnapshotAppliedIds) : null;

        await Parallel.ForAsync(
            0,
            optimizations.Length,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8),
            },
            async (i, ct) =>
            {
                var opt = optimizations[i];
                var hasRevert = appliedIds is not null
                    ? appliedIds.Contains(opt.Id)
                    : await RevertManager.IsAppliedAsync(opt.Id).ConfigureAwait(false);
                var summary = OptimizationState.SummaryCounts.From(
                    ChangeRecordStore.TryRead(opt.Id)
                );
                var revertData = hasRevert
                    ? await RevertManager.GetRevertDataAsync(opt.Id).ConfigureAwait(false)
                    : null;
                var matchesSystem = await ProbeEffectiveTargetAsync(
                        opt,
                        snapshot,
                        revertData,
                        hasRevert,
                        ct
                    )
                    .ConfigureAwait(false);

                var presence = (hasRevert, matchesSystem) switch
                {
                    (true, false) => OptimizationPresence.Drifted,
                    (true, null) => OptimizationPresence.Unverified,
                    (true, _) => OptimizationPresence.Applied,
                    (false, true) => OptimizationPresence.AlreadyOptimal,
                    (false, null) when reads[i].SessionAlreadyOptimal =>
                        OptimizationPresence.AlreadyOptimal,
                    _ => OptimizationPresence.NotApplied,
                };
                var latest =
                    opt is IConfigurableOptimization
                        ? revertData?.Steps.MaxBy(s => s?.Index ?? 0)?.OptionBatch
                        : null;
                var selections =
                    latest is { Options.Count: > 0 } && latest.Id != Guid.Empty
                        ? latest.Options
                        : null;
                IReadOnlySet<string>? unrecorded = null;
                var incomplete = false;
                if (
                    opt is BloatwareAndServices.DisableOptionalFeatureServices
                    && revertData is not null
                )
                    (selections, unrecorded, incomplete) =
                        BloatwareAndServices.DisableOptionalFeatureServices.GetOwnedOptions(
                            revertData.Steps
                        );
                else if (opt is IConfigurableOptimization && revertData is not null)
                    incomplete = revertData.Steps.Any(step =>
                        step is not null
                        && (
                            step.OptionBatch is not { Options.Count: > 0 } batch
                            || batch.Id == Guid.Empty
                        )
                    );
                results[i] = new(
                    presence,
                    hasRevert,
                    revertData?.AppliedAt,
                    latest?.Options,
                    selections,
                    summary,
                    unrecorded,
                    incomplete
                );
            }
        );

        await UiThread.InvokeAsync(() =>
        {
            for (var i = 0; i < optimizations.Length; i++)
                if (ReferenceEquals(optimizations[i].State, reads[i].State))
                    reads[i].State.Publish(reads[i].Revision, results[i]);
        });
    }

    /// <summary>
    ///     Updates the applied state of the specified optimizations using revert files on disk.
    /// </summary>
    public static Task UpdateOptimizationStateAsync(IEnumerable<IOptimization> optimizations)
    {
        return UpdateOptimizationStateAsync(SystemInfo.Unknown, optimizations.ToArray());
    }

    /// <summary>
    ///     Updates the applied state of the specified optimizations using revert files on disk
    ///     combined with live system state probes.
    /// </summary>
    public static Task UpdateOptimizationStateAsync(
        SystemInfo snapshot,
        IEnumerable<IOptimization> optimizations
    )
    {
        return UpdateOptimizationStateAsync(snapshot, optimizations.ToArray());
    }

    /// <summary>
    ///     Retries the specified failed operation steps, optionally in reverse order. Automatically
    ///     persists recovered revert steps if a <see cref="RevertManager"/> is provided.
    /// </summary>
    /// <param name="failedSteps">The steps that failed and should be retried.</param>
    /// <param name="reverseOrder">
    ///     If <see langword="true"/>, retries steps in descending index order (useful for revert
    ///     operations).
    /// </param>
    /// <param name="logger">The logger for retry diagnostics.</param>
    /// <param name="revertManager">
    ///     Optional revert manager to persist recovered revert steps.
    /// </param>
    /// <param name="optimizationId">The optimization ID for revert step persistence.</param>
    /// <param name="optimizationKey">The optimization key for revert step persistence.</param>
    /// <param name="progress">An optional progress reporter.</param>
    /// <returns>The list of steps that remain failed after retry.</returns>
    public static async Task<List<Change>> RetryFailedStepsAsync(
        IReadOnlyList<Change> failedSteps,
        bool reverseOrder,
        ILogger logger,
        RevertManager? revertManager = null,
        Guid? optimizationId = null,
        string? optimizationKey = null,
        IProgress<ProcessingProgress>? progress = null
    )
    {
        return (
            await RetryFailedStepsWithResultsAsync(
                    failedSteps,
                    reverseOrder,
                    logger,
                    revertManager,
                    optimizationId,
                    optimizationKey,
                    progress
                )
                .ConfigureAwait(false)
        ).FailedSteps;
    }

    /// <summary>
    ///     Retries failed operation steps and returns both recovered and remaining failed steps for
    ///     detailed inspection. Automatically persists recovered revert steps if a
    ///     <see cref="RevertManager"/> is provided.
    /// </summary>
    /// <param name="failedSteps">The steps that failed and should be retried.</param>
    /// <param name="reverseOrder">
    ///     If <see langword="true"/>, retries steps in descending index order.
    /// </param>
    /// <param name="logger">The logger for retry diagnostics.</param>
    /// <param name="revertManager">
    ///     Optional revert manager to persist recovered revert steps.
    /// </param>
    /// <param name="optimizationId">The optimization ID for revert step persistence.</param>
    /// <param name="optimizationKey">The optimization key for revert step persistence.</param>
    /// <param name="progress">An optional progress reporter.</param>
    /// <returns>
    ///     A <see cref="RetryFailedStepsResult"/> containing both recovered and remaining failed
    ///     steps.
    /// </returns>
    public static async Task<RetryFailedStepsResult> RetryFailedStepsWithResultsAsync(
        IReadOnlyList<Change> failedSteps,
        bool reverseOrder,
        ILogger logger,
        RevertManager? revertManager = null,
        Guid? optimizationId = null,
        string? optimizationKey = null,
        IProgress<ProcessingProgress>? progress = null
    )
    {
        using var operation = OperationLifetime.Shared.Enter();
        Task<RetryFailedStepsResult> Retry() =>
            RetryAndRecordAsync(
                failedSteps,
                reverseOrder,
                logger,
                revertManager,
                optimizationId,
                optimizationKey,
                progress,
                null,
                operation.Token
            );
        return await (
            optimizationId is Guid id
                ? RevertSubjectLock.RunAsync(id, Retry, operation.Token)
                : Retry()
        ).ConfigureAwait(false);
    }

    private static async Task<RetryFailedStepsResult> RetryAndRecordAsync(
        IReadOnlyList<Change> failedSteps,
        bool reverseOrder,
        ILogger logger,
        RevertManager? revertManager,
        Guid? optimizationId,
        string? optimizationKey,
        IProgress<ProcessingProgress>? progress,
        RevertResult? revert,
        CancellationToken cancellationToken
    )
    {
        if (failedSteps.Count == 0)
            return new RetryFailedStepsResult([], []);

        var remainingFailedSteps = new List<Change>();
        var recoveredSteps = new List<Change>();
        var modifiedSystem = false;
        bool lostCompensation = false;
        var orderedSteps = reverseOrder
            ? failedSteps.OrderByDescending(s => s.Index)
            : failedSteps.OrderBy(s => s.Index);
        var total = failedSteps.Count;
        var processedCount = 0;

        progress?.Report(
            new ProcessingProgress
            {
                Message = Loc.Instance["Optimization.Retry.Processing"],
                IsIndeterminate = true,
            }
        );

        foreach (var step in orderedSteps)
        {
            processedCount++;
            progress?.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance[
                        "Optimization.RetryStep.Processing",
                        step.Name,
                        processedCount,
                        total
                    ],
                    Value = processedCount,
                    Total = total,
                }
            );

            if (step.Retry == null || cancellationToken.IsCancellationRequested || lostCompensation)
            {
                remainingFailedSteps.Add(step);
                continue;
            }

            if (revertManager is not null && optimizationId is Guid subject)
            {
                try
                {
                    RevertManager.CheckWriteTarget(subject);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(ex, "Revert storage unavailable for {Id}", subject);
                    remainingFailedSteps.Add(
                        step with
                        {
                            Error = Loc.Instance["Revert.Error.CannotSave"],
                            ErrorDetail = ex.ToString(),
                        }
                    );
                    continue;
                }
            }

            var attempt = step with { Ok = false, Attempt = step.Attempt + 1 };
            var retryChanges = new ChangeSet { OptionBatch = step.OptionBatch };
            OpResult? outcome = null;
            try
            {
                // The original cancellation token may have expired before the user retried.
                var retryCall = new OpCall
                {
                    Changes = retryChanges,
                    Logger = logger,
                    CancellationToken = cancellationToken,
                };
                outcome = await step.Retry(retryCall).ConfigureAwait(false);
                if (!outcome.Ok)
                {
                    var failed = retryChanges.FailedSteps.LastOrDefault();
                    attempt = attempt with
                    {
                        Error = outcome.Error ?? failed?.Error ?? step.Error,
                        ErrorDetail = outcome.ErrorDetail
                            ?? failed?.ErrorDetail
                            ?? step.ErrorDetail,
                    };
                }
                if (outcome.Ok)
                {
                    var captured = retryChanges.SuccessfulSteps.LastOrDefault();
                    attempt = new Change
                    {
                        Index = step.Index,
                        Name = captured?.Name ?? step.Name,
                        Description = captured?.Description ?? step.Description,
                        Kind = captured?.Kind ?? step.Kind,
                        Ok = true,
                        Revert = captured?.Revert ?? outcome.Revert,
                        Detail = captured?.Detail,
                        NativeErrorCode = captured?.NativeErrorCode,
                        RecordedAt = captured?.RecordedAt ?? step.RecordedAt,
                        ElapsedMs = captured?.ElapsedMs ?? step.ElapsedMs,
                        OptionBatch = step.OptionBatch,
                        Attempt = attempt.Attempt,
                    };
                }
            }
            catch (Exception ex)
            {
                attempt = attempt with { Error = ex.Message };
                logger.LogError(ex, "Retry step {Name} failed", step.Name);
            }

            revert?.RecordAttempt(retryChanges, attempt.Attempt, attempt.Ok);
            modifiedSystem |=
                retryChanges.HasConfirmedMutation
                || (retryChanges.Changes.Count == 0 && outcome?.Revert is not null);

            // A failed or throwing retry can still have written part of the batch.
            var recorded = retryChanges.Changes.LastOrDefault(change => change.Revert is not null);
            if (!attempt.Ok && (recorded?.Revert ?? outcome?.Revert) is { } compensation)
                attempt = attempt with { Revert = compensation };

            if (revertManager is not null && optimizationId is Guid id)
            {
                try
                {
                    if (recorded is not null)
                        await revertManager
                            .SaveRevertDataAsync(
                                retryChanges,
                                id,
                                optimizationKey ?? string.Empty,
                                CancellationToken.None
                            )
                            .ConfigureAwait(false);
                    else if (outcome?.Revert is { } returned)
                        await revertManager
                            .AppendRevertStepAsync(
                                id,
                                optimizationKey ?? string.Empty,
                                returned,
                                step.OptionBatch,
                                CancellationToken.None
                            )
                            .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    lostCompensation = true;
                    logger.LogError(
                        ex,
                        "Failed to persist retry compensation for {Index}",
                        step.Index
                    );
                    attempt = attempt with
                    {
                        Ok = false,
                        Error = ex.Message,
                        ErrorDetail = ex.ToString(),
                        Retry = null,
                    };
                }
            }

            if (attempt.Ok)
                recoveredSteps.Add(attempt);
            else
                remainingFailedSteps.Add(attempt);
        }

        if (lostCompensation)
            for (var i = 0; i < remainingFailedSteps.Count; i++)
                remainingFailedSteps[i] = remainingFailedSteps[i] with { Retry = null };

        if (optimizationId.HasValue)
            TryRecordRetry(
                optimizationId.Value,
                failedSteps,
                recoveredSteps,
                remainingFailedSteps,
                logger
            );

        return new RetryFailedStepsResult(remainingFailedSteps, recoveredSteps)
        {
            ModifiedSystem = modifiedSystem,
        };
    }

    /// <summary>
    ///     Updates the original run's history if it is still current.
    /// </summary>
    private static void TryRecordRetry(
        Guid optimizationId,
        IReadOnlyList<Change> original,
        IReadOnlyList<Change> recovered,
        IReadOnlyList<Change> stillFailed,
        ILogger logger
    )
    {
        try
        {
            var record = ChangeRecordStore.TryRead(optimizationId, logger);
            if (record is null)
                return;

            // A second action on the same subject can finish while the retry dialog is open.
            if (!original.Select(ChangeRecord.StepOf).ToHashSet().IsSubsetOf(record.Steps))
                return;

            ChangeRecordStore.TryWrite(record.Retried(recovered, stillFailed), logger);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record the retry for {Id}", optimizationId);
        }
    }

    /// <summary>Clears downloaded files, logging any that could not be removed.</summary>
    /// <param name="logger">The logger for deletion errors.</param>
    public static void ClearDownloads(ILogger logger)
    {
        using var operation = OperationLifetime.Shared.TryEnter();
        if (operation is not null)
            TryClearDownloads(logger, operation.Token);
    }

    internal static bool TryClearDownloads(ILogger logger, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || OperationLifetime.Shared.IsStopping)
            return false;

        string[] files;
        try
        {
            files = Directory.GetFiles(Shared.DownloadsDirectory);
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Failed to list downloaded files");
            return false;
        }

        var cleared = true;
        foreach (var file in files)
        {
            if (cancellationToken.IsCancellationRequested || OperationLifetime.Shared.IsStopping)
                return false;

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Failed to delete {File}", file);
                cleared = false;
            }
        }
        return cleared;
    }
}

/// <summary>Represents the result of a system restore point creation attempt.</summary>
public enum RestorePointResult
{
    Success,

    Failed,

    /// <summary>
    ///     The creation was skipped because a restore point was already created within the
    ///     frequency limit (24 hours).
    /// </summary>
    FrequencyLimitReached,
}

/// <summary>
///     Represents the result of retrying failed operation steps, separating recovered steps from
///     those that remain failed.
/// </summary>
/// <param name="FailedSteps">The steps that remain failed after retry.</param>
/// <param name="RecoveredSteps">The steps that succeeded on retry.</param>
public sealed record RetryFailedStepsResult(List<Change> FailedSteps, List<Change> RecoveredSteps)
    : IMutationResult
{
    /// <inheritdoc />
    public bool ModifiedSystem { get; init; }
}
