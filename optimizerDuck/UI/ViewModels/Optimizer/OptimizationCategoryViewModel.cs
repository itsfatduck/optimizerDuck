using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Conditions;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels.Optimizer;

public partial class OptimizationCategoryViewModel : ViewModel
{
    #region Dependencies & Constructor

    private readonly IReadOnlyList<IOptimization> _allOptimizations;
    private bool _active;
    private int _visit;

    private readonly IOptionsMonitor<AppSettings> _appOptionsMonitor;
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<OptimizationCategoryViewModel> _logger;
    private readonly SystemInfoService _systemInfoService;
    private readonly OptimizationService _optimizationService;
    private readonly RevertManager _revertManager;
    private readonly ISnackbarService _snackbarService;

    public OptimizationCategoryViewModel(
        IOptimizationCategory category,
        OptimizationService optimizationService,
        RevertManager revertManager,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService,
        SystemInfoService systemInfoService,
        ILogger<OptimizationCategoryViewModel> logger,
        IOptionsMonitor<AppSettings> appOptionsMonitor
    )
    {
        _optimizationService = optimizationService;
        _revertManager = revertManager;
        _snackbarService = snackbarService;
        _logger = logger;
        _contentDialogService = contentDialogService;
        _systemInfoService = systemInfoService;
        _appOptionsMonitor = appOptionsMonitor;

        // The page and its preloaded category share a lifetime. A failed scan can be retried.
        _allOptimizations = category.Optimizations;
        foreach (var item in _allOptimizations.OfType<INotifyPropertyChanged>())
            item.PropertyChanged += OnOptimizationStateChanged;
    }

    #endregion

    #region Observable Properties

