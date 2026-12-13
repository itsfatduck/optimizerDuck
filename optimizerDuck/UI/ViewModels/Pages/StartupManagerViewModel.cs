using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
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
    private readonly StartupManagerService _startupManagerService;
    private Task _inventoryLoad = Task.CompletedTask;
    private long? _appsRevision;
    private long? _tasksRevision;

    internal Func<Task<List<StartupApp>>> ScanAppsAsync { get; init; }
    internal Func<Task<List<StartupTask>>> ScanTasksAsync { get; init; }
    internal CrossPageEventBus InventoryRevisions { get; init; } = CrossPageEventBus.Shared;

    // Per-section: Apps
    [ObservableProperty]
    private string _appSearchText = string.Empty;

    [ObservableProperty]
    private int _appSortByIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleApp))]
    private bool _isTogglingApp;

    internal Task PendingAppToggle { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    private bool _hideMicrosoftTasks = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotLoading))]
    [NotifyPropertyChangedFor(nameof(CanToggleApp))]
    [NotifyPropertyChangedFor(nameof(ShowRefreshButton))]
    private bool _isLoading;

    // Per-section: Tasks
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
        _startupManagerService = startupManagerService;
        _presenter = presenter;
        _contentDialogService = contentDialogService;
        _logger = logger;
        ScanAppsAsync = startupManagerService.GetStartupAppsAsync;
        ScanTasksAsync = startupManagerService.GetStartupTasksAsync;
    }

    public RangeObservableCollection<StartupApp> Apps { get; } = [];
    public RangeObservableCollection<StartupTask> Tasks { get; } = [];

    public bool IsNotLoading => !IsLoading;
    public bool CanToggleApp => !IsLoading && !IsTogglingApp;

    public bool HasApps => _allApps.Count > 0;
    public bool HasTasks => _allTasks.Count > 0;
    public bool HasData => HasApps || HasTasks;

    public bool HasResults => Apps.Count > 0 || Tasks.Count > 0;
    public bool ShowRefreshButton => IsNotLoading && HasResults;

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        await base.OnNavigatedToAsync();

        if (
            !_inventoryLoad.IsCompleted
            || _appsRevision != InventoryRevisions.PackagedStartupAppsRevision
            || _tasksRevision != InventoryRevisions.ScheduledTasksRevision
        )
            await EnsureInventoryAsync(force: false);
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
            Process.Start(
                new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }
            );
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
            Process.Start(new ProcessStartInfo("taskschd.msc") { UseShellExecute = true });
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

            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{safePath}\"",
                    UseShellExecute = false,
                }
            );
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

    private CancellationTokenSource? _appSearchCts;
    private CancellationTokenSource? _taskSearchCts;

    partial void OnAppSearchTextChanged(string value) => ScheduleApplyAppFilter();

    private void ScheduleApplyAppFilter()
    {
        _appSearchCts?.Cancel();
        _appSearchCts?.Dispose();
        _appSearchCts = new CancellationTokenSource();
        var token = _appSearchCts.Token;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await Task.Delay(250, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                        await UiThread.InvokeAsync(ApplyAppFilter, DispatcherPriority.Background);
                }
                catch (OperationCanceledException) { }
            },
            token
        );
    }

    partial void OnAppSortByIndexChanged(int value)
    {
        ApplyAppFilter();
    }

    partial void OnTaskSearchTextChanged(string value) => ScheduleApplyTaskFilter();

    private void ScheduleApplyTaskFilter()
    {
        _taskSearchCts?.Cancel();
        _taskSearchCts?.Dispose();
        _taskSearchCts = new CancellationTokenSource();
        var token = _taskSearchCts.Token;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await Task.Delay(250, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                        await UiThread.InvokeAsync(ApplyTaskFilter, DispatcherPriority.Background);
                }
                catch (OperationCanceledException) { }
            },
            token
        );
    }

    partial void OnTaskSortByIndexChanged(int value)
    {
        ApplyTaskFilter();
    }

    partial void OnHideMicrosoftTasksChanged(bool value)
    {
        ApplyTaskFilter();
    }

    private Task EnsureInventoryAsync(bool force) =>
        _inventoryLoad.IsCompleted ? _inventoryLoad = LoadDataAsync(force) : _inventoryLoad;

    private async Task LoadDataAsync(bool force)
    {
        IsLoading = true;
        try
        {
            while (true)
            {
                // Stamp the snapshot with the revision captured before its read began.
                var appsRevision = InventoryRevisions.PackagedStartupAppsRevision;
                var tasksRevision = InventoryRevisions.ScheduledTasksRevision;
                var scanApps = force || _appsRevision != appsRevision;
                var scanTasks = force || _tasksRevision != tasksRevision;
                if (!scanApps && !scanTasks)
                    break;

                if (scanApps)
                {
                    while (!PendingAppToggle.IsCompleted)
                        await PendingAppToggle;
                    _appsRevision = null;
                }
                if (scanTasks)
                    _tasksRevision = null;

                var apps = scanApps ? ScanAppsAsync() : null;
                var tasks = scanTasks ? ScanTasksAsync() : null;
                if (apps is not null && tasks is not null)
                    await Task.WhenAll(apps, tasks);

                if (apps is not null)
                {
                    var snapshot = await apps;
                    foreach (var app in _allApps)
                        app.PropertyChanged -= App_PropertyChanged;
                    _allApps.Clear();
                    AddScannedApps(snapshot);
                    _appsRevision = appsRevision;
                }
                if (tasks is not null)
                {
                    var snapshot = await tasks;
                    _allTasks.Clear();
                    _allTasks.AddRange(snapshot);
                    ApplyTaskFilter();
                    _tasksRevision = tasksRevision;
                }

                force = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load startup manager data");
        }
        finally
        {
            IsLoading = false;
        }
    }

    internal void AddScannedApps(IEnumerable<StartupApp> apps)
    {
        foreach (var app in apps)
        {
            app.PropertyChanged += App_PropertyChanged;
            _allApps.Add(app);
        }

        ApplyAppFilter();
    }

    private void ApplyAppFilter()
    {
        var search = AppSearchText.Trim();
        var hasSearch = !string.IsNullOrWhiteSpace(search);

        var sortedApps = AppSortByIndex switch
        {
            0 => _allApps.OrderBy(a => a.Name),
            1 => _allApps.OrderBy(a => !a.IsEnabled).ThenBy(a => a.Name),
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

        Apps.ReplaceAll(filteredApps);

        OnPropertyChanged(nameof(HasApps));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowRefreshButton));
    }

    private void ApplyTaskFilter()
    {
        foreach (var task in Tasks)
            task.PropertyChanged -= Task_PropertyChanged;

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
            )
                continue;

            task.PropertyChanged -= Task_PropertyChanged;
            task.PropertyChanged += Task_PropertyChanged;
            filteredTasks.Add(task);
        }

        Tasks.ReplaceAll(filteredTasks);

        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowRefreshButton));
    }

    private readonly HashSet<object> _suppressToggle = [];

    private void App_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName != nameof(StartupApp.IsEnabled)
            || sender is not StartupApp app
            || IsTogglingApp
        )
            return;

        // A TwoWay update may already be queued when refresh disables the row.
        if (IsLoading)
        {
            if (!_suppressToggle.Add(app))
                return;
            try
            {
                app.IsEnabled = !app.IsEnabled;
            }
            finally
            {
                _suppressToggle.Remove(app);
            }
            return;
        }

        IsTogglingApp = true;
        PendingAppToggle = ToggleAppAsync(app, app.IsEnabled);
    }

    private async Task ToggleAppAsync(StartupApp app, bool enable)
    {
        // Let the TwoWay binding finish updating the source before a failure can roll it back.
        await Task.Yield();
        var request = new OperationRequest(
            ToolSubjects.StartupManagerApps,
            app.Name,
            _logger,
            RevertPersistence.Disabled,
            async (_, context) =>
            {
                await _startupManagerService.ToggleStartupApp(context, app, enable);
                return context.Changes.ToApplyResult();
            }
        );

        try
        {
            if (!await _presenter.RunInlineAsync(request))
                app.IsEnabled = !enable;
            else if (AppSortByIndex == 1)
                ApplyAppFilter();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to toggle startup app {Name}", app.Name);
            app.IsEnabled = !enable;
        }
        finally
        {
            IsTogglingApp = false;
        }
    }

    private async void Task_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StartupTask.IsEnabled) || sender is not StartupTask task)
            return;

        if (!_suppressToggle.Add(task))
            return;

        try
        {
            var enable = task.IsEnabled;
            var request = NewTaskRequest(task, enable);
            var result = await _presenter.RunAsync(request);

            if (
                !await _presenter.ReportAsync(
                    request,
                    result,
                    FailureTitle,
                    InventoryRevisions.NotifyScheduledTasksChanged
                )
            )
            {
                _logger.LogWarning(
                    "Startup task toggle did not end as asked for {Name}: {Message}",
                    task.TaskName,
                    result.Message
                );
                task.IsEnabled = !task.IsEnabled;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to toggle startup task {Name}", task.TaskName);
            task.IsEnabled = !task.IsEnabled;
        }
        finally
        {
            _suppressToggle.Remove(task);
        }
    }

    /// <summary>Builds the run for one startup task toggle.</summary>
    /// <param name="task">The startup task the user flipped.</param>
    /// <param name="enable">
    ///     <see langword="true" /> to enable the task; otherwise, <see langword="false" />.
    /// </param>
    private OperationRequest NewTaskRequest(StartupTask task, bool enable) =>
        new(
            ToolSubjects.StartupManagerTasks,
            Loc.Instance["StartupManager.Header.Title"],
            _logger,
            RevertPersistence.Disabled,
            async (_, context) =>
            {
                var result = await _startupManagerService.ToggleStartupTask(context, task, enable);

                return result.Ok
                    ? context.Changes.ToApplyResult()
                    : ApplyResult.False(
                        result.Error ?? Loc.Instance["Optimization.Apply.Error.AllStepsFailed"]
                    );
            }
        );

    /// <summary>Gets the heading a failed action is reported under.</summary>
    private static string FailureTitle => Loc.Instance["StartupManager.Header.Title"];

    [GeneratedRegex(@"^(?:""([^""]+)""|([^\s]+))")]
    private static partial Regex QuotedOrFirstTokenRegex();
}
