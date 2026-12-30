using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.TaskScheduler;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.UI;
using ScheduledTaskModel = optimizerDuck.Domain.Optimizations.Models.ScheduledTask.ScheduledTaskModel;
using Task = Microsoft.Win32.TaskScheduler.Task;

namespace optimizerDuck.Services.System.Primitives;

internal enum ScheduledTaskScope
{
    All,
    Visible,
    MicrosoftDescendants,
}

internal readonly record struct ScheduledTaskScan(List<ScheduledTaskModel> Tasks, bool Succeeded);

internal readonly record struct ScheduledTaskStatus(
    string? State,
    TaskEnabledState Enabled,
    DateTime? LastRunTime = null,
    DateTime? NextRunTime = null,
    int? LastRunResult = null
)
{
    internal bool Missing => Enabled == TaskEnabledState.NotFound;

    internal bool? ObservedEnabled =>
        Enabled is TaskEnabledState.Enabled or TaskEnabledState.Disabled
        && !string.IsNullOrWhiteSpace(State)
        && !string.Equals(State, "Unknown", StringComparison.OrdinalIgnoreCase)
            ? Enabled == TaskEnabledState.Enabled
            : null;

    internal void ApplyTo(ScheduledTaskModel task)
    {
        var enabled = ObservedEnabled;
        task.LastRunTime = enabled.HasValue ? LastRunTime : null;
        task.NextRunTime = enabled.HasValue ? NextRunTime : null;
        task.LastRunResult = enabled.HasValue ? LastRunResult : null;
        if (Missing)
            return;

        task.IsStateKnown = enabled.HasValue;
        task.IsEnabled = enabled ?? task.IsEnabled;
        task.State = enabled.HasValue ? State! : string.Empty;
    }
}

/// <summary>
///     Scheduled task state read and changed through the Task Scheduler library. Stateless and
///     static: callers pass an <see cref="OpCall" /> that receives the recorded changes.
/// </summary>
public static class ScheduledTaskService
{
    private static Task? OpenTask(TaskService service, string fullPath) =>
        OpenTask(fullPath, (folderPath, name) =>
        {
            // TaskService.GetTask masks every V2 lookup error. The collection indexer
            // preserves the scheduler's error, including access denied.
            using var folder = service.GetFolder(folderPath);
            if (folder is null)
            {
                if (folderPath == "\\")
                    throw new InvalidOperationException("Task Scheduler root unavailable.");
                throw new DirectoryNotFoundException(folderPath);
            }
            using var tasks = folder.Tasks;
            return tasks[name];
        });

