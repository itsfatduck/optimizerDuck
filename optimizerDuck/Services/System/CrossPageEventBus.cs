namespace optimizerDuck.Services.System;

/// <summary>Tracks revisions for Windows inventories shown on the tool pages.</summary>
internal sealed class CrossPageEventBus
{
    internal static CrossPageEventBus Shared { get; } = new();

    private long _scheduledTasksRevision;
    private long _packagedStartupAppsRevision;

    internal long ScheduledTasksRevision => Interlocked.Read(ref _scheduledTasksRevision);

    internal long PackagedStartupAppsRevision => Interlocked.Read(ref _packagedStartupAppsRevision);

    internal void NotifyScheduledTasksChanged() =>
        Interlocked.Increment(ref _scheduledTasksRevision);

    internal void NotifyAppXRemoved()
    {
        Interlocked.Increment(ref _packagedStartupAppsRevision);
        NotifyScheduledTasksChanged();
    }
}
