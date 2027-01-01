using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels;
using Wpf.Ui;
using Wpf.Ui.Controls;
using StartupApp = optimizerDuck.Domain.Optimizations.Models.StartupManager.StartupApp;
using StartupTask = optimizerDuck.Domain.Optimizations.Models.StartupManager.StartupTask;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class StartupManagerViewModel : ViewModel
{
    private readonly List<StartupApp> _allApps = [];
    private readonly List<StartupTask> _allTasks = [];
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<StartupManagerViewModel> _logger;
    private readonly ToolRunPresenter _presenter;
    private Task _inventoryLoad = Task.CompletedTask;
    private long? _appsRevision;
    private long? _tasksRevision;
    private bool _appsIncomplete;
    private bool _tasksIncomplete;
    private bool _active;

    internal Func<Task<StartupScan<StartupApp>>> ScanAppsAsync { get; init; }
    internal Func<Task<StartupScan<StartupTask>>> ScanTasksAsync { get; init; }
    internal Func<StartupApp, bool?> ReadAppState { get; init; }
    internal Func<OpCall, StartupApp, bool, Task<OpResult>> SetAppEnabledAsync { get; init; }
    internal Func<OpCall, StartupTask, bool, Task<OpResult>> SetTaskEnabledAsync { get; init; }
    internal Func<string, ScheduledTaskStatus> ReadTaskState { get; init; } =
        ScheduledTaskService.GetTaskStatus;
    internal CrossPageEventBus InventoryRevisions { get; init; } = CrossPageEventBus.Shared;

    [ObservableProperty]
    private string _appSearchText = string.Empty;

    [ObservableProperty]
    private int _appSortByIndex;

    [ObservableProperty]
    private bool _hideMicrosoftTasks = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotLoading))]
    [NotifyPropertyChangedFor(nameof(HasData))]
    [NotifyPropertyChangedFor(nameof(ShowRefreshButton))]
    [NotifyCanExecuteChangedFor(nameof(ToggleAppCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleTaskCommand))]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isScanIncomplete;

    [ObservableProperty]
    private string _taskSearchText = string.Empty;

    [ObservableProperty]
    private int _taskSortByIndex;

    public StartupManagerViewModel(
        StartupManagerService startupManagerService,
        ToolRunPresenter presenter,
        IContentDialogService contentDialogService,
        ILogger<StartupManagerViewModel> logger
    )
    {
        _presenter = presenter;
        _contentDialogService = contentDialogService;
        _logger = logger;
        ScanAppsAsync = startupManagerService.ScanStartupAppsAsync;
        ScanTasksAsync = startupManagerService.ScanStartupTasksAsync;
        ReadAppState = startupManagerService.ReadAppState;
        SetAppEnabledAsync = startupManagerService.ToggleStartupApp;
        SetTaskEnabledAsync = startupManagerService.ToggleStartupTask;
    }

    public RangeObservableCollection<StartupApp> Apps { get; } = [];
    public RangeObservableCollection<StartupTask> Tasks { get; } = [];

    public bool IsNotLoading => !IsLoading;

    public bool HasApps => _allApps.Count > 0;
    public bool HasTasks => _allTasks.Count > 0;
    public bool HasData => IsNotLoading && (HasApps || HasTasks);

    public bool HasResults => Apps.Count > 0 || Tasks.Count > 0;
    public bool ShowRefreshButton => HasData;

    private bool CanToggleApp(StartupApp? app) =>
        IsNotLoading && _appsRevision.HasValue && app is { IsStateKnown: true };

    private bool CanToggleTask(StartupTask? task) =>
        IsNotLoading && _tasksRevision.HasValue && task is { IsStateKnown: true };

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        _active = true;
        await base.OnNavigatedToAsync();

        if (
            !_inventoryLoad.IsCompleted
            || _appsIncomplete
            || _tasksIncomplete
            || InventoryRevisions.HasPendingTaskToggles
            || _appsRevision != InventoryRevisions.PackagedStartupAppsRevision
            || _tasksRevision != InventoryRevisions.ScheduledTasksRevision
        )
            await EnsureInventoryAsync(force: false);
    }

    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        return base.OnNavigatedFromAsync();
    }

    [RelayCommand]
    private async Task Refresh()
    {
        await _inventoryLoad;
        await EnsureInventoryAsync(force: true);
    }

    [RelayCommand]
    private void OpenStartupSettings()
    {
        try
        {
            WindowsShell.Open("ms-settings:startupapps");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open Startup Settings");
        }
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

    [RelayCommand]
    private void OpenLocation(StartupApp? app)
    {
        if (app?.CanOpenLocation != true || string.IsNullOrWhiteSpace(app.FilePath))
            return;

        try
        {
            var rawPath = app.FilePath.Trim().Trim('"');
            if (!File.Exists(rawPath) && !Directory.Exists(rawPath))
            {
                var match = QuotedOrFirstTokenRegex().Match(app.FilePath);
                if (match.Success)
                {
                    var extracted = match.Groups[1].Success
                        ? match.Groups[1].Value
                        : match.Groups[2].Value;
                    if (File.Exists(extracted) || Directory.Exists(extracted))
                        rawPath = extracted;
                }
            }

            var safePath = Path.GetFullPath(rawPath);
            if (!File.Exists(safePath) && !Directory.Exists(safePath))
                return;

            WindowsShell.RevealInExplorer(safePath, useShellExecute: false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open location for {Name}", app.Name);
        }
    }

    [RelayCommand]
    private async Task ViewTaskDetails(StartupTask? task)
    {
        if (task == null)
            return;

        var dialog = new ContentDialog
        {
            Title = task.TaskName,
            Content = new StartupTaskDetailsPanel(task),
            CloseButtonText = Loc.Instance["Button.Ok"],
        };

        await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
    }

    partial void OnAppSearchTextChanged(string value) => ApplyAppFilter();

    partial void OnAppSortByIndexChanged(int value) => ApplyAppFilter();

    partial void OnTaskSearchTextChanged(string value) => ApplyTaskFilter();

    partial void OnTaskSortByIndexChanged(int value) => ApplyTaskFilter();

    partial void OnHideMicrosoftTasksChanged(bool value) => ApplyTaskFilter();

    private Task EnsureInventoryAsync(bool force) =>
        _inventoryLoad.IsCompleted ? _inventoryLoad = LoadDataAsync(force) : _inventoryLoad;

    private async Task LoadDataAsync(bool force)
    {
        IsLoading = true;
        try
        {
            if (ToggleAppCommand.ExecutionTask is { IsCompleted: false } appToggle)
                await appToggle;

            var retryApps = force || _appsIncomplete;
            var retryTasks = force || _tasksIncomplete;
            while (true)
            {
                await InventoryRevisions.WaitForTaskTogglesAsync();
                // Stamp the snapshot with the revision captured before its read began.
                var appsRevision = InventoryRevisions.PackagedStartupAppsRevision;
                var tasksRevision = InventoryRevisions.ScheduledTasksRevision;
                var scanApps = retryApps || _appsRevision != appsRevision;
                var scanTasks = retryTasks || _tasksRevision != tasksRevision;
                if (!scanApps && !scanTasks)
                    break;
                retryApps = retryTasks = false;

                await Task.WhenAll(
                    scanApps ? LoadAppsAsync(appsRevision) : Task.CompletedTask,
                    scanTasks ? LoadTasksAsync(tasksRevision) : Task.CompletedTask
                );
            }

            if (_appsIncomplete || _tasksIncomplete)
                ShowScanFailure();
            else
                IsScanIncomplete = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load startup manager data");
            ShowScanFailure();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ShowScanFailure()
    {
        IsScanIncomplete = true;
        if (_active)
            _presenter.ShowInventoryFailure(Loc.Instance["StartupManager.Header.Title"]);
    }

    private async Task LoadAppsAsync(long revision)
    {
        _appsRevision = null;
        var snapshot = await ScanAppsAsync();
        if (revision != InventoryRevisions.PackagedStartupAppsRevision)
            return;

        _appsIncomplete = !snapshot.Succeeded;
        _allApps.Clear();
        _allApps.AddRange(snapshot.Items);
        ApplyAppFilter();
        _appsRevision = revision;
    }

    private async Task LoadTasksAsync(long revision)
    {
        _tasksRevision = null;
        var snapshot = await ScanTasksAsync();
        await InventoryRevisions.WaitForTaskTogglesAsync();
        if (revision != InventoryRevisions.ScheduledTasksRevision)
            return;

        _tasksIncomplete = !snapshot.Succeeded;
        _allTasks.Clear();
        _allTasks.AddRange(snapshot.Items);
        ApplyTaskFilter();
        _tasksRevision = revision;
    }

    private void ApplyAppFilter()
    {
        var search = AppSearchText.Trim();
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        var sortedApps = AppSortByIndex switch
        {
            0 => _allApps.OrderBy(a => a.Name),
            1 => _allApps
                .OrderBy(a => !a.IsStateKnown)
                .ThenBy(a => !a.IsEnabled)
                .ThenBy(a => a.Name),
            2 => _allApps.OrderBy(a => a.LocationDisplay).ThenBy(a => a.Name),
            _ => _allApps.OrderBy(a => a.Name),
        };

        var filteredApps = new List<StartupApp>();
        foreach (var app in sortedApps)
        {
            if (
                hasSearch
                && !app.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !app.Command.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !app.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
            )
                continue;

            filteredApps.Add(app);
        }

        if (!Apps.SequenceEqual(filteredApps, ReferenceEqualityComparer.Instance))
            Apps.ReplaceAll(filteredApps);

        OnPropertyChanged(nameof(HasApps));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowRefreshButton));
    }

    private void ApplyTaskFilter()
    {
        var search = TaskSearchText.Trim();
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        var sortedTasks = TaskSortByIndex switch
        {
            0 => _allTasks.OrderBy(t => t.TaskName),
            1 => _allTasks.OrderBy(t => !t.IsEnabled).ThenBy(t => t.TaskName),
            2 => _allTasks.OrderBy(t => t.TaskPath).ThenBy(t => t.TaskName),
            _ => _allTasks.OrderBy(t => t.TaskName),
        };

        var filteredTasks = new List<StartupTask>();
        foreach (var task in sortedTasks)
        {
            if (HideMicrosoftTasks && task.IsMicrosoftTask)
                continue;

            if (
                hasSearch
                && !task.TaskName.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !(
                    task.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false
                )
                && !task.TaskPath.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !(
                    task.ActionSummary?.Contains(search, StringComparison.OrdinalIgnoreCase)
                    ?? false
                )
            )
                continue;

            filteredTasks.Add(task);
        }

        if (!Tasks.SequenceEqual(filteredTasks, ReferenceEqualityComparer.Instance))
            Tasks.ReplaceAll(filteredTasks);

        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowRefreshButton));
    }

    [RelayCommand(CanExecute = nameof(CanToggleApp))]
    private Task ToggleAppAsync(StartupApp? app)
    {
        if (ToggleAppCommand.ExecutionTask is { IsCompleted: false } pending)
            return pending;

        return app is null || !CanToggleApp(app) || !_allApps.Contains(app)
            ? Task.CompletedTask
            : ApplyAppToggleAsync(app);
    }

    private async Task ApplyAppToggleAsync(StartupApp app)
    {
        var enable = !app.IsEnabled;
        app.IsEnabled = enable;
        var request = ToolRunPresenter.ToggleRequest(
            ToolSubjects.StartupManagerApps,
            app.Name,
            _logger,
            call => SetAppEnabledAsync(call, app, enable)
        );

        var succeeded = await _presenter.RunInlineAsync(request);
        bool? observed;
        try
        {
            observed = await Task.Run(() => ReadAppState(app));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not verify startup app {Name}", app.Name);
            observed = null;
        }

        app.IsStateKnown = observed.HasValue;
        app.IsEnabled = observed ?? !enable;
        if (!app.IsStateKnown)
        {
            _appsIncomplete = true;
            ToggleAppCommand.NotifyCanExecuteChanged();
        }
        if (succeeded && observed != enable)
        {
            var key = observed.HasValue
                ? "Optimization.Apply.Error.Failed"
                : "Optimization.Apply.Error.Unknown";
            _presenter.ShowFailure(app.Name, Loc.Instance[key, app.Name]);
        }
        if (AppSortByIndex == 1)
            ApplyAppFilter();
    }

    [RelayCommand(CanExecute = nameof(CanToggleTask), AllowConcurrentExecutions = true)]
    private Task ToggleTaskAsync(StartupTask? task)
    {
        if (task is null || !CanToggleTask(task) || task.IsToggling || !_allTasks.Contains(task))
            return Task.CompletedTask;

        var fullPath = StartupManagerService.GetTaskPath(task);
        return InventoryRevisions.RunTaskToggleAsync(fullPath, () =>
            ApplyTaskToggleAsync(task, fullPath)
        );
    }

    private async Task ApplyTaskToggleAsync(StartupTask task, string fullPath)
    {
        var enable = !task.IsEnabled;
        task.IsToggling = true;
        task.IsEnabled = enable;
        try
        {
            var request = ToolRunPresenter.ToggleRequest(
                ToolSubjects.StartupManagerTasks,
                task.TaskName,
                _logger,
                call => SetTaskEnabledAsync(call, task, enable)
            );
            var live = await _presenter.ToggleTaskAsync(
                request,
                enable,
                () => ReadTaskState(fullPath),
                InventoryRevisions,
                Loc.Instance["StartupManager.Header.Title"]
            );
            task.IsEnabled = live.ObservedEnabled ?? !enable;
            if (!live.ObservedEnabled.HasValue && !live.Missing)
            {
                task.IsStateKnown = false;
                ToggleTaskCommand.NotifyCanExecuteChanged();
            }
            if (live.Missing)
                _allTasks.Remove(task);
            if (live.Missing || TaskSortByIndex == 1)
                ApplyTaskFilter();
        }
        finally
        {
            task.IsToggling = false;
        }
    }

    [GeneratedRegex(@"^(?:""([^""]+)""|([^\s]+))")]
    private static partial Regex QuotedOrFirstTokenRegex();
}
