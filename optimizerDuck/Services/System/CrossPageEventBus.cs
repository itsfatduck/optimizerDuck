namespace optimizerDuck.Services.System;

/// <summary>Tracks revisions for Windows inventories shown on the tool pages.</summary>
internal sealed class CrossPageEventBus
{
    internal static CrossPageEventBus Shared { get; } = new();

    private long _scheduledTasksRevision;
    private long _packagedStartupAppsRevision;
    private readonly HashSet<string> _togglingTasks = new(StringComparer.OrdinalIgnoreCase);
    private TaskCompletionSource? _togglesFinished;

    internal long ScheduledTasksRevision => Interlocked.Read(ref _scheduledTasksRevision);

    internal long PackagedStartupAppsRevision => Interlocked.Read(ref _packagedStartupAppsRevision);

    internal bool HasPendingTaskToggles => _togglesFinished is not null;

    // Both pages start toggles and publish their inventories on the same dispatcher.
    internal async Task RunTaskToggleAsync(string fullPath, Func<Task> toggle)
    {
        if (!_togglingTasks.Add(fullPath))
            return;

        var finished = _togglesFinished ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await toggle();
        }
        finally
        {
            _togglingTasks.Remove(fullPath);
            if (_togglingTasks.Count == 0)
            {
                _togglesFinished = null;
                finished.SetResult();
            }
        }
    }

    internal async Task WaitForTaskTogglesAsync()
    {
        while (_togglesFinished is { } pending)
            await pending.Task;
    }

    internal void NotifyScheduledTasksChanged() =>
        Interlocked.Increment(ref _scheduledTasksRevision);

    internal void NotifyAppXRemoved()
    {
        Interlocked.Increment(ref _packagedStartupAppsRevision);
        NotifyScheduledTasksChanged();
    }
}
