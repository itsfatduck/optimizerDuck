using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;
using ScheduledTaskModel = optimizerDuck.Domain.Optimizations.Models.ScheduledTask.ScheduledTaskModel;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class ScheduledTasksViewModel : ViewModel
{
    private readonly List<ScheduledTaskModel> _allTasks = [];
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<ScheduledTasksViewModel> _logger;
    private readonly ToolRunPresenter _presenter;
    private readonly ISnackbarService _snackbarService;
    private Task _inventoryLoad = Task.CompletedTask;
    private long? _tasksRevision;
    private bool _hasCurrentTasks;
    private bool _includesMicrosoft;
    private bool _scanFailed;
    private bool _active;

    internal Func<ScheduledTaskScope, Task<ScheduledTaskScan>> ScanTasksAsync { get; init; }
    internal Func<OpCall, string, bool, Task<OpResult>> SetTaskEnabledAsync { get; init; } =
        StartupManagerService.SetScheduledTaskEnabledAsync;
    internal Func<string, ScheduledTaskStatus> ReadTaskState { get; init; } =
        ScheduledTaskService.GetTaskStatus;
    internal Func<OpCall, string, bool, OpResult> RequestExecution { get; init; } =
        (call, path, run) =>
            run
                ? ScheduledTaskService.RunTask(call, path)
                : ScheduledTaskService.StopTask(call, path);
    internal CrossPageEventBus InventoryRevisions { get; init; } = CrossPageEventBus.Shared;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanIncomplete))]
    private bool _hideMicrosoftTasks = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotLoading))]
    [NotifyPropertyChangedFor(nameof(ShowRefreshButton))]
    [NotifyCanExecuteChangedFor(nameof(ToggleTaskCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunTaskCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopTaskCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteTaskCommand))]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isLoadingMore;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _sortByIndex;

    public ScheduledTasksViewModel(
        ToolRunPresenter presenter,
        IContentDialogService contentDialogService,
        ISnackbarService snackbarService,
        ILogger<ScheduledTasksViewModel> logger
    )
    {
        _presenter = presenter;
        _contentDialogService = contentDialogService;
        _snackbarService = snackbarService;
        _logger = logger;
        ScanTasksAsync = scope => Task.Run(() => ScheduledTaskService.ScanTasks(scope, logger));
    }

    public RangeObservableCollection<ScheduledTaskModel> Tasks { get; } = [];

    public bool IsNotLoading => !IsLoading;
    public bool IsScanIncomplete => _scanFailed && NeedsScan;
    public bool HasData => _allTasks.Count > 0;

    public bool HasResults => Tasks.Count > 0;
    public bool ShowRefreshButton => IsNotLoading;

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        _active = true;
        await base.OnNavigatedToAsync();
        await EnsureInventoryAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        return base.OnNavigatedFromAsync();
    }

    [RelayCommand]
    private Task Refresh() => EnsureInventoryAsync(force: true);

    private bool NeedsScan =>
        _tasksRevision != InventoryRevisions.ScheduledTasksRevision
        || (!HideMicrosoftTasks && !_includesMicrosoft);

    private Task EnsureInventoryAsync(bool force = false)
    {
        var pending = InventoryRevisions.HasPendingTaskToggles;
        if (
            force
            || (
                IsLoadingMore
                && (_tasksRevision != InventoryRevisions.ScheduledTasksRevision || pending)
            )
        )
        {
            // A folder scan can only extend the same set of visible rows it started with.
            _tasksRevision = null;
            _hasCurrentTasks = false;
            IsLoadingMore = false;
            IsLoading = true;
        }

        if (_inventoryLoad.IsCompleted && (NeedsScan || pending))
            _inventoryLoad = LoadDataAsync();

        return _inventoryLoad;
    }

    [RelayCommand]
    private void OpenTaskScheduler()
    {
        try
        {
            WindowsShell.Open("taskschd.msc");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open Task Scheduler");
        }
    }

    private bool CanActOnTask(ScheduledTaskModel? task) =>
        IsNotLoading && _hasCurrentTasks && task is { IsStateKnown: true };

    [RelayCommand(CanExecute = nameof(CanActOnTask), AllowConcurrentExecutions = true)]
    private Task ToggleTaskAsync(ScheduledTaskModel? task)
    {
        if (task is null || !CanActOnTask(task) || task.IsToggling || !_allTasks.Contains(task))
            return Task.CompletedTask;

        return InventoryRevisions.RunTaskToggleAsync(task.FullPath, () =>
            ApplyTaskToggleAsync(task)
        );
    }

    private async Task ApplyTaskToggleAsync(ScheduledTaskModel task)
    {
        var enable = !task.IsEnabled;
        task.StateReadVersion++;
        task.IsToggling = true;
        task.IsEnabled = enable;
        try
        {
            var request = ToolRunPresenter.ToggleRequest(
                ToolSubjects.ScheduledTasks,
                task.Name,
                _logger,
                call => SetTaskEnabledAsync(call, task.FullPath, enable)
            );

            var live = await _presenter.ToggleTaskAsync(
                request,
                enable,
                () => ReadTaskState(task.FullPath),
                InventoryRevisions,
                FailureTitle
            );
            if (!live.ObservedEnabled.HasValue)
                task.IsEnabled = !enable;
            ReconcileTask(task, live);
        }
        finally
        {
            task.IsToggling = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanActOnTask))]
    private Task RunTask(ScheduledTaskModel? task) => RequestExecutionAsync(task, run: true);

    [RelayCommand(CanExecute = nameof(CanActOnTask))]
    private Task StopTask(ScheduledTaskModel? task) => RequestExecutionAsync(task, run: false);

    private async Task RequestExecutionAsync(ScheduledTaskModel? task, bool run)
    {
        if (task is null || !CanActOnTask(task) || !_allTasks.Contains(task))
            return;

        var request = NewToolRequest(context => RequestExecution(context, task.FullPath, run));
        var result = await _presenter.RunAsync(request);
        var accepted = await _presenter.ReportAsync(request, result, FailureTitle);
        var verified = await RefreshTaskStateAsync(task, reportFailure: accepted);
        if (!accepted || !verified)
            return;

        _snackbarService.Show(
            Loc.Instance[
                run ? "ScheduledTasks.Snackbar.Run.Title" : "ScheduledTasks.Snackbar.Stop.Title"
            ],
            Loc.Instance[
                run
                    ? "ScheduledTasks.Snackbar.Run.Message"
                    : "ScheduledTasks.Snackbar.Stop.Message",
                task.Name
            ],
            ControlAppearance.Success,
            new SymbolIcon
            {
                Symbol = run ? SymbolRegular.Play24 : SymbolRegular.Stop24,
                Filled = true,
            },
            TimeSpan.FromSeconds(3)
        );
    }

    [RelayCommand(CanExecute = nameof(CanActOnTask))]
    private async Task DeleteTask(ScheduledTaskModel? task)
    {
        if (task is null || !CanActOnTask(task) || !_allTasks.Contains(task))
            return;

        var dialog = new ContentDialog
        {
            Title = Loc.Instance["ScheduledTasks.Dialog.DeleteTitle"],
            Content = new ScheduledTaskDeleteDialog { DataContext = task },
            PrimaryButtonText = Loc.Instance["Common.Delete"],
            CloseButtonText = Loc.Instance["Common.Cancel"],
        };

        var result = await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
        if (
            result != ContentDialogResult.Primary
            || !CanActOnTask(task)
            || !_allTasks.Contains(task)
        )
            return;

        var request = NewToolRequest(context =>
            ScheduledTaskService.DeleteTask(context, task.FullPath)
        );
        var run = await _presenter.RunAsync(request);

        if (
            !await _presenter.ReportAsync(
                request,
                run,
                FailureTitle,
                InventoryRevisions.NotifyScheduledTasksChanged
            )
        )
            return;

        _allTasks.RemoveAll(t => t.FullPath == task.FullPath);
        ApplyFilter();

        _snackbarService.Show(
            Loc.Instance["ScheduledTasks.Snackbar.Delete.Title"],
            Loc.Instance["ScheduledTasks.Snackbar.Delete.Message", task.Name],
            ControlAppearance.Success,
            new SymbolIcon { Symbol = SymbolRegular.Delete24, Filled = true },
            TimeSpan.FromSeconds(3)
        );
    }

    [RelayCommand]
    private async Task ViewDetails(ScheduledTaskModel? task)
    {
        if (task == null)
            return;

        var dialogContent = new ScheduledTaskDetailsDialog { TaskModel = task };
        var dialog = new ContentDialog
        {
            Title = task.Name,
            TitleTemplate = (DataTemplate)dialogContent.Resources["TaskTitle"],
            Content = dialogContent,
            CloseButtonText = Loc.Instance["Button.Ok"],
        };

        await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSortByIndexChanged(int value) => ApplyFilter();

    partial void OnHideMicrosoftTasksChanged(bool value)
    {
        if (!value && _active && NeedsScan)
            _ = EnsureInventoryAsync();
        else
            ApplyFilter();
    }

    internal async Task<bool> RefreshTaskStateAsync(
        ScheduledTaskModel task,
        bool reportFailure = true
    )
    {
        if (task.IsToggling)
            await InventoryRevisions.WaitForTaskTogglesAsync();

        var version = ++task.StateReadVersion;
        ScheduledTaskStatus live;
        try
        {
            live = await Task.Run(() => ReadTaskState(task.FullPath));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh state for {Name}", task.Name);
            live = new(null, TaskEnabledState.Unknown);
        }

        if (task.StateReadVersion != version || !_allTasks.Contains(task))
            return false;

        var observed = live.ObservedEnabled;
        if (task.IsEnabled != observed)
            InventoryRevisions.NotifyScheduledTasksChanged();

        ReconcileTask(task, live);

        if (reportFailure && !observed.HasValue)
        {
            var key = live.Missing
                ? "ScheduledTasks.Error.TaskNotFound"
                : "Optimization.Apply.Error.Unknown";
            _presenter.ShowFailure(FailureTitle, Loc.Instance[key, task.Name]);
        }
        return observed.HasValue;
    }

    private void ReconcileTask(ScheduledTaskModel task, ScheduledTaskStatus live)
    {
        var wasKnown = task.IsStateKnown;
        live.ApplyTo(task);
        if (live.Missing)
            _allTasks.Remove(task);
        else
        {
            if (task.IsStateKnown != wasKnown)
            {
                ToggleTaskCommand.NotifyCanExecuteChanged();
                RunTaskCommand.NotifyCanExecuteChanged();
                StopTaskCommand.NotifyCanExecuteChanged();
                DeleteTaskCommand.NotifyCanExecuteChanged();
            }
            task.NotifyStateChanged();
        }

        if (live.Missing || SortByIndex is 1 or 3)
            ApplyFilter();
    }

    private async Task LoadDataAsync()
    {
        try
        {
            if (InventoryRevisions.HasPendingTaskToggles)
            {
                IsLoading = true;
                await InventoryRevisions.WaitForTaskTogglesAsync();
            }

            while (NeedsScan)
            {
                var expanding = _tasksRevision == InventoryRevisions.ScheduledTasksRevision;
                IsLoading = !expanding;
                if (!expanding)
                    _hasCurrentTasks = false;
                IsLoadingMore = expanding;
                var revision = InventoryRevisions.ScheduledTasksRevision;
                var scope =
                    expanding ? ScheduledTaskScope.MicrosoftDescendants
                    : HideMicrosoftTasks ? ScheduledTaskScope.Visible
                    : ScheduledTaskScope.All;
                var scan = await ScanTasksAsync(scope);
                await InventoryRevisions.WaitForTaskTogglesAsync();
                if (
                    revision != InventoryRevisions.ScheduledTasksRevision
                    || (expanding && _tasksRevision != revision)
                )
                {
                    if (!_active)
                        return;
                    continue;
                }

                if (scan.Succeeded || scan.Tasks.Count != 0)
                {
                    if (expanding)
                        _allTasks.RemoveAll(task => task.IsMicrosoftTask);
                    else
                        _allTasks.Clear();
                    _allTasks.AddRange(scan.Tasks);
                    _tasksRevision = scan.Succeeded || expanding ? revision : null;
                    _includesMicrosoft = scan.Succeeded && scope != ScheduledTaskScope.Visible;
                    ApplyFilter();
                    _hasCurrentTasks = true;
                }
                if (!scan.Succeeded)
                {
                    _logger.LogWarning(
                        "Scheduled task scan {Scope} returned partial results",
                        scope
                    );
                    ShowScanFailure();
                    return;
                }
                _scanFailed = false;
                _logger.LogInformation(
                    "Loaded {Count} scheduled tasks ({Scope})",
                    _allTasks.Count,
                    scope
                );
                if (!_active)
                    return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load scheduled tasks");
            ShowScanFailure();
        }
        finally
        {
            OnPropertyChanged(nameof(IsScanIncomplete));
            IsLoading = false;
            IsLoadingMore = false;
        }
    }

    private void ShowScanFailure()
    {
        _scanFailed = true;
        if (_active && IsScanIncomplete)
            _presenter.ShowInventoryFailure(Loc.Instance["ScheduledTasks.Header.Title"]);
    }

    /// <summary>Builds the run for one tool action.</summary>
    /// <param name="work">The provider call that records the run's steps.</param>
    private OperationRequest NewToolRequest(Func<OptimizationContext, OpResult> work) =>
        new(
            ToolSubjects.ScheduledTasks,
            Loc.Instance["ScheduledTasks.Header.Title"],
            _logger,
            RevertPersistence.Disabled,
            (_, context) =>
                Task.Run(
                    () =>
                    {
                        var result = work(context);
                        return result.Ok
                            ? context.Changes.ToApplyResult()
                            : ApplyResult.False(
                                result.Error
                                    ?? Loc.Instance["Optimization.Apply.Error.AllStepsFailed"]
                            );
                    },
                    context.CancellationToken
                )
        );

    /// <summary>Gets the heading a failed action is reported under.</summary>
    private static string FailureTitle => Loc.Instance["ScheduledTasks.Snackbar.Error.Title"];

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        var sorted = SortByIndex switch
        {
            0 => _allTasks.OrderBy(t => t.Name),
            1 => _allTasks.OrderBy(t => !t.IsEnabled).ThenBy(t => t.Name),
            2 => _allTasks.OrderBy(t => t.Path).ThenBy(t => t.Name),
            3 => _allTasks.OrderBy(t => t.State).ThenBy(t => t.Name),
            _ => _allTasks.OrderBy(t => t.Name),
        };

        var filtered = new List<ScheduledTaskModel>();
        foreach (var task in sorted)
        {
            if (HideMicrosoftTasks && task.IsMicrosoftTask)
                continue;

            if (
                hasSearch
                && !task.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !(
                    task.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false
                )
                && !task.FullPath.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !task.ActionSummary.Contains(search, StringComparison.OrdinalIgnoreCase)
            )
                continue;

            filtered.Add(task);
        }

        if (!Tasks.SequenceEqual(filtered, ReferenceEqualityComparer.Instance))
            Tasks.ReplaceAll(filtered);

        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasResults));
    }
}
