using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.UI;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using TextBlock = Wpf.Ui.Controls.TextBlock;

namespace optimizerDuck.UI.ViewModels.Optimizer;

public partial class OptimizationCategoryViewModel
{
    /// <summary>
    ///     Runs a long-running action with a processing dialog.
    /// </summary>
    private async Task<T> RunWithProcessingDialogAsync<T>(
        IOptimization optimization,
        Func<IProgress<ProcessingProgress>, Task<T>> action
    )
        where T : IMutationResult
    {
        var viewModel = new ProcessingViewModel();
        var dialog = new ContentDialog
        {
            Title = BuildDialogTitle(optimization),
            Content = new ProcessingDialog { DataContext = viewModel },
            IsFooterVisible = false,
        };

        var presentation = _contentDialogService.ShowAsync(dialog, CancellationToken.None);

        try
        {
            var progress = viewModel.ProgressReporter;
            return await RestartPrompt.RunAsync(() => Task.Run(() => action(progress)));
        }
        finally
        {
            dialog.Hide();
            await presentation;
        }
    }

    private async Task<OptimizationOptionsResult> ShowOptionsDialogAsync(
        IOptimization optimization,
        IConfigurableOptimization configurable,
        IReadOnlyDictionary<string, string>? previousSelections,
        int visit,
        bool isReconfiguring
    )
    {
        if (!CanContinue(visit))
            return new(OptimizationOptionsAction.Cancelled);
        var options = await Task.Run(() =>
            configurable.GetOptions(_systemInfoService.Snapshot, previousSelections)
        );
        if (!CanContinue(visit))
            return new(OptimizationOptionsAction.Cancelled);
        var viewModel = new OptimizationOptionsViewModel(
            optimization,
            options,
            configurable.RequiresAtLeastOneSelection,
            isReconfiguring,
            previousSelections
        );
        var dialog = new ContentDialog
        {
            Title = BuildDialogTitle(optimization),
            Content = new OptimizationOptionsDialog { DataContext = viewModel },
        };
        void BindOption(DependencyProperty property, string path) =>
            dialog.SetBinding(
                property,
                new Binding(path) { Source = viewModel, Mode = BindingMode.OneWay }
            );

        BindLocalized(dialog, ContentDialog.CloseButtonTextProperty, "Button.Cancel");
        BindOption(
            ContentDialog.PrimaryButtonTextProperty,
            nameof(OptimizationOptionsViewModel.PrimaryButtonText)
        );
        BindOption(
            ContentDialog.PrimaryButtonAppearanceProperty,
            nameof(OptimizationOptionsViewModel.PrimaryButtonAppearance)
        );
        BindOption(
            ContentDialog.IsPrimaryButtonEnabledProperty,
            nameof(OptimizationOptionsViewModel.CanApply)
        );

        var result = await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary && CanContinue(visit)
            ? viewModel.BuildConfirmResult()
            : new(OptimizationOptionsAction.Cancelled);
    }

    private async Task<bool> ShowRiskyConfirmationAsync(IOptimization optimization)
    {
        var stack = new StackPanel { MinWidth = 420, MaxWidth = 540 };
        stack.Children.Add(
            new TextBlock
            {
                FontTypography = FontTypography.Body,
                Text = Loc.Instance["Optimizer.Confirm.Message"],
                TextWrapping = TextWrapping.Wrap,
            }
        );

        if (optimization is BaseOptimization { HasTradeOff: true } bo)
        {
            stack.Children.Add(
                new InfoBar
                {
                    Margin = new Thickness(0, 12, 0, 0),
                    Severity = InfoBarSeverity.Warning,
                    IsOpen = true,
                    IsClosable = false,
                    Title = Loc.Instance["OptimizationDetailsDialog.TradeOff"],
                    Message = bo.TradeOff,
                }
            );
        }

        var dialog = new ContentDialog
        {
            Title = BuildDialogTitle(optimization),
            Content = stack,
            PrimaryButtonAppearance = ControlAppearance.Danger,
            DefaultButton = ContentDialogButton.Close,
        };
        BindLocalized(dialog, ContentDialog.PrimaryButtonTextProperty, "Optimizer.Confirm.Apply");
        BindLocalized(dialog, ContentDialog.CloseButtonTextProperty, "Button.Cancel");

        var result = await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary;
    }

