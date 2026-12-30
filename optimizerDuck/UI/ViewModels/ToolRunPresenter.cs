using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels;

/// <summary>
///     Runs one tool action and reports the outcome to the user, offering a retry for failed steps.
/// </summary>
public class ToolRunPresenter(
    OperationRunner runner,
    IContentDialogService contentDialogService,
    ISnackbarService snackbarService,
    ILogger<ToolRunPresenter> logger
)
{
    private static readonly IProgress<ProcessingProgress> NoProgress =
        new Progress<ProcessingProgress>();

    internal Task<OptimizationResult> RunWithoutDialogAsync(
        OperationRequest request,
        CancellationToken cancellationToken = default
    ) => runner.RunAsync(request, NoProgress, cancellationToken);

    internal void ShowInventoryFailure(string title, string pageName) =>
        snackbarService.Show(
            title,
            Loc.Instance["Error.Unhandled.Message", pageName],
            ControlAppearance.Caution,
            null,
            TimeSpan.FromSeconds(5)
        );

    internal static OperationRequest ToggleRequest(
        OperationSubject subject,
        string name,
        ILogger runLogger,
        Func<OpCall, Task<OpResult>> setEnabled
    ) => new(subject, name, runLogger, RevertPersistence.Disabled, async (_, context) =>
        {
            var result = await setEnabled(context).ConfigureAwait(false);
            return result.Ok
                ? context.Changes.ToApplyResult()
                : ApplyResult.False(
                    result.Error ?? Loc.Instance["Optimization.Apply.Error.AllStepsFailed"]
                );
        });

    internal async Task<bool> RunInlineAsync(
        OperationRequest request,
        Action? onModified = null,
        string? failureTitle = null
    )
    {
        var title = failureTitle ?? request.DisplayName;
        OptimizationResult result;
        try
        {
            result = await RunWithoutDialogAsync(request);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not run {Name}", request.DisplayName);
            ShowFailure(
                title,
                Loc.Instance["Optimization.Apply.Error.Failed", request.DisplayName]
            );
            return false;
        }

        if (result.ModifiedSystem)
            onModified?.Invoke();

        if (
            result.Status
            is not (OptimizationSuccessResult.Failed or OptimizationSuccessResult.PartialSuccess)
        )
            return true;

        var failures = result.FailedSteps;
        if (
            request.Subject != ToolSubjects.StartupManagerApps
            && failures.Any(step => step.Retry is not null)
        )
        {
            try
            {
                failures = await OfferRetryAsync(request, failures, onModified, inline: true);
                if (failures.Count == 0)
                    return true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not retry {Name}", request.DisplayName);
            }
        }

        var firstFailure = failures.FirstOrDefault();
        var message = result.Message;
        if (
            result.Status == OptimizationSuccessResult.Failed
            && result.Exception is not OperationCanceledException
            && firstFailure is not null
        )
            message =
                firstFailure.Kind == ChangeKind.Refused
                    ? Loc.Instance["Optimizer.Details.Step.Refused"]
                    : Loc.Instance["Optimization.Apply.Error.Failed", request.DisplayName];
        if (failureTitle is not null && firstFailure?.Error is { Length: > 0 } error)
        {
            var reason =
                error == ServiceStrings.CommonErrorAccessDenied
                    ? Loc.Instance["Optimizer.Details.Step.Refused"]
                    : error;
            if (reason != message)
                message = $"{message} {reason}";
        }
        ShowFailure(title, message);
        return false;
    }

    internal async Task<(string? State, bool? Enabled, bool Missing)> ToggleTaskAsync(
        OperationRequest request,
        bool enable,
        Func<(string? State, TaskEnabledState Enabled)> readState,
        Action invalidate,
        string failureTitle
    )
    {
        var modified = false;
        var succeeded = await RunInlineAsync(request, () => modified = true, failureTitle);
        (string? State, TaskEnabledState Enabled) live;
        try
        {
            live = await Task.Run(readState);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not verify task {Name}", request.DisplayName);
            live = (null, TaskEnabledState.Unknown);
        }

        bool? observed = live.Enabled switch
        {
            TaskEnabledState.Enabled => true,
            TaskEnabledState.Disabled => false,
            _ => null,
        };
        // A skip can also mean another process has changed a cached row.
        var previous = !enable;
        if (modified || observed != previous)
            invalidate();

        var missing = live.Enabled == TaskEnabledState.NotFound;
        if (succeeded && observed != enable)
        {
            var key = live.Enabled switch
            {
                TaskEnabledState.NotFound => "ScheduledTasks.Error.TaskNotFound",
                TaskEnabledState.Unknown => "Optimization.Apply.Error.Unknown",
                _ => "Optimization.Apply.Error.Failed",
            };
            ShowFailure(failureTitle, Loc.Instance[key, request.DisplayName]);
        }
        return (live.State, observed, missing);
    }

    /// <summary>
    ///     Runs the request while a progress dialog is shown. A dialog that cannot be built does
    ///     not stop the run.
    /// </summary>
    /// <param name="request">The run to execute.</param>
    /// <returns>The classified outcome of the run.</returns>
    public async Task<OptimizationResult> RunAsync(OperationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var progressViewModel = new ProcessingViewModel();
        var dialog = TryCreateProgressDialog(request, progressViewModel);
        if (dialog is not null)
            _ = ShowProgressAsync(dialog);

        try
        {
            return await runner.RunAsync(request, progressViewModel.ProgressReporter);
        }
        finally
        {
            if (dialog is not null)
            {
                try
                {
                    dialog.Hide();
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not hide the progress dialog");
                }
            }
        }
    }

    /// <summary>
    ///     Reports the outcome to the user: the failed steps get a retry dialog, and a failure with
    ///     no retryable step is shown in a snackbar.
    /// </summary>
    /// <param name="request">The run that produced the outcome.</param>
    /// <param name="result">The outcome of the run.</param>
    /// <param name="failureTitle">The heading a failure is shown under.</param>
    /// <param name="onModified">Called for each attempt that confirmed a mutation.</param>
    /// <returns>
    ///     <see langword="true" /> if the action ended up as the user asked; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    public async Task<bool> ReportAsync(
        OperationRequest request,
        OptimizationResult result,
        string failureTitle,
        Action? onModified = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);

        if (result.ModifiedSystem)
            onModified?.Invoke();

        if (result.FailedSteps.Count > 0)
            return (await OfferRetryAsync(request, result.FailedSteps, onModified)).Count == 0;

        if (result.Status == OptimizationSuccessResult.Failed)
        {
            ShowFailure(failureTitle, result.Message);
            return false;
        }

        return true;
    }

    /// <summary>Shows the failed steps and retries them while the user asks for it.</summary>
    /// <param name="request">The run whose steps failed.</param>
    /// <param name="failedSteps">The steps that failed.</param>
    /// <param name="onModified">Called for each retry that confirmed a mutation.</param>
    /// <param name="inline">Leave any dialog opened during a toggle in place.</param>
    /// <returns>Steps still failing when the user dismisses the result.</returns>
    private async Task<List<Change>> OfferRetryAsync(
        OperationRequest request,
        IReadOnlyList<Change> failedSteps,
        Action? onModified,
        bool inline = false
    )
    {
        var remaining = failedSteps.OrderBy(step => step.Index).ToList();

        while (remaining.Count > 0)
        {
            if (inline && contentDialogService.GetDialogHostEx()?.Content is not null)
                break;

            var canRetry = remaining.Any(step => step.Retry != null);
            var dialog = new ContentDialog
            {
                Title = request.DisplayName,
                Content = new OptimizationResultDialogViewModel(remaining),
                CloseButtonText = Loc.Instance[canRetry ? "Button.Cancel" : "Button.Ok"],
            };
            if (canRetry)
                dialog.PrimaryButtonText = Loc.Instance["Button.Retry"];

            var answer = await contentDialogService.ShowAsync(dialog, CancellationToken.None);
            if (!canRetry || answer != ContentDialogResult.Primary)
                break;

            var retry = await RetryAsync(request, remaining, onModified);

            remaining = retry.FailedSteps.OrderBy(step => step.Index).ToList();
        }

        return remaining;
    }

    /// <summary>
    ///     Retries failed steps off the UI thread and reports confirmed changes to the caller.
    /// </summary>
    /// <param name="request">The run whose steps failed.</param>
    /// <param name="failedSteps">The steps to retry.</param>
    /// <param name="onModified">Called if the retry confirmed a mutation.</param>
    /// <returns>What the retry recovered and what still failed.</returns>
    internal async Task<RetryFailedStepsResult> RetryAsync(
        OperationRequest request,
        IReadOnlyList<Change> failedSteps,
        Action? onModified = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(failedSteps);

        var result = await Task.Run(() =>
            OptimizationService.RetryFailedStepsWithResultsAsync(
                failedSteps,
                reverseOrder: false,
                logger,
                revertManager: null,
                optimizationId: request.Subject.Id,
                optimizationKey: request.Subject.Key
            )
        );
        if (result.ModifiedSystem)
            onModified?.Invoke();
        return result;
    }

    /// <summary>
    ///     Builds the progress dialog, or <see langword="null" /> when the shell cannot build it.
    /// </summary>
    private ContentDialog? TryCreateProgressDialog(
        OperationRequest request,
        ProcessingViewModel progressViewModel
    )
    {
        try
        {
            return new ContentDialog
            {
                Title = request.DisplayName,
                Content = new ProcessingDialog { DataContext = progressViewModel },
                IsFooterVisible = false,
            };
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not build the progress dialog");
            return null;
        }
    }

    /// <summary>Shows the progress dialog, keeping a failure of it out of the run.</summary>
    private async Task ShowProgressAsync(ContentDialog dialog)
    {
        try
        {
            await contentDialogService.ShowAsync(dialog, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not show the progress dialog");
        }
    }

    private void ShowFailure(string title, string message)
    {
        snackbarService.Show(
            title,
            message,
            ControlAppearance.Danger,
            new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
            TimeSpan.FromSeconds(5)
        );
    }
}
