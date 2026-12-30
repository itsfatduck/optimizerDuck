using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Customize;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels.Customize;

public partial class CustomizeItemViewModel(
    ICustomizeSetting setting,
    ILoggerFactory loggerFactory,
    IRegistryWatcher registryWatcher,
    OperationRunner runner,
    ISnackbarService? snackbarService = null
) : LocalizedObject, IDisposable
{
    private static readonly IProgress<ProcessingProgress> Progress =
        new Progress<ProcessingProgress>();
    private readonly OperationSubject _subject = ToolSubjects.Customize(setting);

    private readonly ILogger<CustomizeItemViewModel> _logger =
        loggerFactory.CreateLogger<CustomizeItemViewModel>();

    private readonly CustomizationExecutor _executor = new(
        loggerFactory.CreateLogger<CustomizationExecutor>()
    );
    private bool _disposed;

    private readonly HashSet<string> _watchedPaths = new(StringComparer.OrdinalIgnoreCase);
    private int _readRevision;
    private bool _syncingSelection;

    [ObservableProperty]
    public partial bool HasLoaded { get; private set; }

    public ICustomizeSetting Setting => setting;
    public CustomizeControlType ControlType => setting.ControlType;

    [ObservableProperty]
    private IReadOnlyList<SettingOption>? _options;

    public SymbolRegular Icon => setting.Icon;

    public string Description => setting.Description;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
    private bool _isLoading;

    public string Name => setting.Name;

    public string Section => setting.Section;

    internal bool IsTaskbarBehavior =>
        setting.FeatureKey
            is nameof(Preferences.TaskbarAlignment)
                or nameof(Preferences.CombineTaskbarButtons)
                or nameof(Preferences.TaskbarAnimations)
                or nameof(Preferences.TaskbarLastActiveClick)
                or nameof(Preferences.TaskbarEndTask);

    public bool IsDesktopIcon =>
        setting.FeatureKey
            is nameof(Desktop.ShowThisPc)
                or nameof(Desktop.ShowRecycleBin)
                or nameof(Desktop.ShowNetwork)
                or nameof(Desktop.ShowUserFiles)
                or nameof(Desktop.ShowControlPanel);

    [ObservableProperty]
    private object? _currentValue;

    /// <summary>Gets or sets the evaluated compatibility result for this setting.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnsupported))]
    [NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
    [NotifyPropertyChangedFor(nameof(ConditionTitle))]
    [NotifyPropertyChangedFor(nameof(ConditionDescription))]
    private ConditionResult _conditionResult = ConditionResult.Available;

    public CustomizeRecommendationResult? Recommendation => setting.GetRecommendation();
    public bool HasRecommendation => Recommendation != null;

    /// <summary>
    ///     Gets a value that indicates whether the setting is unsupported on the current system.
    /// </summary>
    public bool IsUnsupported => ConditionResult.IsBlocking;

    /// <summary>
    ///     Gets the localized condition failure title, or <see langword="null" />.
    /// </summary>
    public string? ConditionTitle => ConditionResult.Title;

    /// <summary>
    ///     Gets the localized condition failure description, or <see langword="null" />.
    /// </summary>
    public string? ConditionDescription => ConditionResult.Description;

    public string? RecommendationStateDisplay =>
        Recommendation?.State switch
        {
            RecommendationState.On => Loc.Instance["Common.Recommendation.On"],
            RecommendationState.Off => Loc.Instance["Common.Recommendation.Off"],
            RecommendationState.Experimental => Loc.Instance["Common.Recommendation.Experimental"],
            RecommendationState.Depends => Loc.Instance["Common.Recommendation.Depends"],
            _ => null,
        };

    public SymbolRegular RecommendationIcon =>
        Recommendation?.State switch
        {
            RecommendationState.On => SymbolRegular.Checkmark24,
            RecommendationState.Off => SymbolRegular.Dismiss24,
            RecommendationState.Experimental => SymbolRegular.Beaker24,
            RecommendationState.Depends => SymbolRegular.PersonQuestionMark24,
            _ => SymbolRegular.PersonQuestionMark24,
        };

    public string? RecommendationReason =>
        Recommendation != null ? Loc.Instance[Recommendation.ReasonTranslationKey] : null;

    public async Task LoadStateAsync()
    {
        try
        {
            var (state, options, current) = await Task.Run(async () =>
                {
                    var s = await setting.GetStateAsync().ConfigureAwait(false);
                    var selection = ReadSelection();
                    return (s, selection.Options, selection.Value);
                })
                .ConfigureAwait(true);

            IsEnabled = state;
            PublishSelection(options, current);
            HasLoaded = true;
            if (ControlType == CustomizeControlType.Toggle)
                ToggleCommand.NotifyCanExecuteChanged();

            SubscribeToRegistryChanges();
        }
        catch (Exception ex)
        {
            // Leave the state unloaded on a failed read, so the toggle does not read as off.
            _logger.LogWarning(ex, "Failed to load customize setting {Setting}", setting.LogName());
        }
    }

    private (IReadOnlyList<SettingOption>? Options, object? Value) ReadSelection() =>
        setting is BaseCustomizeSetting data && data.ReadDropdown() is { } dropdown
            ? dropdown
            : (setting.Options, setting.CurrentValue);

    private void PublishSelection(
        IReadOnlyList<SettingOption>? options,
        object? current,
        bool relabel = false
    )
    {
        _syncingSelection = true;
        try
        {
            if (relabel || !HasSameOptionValues(Options, options))
                Options = options;
            CurrentValue = current;
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    protected override void OnLanguageChanged(CultureInfo newCulture)
    {
        if (!HasLoaded || Options is null)
            return;
        try
        {
            var options = setting is BaseCustomizeSetting data
                ? data.LocalizedOptions(CurrentValue)
                : setting.Options;
            PublishSelection(options, CurrentValue, relabel: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh options after language change");
        }
    }

    private static bool HasSameOptionValues(
        IReadOnlyList<SettingOption>? a,
        IReadOnlyList<SettingOption>? b
    )
    {
        if (a is null || b is null)
            return a is null && b is null;

        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
            if (!Equals(a[i].Value, b[i].Value))
                return false;

        return true;
    }

    private void SubscribeToRegistryChanges()
    {
        if (_disposed || _watchedPaths.Count > 0)
            return;

        foreach (var path in setting.WatchedRegistryPaths)
        {
            if (_watchedPaths.Add(path))
                registryWatcher.Watch(path);
        }

        if (_watchedPaths.Count > 0)
            registryWatcher.RegistryKeyChanged += OnRegistryKeyChanged;
    }

    private void OnRegistryKeyChanged(object? sender, string path)
    {
        if (_disposed || !HasLoaded)
            return;

        if (!_watchedPaths.Contains(path))
            return;

        _ = UiThread.InvokeAsync(RefreshFromRegistryAsync);
    }

    internal async Task RefreshFromRegistryAsync()
    {
        try
        {
            if (_executor.IsApplying)
                return;

            var revision = ++_readRevision;
            var (enabled, options, current) = await Task.Run(async () =>
            {
                var state = await setting.GetStateWithRetryAsync(maxRetries: 4, delayMs: 80);
                var selection = ReadSelection();
                return (state, selection.Options, selection.Value);
            });

            if (_disposed || revision != _readRevision)
                return;

            IsEnabled = enabled;
            PublishSelection(options, current);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "RegistryWatcher: failed to refresh state for {Setting}",
                setting.LogName()
            );
        }
    }

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private void Toggle()
    {
        if (!CanToggle() || _executor.IsApplying)
            return;
        _ = _executor.ApplyWithDebounceAsync(!IsEnabled, ApplyCoreAsync, debounceMs: 0);
    }

    private bool CanToggle() => HasLoaded && !IsLoading && !IsUnsupported;

    partial void OnCurrentValueChanged(object? value)
    {
        if (
            _syncingSelection
            || !HasLoaded
            || IsUnsupported
            || ControlType == CustomizeControlType.Toggle
        )
            return;

        if (
            value is null
            && ControlType is CustomizeControlType.Dropdown or CustomizeControlType.Option
        )
            return;

        var debounce = ControlType == CustomizeControlType.String ? 400 : 0;
        _ = _executor.ApplyWithDebounceAsync(value, ApplyCoreAsync, debounce);
    }

    private async Task ApplyCoreAsync(object? valueToApply)
    {
        using var operation = OperationLifetime.Shared.Enter();
        _readRevision++;
        var wasEnabled = IsEnabled;
        var modifiedSystem = false;
        IsLoading = true;
        try
        {
            _logger.LogInformation(
                "Apply {Value} for {Setting} ({Key})",
                valueToApply,
                setting.LogName(),
                setting.FeatureKey
            );

            var request = new OperationRequest(
                _subject,
                Name,
                _logger,
                RevertPersistence.Disabled,
                async (_, call) =>
                {
                    var result = await setting.ApplyAsync(valueToApply, call).ConfigureAwait(false);
                    if (!result.Ok && !call.Changes.HasFailedSteps)
                        call.Changes.Add(
                            _subject.Key,
                            _subject.LogName,
                            false,
                            error: result.Error,
                            errorDetail: result.ErrorDetail
                        );
                    else if (
                        result.Ok
                        && !call.Changes.HasFailedSteps
                        && !call.Changes.HasSuccessfulSteps
                    )
                        call.Changes.AddSkip(_subject.Key, _subject.LogName);

                    return call.Changes.ToApplyResult();
                }
            );
            // A synchronous provider can otherwise keep the history write on the dispatcher.
            var applyResult = await Task.Run(() =>
                runner.RunAsync(request, Progress, operation.Token)
            );
            modifiedSystem = applyResult.ModifiedSystem;

            if (
                snackbarService is not null
                && applyResult.Status
                    is OptimizationSuccessResult.Failed
                        or OptimizationSuccessResult.PartialSuccess
            )
            {
                var partial = applyResult.Status == OptimizationSuccessResult.PartialSuccess;
                var errorText = applyResult.FailedSteps.FirstOrDefault() is { } failure
                    ? failure.Error ?? failure.ErrorDetail ?? applyResult.Message
                    : applyResult.Message;
                await UiThread.InvokeAsync(() =>
                    snackbarService.Show(
                        partial ? Name : Loc.Instance["Customize.Snackbar.ApplyFailed.Title"],
                        partial
                            ? applyResult.Message
                            : Loc.Instance[
                                "Customize.Snackbar.ApplyFailed.Message",
                                Name,
                                errorText
                            ],
                        partial ? ControlAppearance.Caution : ControlAppearance.Danger,
                        new SymbolIcon
                        {
                            Symbol = partial
                                ? SymbolRegular.Warning24
                                : SymbolRegular.ErrorCircle24,
                            Filled = true,
                        },
                        TimeSpan.FromSeconds(5)
                    )
                );
            }

            IsEnabled = await Task.Run(() => setting.GetStateWithRetryAsync());

            if (ControlType != CustomizeControlType.Toggle)
            {
                var (options, current) = await Task.Run(ReadSelection);
                PublishSelection(options, current);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply {SettingName}", setting.LogName());
        }
        finally
        {
            if (modifiedSystem && Application.Current is App app)
                app.HasPendingChanges = true;
            // A one-way toggle has already moved, even if the readback didn't change.
            if (ControlType == CustomizeControlType.Toggle && IsEnabled == wasEnabled)
                OnPropertyChanged(nameof(IsEnabled));
            IsLoading = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        registryWatcher.RegistryKeyChanged -= OnRegistryKeyChanged;

        foreach (var path in _watchedPaths)
            registryWatcher.Unwatch(path);

        _watchedPaths.Clear();
        _executor.Dispose();
    }
}