    private async Task<int> RetryAndCountRemainingFailuresAsync(
        IOptimization optimization,
        IReadOnlyList<Change> failedSteps,
        RevertResult? revert = null
    )
    {
        if (failedSteps.Count == 0)
            return 0;

        var remainingFailedSteps = failedSteps.OrderBy(s => s.Index).ToList();
        while (remainingFailedSteps.Count > 0)
        {
            var canRetry = remainingFailedSteps.Any(s => s.Retry != null);
            var dialogViewModel = new OptimizationResultDialogViewModel(
                remainingFailedSteps,
                revert is not null ? ChangeRecordOperation.Revert : ChangeRecordOperation.Apply
            );
            var dialog = new ContentDialog
            {
                Title = BuildDialogTitle(optimization),
                Content = dialogViewModel,
            };
            if (canRetry)
            {
                BindLocalized(dialog, ContentDialog.PrimaryButtonTextProperty, "Button.Retry");
                BindLocalized(dialog, ContentDialog.CloseButtonTextProperty, "Button.Cancel");
            }
            else
            {
                BindLocalized(dialog, ContentDialog.CloseButtonTextProperty, "Button.Ok");
            }

            var result = await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
            if (!canRetry || result != ContentDialogResult.Primary)
                break;

            var retryResult = await RunWithProcessingDialogAsync(optimization, progress =>
                revert is not null
                    ? OptimizationService.RetryRevertStepsAsync(
                        optimization,
                        revert,
                        remainingFailedSteps,
                        _logger,
                        progress
                    )
                    : OptimizationService.RetryFailedStepsWithResultsAsync(
                        remainingFailedSteps,
                        false,
                        _logger,
                        _revertManager,
                        optimization.Id,
                        optimization.OptimizationKey,
                        progress
                    )
            );
            remainingFailedSteps = retryResult.FailedSteps.OrderBy(s => s.Index).ToList();
        }

        return remainingFailedSteps.Count;
    }

    private async Task<OperationNotification> ResolveApplyNotificationAsync(
        IOptimization optimization,
        OptimizationResult result
    )
    {
        var remaining = await RetryAndCountRemainingFailuresAsync(optimization, result.FailedSteps);
        return ResolveApplyNotification(optimization.Name, result, remaining);
    }

    private async Task<OperationNotification> ResolveRevertNotificationAsync(
        IOptimization optimization,
        RevertResult result
    )
    {
        var remaining = await RetryAndCountRemainingFailuresAsync(
            optimization,
            result.FailedSteps,
            result
        );
        return ResolveRevertNotification(optimization.Name, result, remaining);
    }

    internal static OperationNotification ResolveApplyNotification(
        string name,
        OptimizationResult result,
        int remaining
    )
    {
        if (result.Status == OptimizationSuccessResult.Success)
            return new(OperationNotificationState.Success, result.Message);
        if (result.FailedSteps.Count == 0)
            return new(OperationNotificationState.Failed, result.Message);
        if (remaining == result.FailedSteps.Count || result.Exception is OperationCanceledException)
            return new(OperationNotificationState.Partial, result.Message);

        return remaining == 0
            ? new(
                OperationNotificationState.Success,
                Loc.Instance["Optimization.Apply.Success", name]
            )
            : new(
                OperationNotificationState.Partial,
                Loc.Instance["Optimization.Apply.Error.FailedWithSteps", name, remaining]
            );
    }

    internal static OperationNotification ResolveRevertNotification(
        string name,
        RevertResult result,
        int remaining
    )
    {
        if (result.Success)
            return new(OperationNotificationState.Success, result.Message);
        if (remaining == result.FailedSteps.Count || result.CleanupFailed)
            return new(
                result.AllStepsFailed
                    ? OperationNotificationState.Failed
                    : OperationNotificationState.Partial,
                result.Message
            );

        return remaining == 0
            ? new(
                OperationNotificationState.Success,
                Loc.Instance["Optimization.Revert.Success", name]
            )
            : new(
                OperationNotificationState.Partial,
                Loc.Instance["Optimization.Revert.Error.FailedWithSteps", name, remaining]
            );
    }

