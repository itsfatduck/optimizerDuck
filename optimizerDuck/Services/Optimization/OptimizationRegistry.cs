using System.IO;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;

namespace optimizerDuck.Services.Optimization;

public class OptimizationRegistry(ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<OptimizationRegistry>();
    private HashSet<Guid> _activeIds = [];
    private readonly Lock _preloadLock = new();
    private volatile Task? _preloadTask;
    private readonly Lock _legacyLock = new();
    private long _legacyRevision;

    /// <summary>Gets the optimization categories discovered by preloading.</summary>
    public IOptimizationCategory[] OptimizationCategories { get; private set; } = [];

    /// <summary>Gets revert payloads on disk that belong to retired optimization IDs.</summary>
    public IReadOnlyList<LegacyRevertItem> LegacyRevertItems { get; private set; } = [];

    /// <summary>Raised whenever <see cref="LegacyRevertItems"/> is refreshed or pruned.</summary>
    public event Action? LegacyRevertsChanged;

    /// <summary>
    ///     Gets a value that indicates whether the optimizations have been fully discovered and
    ///     their applied states loaded.
    /// </summary>
    public bool IsPreloaded => _preloadTask?.IsCompletedSuccessfully == true;

    /// <summary>
    ///     Ensures categories and applied-state are loaded before the optimize UI binds.
    ///     Concurrent callers share a single discovery; a failed discovery is retried.
    /// </summary>
    public Task EnsurePreloadedAsync()
    {
        lock (_preloadLock)
        {
            if (
                _preloadTask is null
                || _preloadTask.Status is TaskStatus.Faulted or TaskStatus.Canceled
            )
                _preloadTask = Task.Run(LoadCatalogAsync);

            return _preloadTask;
        }
    }

    private async Task LoadCatalogAsync()
    {
        var seenIds = new HashSet<Guid>();
        var optimizationCategories = CategoryDiscovery.Discover<
            IOptimizationCategory,
            IOptimization
        >(
            nameof(IOptimizationCategory.Optimizations),
            t => CategoryDiscovery.NestedItems<IOptimization>(t, (opt, owner) =>
                {
                    if (opt is BaseOptimization bo)
                    {
                        bo.OwnerType = owner;
                        OptimizationValidation.Validate(bo, seenIds);
                        ConditionValidation.Validate(bo.ConditionType, bo.OptimizationKey);
                    }
                }),
            c => (int)c.Order
        );

        _logger.LogInformation(
            "Total {CategoryCount} categories and {OptimizationCount} optimizations found",
            optimizationCategories.Length,
            optimizationCategories.Sum(c => c.Optimizations.Count)
        );

        _activeIds = seenIds;
        await OptimizationService
            .UpdateOptimizationStateAsync(
                SystemInfo.Unknown,
                optimizationCategories.SelectMany(c => c.Optimizations)
            )
            .ConfigureAwait(false);

        await RefreshLegacyRevertsAsync().ConfigureAwait(false);

        OptimizationCategories = optimizationCategories;
    }

    /// <summary>Scans the revert directory for files belonging to retired optimization IDs.</summary>
    public Task RefreshLegacyRevertsAsync() =>
        RefreshLegacyRevertsAsync(() => ScanLegacyRevertsAsync(_activeIds, _logger));

    internal async Task RefreshLegacyRevertsAsync(Func<Task<IReadOnlyList<LegacyRevertItem>>> scan)
    {
        long revision;
        lock (_legacyLock)
            revision = ++_legacyRevision;

        var items = await scan();
        lock (_legacyLock)
        {
            if (revision != _legacyRevision)
                return;

            LegacyRevertItems = items;
        }

        LegacyRevertsChanged?.Invoke();
    }

    /// <summary>Removes a reverted legacy item from the cached list.</summary>
    public void RemoveLegacyRevertItem(Guid id)
    {
        lock (_legacyLock)
        {
            _legacyRevision++;
            LegacyRevertItems = [.. LegacyRevertItems.Where(item => item.Id != id)];
        }

        LegacyRevertsChanged?.Invoke();
    }

    internal static async Task<IReadOnlyList<LegacyRevertItem>> ScanLegacyRevertsAsync(
        IReadOnlySet<Guid> activeIds,
        ILogger? logger = null
    )
    {
        if (!Directory.Exists(Shared.RevertDirectory))
            return [];

        var items = new List<LegacyRevertItem>();
        foreach (var file in Directory.EnumerateFiles(Shared.RevertDirectory, "*.json"))
        {
            var fileName = Path.GetFileNameWithoutExtension(file);
            if (!Guid.TryParse(fileName, out var id) || activeIds.Contains(id))
                continue;

            try
            {
                var data = await RevertManager.GetRevertDataAsync(id).ConfigureAwait(false);
                if (data is null)
                    continue;

                var stepCount = data.Steps.Count(static s => s is not null);
                if (stepCount == 0)
                    continue;

                var record = ChangeRecordStore.TryRead(id, logger);
                var key = string.IsNullOrWhiteSpace(data.OptimizationName)
                    ? id.ToString()
                    : data.OptimizationName;
                var displayName = !string.IsNullOrWhiteSpace(record?.LogName)
                    ? record.LogName
                    : key;

                items.Add(new LegacyRevertItem(id, key, displayName, data.AppliedAt, stepCount));
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to inspect legacy revert file {Path}", file);
            }
        }

        return [.. items.OrderByDescending(i => i.AppliedAt)];
    }

    /// <summary>
    ///     Gets the category with the given runtime type, which must have been preloaded.
    /// </summary>
    /// <param name="type">The runtime type of the category to retrieve.</param>
    /// <returns>The matching <see cref="IOptimizationCategory"/> instance.</returns>
    public IOptimizationCategory GetCategory(Type type)
    {
        return OptimizationCategories.First(c => c.GetType() == type);
    }
}
