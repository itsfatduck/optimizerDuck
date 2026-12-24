using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Conditions;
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

    [ObservableProperty]
    public partial bool HasLoaded { get; private set; }

    public ICustomizeSetting Setting => setting;
    public CustomizeControlType ControlType => setting.ControlType;

    // Populated by LoadStateAsync: materializing Options here would perform registry
    // I/O on the UI thread during construction.
    [ObservableProperty]
    private IReadOnlyList<SettingOption>? _options;

    public SymbolRegular Icon => setting.Icon;

    /// <summary>
    ///     Gets the setting description, resolved against the current culture on every read.
    /// </summary>
    public string Description => setting.Description;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
    private bool _isLoading;

    public string Name => setting.Name;

    public string Section => setting.Section;

    [ObservableProperty]
    private object? _currentValue;

    /// <summary>Gets or sets the evaluated compatibility result for this setting.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnsupported))]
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

    /// <summary>
    ///     Loads the setting state, options and value, then subscribes to registry changes. The
    ///     registry reads run on the thread pool.
    /// </summary>
    public async Task LoadStateAsync()
    {
        try
        {
            var (state, options, current) = await Task.Run(async () =>
                {
                    var s = await setting.GetStateAsync().ConfigureAwait(false);
                    return (s, setting.Options, setting.CurrentValue);
                })
                .ConfigureAwait(true);

            IsEnabled = state;
            UpdateOptions(options);
            CurrentValue = current;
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

    /// <summary>Publishes the options only when the list of values changed.</summary>
    private void UpdateOptions(IReadOnlyList<SettingOption>? options)
    {
        if (HasSameOptionValues(Options, options))
            return;

        Options = options;
    }

    /// <summary>
    ///     Re-publishes the options so their display text re-resolves in the new language.
    /// </summary>
    protected override void OnLanguageChanged(CultureInfo newCulture)
    {
        if (!HasLoaded)
            return;
        try
        {
            Options = setting.Options;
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
        if (_disposed)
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

        // The watcher raises on a background thread, so the refresh is marshalled to the UI
        // thread. UiThread.InvokeAsync resolves to the Func<Task> overload, so the refresh task
        // is observed. Without a WPF Application (unit tests) it runs inline.
        _ = UiThread.InvokeAsync(RefreshFromRegistryAsync);
    }

    /// <summary>
    ///     Re-reads the live registry state and republishes the options and the selection value.
    ///     Runs on the UI thread when called from <see cref="OnRegistryKeyChanged"/>.
    /// </summary>
    internal async Task RefreshFromRegistryAsync()
    {
        try
        {
            if (_executor.IsApplying)
                return;

            // The property assignments run on the UI thread; the registry reads stay off it.
            IsEnabled = await Task.Run(() =>
                setting.GetStateWithRetryAsync(maxRetries: 4, delayMs: 80)
            );
            var options = await Task.Run(() => setting.Options);
            UpdateOptions(options);
            CurrentValue = await Task.Run(() => setting.CurrentValue);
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
        // The first call marks the executor busy synchronously, so a same-tick second click
        // is ignored.
        if (!CanToggle() || _executor.IsApplying)
            return;
        _ = _executor.ApplyWithDebounceAsync(!IsEnabled, ApplyCoreAsync, debounceMs: 0);
    }

    private bool CanToggle() => HasLoaded && !IsLoading;

    partial void OnCurrentValueChanged(object? value)
    {
        if (!HasLoaded || ControlType == CustomizeControlType.Toggle)
            return;

        if (Equals(value, setting.CurrentValue))
            return;

        var debounce = ControlType == CustomizeControlType.String ? 400 : 0;
        _ = _executor.ApplyWithDebounceAsync(value, ApplyCoreAsync, debounce);
    }

    private async Task ApplyCoreAsync(object? valueToApply)
    {
        using var operation = OperationLifetime.Shared.Enter();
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
                var (options, current) = await Task.Run(() =>
                    (setting.Options, setting.CurrentValue)
                );
                UpdateOptions(options);
                CurrentValue = current;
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