    [ObservableProperty]
    private bool _hideApplied;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowDetailsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleOptimizationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReconfigureOptimizationCommand))]
    private bool _isProcessing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleCards))]
    private ObservableCollection<IOptimization> _optimizations = [];

    public IReadOnlySet<IOptimization> VisibleCards { get; private set; } =
        new HashSet<IOptimization>();

    partial void OnOptimizationsChanged(ObservableCollection<IOptimization> value) =>
        VisibleCards = value.ToHashSet<IOptimization>(ReferenceEqualityComparer.Instance);

    [ObservableProperty]
    private IReadOnlyList<IOptimization> _orderedOptimizations = [];

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _selectedRiskFilterIndex; // 0=All, 1=Safe, 2=Moderate, 3=Risky

    [ObservableProperty]
    private int _selectedSortByIndex; // 0=Risk & Status, 1=Name, 2=Risk, 3=Status
    #endregion

    #region Filter & Search

    public bool HasAppliedOptimizations =>
        _allOptimizations.Any(o => o.State.IsApplied || o.State.IsAlreadyOptimal);

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedRiskFilterIndexChanged(int value) => ApplyFilter();

    partial void OnSelectedSortByIndexChanged(int value) => SortAndFilter();

    partial void OnHideAppliedChanged(bool value) => ApplyFilter();

    #endregion

    #region CanExecutes

    private bool CanToggleOptimization(IOptimization? optimization) =>
        !IsProcessing && optimization is not null;

    #endregion CanExecutes

    #region Commands

    /// <summary>
    ///     Applies the optimization when it is not applied (or drifted) and reverts it when it
    ///     matches and carries revert data.
    /// </summary>
    /// <param name="optimization">The optimization to apply or revert.</param>
    [RelayCommand(CanExecute = nameof(CanToggleOptimization))]
    private async Task ToggleOptimizationAsync(IOptimization optimization)
    {
        if (optimization.State.Presence == OptimizationPresence.AlreadyOptimal)
            return;

        IsProcessing = true;
        try
        {
            var visit = _visit;
            var isReverting = optimization.State.IsUndoSelected;
            IReadOnlyDictionary<string, string>? selectedOptions = null;

            if (!isReverting)
            {
                if (optimization is IConfigurableOptimization configurable)
                {
                    var id = optimization.Id;
                    var previousSelections = optimization.State.HasRevertData
                        ? optimization.State.GetInitialOptions(isReconfiguring: false)
                        : await Task.Run(() =>
                            ChangeRecordStore.TryRead(id, _logger)?.SelectedOptions
                        );
                    var optionsResult = await ShowOptionsDialogAsync(
                        optimization,
                        configurable,
                        previousSelections,
                        visit,
                        isReconfiguring: false
                    );
                    if (optionsResult.Action != OptimizationOptionsAction.Apply)
                        return;

                    selectedOptions = optionsResult.SelectedOptions;
                }
                else if (optimization is BaseOptimization { RequiresConfirmation: true })
                {
                    var confirmed = await ShowRiskyConfirmationAsync(optimization);
                    if (!confirmed || !CanContinue(visit))
                        return;
                }
            }

            var (canProceed, restorePointCreated) = await EnsureRestorePointAsync();
            if (!canProceed || !CanContinue(visit))
                return;

            if (!isReverting)
                await ApplyOptimizationAsync(optimization, restorePointCreated, selectedOptions);
            else
                await RevertOptimizationAsync(optimization, restorePointCreated);
        }
        catch (Exception ex)
        {
            await FinalizeOperationAsync(optimization);
            _logger.LogError(
                ex,
                "Failed to toggle optimization {Name}",
                optimization.OptimizationKey
            );
            _snackbarService.Show(
                Loc.Instance["Optimization.Toggle.Snackbar.Error.Title"],
                Loc.Instance["Optimization.Toggle.Snackbar.Error.Message", ex.Message],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
        finally
        {
            IsProcessing = false;
            // A one-way switch toggles locally even if the operation leaves the source unchanged.
            optimization.State.NotifyToggleVisualReset();
        }
    }

    /// <summary>
    ///     Reconfigures an applied configurable optimization via Revert-then-Apply.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanToggleOptimization))]
    private async Task ReconfigureOptimizationAsync(IOptimization optimization)
    {
        if (
            optimization is not IConfigurableOptimization configurable
            || !optimization.State.IsUndoSelected
        )
            return;

        IsProcessing = true;
        try
        {
            var previousSelections = optimization.State.GetInitialOptions(isReconfiguring: true);
            var optionsResult = await ShowOptionsDialogAsync(
                optimization,
                configurable,
                previousSelections,
                _visit,
                isReconfiguring: true
            );
            if (optionsResult.Action == OptimizationOptionsAction.Cancelled)
                return;

            if (optionsResult.Action == OptimizationOptionsAction.Revert)
            {
                await RevertOptimizationAsync(optimization, restorePointCreated: false);
                return;
            }

            var revertResult = await RunWithProcessingDialogAsync(optimization, p =>
                _optimizationService.RevertAsync(optimization, p)
            );

            var (revertNotification, message) = await ResolveRevertNotificationAsync(
                optimization,
                revertResult
            );

            if (revertNotification != OperationNotificationState.Success)
            {
                await FinalizeOperationAsync(optimization);
                ShowOperationOutcomeSnackbar(
                    revertNotification,
                    OptimizationOperation.Revert,
                    message
                );
                LogOperationOutcome(revertNotification, "revert", optimization);
                return;
            }

            await ApplyOptimizationAsync(
                optimization,
                restorePointCreated: false,
                optionsResult.SelectedOptions
            );
        }
        catch (Exception ex)
        {
            await FinalizeOperationAsync(optimization);
            _logger.LogError(
                ex,
                "Failed to reconfigure optimization {Name}",
                optimization.OptimizationKey
            );
            _snackbarService.Show(
                Loc.Instance["Optimization.Toggle.Snackbar.Error.Title"],
                Loc.Instance["Optimization.Toggle.Snackbar.Error.Message", ex.Message],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
        finally
        {
            IsProcessing = false;
        }
    }

    private async Task RevertRemainingAfterDriftAsync(IOptimization optimization)
    {
        IsProcessing = true;
        try
        {
            await RevertOptimizationAsync(optimization, restorePointCreated: false);
        }
        catch (OperationCanceledException)
        {
            await FinalizeOperationAsync(optimization);
        }
        finally
        {
            IsProcessing = false;
        }
    }

    /// <summary>
    ///     Ensures a restore point is created before modifying system settings.
    /// </summary>
    private async Task<(bool Proceed, bool RestorePointCreated)> EnsureRestorePointAsync()
    {
        if (_optimizationService.WasRequestedRestorePoint)
            return (true, false);

        var (proceed, created) = await HandleRestorePointAsync();
        if (!proceed)
            return (false, false);

        _optimizationService.WasRequestedRestorePoint = true;
        return (true, created);
    }

    /// <summary>
    ///     Applies an optimization with progress reporting and retry handling.
    /// </summary>
    private async Task ApplyOptimizationAsync(
        IOptimization optimization,
        bool restorePointCreated,
        IReadOnlyDictionary<string, string>? selectedOptions = null
    )
    {
        _logger.LogInformation(
            "===== START applying {Name} ({Id}) =====",
            optimization.OptimizationKey,
            optimization.Id
        );

        var applyResult = await RunWithProcessingDialogAsync(optimization, p =>
            _optimizationService.ApplyAsync(optimization, p, selectedOptions)
        );

        if (applyResult.Status == OptimizationSuccessResult.Failed)
        {
            ShowOperationOutcomeSnackbar(
                OperationNotificationState.Failed,
                OptimizationOperation.Apply,
                applyResult.Message,
                restorePointCreated
            );
            _logger.LogWarning("Apply failed: {Message}", applyResult.Message);
            await FinalizeOperationAsync(optimization);
            return;
        }

        if (applyResult.Status == OptimizationSuccessResult.NothingToDo)
        {
            await FinalizeOperationAsync(optimization);
            ShowOperationOutcomeSnackbar(
                OperationNotificationState.NothingToDo,
                OptimizationOperation.Apply,
                applyResult.Message,
                restorePointCreated
            );
            LogOperationOutcome(OperationNotificationState.NothingToDo, "apply", optimization);
            _logger.LogInformation(
                "===== END applying {Name} ({Id}) =====",
                optimization.OptimizationKey,
                optimization.Id
            );
            return;
        }

        var (notificationState, message) = await ResolveApplyNotificationAsync(
            optimization,
            applyResult
        );
        await FinalizeOperationAsync(optimization);
        ShowOperationOutcomeSnackbar(
            notificationState,
            OptimizationOperation.Apply,
            message,
            restorePointCreated
        );

        LogOperationOutcome(notificationState, "apply", optimization);
        _logger.LogInformation(
            "===== END applying {Name} ({Id}) =====",
            optimization.OptimizationKey,
            optimization.Id
        );
    }

    /// <summary>
    ///     Reverts an optimization with progress reporting and retry handling.
    /// </summary>
    /// <param name="optimization">The optimization to revert.</param>
    /// <param name="restorePointCreated">Whether a restore point was created beforehand.</param>
    private async Task RevertOptimizationAsync(IOptimization optimization, bool restorePointCreated)
    {
        _logger.LogInformation(
            "===== START reverting {Name} ({Id}) =====",
            optimization.OptimizationKey,
            optimization.Id
        );

        var revertResult = await RunWithProcessingDialogAsync(optimization, p =>
            _optimizationService.RevertAsync(optimization, p)
        );

        var (notificationState, message) = await ResolveRevertNotificationAsync(
            optimization,
            revertResult
        );
        await FinalizeOperationAsync(optimization);
        ShowOperationOutcomeSnackbar(
            notificationState,
            OptimizationOperation.Revert,
            message,
            restorePointCreated
        );

        LogOperationOutcome(notificationState, "revert", optimization);
        _logger.LogInformation(
            "===== END reverting {Name} ({Id}) =====",
            optimization.OptimizationKey,
            optimization.Id
        );
    }

    private async Task FinalizeOperationAsync(IOptimization optimization)
    {
        await OptimizationService.UpdateOptimizationStateAsync(
            _systemInfoService.Snapshot,
            optimization
        );
        ApplyFilter();
    }

    private void LogOperationOutcome(
        OperationNotificationState notificationState,
        string operationName,
        IOptimization optimization
    )
    {
        var level = notificationState
            is OperationNotificationState.Success
                or OperationNotificationState.NothingToDo
            ? LogLevel.Information
            : LogLevel.Warning;

        var pastTense = operationName switch
        {
            "apply" => "applied",
            "revert" => "reverted",
            _ => $"{operationName}ed",
        };

        var message =
            notificationState == OperationNotificationState.Success ? $"Successfully {pastTense}"
            : notificationState == OperationNotificationState.NothingToDo
                ? $"Nothing to {operationName} for"
            : notificationState == OperationNotificationState.Partial ? $"Partially {pastTense}"
            : $"Failed to {operationName}";

        _logger.Log(level, "{Message}: {Name}", message, optimization.OptimizationKey);
    }

    /// <summary>
    ///     Hides the unsupported condition state for this session, so the optimization shows its
    ///     normal card and can be applied anyway. The hide choice is not persisted.
    /// </summary>
    [RelayCommand]
    private void HideCondition(IOptimization optimization)
    {
        if (optimization is BaseOptimization baseOptimization)
            baseOptimization.IsConditionHidden = true;
    }

    private bool CanContinue(int visit) =>
        visit == _visit
        && !OperationLifetime.Shared.IsStopping
        && _contentDialogService.GetDialogHostEx() is { Content: null };

    [RelayCommand(CanExecute = nameof(CanToggleOptimization))]
    private async Task ShowDetailsAsync(IOptimization optimization)
    {
        try
        {
            var id = optimization.Id;
            var visit = _visit;
            var driftedRevert = optimization.State.IsDrifted
                ? await Task.Run(() => RevertManager.GetRevertDigestAsync(id))
                : null;
            if (IsProcessing || !CanContinue(visit))
                return;
            var dialogViewModel = new OptimizationDetailsViewModel(
                optimization,
                _systemInfoService.Snapshot,
                _snackbarService,
                _logger
            );
            var dialogContent = new OptimizationDetailsDialog { DataContext = dialogViewModel };
            var dialog = new ContentDialog
            {
                Title = BuildDialogTitle(optimization),
                Content = dialogContent,
                CloseButtonText = Loc.Instance["Button.Ok"],
            };

            void OnCloseRequested() => dialog.Hide();
            dialogViewModel.CloseRequested += OnCloseRequested;
            try
            {
                await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
            }
            finally
            {
                dialogViewModel.CloseRequested -= OnCloseRequested;
            }

            if (!CanContinue(visit))
                return;

            switch (dialogViewModel.PendingAction)
            {
                case DetailsDialogAction.Reconfigure:
                    await ReconfigureOptimizationAsync(optimization);
                    break;
                case DetailsDialogAction.RevertRemaining:
                    await RevertRemainingAfterDriftAsync(optimization);
                    break;
                case DetailsDialogAction.ClearStaleRevert:
                    await _optimizationService.ClearStaleRevertDataAsync(
                        optimization,
                        _systemInfoService.Snapshot,
                        driftedRevert
                    );
                    ApplyFilter();
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Failed to access revert data for {Id}", optimization.Id);
            _snackbarService.Show(
                Loc.Instance["OptimizationDetailsDialog.ClearStale"],
                ex.Message,
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
    }

    #endregion Commands

    #region Helpers

    protected override async Task InitializeOnceAsync()
    {
        IsLoading = true;
        try
        {
            var snapshot = await _systemInfoService.EnsureSnapshotAsync();
            if (snapshot.IsUnknown)
                _logger.LogWarning(
                    "System snapshot is unavailable; conditions fail open for this session"
                );

            await OptimizationService.UpdateOptimizationStateAsync(snapshot, _allOptimizations);

            await UiThread.InvokeAsync(() =>
            {
                EvaluateConditions(_systemInfoService.Snapshot);
                SortAndFilter();
            });
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    ///     Re-evaluates every condition and re-applies the filter when the system snapshot is
    ///     refreshed.
    /// </summary>
    private void OnSnapshotRefreshed(object? sender, SystemInfo snapshot) =>
        _ = ReEvaluateConditionsAsync();

    protected override void OnLanguageChanged(CultureInfo newCulture) =>
        _ = ReEvaluateConditionsAsync(sort: SelectedSortByIndex == 1);

    private Task ReEvaluateConditionsAsync(bool sort = false) =>
        UiThread.InvokeAsync(() =>
        {
            if (!_active || !IsInitialized)
                return;

            EvaluateConditions(_systemInfoService.Snapshot);
            if (sort)
                SortAndFilter();
            else
                ApplyFilter();
        });

    /// <summary>
    ///     Keeps <see cref="HasAppliedOptimizations"/> in sync when any optimization's
    ///     <see cref="IOptimization.State"/> changes (applied status or instance swap).
    /// </summary>
    private void OnOptimizationStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IOptimization.State))
            OnPropertyChanged(nameof(HasAppliedOptimizations));
    }

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        var wasAlreadyInitialized = IsInitialized;
        if (!_active)
        {
            _active = true;
            _systemInfoService.SnapshotRefreshed += OnSnapshotRefreshed;
        }

        await base.OnNavigatedToAsync();

        if (wasAlreadyInitialized && _allOptimizations.Count > 0)
        {
            var snapshot = _systemInfoService.Snapshot;
            if (!snapshot.IsUnknown)
                await OptimizationService.UpdateOptimizationStateAsync(snapshot, _allOptimizations);

            await ReEvaluateConditionsAsync(sort: true);
        }
    }

    /// <inheritdoc />
    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        _visit++;
        _systemInfoService.SnapshotRefreshed -= OnSnapshotRefreshed;
        return base.OnNavigatedFromAsync();
    }

    /// <summary>
    ///     Re-evaluates every optimization's condition against the system snapshot.
    /// </summary>
    private void EvaluateConditions(SystemInfo snapshot)
    {
        ConditionEvaluator.EvaluateAll(
            _allOptimizations,
            o => o.ConditionType,
            (o, r) => o.ConditionResult = r,
            snapshot,
            _logger
        );
    }

    private void SortAndFilter()
    {
        SortCards();
        ApplyFilter();
    }

    private void SortCards()
    {
        var ordered = SelectedSortByIndex switch
        {
            1 => _allOptimizations.OrderBy(o => o.Name),
            2 => _allOptimizations.OrderBy(o => o.Risk),
            3 => _allOptimizations.OrderByDescending(o => o.State.IsApplied),
            _ => _allOptimizations.OrderBy(o => o.Risk).ThenByDescending(o => o.State.IsApplied),
        };

        var cards = ordered.ToArray();
        if (!OrderedOptimizations.SequenceEqual(cards, ReferenceEqualityComparer.Instance))
            OrderedOptimizations = cards;
    }

    private void ApplyFilter()
    {
        // Keep the current card under the pointer after apply or undo.
        if (OrderedOptimizations.Count == 0 && _allOptimizations.Count > 0)
            SortCards();

        var query = OrderedOptimizations.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            static string WithoutDirectionMarks(string text) =>
                text.Replace("\u200E", string.Empty, StringComparison.Ordinal);

            var search = WithoutDirectionMarks(SearchText.Trim());
            bool Matches(string text) =>
                WithoutDirectionMarks(text).Contains(search, StringComparison.OrdinalIgnoreCase);

            query = query.Where(o =>
                Matches(o.Name)
                || Matches(o.ShortDescription)
                || (
                    o is BaseOptimization bo
                    && (
                        bo.TagDisplays.Any(t => Matches(t.Display))
                        || bo.ImpactDisplays.Any(i => Matches(i.Label))
                    )
                )
            );
        }

        query = SelectedRiskFilterIndex switch
        {
            1 => query.Where(o => o.Risk == OptimizationRisk.Safe),
            2 => query.Where(o => o.Risk == OptimizationRisk.Moderate),
            3 => query.Where(o => o.Risk == OptimizationRisk.Risky),
            _ => query,
        };

        if (HideApplied)
            query = query.Where(o => !o.State.IsApplied && !o.State.IsAlreadyOptimal);

        var filtered = query.ToList();
        if (!Optimizations.SequenceEqual(filtered, ReferenceEqualityComparer.Instance))
            Optimizations = new ObservableCollection<IOptimization>(filtered);

        OnPropertyChanged(nameof(HasAppliedOptimizations));
    }

    #endregion Helpers
}
