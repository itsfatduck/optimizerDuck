using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Conditions;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using optimizerDuck.UI.ViewModels.Customize;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class CustomizeCategoryViewModel : ViewModel
{
    #region Observable Properties

    public string CategoryDescription => _currentCategory.Description;

    [ObservableProperty]
    private SymbolRegular _categoryIcon;

    public string CategoryName => _currentCategory.Name;

    [ObservableProperty]
    private bool _isLoading = true;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ObservableCollection<CustomizeSection> _sections = [];

    [ObservableProperty]
    private ObservableCollection<CustomizeSection> _unsupportedSections = [];

    [ObservableProperty]
    private bool _hasUnsupportedSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnsupportedSettingsHeader))]
    private int _unsupportedSettingsCount;

    public string UnsupportedSettingsHeader =>
        Loc.Instance["Customize.UI.UnsupportedSettings.Header", UnsupportedSettingsCount];

    [ObservableProperty]
    private bool _isGroupExpanded;

    [ObservableProperty]
    private int _selectedSortByIndex;

    #endregion

    #region Lifecycle

    private readonly List<CustomizeItemViewModel> _allSettings = [];
    private readonly ICustomizeCategory _currentCategory;
    private readonly ILogger<CustomizeCategoryViewModel> _logger;
    private readonly SystemInfoService _systemInfoService;
    private bool _active;
    private Task _stateLoad = Task.CompletedTask;

    public CustomizeCategoryViewModel(
        ICustomizeCategory category,
        ILoggerFactory loggerFactory,
        IRegistryWatcher registryWatcher,
        SystemInfoService systemInfoService,
        OperationRunner runner,
        ISnackbarService? snackbarService = null
    )
    {
        _currentCategory = category;
        _systemInfoService = systemInfoService;
        _logger = loggerFactory.CreateLogger<CustomizeCategoryViewModel>();

        CategoryIcon = _currentCategory.Icon;

        foreach (var setting in _currentCategory.Features)
            _allSettings.Add(
                new CustomizeItemViewModel(
                    setting,
                    loggerFactory,
                    registryWatcher,
                    runner,
                    snackbarService
                )
            );
    }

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

            await LoadUnreadSettingsAsync();
            RefreshSections();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void EvaluateConditions(SystemInfo snapshot)
    {
        ConditionEvaluator.EvaluateAll(
            _allSettings,
            s => s.Setting.ConditionType,
            (s, r) => s.ConditionResult = r,
            snapshot,
            _logger
        );
    }

    private void RefreshSections()
    {
        EvaluateConditions(_systemInfoService.Snapshot);
        ApplyFilters();
        UnsupportedSections = GroupIntoSections(
            _allSettings.Where(static item => item.IsUnsupported)
        );
        UnsupportedSettingsCount = UnsupportedSections.Sum(static section =>
            section.Features.Count
        );
        HasUnsupportedSettings = UnsupportedSettingsCount > 0;
    }

    private static ObservableCollection<CustomizeSection> GroupIntoSections(
        IEnumerable<CustomizeItemViewModel> settings,
        bool groupDetails = false
    )
    {
        var other = Loc.Instance["Common.Other"];
        var sections = settings
            .GroupBy(item => string.IsNullOrEmpty(item.Section) ? other : item.Section)
            .OrderBy(group => group.Key == other)
            .ThenBy(group => group.Key);

        return new ObservableCollection<CustomizeSection>(
            sections.Select(group =>
            {
                if (!groupDetails)
                    return new CustomizeSection(group.Key, [.. group]);

                var details = group
                    .Where(item => item.IsTaskbarBehavior || item.IsDesktopIcon)
                    .ToArray();
                if (details.Length == 0)
                    return new CustomizeSection(group.Key, [.. group]);

                var icons = details[0].IsDesktopIcon;
                var expander = new SettingGroup(
                    Loc.Instance[
                        icons ? "Customize.UI.DesktopIcons" : "Customize.UI.TaskbarBehaviors"
                    ],
                    Loc.Instance[
                        icons
                            ? "Customize.UI.DesktopIconsDescription"
                            : "Customize.UI.TaskbarBehaviorsDescription"
                    ],
                    icons ? SymbolRegular.ViewDesktop24 : SymbolRegular.SlideTransition24,
                    details
                );
                return new CustomizeSection(
                    group.Key,
                    [.. group.Where(item => !item.IsTaskbarBehavior && !item.IsDesktopIcon)],
                    expander
                );
            })
        );
    }

    public override async Task OnNavigatedToAsync()
    {
        if (!_active)
        {
            _active = true;
            _systemInfoService.SnapshotRefreshed += OnSnapshotRefreshed;
        }

        var wasInitialized = IsInitialized;
        await base.OnNavigatedToAsync();
        if (wasInitialized)
        {
            await LoadUnreadSettingsAsync();
            await ReEvaluateConditionsAsync();
        }
    }

    // An individual read may fail without failing the page. Share a retry across quick returns.
    private Task LoadUnreadSettingsAsync()
    {
        if (_stateLoad.IsCompleted)
            _stateLoad = Task.WhenAll(
                _allSettings.Where(item => !item.HasLoaded).Select(item => item.LoadStateAsync())
            );
        return _stateLoad;
    }

    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        _systemInfoService.SnapshotRefreshed -= OnSnapshotRefreshed;

        return base.OnNavigatedFromAsync();
    }

    private void OnSnapshotRefreshed(object? sender, SystemInfo snapshot) =>
        _ = ReEvaluateConditionsAsync();

    protected override void OnLanguageChanged(CultureInfo newCulture) =>
        _ = ReEvaluateConditionsAsync();

    private Task ReEvaluateConditionsAsync() =>
        UiThread.InvokeAsync(() =>
        {
            if (_active && IsInitialized)
                RefreshSections();
        });

    #endregion

    #region Filtering & Sorting

    partial void OnSearchTextChanged(string value)
    {
        if (!IsLoading)
            ApplyFilters();
    }

    partial void OnSelectedSortByIndexChanged(int value)
    {
        if (!IsLoading)
            ApplyFilters();
    }

    private void ApplyFilters()
    {
        var query = SearchText.Trim();
        var filtered = _allSettings.Where(static item => !item.IsUnsupported);
        if (query.Length > 0)
        {
            bool Matches(string text) =>
                text.Contains(query, StringComparison.CurrentCultureIgnoreCase);

            filtered = filtered.Where(item =>
                Matches(item.Name)
                || Matches(item.Description)
                || Matches(item.Section)
                || (
                    item.IsTaskbarBehavior && Matches(Loc.Instance["Customize.UI.TaskbarBehaviors"])
                )
                || (item.IsDesktopIcon && Matches(Loc.Instance["Customize.UI.DesktopIcons"]))
            );
        }

        var sorted =
            SelectedSortByIndex == 1
                ? filtered.OrderByDescending(item => item.IsEnabled).ThenBy(item => item.Name)
                : filtered.OrderBy(item => item.Name);

        var sections = GroupIntoSections(sorted, groupDetails: query.Length == 0);
        if (
            Sections.Count != sections.Count
            || !Sections
                .Zip(sections)
                .All(pair =>
                    pair.First.Name == pair.Second.Name
                    && pair.First.Features.SequenceEqual(pair.Second.Features)
                    && pair.First.Group?.Title == pair.Second.Group?.Title
                    && (pair.First.Group?.Features ?? []).SequenceEqual(
                        pair.Second.Group?.Features ?? []
                    )
                )
        )
            Sections = sections;
    }

    #endregion

    [RelayCommand]
    private async Task ViewSourceOnGitHubAsync(CustomizeItemViewModel itemViewModel)
    {
        if (itemViewModel is null)
            return;

        if (
            itemViewModel.Setting is not BaseCustomizeSetting baseSetting
            || baseSetting.OwnerType == null
        )
            return;

        await GitHubSourceHelper.OpenSourceOnGitHubAsync(
            baseSetting.OwnerType,
            baseSetting.FeatureKey,
            nameof(BaseCustomizeSetting)
        );
    }
}
