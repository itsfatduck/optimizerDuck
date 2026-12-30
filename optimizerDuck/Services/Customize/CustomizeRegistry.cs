using System.Reflection;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Customize.Models;
using Wpf.Ui.Controls;

namespace optimizerDuck.Services.Customize;

public class CustomizeRegistry
{
    private readonly ILogger<CustomizeRegistry> _logger;
    private readonly Lock _preloadLock = new();
    private volatile Task? _preloadTask;

    public CustomizeRegistry(ILogger<CustomizeRegistry> logger)
    {
        _logger = logger;
    }

    /// <summary>Gets the customize categories discovered by preloading.</summary>
    public ICustomizeCategory[] Categories { get; private set; } = [];

    /// <summary>
    ///     Gets a value that indicates whether the customize categories have been fully
    ///     discovered.
    /// </summary>
    public bool IsPreloaded => _preloadTask?.IsCompletedSuccessfully == true;

    /// <summary>
    ///     Ensures categories have been discovered before the customize UI binds.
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
                _preloadTask = Task.Run(LoadCatalog);

            return _preloadTask;
        }
    }

    private void LoadCatalog()
    {
        _logger.LogInformation("Discovering customize setting categories...");

        // Existing history IDs include the nested setting type. Group these rows without moving the types.
        var preferences = DiscoverSettings(typeof(Preferences))
            .ToLookup(setting =>
                setting switch
                {
                    BaseCustomizeSetting { SectionKey: nameof(Preferences.Sections.Taskbar) } =>
                        typeof(TaskbarSettings),
                    BaseCustomizeSetting { SectionKey: nameof(Preferences.Sections.Explorer) } =>
                        typeof(FileExplorerSettings),
                    _ => typeof(Preferences),
                }
            );

        var categories = CategoryDiscovery.Discover<ICustomizeCategory, ICustomizeSetting>(
            nameof(ICustomizeCategory.Features),
            type =>
                type == typeof(Preferences)
                    ? [.. preferences[type]]
                    : [.. preferences[type], .. DiscoverSettings(type)],
            c => (int)c.Order
        );

        _logger.LogInformation(
            "Registered {CategoryCount} customize categories with {SettingCount} total settings",
            categories.Length,
            categories.Sum(c => c.Features.Count)
        );

        Categories = categories;
    }

    private static List<ICustomizeSetting> DiscoverSettings(Type owner) =>
        CategoryDiscovery.NestedItems<ICustomizeSetting>(owner, (setting, category) =>
        {
            if (setting is BaseCustomizeSetting item)
            {
                item.OwnerType = category;
                ConditionValidation.Validate(item.ConditionType, item.FeatureKey);
            }
        });

    /// <summary>Builds a navigation item for each registered category.</summary>
    /// <returns>The items, each mapped to its customize page.</returns>
    public IEnumerable<NavigationViewItem> GetNavigationItems()
    {
        if (Categories.Length == 0 && !IsPreloaded)
            _logger.LogWarning(
                "GetNavigationItems() called before categories were preloaded, returning empty. "
                    + "Await EnsurePreloadedAsync() before requesting navigation items."
            );

        return Categories
            .Select(c => new NavigationViewItem
            {
                Content = c.Name,
                TargetPageType = c.GetType()
                    .GetCustomAttribute<CustomizeCategoryAttribute>()
                    ?.PageType,
                TargetPageTag = c.GetType().Name,
            })
            .Where(item => item.TargetPageType != null);
    }
}