    internal static Task? OpenTask(string fullPath, Func<string, string, Task> read)
    {
        var separator = fullPath.LastIndexOf('\\');
        var folderPath = separator > 0 ? fullPath[..separator] : "\\";
        var name = fullPath[(separator + 1)..];
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            return read(folderPath, name)
                ?? throw new InvalidOperationException(
                    $"Task Scheduler returned no task for {fullPath}."
                );
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Reads whether a scheduled task exists and is enabled.
    /// </summary>
    /// <param name="fullPath">The full path of the task.</param>
    /// <param name="logger">Optional logger for query diagnostics.</param>
    /// <returns>
    ///     The task state. A failed query reports <see cref="TaskEnabledState.Unknown"/>,
    ///     never "disabled".
    /// </returns>
    public static TaskEnabledState GetTaskEnabledState(string fullPath, ILogger? logger = null) =>
        ReadTaskState(fullPath, logger, path => QueryTask(path, includeState: false)).Enabled;

    /// <summary>
    ///     Reads both the current Windows state label and enabled state of a scheduled task
    ///     using a single <see cref="TaskService" /> session.
    /// </summary>
    public static (string? State, TaskEnabledState Enabled) GetTaskStateAndEnabled(
        string fullPath,
        ILogger? logger = null
    ) => ReadTaskState(fullPath, logger, path => QueryTask(path, includeState: true));

    internal static ScheduledTaskStatus GetTaskStatus(string fullPath)
    {
        using var service = new TaskService();
        using var task = OpenTask(service, fullPath);
        return task is null ? new(null, TaskEnabledState.NotFound) : GetTaskStatus(task);
    }

    private static ScheduledTaskStatus GetTaskStatus(Task task)
    {
        var last = task.LastRunTime;
        var next = task.NextRunTime;
        return new(
            task.State.ToString(),
            task.Enabled ? TaskEnabledState.Enabled : TaskEnabledState.Disabled,
            last == DateTime.MinValue ? null : last,
            next == DateTime.MinValue ? null : next,
            task.LastTaskResult
        );
    }

    private static (string? State, bool Enabled)? QueryTask(string fullPath, bool includeState)
    {
        using var ts = new TaskService();
        using var task = OpenTask(ts, fullPath);
        return task is null ? null : (includeState ? task.State.ToString() : null, task.Enabled);
    }

    internal static (string? State, TaskEnabledState Enabled) ReadTaskState(
        string fullPath,
        ILogger? logger,
        Func<string, (string? State, bool Enabled)?> read
    )
    {
        try
        {
            if (read(fullPath) is not { } task)
                return (null, TaskEnabledState.NotFound);

            return (
                task.State,
                task.Enabled ? TaskEnabledState.Enabled : TaskEnabledState.Disabled
            );
        }
        catch (Exception ex)
        {
            logger?.LogWarning("Failed to check task state {Path}: {Error}", fullPath, ex.Message);
            return (null, TaskEnabledState.Unknown);
        }
    }

    /// <summary>
    ///     Disables a scheduled task, recording the change into <paramref name="call"/>.
    /// </summary>
    /// <param name="call">
    ///     The explicit call context: change collector, logger and cancellation token.
    /// </param>
    /// <param name="fullPath">The full path of the task to disable.</param>
    /// <returns>The outcome of the disable request.</returns>
    public static OpResult DisableTask(OpCall call, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(call);

        var description = ServiceStrings.Format(
            ServiceStrings.ScheduledTaskDescriptionDisable,
            fullPath
        );
        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath);
            if (task is null)
            {
                call.Logger.LogInformation("Task {Path} not found, nothing to change", fullPath);
                call.Changes.AddNotApplicable(
                    ServiceStrings.ScheduledTaskName,
                    ServiceStrings.Format(
                        ServiceStrings.ScheduledTaskInfoSkippedNotFound,
                        fullPath
                    ),
                    new ScheduledTaskDisableDetail
                    {
                        TaskPath = fullPath,
                        Reason = TaskReasonNotFound,
                    }
                );
                return OpResult.Success();
            }

            if (!task.Enabled)
            {
                call.Logger.LogInformation("Task {Path} is already disabled, skipping", fullPath);
                call.Changes.AddSkip(
                    ServiceStrings.ScheduledTaskName,
                    ServiceStrings.Format(
                        ServiceStrings.ScheduledTaskInfoAlreadyConfigured,
                        fullPath,
                        "disabled"
                    ),
                    new ScheduledTaskDisableDetail { TaskPath = fullPath, PreviousEnabled = false }
                );
                return OpResult.Success();
            }

            task.Enabled = false;
            CrossPageEventBus.Shared.NotifyScheduledTasksChanged();
            var revertStep = new ScheduledTaskRevertStep
            {
                FullPath = fullPath,
                OriginalEnabled = true,
            };

            call.Logger.LogInformation("Disabled task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                true,
                revertStep,
                detail: new ScheduledTaskDisableDetail
                {
                    TaskPath = fullPath,
                    PreviousEnabled = true,
                    NewEnabled = false,
                }
            );
            return OpResult.Success(revertStep);
        }
        catch (UnauthorizedAccessException ex)
        {
            var error = ServiceStrings.CommonErrorAccessDenied;
            var errorDetail = ServiceStrings.Format(
                ServiceStrings.ScheduledTaskErrorDetailAccessDeniedDisable,
                fullPath
            );
            call.Logger.LogError(ex, "Access denied disabling task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(DisableTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call.Logger.LogError(ex, "Failed to disable task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(DisableTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    /// <summary>
    ///     Enables a scheduled task, recording the change into <paramref name="call"/>.
    /// </summary>
    /// <param name="call">
    ///     The explicit call context: change collector, logger and cancellation token.
    /// </param>
    /// <param name="fullPath">The full path of the task to enable.</param>
    /// <returns>The outcome of the enable request.</returns>
    public static OpResult EnableTask(OpCall call, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(call);

        var description = ServiceStrings.Format(
            ServiceStrings.ScheduledTaskDescriptionEnable,
            fullPath
        );
        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath);
            if (task is null)
            {
                call.Logger.LogInformation("Task {Path} not found, nothing to change", fullPath);
                call.Changes.AddNotApplicable(
                    ServiceStrings.ScheduledTaskName,
                    ServiceStrings.Format(
                        ServiceStrings.ScheduledTaskInfoSkippedNotFound,
                        fullPath
                    ),
                    new ScheduledTaskEnableDetail
                    {
                        TaskPath = fullPath,
                        Reason = TaskReasonNotFound,
                    }
                );
                return OpResult.Success();
            }

            if (task.Enabled)
            {
                call.Logger.LogInformation("Task {Path} is already enabled, skipping", fullPath);
                call.Changes.AddSkip(
                    ServiceStrings.ScheduledTaskName,
                    ServiceStrings.Format(
                        ServiceStrings.ScheduledTaskInfoAlreadyConfigured,
                        fullPath,
                        "enabled"
                    ),
                    new ScheduledTaskEnableDetail { TaskPath = fullPath, PreviousEnabled = true }
                );
                return OpResult.Success();
            }

            task.Enabled = true;
            CrossPageEventBus.Shared.NotifyScheduledTasksChanged();
            var revertStep = new ScheduledTaskRevertStep
            {
                FullPath = fullPath,
                OriginalEnabled = false,
            };

            call.Logger.LogInformation("Enabled task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                true,
                revertStep,
                detail: new ScheduledTaskEnableDetail
                {
                    TaskPath = fullPath,
                    PreviousEnabled = false,
                    NewEnabled = true,
                }
            );
            return OpResult.Success(revertStep);
        }
        catch (UnauthorizedAccessException ex)
        {
            var error = ServiceStrings.CommonErrorAccessDenied;
            var errorDetail = ServiceStrings.Format(
                ServiceStrings.ScheduledTaskErrorDetailAccessDeniedEnable,
                fullPath
            );
            call.Logger.LogError(ex, "Access denied enabling task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(EnableTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call.Logger.LogError(ex, "Failed to enable task {Path}", fullPath);
            call.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(EnableTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    /// <summary>Retrieves all scheduled tasks from the system, including icon extraction.</summary>
    public static List<ScheduledTaskModel> GetAllTasks(
        ILogger? logger = null,
        bool extractIcons = true
    ) => ScanTasks(ScheduledTaskScope.All, logger, extractIcons).Tasks;

    internal static ScheduledTaskScan ScanTasks(
        ScheduledTaskScope scope,
        ILogger? logger = null,
        bool extractIcons = true
    )
    {
        var results = new List<ScheduledTaskModel>();
        var succeeded = true;
        try
        {
            using var ts = new TaskService();
            if (scope == ScheduledTaskScope.MicrosoftDescendants)
            {
                // Direct tasks in \Microsoft were already read with the visible rows.
                var microsoft = ts.RootFolder.SubFolders.FirstOrDefault(IsMicrosoftRoot);
                if (microsoft is not null)
                    foreach (var child in microsoft.SubFolders)
                        succeeded &= CollectTasks(child, results, logger);
            }
            else
            {
                succeeded = CollectTasks(
                    ts.RootFolder,
                    results,
                    logger,
                    skipMicrosoftDescendants: scope == ScheduledTaskScope.Visible
                );
            }

            if (extractIcons)
                LoadIcons(results);
        }
        catch (Exception ex)
        {
            succeeded = false;
            logger?.LogError(ex, "Failed to enumerate scheduled tasks");
        }

        return new ScheduledTaskScan(results, succeeded);
    }

    /// <summary>Returns startup-related tasks: those with a LogonTrigger or BootTrigger.</summary>
    /// <returns>A list of startup-related tasks ordered by name.</returns>
    public static List<ScheduledTaskModel> GetStartupTasks(ILogger? logger = null) =>
        SelectStartupTasks(GetAllTasks(logger, extractIcons: false));

    internal static List<ScheduledTaskModel> SelectStartupTasks(
        IEnumerable<ScheduledTaskModel> tasks
    )
    {
        var startup = tasks
            .Where(t => t.HasLogonTrigger || t.HasBootTrigger)
            .OrderBy(t => t.Name)
            .ToList();
        LoadIcons(startup);
        return startup;
    }

    private static void LoadIcons(List<ScheduledTaskModel> tasks) =>
        Parallel.ForEach(
            tasks,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            task =>
            {
                if (!string.IsNullOrWhiteSpace(task.ActionSummary))
                    task.LogoImage ??= StartupManagerService.ExtractIcon(task.ActionSummary);
            }
        );

    /// <summary>Runs a scheduled task immediately.</summary>
    /// <param name="call">Optional call context used for change recording and logging.</param>
    /// <param name="fullPath">The full path of the task to run.</param>
    /// <returns>
    ///     The outcome of the run request. No revert step: starting a task is not reversible.
    /// </returns>
    public static OpResult RunTask(OpCall? call, string fullPath)
    {
        var description = ServiceStrings.Format("Run scheduled task: {0}", fullPath);

        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath)
                ?? throw new InvalidOperationException(
                    Loc.Instance["ScheduledTasks.Error.TaskNotFound", fullPath]
                );
            task.Run();
            call?.Logger.LogInformation("Started task {Path}", fullPath);
            call?.Changes.AddIrreversible(ServiceStrings.ScheduledTaskName, description);
            return OpResult.Success();
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call?.Logger.LogError(ex, "Failed to run task {Path}", fullPath);
            call?.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(RunTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    /// <summary>Stops a running scheduled task.</summary>
    /// <param name="call">Optional call context used for change recording and logging.</param>
    /// <param name="fullPath">The full path of the task to stop.</param>
    /// <returns>
    ///     The outcome of the stop request. No revert step: stopping a task is not reversible.
    /// </returns>
    public static OpResult StopTask(OpCall? call, string fullPath)
    {
        var description = ServiceStrings.Format("Stop scheduled task: {0}", fullPath);

        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath)
                ?? throw new InvalidOperationException(
                    Loc.Instance["ScheduledTasks.Error.TaskNotFound", fullPath]
                );
            task.Stop();
            call?.Logger.LogInformation("Stopped task {Path}", fullPath);
            call?.Changes.AddIrreversible(ServiceStrings.ScheduledTaskName, description);
            return OpResult.Success();
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call?.Logger.LogError(ex, "Failed to stop task {Path}", fullPath);
            call?.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(StopTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    /// <summary>Gets the current state string of a task.</summary>
    /// <param name="fullPath">The full path of the task.</param>
    /// <param name="logger">Optional logger used only for logging.</param>
    /// <returns>
    ///     The task state string, or <see langword="null" /> if the task is not found or an error
    ///     occurs.
    /// </returns>
    public static string? GetTaskState(string fullPath, ILogger? logger = null)
    {
        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath);
            return task?.State.ToString();
        }
        catch (Exception ex)
        {
            logger?.LogDebug("Failed to get state for task {Path}: {Error}", fullPath, ex.Message);
            return null;
        }
    }

    /// <summary>Deletes a scheduled task. This is destructive and cannot be undone.</summary>
    /// <param name="call">Optional call context used for change recording and logging.</param>
    /// <param name="fullPath">The full path of the task to delete.</param>
    /// <returns>The outcome of the delete request. No revert step.</returns>
    public static OpResult DeleteTask(OpCall? call, string fullPath)
    {
        var description = ServiceStrings.Format(
            "Delete scheduled task: {0} (cannot be undone)",
            fullPath
        );

        try
        {
            using var ts = new TaskService();
            using var task = OpenTask(ts, fullPath)
                ?? throw new InvalidOperationException(
                    Loc.Instance["ScheduledTasks.Error.TaskNotFound", fullPath]
                );
            var folderPath = task.Folder.Path;
            ts.GetFolder(folderPath).DeleteTask(task.Name);
            call?.Logger.LogInformation("Deleted task {Path}", fullPath);
            call?.Changes.AddIrreversible(ServiceStrings.ScheduledTaskName, description);
            return OpResult.Success();
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call?.Logger.LogError(ex, "Failed to delete task {Path}", fullPath);
            call?.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(DeleteTask(retryCall, fullPath))
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    /// <summary>
    ///     Registers a new scheduled task from a model definition. Overwrites any existing task
    ///     with the same name.
    /// </summary>
    /// <param name="call">Optional call context used for change recording and logging.</param>
    /// <param name="folderPath">The target folder path (e.g. <c>\MyApp</c>).</param>
    /// <param name="model">The task definition model.</param>
    /// <returns>The outcome of the registration. No revert step.</returns>
    public static OpResult RegisterTask(OpCall? call, string folderPath, ScheduledTaskModel model)
    {
        var displayPath =
            string.IsNullOrWhiteSpace(folderPath) || folderPath == "\\"
                ? $"\\{model.Name}"
                : $"{folderPath.TrimEnd('\\')}\\{model.Name}";
        var description = ServiceStrings.Format(
            "Register scheduled task: {0} (overwrites existing task, cannot be undone)",
            displayPath
        );

        try
        {
            using var ts = new TaskService();
            var td = ts.NewTask();
            td.RegistrationInfo.Description = model.Description ?? string.Empty;
            td.RegistrationInfo.Author = model.Author ?? string.Empty;
            td.Settings.Enabled = model.IsEnabled;
            td.Settings.Hidden = model.Hidden;

            if (model.RunWithHighestPrivileges)
                td.Principal.RunLevel = TaskRunLevel.Highest;

            if (!string.IsNullOrWhiteSpace(model.ExecutablePath))
            {
                var action = new ExecAction(model.ExecutablePath);
                if (!string.IsNullOrWhiteSpace(model.Arguments))
                    action.Arguments = model.Arguments;
                td.Actions.Add(action);
            }
            else if (!string.IsNullOrWhiteSpace(model.ActionSummary))
            {
                var parts = model.ActionSummary.Trim();
                var spaceIdx = parts.IndexOf(' ');
                if (spaceIdx > 0)
                    td.Actions.Add(new ExecAction(parts[..spaceIdx], parts[(spaceIdx + 1)..]));
                else
                    td.Actions.Add(new ExecAction(parts));
            }

            if (model.HasLogonTrigger)
                td.Triggers.Add(new LogonTrigger());
            if (model.HasBootTrigger)
                td.Triggers.Add(new BootTrigger());
            if (model.HasIdleTrigger)
                td.Triggers.Add(new IdleTrigger());
            if (model.HasRegistrationTrigger)
                td.Triggers.Add(new RegistrationTrigger());
            if (model.HasDailyTrigger)
                td.Triggers.Add(
                    new DailyTrigger { StartBoundary = DateTime.Today + model.DailyTriggerTime }
                );

            var folder = ts.RootFolder;
            if (!string.IsNullOrWhiteSpace(folderPath) && folderPath != "\\")
                try
                {
                    folder = ts.GetFolder(folderPath);
                }
                catch
                {
                    folder = ts.RootFolder.CreateFolder(folderPath);
                }

            folder.RegisterTaskDefinition(model.Name, td);
            call?.Logger.LogInformation(
                "Registered task {Name} in folder {Folder}",
                model.Name,
                folderPath
            );
            call?.Changes.AddIrreversible(ServiceStrings.ScheduledTaskName, description);
            return OpResult.Success();
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            call?.Logger.LogError(
                ex,
                "Failed to register task {Name} in {Folder}",
                model.Name,
                folderPath
            );
            call?.Changes.Add(
                ServiceStrings.ScheduledTaskName,
                description,
                false,
                null,
                error,
                errorDetail,
                retryCall =>
                    global::System.Threading.Tasks.Task.FromResult(
                        RegisterTask(retryCall, folderPath, model)
                    )
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    private static bool IsMicrosoftRoot(TaskFolder folder) =>
        folder.Path.Equals(ScheduledTaskModel.MicrosoftRoot, StringComparison.OrdinalIgnoreCase);

    private static bool CollectTasks(
        TaskFolder folder,
        List<ScheduledTaskModel> results,
        ILogger? logger,
        bool skipMicrosoftDescendants = false
    )
    {
        var succeeded = true;
        try
        {
            foreach (var task in folder.Tasks)
                try
                {
                    results.Add(MapTaskToModel(task));
                }
                catch (Exception ex)
                {
                    succeeded = false;
                    logger?.LogDebug(ex, "Failed to map scheduled task");
                }

            if (skipMicrosoftDescendants && IsMicrosoftRoot(folder))
                return succeeded;

            foreach (var subFolder in folder.SubFolders)
                succeeded &= CollectTasks(subFolder, results, logger, skipMicrosoftDescendants);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Failed to enumerate scheduled task folder");
            return false;
        }
        return succeeded;
    }

    /// <summary>Maps a task trigger type to its localization key, never raw library text.</summary>
    private static string TriggerTranslationKey(TaskTriggerType type) =>
        type switch
        {
            TaskTriggerType.Event => "ScheduledTasks.Trigger.Event",
            TaskTriggerType.Time => "ScheduledTasks.Trigger.Time",
            TaskTriggerType.Daily => "ScheduledTasks.Trigger.Daily",
            TaskTriggerType.Weekly => "ScheduledTasks.Trigger.Weekly",
            TaskTriggerType.Monthly => "ScheduledTasks.Trigger.Monthly",
            TaskTriggerType.MonthlyDOW => "ScheduledTasks.Trigger.MonthlyDOW",
            TaskTriggerType.Idle => "ScheduledTasks.Trigger.Idle",
            TaskTriggerType.Registration => "ScheduledTasks.Trigger.Registration",
            TaskTriggerType.Boot => "ScheduledTasks.Trigger.Boot",
            TaskTriggerType.Logon => "ScheduledTasks.Trigger.Logon",
            TaskTriggerType.SessionStateChange => "ScheduledTasks.Trigger.SessionStateChange",
            _ => "ScheduledTasks.Trigger.Other",
        };

    /// <summary>
    ///     Builds localized display data for one trigger; unknown types fall back to raw text.
    /// </summary>
    private static ScheduledTaskTriggerInfo DescribeTrigger(Trigger trigger)
    {
        var info = DescribeCore(trigger);
        var interval = trigger.Repetition?.Interval ?? TimeSpan.Zero;
        if (interval <= TimeSpan.Zero)
            return info;

        var duration = trigger.Repetition!.Duration;
        return duration > TimeSpan.Zero
            ? info with
            {
                RepeatKey = "ScheduledTasks.TriggerDetail.RepeatFor",
                RepeatArgs = [interval.ToString(), duration.ToString()],
            }
            : info with
            {
                RepeatKey = "ScheduledTasks.TriggerDetail.Repeat",
                RepeatArgs = [interval.ToString()],
            };
    }

    private static ScheduledTaskTriggerInfo DescribeCore(Trigger trigger)
    {
        return trigger switch
        {
            LogonTrigger logon => WithUser("Logon", logon.UserId, logon.Delay),
            BootTrigger boot => WithDelay("Boot", boot.Delay),
            RegistrationTrigger registration => WithDelay("Registration", registration.Delay),
            IdleTrigger => new(TriggerTranslationKey(TaskTriggerType.Idle), null, [], null),
            TimeTrigger time => new(
                TriggerTranslationKey(TaskTriggerType.Time),
                DetailKey("Time"),
                [FormatTriggerTime(time.StartBoundary)],
                null
            ),
            DailyTrigger daily => new(
                TriggerTranslationKey(TaskTriggerType.Daily),
                DetailKey("Daily"),
                [
                    daily.DaysInterval.ToString(CultureInfo.InvariantCulture),
                    FormatTriggerTime(daily.StartBoundary),
                ],
                null
            ),
            WeeklyTrigger weekly => new(
                TriggerTranslationKey(TaskTriggerType.Weekly),
                DetailKey("Weekly"),
                [
                    weekly.WeeksInterval.ToString(CultureInfo.InvariantCulture),
                    FormatDays(weekly.DaysOfWeek),
                    FormatTriggerTime(weekly.StartBoundary),
                ],
                null
            ),
            MonthlyTrigger monthly => new(
                TriggerTranslationKey(TaskTriggerType.Monthly),
                DetailKey("Monthly"),
                [string.Join(", ", monthly.DaysOfMonth), FormatMonths(monthly.MonthsOfYear)],
                null
            ),
            MonthlyDOWTrigger monthlyDow => new(
                TriggerTranslationKey(TaskTriggerType.MonthlyDOW),
                DetailKey("MonthlyDOW"),
                [
                    ResolveWeekLabel(monthlyDow.WeeksOfMonth),
                    FormatDays(monthlyDow.DaysOfWeek),
                    FormatMonths(monthlyDow.MonthsOfYear),
                ],
                null
            ),
            SessionStateChangeTrigger session => DescribeSession(session),
            _ => new(
                TriggerTranslationKey(trigger.TriggerType),
                null,
                [],
                trigger.ToString() ?? trigger.TriggerType.ToString()
            ),
        };
    }

    private static string Label(string name) => "ScheduledTasks.Trigger." + name;

    private static string DetailKey(string name) => "ScheduledTasks.TriggerDetail." + name;

    private static ScheduledTaskTriggerInfo WithUser(string label, string? userId, TimeSpan delay)
    {
        if (!string.IsNullOrWhiteSpace(userId) && delay > TimeSpan.Zero)
            return new(Label(label), DetailKey("UserDelay"), [userId, delay.ToString()], null);
        if (!string.IsNullOrWhiteSpace(userId))
            return new(Label(label), DetailKey("User"), [userId], null);
        return WithDelay(label, delay);
    }

    private static ScheduledTaskTriggerInfo WithDelay(string label, TimeSpan delay) =>
        delay > TimeSpan.Zero
            ? new(Label(label), DetailKey("Delay"), [delay.ToString()], null)
            : new(Label(label), null, [], null);

    /// <summary>
    ///     Describes a session-state trigger. Known states are label-only; anything else
    ///     falls back to the raw library text.
    /// </summary>
    private static ScheduledTaskTriggerInfo DescribeSession(SessionStateChangeTrigger session) =>
        SessionLabelKey(session.StateChange) is { } label
            ? new(label, null, [], null)
            : new(
                TriggerTranslationKey(TaskTriggerType.SessionStateChange),
                null,
                [],
                session.ToString() ?? nameof(TaskSessionStateChangeType)
            );

    private static string? SessionLabelKey(TaskSessionStateChangeType state) =>
        state switch
        {
            TaskSessionStateChangeType.SessionLock => "ScheduledTasks.Trigger.Session.Lock",
            TaskSessionStateChangeType.SessionUnlock => "ScheduledTasks.Trigger.Session.Unlock",
            TaskSessionStateChangeType.ConsoleConnect =>
                "ScheduledTasks.Trigger.Session.ConsoleConnect",
            TaskSessionStateChangeType.ConsoleDisconnect =>
                "ScheduledTasks.Trigger.Session.ConsoleDisconnect",
            TaskSessionStateChangeType.RemoteConnect =>
                "ScheduledTasks.Trigger.Session.RemoteConnect",
            TaskSessionStateChangeType.RemoteDisconnect =>
                "ScheduledTasks.Trigger.Session.RemoteDisconnect",
            _ => null,
        };

    private static string ResolveWeekLabel(WhichWeek weeks) =>
        weeks switch
        {
            WhichWeek.FirstWeek => Loc.Instance["ScheduledTasks.Trigger.Week.First"],
            WhichWeek.SecondWeek => Loc.Instance["ScheduledTasks.Trigger.Week.Second"],
            WhichWeek.ThirdWeek => Loc.Instance["ScheduledTasks.Trigger.Week.Third"],
            WhichWeek.FourthWeek => Loc.Instance["ScheduledTasks.Trigger.Week.Fourth"],
            WhichWeek.LastWeek => Loc.Instance["ScheduledTasks.Trigger.Week.Last"],
            _ => Loc.Instance["ScheduledTasks.Trigger.Week.Every"],
        };

    private static string FormatTriggerTime(DateTime boundary) =>
        boundary.ToString("g", CultureInfo.CurrentCulture);

    private static string FormatDays(DaysOfTheWeek days)
    {
        var culture = CultureInfo.CurrentCulture;
        var names = new List<string>();
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            if (Enum.TryParse<DaysOfTheWeek>(day.ToString(), out var flag) && days.HasFlag(flag))
                names.Add(culture.DateTimeFormat.GetDayName(day));
        return string.Join(", ", names);
    }

    private static string FormatMonths(MonthsOfTheYear months)
    {
        var culture = CultureInfo.CurrentCulture;
        var invariant = CultureInfo.InvariantCulture;
        var names = new List<string>();
        for (var month = 1; month <= 12; month++)
            if (
                Enum.TryParse<MonthsOfTheYear>(
                    invariant.DateTimeFormat.GetMonthName(month),
                    out var flag
                ) && months.HasFlag(flag)
            )
                names.Add(culture.DateTimeFormat.GetMonthName(month));
        return string.Join(", ", names);
    }

    private static ScheduledTaskModel MapTaskToModel(Task task)
    {
        var def = task.Definition;
        var triggers = def.Triggers;
        var actions = def.Actions;

        var triggerInfos = new List<ScheduledTaskTriggerInfo>();
        var hasLogon = false;
        var hasBoot = false;

        foreach (var t in triggers)
        {
            triggerInfos.Add(DescribeTrigger(t));
            if (t.TriggerType == TaskTriggerType.Logon)
                hasLogon = true;
            if (t.TriggerType == TaskTriggerType.Boot)
                hasBoot = true;
        }

        var actionSummary = string.Empty;
        if (actions.Count > 0 && actions[0] is ExecAction exec)
            actionSummary = string.IsNullOrWhiteSpace(exec.Arguments)
                ? exec.Path ?? string.Empty
                : $"{exec.Path} {exec.Arguments}";

        var model = new ScheduledTaskModel
        {
            Name = task.Name,
            Path = task.Folder.Path,
            FullPath = task.Path,
            Description = def.RegistrationInfo.Description,
            Author = def.RegistrationInfo.Author,
            TriggerInfos = triggerInfos,
            ActionSummary = actionSummary,
            HasLogonTrigger = hasLogon,
            HasBootTrigger = hasBoot,
        };
        GetTaskStatus(task).ApplyTo(model);
        return model;
    }

    internal const string TaskReasonNotFound = "task.notFound";
}