    /// <summary>
    ///     Shows a snackbar notification based on the operation outcome.
    /// </summary>
    private void ShowOperationOutcomeSnackbar(
        OperationNotificationState notificationState,
        OptimizationOperation operation,
        string message,
        bool restorePointCreated = false
    )
    {
        var showSuccess = _appOptionsMonitor.CurrentValue.Optimize.ShowCompletionNotification;
        var finalMessage = message;

        if (restorePointCreated && showSuccess)
            finalMessage +=
                "\n"
                + Loc.Instance["RestorePoint.Snackbar.Success.Message", Shared.RestorePointName];

        if (notificationState == OperationNotificationState.NothingToDo)
        {
            // Respects the completion notification setting like the success path, because the
            // card already carries the mark when the toast is turned off.
            if (showSuccess)
                _snackbarService.Show(
                    Loc.Instance["Optimization.Apply.Snackbar.NothingToDo.Title"],
                    finalMessage,
                    ControlAppearance.Info,
                    new SymbolIcon { Symbol = SymbolRegular.Info24, Filled = true },
                    TimeSpan.FromSeconds(5)
                );
        }
        else if (notificationState == OperationNotificationState.Success)
        {
            if (showSuccess)
                _snackbarService.Show(
                    operation == OptimizationOperation.Apply
                        ? Loc.Instance["Optimization.Apply.Snackbar.Success.Title"]
                        : Loc.Instance["Optimization.Revert.Snackbar.Success.Title"],
                    finalMessage,
                    ControlAppearance.Success,
                    new SymbolIcon { Symbol = SymbolRegular.CheckmarkCircle24, Filled = true },
                    TimeSpan.FromSeconds(5)
                );
        }
        else if (notificationState == OperationNotificationState.Partial)
        {
            _snackbarService.Show(
                operation == OptimizationOperation.Apply
                    ? Loc.Instance["Optimization.Apply.Snackbar.Error.Title"]
                    : Loc.Instance["Optimization.Revert.Snackbar.Error.Title"],
                finalMessage,
                ControlAppearance.Caution,
                new SymbolIcon { Symbol = SymbolRegular.Warning24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
        else if (notificationState == OperationNotificationState.Failed)
        {
            _snackbarService.Show(
                operation == OptimizationOperation.Apply
                    ? Loc.Instance["Optimization.Apply.Snackbar.Error.Title"]
                    : Loc.Instance["Optimization.Revert.Snackbar.Error.Title"],
                finalMessage,
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
    }

    private async Task<(bool Proceed, bool RestorePointCreated)> HandleRestorePointAsync()
    {
        var dialogContent = new RestorePointDialog();
        var dialog = new ContentDialog { Content = dialogContent };
        BindLocalized(dialog, ContentDialog.TitleProperty, "RestorePoint.Title");
        BindLocalized(dialog, ContentDialog.PrimaryButtonTextProperty, "Button.Ok");
        BindLocalized(dialog, ContentDialog.SecondaryButtonTextProperty, "Button.Skip");
        BindLocalized(dialog, ContentDialog.CloseButtonTextProperty, "Button.Cancel");

        var result = await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
        if (result == ContentDialogResult.None)
        {
            _logger.LogInformation("User cancelled the restore point dialog");
            return (false, false);
        }

        if (result == ContentDialogResult.Secondary)
        {
            _logger.LogInformation("User chose to skip creating a restore point");
            return (true, false);
        }

        RestorePointResult resultState;
        try
        {
            resultState = await _optimizationService.CreateRestorePointAsync();
        }
        catch (OperationCanceledException)
        {
            return (false, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create a restore point");
            resultState = RestorePointResult.Failed;
        }

        if (resultState == RestorePointResult.Success)
        {
            if (!_appOptionsMonitor.CurrentValue.Optimize.ShowCompletionNotification)
                _snackbarService.Show(
                    Loc.Instance["RestorePoint.Snackbar.Success.Title"],
                    Loc.Instance["RestorePoint.Snackbar.Success.Message", Shared.RestorePointName],
                    ControlAppearance.Success,
                    new SymbolIcon { Symbol = SymbolRegular.CheckmarkCircle24, Filled = true },
                    TimeSpan.FromSeconds(5)
                );

            return (true, true);
        }

        var message = Loc.Instance["RestorePoint.Snackbar.Error.Message"];
        if (resultState == RestorePointResult.FrequencyLimitReached)
            message = $"{Loc.Instance["RestorePoint.Snackbar.Warning.LimitReached"]}\n{message}";

        var choice = await _contentDialogService.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = Loc.Instance["RestorePoint.Snackbar.Error.Title"],
                Content = message,
                PrimaryButtonText = Loc.Instance["Button.Skip"],
                CloseButtonText = Loc.Instance["Button.Cancel"],
                DefaultButton = ContentDialogButton.Close,
            },
            CancellationToken.None
        );

        return (choice == ContentDialogResult.Primary, false);
    }

    /// <summary>
    ///     Binds a dialog property to a localization key so it follows runtime language changes.
    /// </summary>
    private static void BindLocalized(ContentDialog dialog, DependencyProperty property, string key)
    {
        dialog.SetBinding(
            property,
            new Binding($"[{key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }
        );
    }

    /// <summary>
    ///     Builds the dialog title for an optimization.
    /// </summary>
    private static TextBlock BuildDialogTitle(IOptimization optimization) =>
        new()
        {
            FontTypography = FontTypography.Subtitle,
            Text = optimization.Name,
            TextWrapping = TextWrapping.Wrap,
        };

    internal readonly record struct OperationNotification(
        OperationNotificationState State,
        string Message
    );

    internal enum OperationNotificationState
    {
        Success,
        Partial,
        Failed,
        NothingToDo,
    }

    private enum OptimizationOperation
    {
        Apply,
        Revert,
    }
}
