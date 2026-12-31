using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;

namespace optimizerDuck.Domain.UI;

/// <summary>
///     Tracks the applied state and timing of an optimization.
/// </summary>
public partial class OptimizationState : ObservableObject
{
    private static DispatcherTimer? _globalTimer;
    private static readonly List<WeakReference<OptimizationState>> _instances = [];
    private static readonly Lock _lock = new();

    private (string? Key, int Count) _lastPeriod;
    private readonly Lock _readLock = new();
    private long _readRevision;
    private bool _sessionAlreadyOptimal;
    private List<PropertyChangedEventArgs>? _pendingChanges;

    internal event Action? StatusChanged;

    static OptimizationState()
    {
        // Static handler held by the Loc singleton: references no instance, so the
        // WeakReference tracking above still allows instances to be collected.
        Loc.Instance.LanguageChanged += OnLanguageChanged;
    }

    private static void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        lock (_lock)
        {
            for (var i = _instances.Count - 1; i >= 0; i--)
            {
                if (!_instances[i].TryGetTarget(out var instance))
                {
                    _instances.RemoveAt(i);
                    continue;
                }

                instance.UpdateRelativeTime(force: true);
                if (instance._summaryCounts is not null)
                    instance.OnPropertyChanged(nameof(AppliedSummary));
                instance.OnPropertyChanged(nameof(AppliedTooltip));
            }
        }
    }

    [ObservableProperty]
    private DateTime? appliedAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrifted))]
    [NotifyPropertyChangedFor(nameof(IsUnverified))]
    [NotifyPropertyChangedFor(nameof(IsUndoSelected))]
    [NotifyPropertyChangedFor(nameof(ShowToggle))]
    private OptimizationPresence presence = OptimizationPresence.NotApplied;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUndoSelected))]
    private bool isApplied;

    /// <summary>
    ///     Indicates that the machine already matches the optimization without optimizerDuck revert data.
    /// </summary>
    [ObservableProperty]
    private bool isAlreadyOptimal;

    /// <summary>
    ///     Gets or sets whether an undo backup currently exists on disk.
    /// </summary>
    [ObservableProperty]
    private bool hasRevertData;

    /// <summary>Gets whether revert data exists on disk while Windows has drifted from the target.</summary>
    public bool IsDrifted => Presence == OptimizationPresence.Drifted;

    /// <summary>Gets whether an undo backup exists but its target could not be verified.</summary>
    public bool IsUnverified => Presence == OptimizationPresence.Unverified;

    /// <summary>Gets whether switching off the toggle will undo an existing run.</summary>
    public bool IsUndoSelected => IsApplied || IsUnverified;

    internal IReadOnlyDictionary<string, string>? LastAppliedOptions { get; set; }

    internal IReadOnlyDictionary<string, string>? ReconfigureOptions { get; private set; }

    internal IReadOnlySet<string>? UnrecordedOptionKeys { get; private set; }

    internal bool HasIncompleteOptions { get; private set; }

    internal IReadOnlyDictionary<string, string>? GetInitialOptions(bool isReconfiguring) =>
        isReconfiguring ? ReconfigureOptions : LastAppliedOptions;

    /// <summary>Gets whether the card should render the apply/revert toggle switch.</summary>
    public bool ShowToggle => Presence != OptimizationPresence.AlreadyOptimal;

    /// <summary>
    ///     Marks the optimization as matching the machine for the current session after an apply
    ///     found nothing left to change on disk-less/unprobeable optimizations.
    /// </summary>
    public void MarkSessionAlreadyOptimal() => SetStatus(OptimizationPresence.AlreadyOptimal);

    internal readonly record struct ProbeResult(
        OptimizationPresence Presence,
        bool HasRevertData,
        DateTime? AppliedAt,
        IReadOnlyDictionary<string, string>? Options,
        IReadOnlyDictionary<string, string>? ReconfigureOptions,
        SummaryCounts? Summary,
        IReadOnlySet<string>? UnrecordedOptionKeys = null,
        bool HasIncompleteOptions = false
    );

    internal (OptimizationState State, long Revision, bool SessionAlreadyOptimal) BeginRead()
    {
        lock (_readLock)
            return (this, ++_readRevision, _sessionAlreadyOptimal);
    }

    internal void Publish(long revision, ProbeResult result) =>
        SetStatus(result.Presence, revision, result);

    private void SetStatus(
        OptimizationPresence status,
        long? revision = null,
        ProbeResult? probe = null
    )
    {
        List<PropertyChangedEventArgs> changes;
        lock (_readLock)
        {
            if (revision is null)
            {
                _readRevision++;
                _sessionAlreadyOptimal = status == OptimizationPresence.AlreadyOptimal;
            }
            else if (revision != _readRevision)
                return;
            else if (status != OptimizationPresence.AlreadyOptimal)
                _sessionAlreadyOptimal = false;

            // Generated setters also notify dependent bindings. Delay those until all values agree.
            changes = [];
            _pendingChanges = changes;
            try
            {
                Presence = status;
                IsApplied = status == OptimizationPresence.Applied;
                IsAlreadyOptimal = status == OptimizationPresence.AlreadyOptimal;
                if (probe is { } result)
                {
                    HasRevertData = result.HasRevertData;
                    LastAppliedOptions = result.Options;
                    ReconfigureOptions = result.ReconfigureOptions;
                    UnrecordedOptionKeys = result.UnrecordedOptionKeys;
                    HasIncompleteOptions = result.HasIncompleteOptions;
                    AppliedAt = result.AppliedAt;
                    SetSummary(string.Empty, result.Summary);
                }
            }
            finally
            {
                _pendingChanges = null;
            }
        }

        foreach (var change in changes)
            base.OnPropertyChanged(change);
        if (changes.Exists(AffectsStatus))
            StatusChanged?.Invoke();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_pendingChanges is { } changes)
        {
            foreach (var change in changes)
                if (change.PropertyName == e.PropertyName)
                    return;
            changes.Add(e);
            return;
        }

        base.OnPropertyChanged(e);
        if (AffectsStatus(e))
            StatusChanged?.Invoke();
    }

    private static bool AffectsStatus(PropertyChangedEventArgs e) =>
        e.PropertyName is nameof(Presence) or nameof(IsApplied) or nameof(HasRevertData);

    /// <summary>Re-raises the undo-toggle binding after a cancelled toggle.</summary>
    public void NotifyToggleVisualReset() => OnPropertyChanged(nameof(IsUndoSelected));

    /// <summary>The relative time text, for example "5 minutes ago".</summary>
    [ObservableProperty]
    private string? relativeTime = string.Empty;

    /// <summary>
    ///     One line describing what the last recorded apply did, read from the record when there
    ///     is one. Empty when nothing is known.
    /// </summary>
    public string AppliedSummary
    {
        get =>
            _summaryCounts is { } counts
                ? Loc.Instance[
                    "Optimizer.UI.State.Applied.Summary",
                    counts.Changed,
                    counts.Optimal,
                    counts.Skipped,
                    counts.Refused
                ]
                : _appliedSummary;
        set => SetSummary(value, null);
    }

    private string _appliedSummary = string.Empty;
    private SummaryCounts? _summaryCounts;

    internal sealed record SummaryCounts(int Changed, int Optimal, int Skipped, int Refused)
    {
        internal static SummaryCounts? From(ChangeRecord? record) =>
            record is null
                ? null
                : new SummaryCounts(
                    record.ChangedCount,
                    record.CountOf(ChangeKind.Skip),
                    record.CountOf(ChangeKind.NotApplicable),
                    record.CountOf(ChangeKind.Refused)
                );
    }

    internal void SetAppliedRecord(ChangeRecord? record) =>
        SetSummary(string.Empty, SummaryCounts.From(record));

    private void SetSummary(string text, SummaryCounts? counts)
    {
        if (counts == _summaryCounts && text == _appliedSummary)
            return;

        OnPropertyChanging(nameof(AppliedSummary));
        _appliedSummary = text;
        _summaryCounts = counts;
        OnPropertyChanged(nameof(AppliedSummary));
        OnPropertyChanged(nameof(AppliedTooltip));
    }

    /// <summary>The applied badge tooltip: what the run did, and what a click does.</summary>
    public string AppliedTooltip =>
        AppliedSummary is { Length: > 0 } summary
            ? Loc.Instance["Optimizer.UI.State.Applied.Tooltip", summary]
            : Loc.Instance["Optimizer.UI.State.Applied.Tooltip.NoSummary"];

    [ObservableProperty]
    private OptimizationRisk risk;

    public OptimizationState()
    {
        EnsureTimerRunning();
        lock (_lock)
        {
            _instances.Add(new WeakReference<OptimizationState>(this));
        }
    }

    private static void EnsureTimerRunning()
    {
        if (_globalTimer != null)
            return;

        // Defer timer creation to avoid accessing the dispatcher during static init. The
        // dispatcher is reached through Application.Current so Domain keeps no hard reference
        // to the UI.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
            return; // headless/tests, no timer needed
        _ = dispatcher.InvokeAsync(() =>
        {
            lock (_lock)
            {
                if (_globalTimer != null)
                    return;
                _globalTimer = new DispatcherTimer(
                    TimeSpan.FromSeconds(1),
                    DispatcherPriority.Background,
                    (s, e) => UpdateAllRelativeTimes(),
                    dispatcher
                );
                _globalTimer.Start();
            }
        });
    }

    private static void UpdateAllRelativeTimes()
    {
        lock (_lock)
        {
            for (var i = _instances.Count - 1; i >= 0; i--)
                if (_instances[i].TryGetTarget(out var instance))
                {
                    if (instance.AppliedAt == null)
                    {
                        if (!string.IsNullOrEmpty(instance.RelativeTime))
                            instance.UpdateRelativeTime();
                    }
                    else
                    {
                        instance.UpdateRelativeTime();
                    }
                }
                else
                    _instances.RemoveAt(i);

            if (_instances.Count == 0 && _globalTimer != null)
            {
                _globalTimer.Stop();
                _globalTimer = null;
            }
        }
    }

    private void UpdateRelativeTime(bool force = false)
    {
        if (AppliedAt is not { } applied)
        {
            _lastPeriod = default;
            RelativeTime = string.Empty;
            return;
        }

        var period = RelativePeriod(DateTime.UtcNow - applied.ToUniversalTime());
        if (!force && period == _lastPeriod)
            return;

        _lastPeriod = period;
        RelativeTime =
            period.Count > 1 ? Loc.Instance[period.Key, period.Count] : Loc.Instance[period.Key];
    }

    private static (string Key, int Count) RelativePeriod(TimeSpan age) =>
        age switch
        {
            { TotalSeconds: < 15 } => ("Common.AppliedJustNow", 0),
            { TotalSeconds: < 60 } => ("Common.AppliedSecondsAgo", age.Seconds),
            { TotalMinutes: < 2 } => ("Common.AppliedOneMinuteAgo", 1),
            { TotalMinutes: < 60 } => ("Common.AppliedMinutesAgo", age.Minutes),
            { TotalHours: < 2 } => ("Common.AppliedOneHourAgo", 1),
            { TotalHours: < 24 } => ("Common.AppliedHoursAgo", age.Hours),
            { Days: 1 } => ("Common.AppliedOneDayAgo", 1),
            { Days: < 30 } => ("Common.AppliedDaysAgo", age.Days),
            { Days: < 60 } => ("Common.AppliedOneMonthAgo", 1),
            { Days: < 365 } => ("Common.AppliedMonthsAgo", age.Days / 30),
            { Days: < 730 } => ("Common.AppliedOneYearAgo", 1),
            _ => ("Common.AppliedYearsAgo", age.Days / 365),
        };

    partial void OnAppliedAtChanged(DateTime? value) => UpdateRelativeTime();
}
