using System.Collections.ObjectModel;
using System.Linq.Expressions;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.UI.Behaviors;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class SettingsViewModel(
    ConfigManager configManager,
    IOptionsMonitor<AppSettings> appOptionsMonitor,
    OptimizationRegistry optimizationRegistry,
    SystemInfoService systemInfoService,
    IContentDialogService contentDialogService,
    ISnackbarService snackbarService,
    ILogger<SettingsViewModel> logger
) : ViewModel
{
    private readonly SettingEdit _themeEdit = new();
    private readonly SettingEdit _accentEdit = new();
    private readonly SettingEdit _motionEdit = new();
    private readonly SettingEdit _cultureEdit = new();
    private readonly SettingEdit _timeoutEdit = new();
    private bool _syncing;
    private int _navigation;

    [ObservableProperty]
    private bool _areEditorsReady;

    internal Task PendingEdits =>
        Task.WhenAll(
            _themeEdit.Pending,
            _accentEdit.Pending,
            _motionEdit.Pending,
            _cultureEdit.Pending,
            _timeoutEdit.Pending
        );

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

    [ObservableProperty]
    private ThemePreference _selectedTheme;

    [ObservableProperty]
    private AccentMode _selectedAccent;

    [ObservableProperty]
    private MotionMode _selectedMotion;

    [ObservableProperty]
    private bool _removeProvisioned;

    [ObservableProperty]
    private string _selectedCultureName = string.Empty;

    [ObservableProperty]
    private int _shellTimeoutMs;

    [ObservableProperty]
    private bool _showSnackbarNotificationAfterAppliedSuccessfully;

    [ObservableProperty]
    private bool _smoothScrolling;
    public string Version { get; } = Shared.FileVersion;

    public ObservableCollection<LanguageOption> Languages { get; } = new(SupportedLanguages.All);

    public override async Task OnNavigatedToAsync()
    {
        var navigation = ++_navigation;
        AreEditorsReady = false;
        await base.OnNavigatedToAsync();
        await PendingEdits;
        if (navigation != _navigation)
            return;

        RefreshSettings(applyChanges: false);
        ApplicationThemeManager.Changed -= OnThemeChanged;
        ApplicationThemeManager.Changed += OnThemeChanged;
        AreEditorsReady = true;
    }

    public override Task OnNavigatedFromAsync()
    {
        _navigation++;
        AreEditorsReady = false;
        ApplicationThemeManager.Changed -= OnThemeChanged;
        return base.OnNavigatedFromAsync();
    }

    private void OnThemeChanged(ApplicationTheme theme, Color systemAccent) =>
        _ = UiThread.InvokeAsync(() =>
        {
            if (AreEditorsReady && !_syncing)
                Sync(() => CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme());
        });

    private void Sync(Action update)
    {
        _syncing = true;
        try
        {
            update();
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task SaveSettingAsync<T>(Expression<Func<AppSettings, T>> property, T value)
    {
        await configManager.SetAsync(property, value);
        RefreshSettings(applyChanges: true);
    }

    private void RefreshSettings(bool applyChanges)
    {
        var settings = appOptionsMonitor.CurrentValue;
        Sync(() =>
        {
            // A save can merge another instance's edits. Keep previews still awaiting their own save.
            if (_cultureEdit.Pending.IsCompleted && SelectedCultureName != settings.App.Language)
            {
                SelectedCultureName = settings.App.Language;
                if (applyChanges)
                    AppearancePreview.ApplyCulture(SelectedCultureName);
            }
            var themeChanged =
                _themeEdit.Pending.IsCompleted && SelectedTheme != settings.App.Theme;
            var accentChanged =
                _accentEdit.Pending.IsCompleted && SelectedAccent != settings.App.Accent;
            if (themeChanged)
                SelectedTheme = settings.App.Theme;
            if (accentChanged)
                SelectedAccent = settings.App.Accent;
            if (applyChanges && (themeChanged || accentChanged))
                App.ApplyAppearance(SelectedTheme, SelectedAccent);
            if (_motionEdit.Pending.IsCompleted && SelectedMotion != settings.App.Motion)
            {
                SelectedMotion = settings.App.Motion;
                if (applyChanges)
                    AppearancePreview.ApplyMotion(SelectedMotion);
            }
            if (_timeoutEdit.Pending.IsCompleted)
                ShellTimeoutMs = settings.Optimize.ShellTimeoutMs;
            if (!ToggleShowCompletionNotificationCommand.IsRunning)
                ShowSnackbarNotificationAfterAppliedSuccessfully = settings
                    .Optimize
                    .ShowCompletionNotification;
            if (!ToggleSmoothScrollingCommand.IsRunning)
            {
                SmoothScrolling = settings.Optimize.SmoothScrolling;
                SmoothScrollBehavior.GlobalEnabled = SmoothScrolling;
            }
            if (!ToggleRemoveProvisionedCommand.IsRunning)
                RemoveProvisioned = settings.Bloatware.RemoveProvisioned;
            CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
        });
    }

    #region Helpers

    private async Task<ContentDialogResult> ConfirmationDialogAsync(string content)
    {
        var dialog = new ContentDialog
        {
            Title = Loc.Instance["Dialog.AreYouSure.Title"],
            Content = content,
            PrimaryButtonText = Loc.Instance["Button.Clear"],
            PrimaryButtonAppearance = ControlAppearance.Danger,

            CloseButtonText = Loc.Instance["Button.Cancel"],

            DefaultButton = ContentDialogButton.Close,
            MaxWidth = 500,
        };
        return await contentDialogService.ShowAsync(dialog, CancellationToken.None);
    }

    #endregion Helpers

    private void ReportSaveFailure(Exception ex)
    {
        logger.LogError(ex, "Failed to save configuration");
        snackbarService.Show(
            Loc.Instance["Settings.Header.Title"],
            Loc.Instance["Optimization.Toggle.Snackbar.Error.Message", ex.Message],
            ControlAppearance.Danger,
            new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
            TimeSpan.FromSeconds(5)
        );
    }

    #region Commands

    [RelayCommand]
    private void OpenRootDir()
    {
        try
        {
            logger.LogInformation("Opening root directory: {Path}", Shared.RootDirectory);
            WindowsShell.Open(Shared.RootDirectory);
        }
        catch (Exception ex)
        {
            snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            logger.LogError(ex, "Failed to open root directory: {Path}", Shared.RootDirectory);
        }
    }

    [RelayCommand]
    private async Task ClearDownloads()
    {
        var result = await ConfirmationDialogAsync(
            Loc.Instance["Settings.ClearDownloads.Description"]
        );
        if (result != ContentDialogResult.Primary)
            return;

        using var operation = OperationLifetime.Shared.TryEnter();
        if (operation is null)
            return;

        var cleared = await Task.Run(() =>
            OptimizationService.TryClearDownloads(logger, operation.Token)
        );
        if (!cleared && !OperationLifetime.Shared.IsStopping)
            snackbarService.Show(
                Loc.Instance["Settings.Advanced.ClearDownloads.Title"],
                Loc.Instance["DiskCleanup.Error.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
    }

    [RelayCommand]
    private async Task ClearAllRevertData()
    {
        var result = await ConfirmationDialogAsync(
            Loc.Instance["Settings.ClearRevertData.Description"]
        );
        if (result == ContentDialogResult.Primary)
        {
            try
            {
                await RevertManager.ClearAllRevertDataAsync(logger);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to clear revert data");
                snackbarService.Show(
                    Loc.Instance["Settings.Advanced.ClearRevertDatas.Title"],
                    ex.Message,
                    ControlAppearance.Danger,
                    new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                    TimeSpan.FromSeconds(5)
                );
            }
            await optimizationRegistry.RefreshLegacyRevertsAsync();
            await OptimizationService.UpdateOptimizationStateAsync(
                systemInfoService.Snapshot,
                optimizationRegistry.OptimizationCategories.SelectMany(c => c.Optimizations)
            );
        }
    }

    [RelayCommand]
    private void OpenWebsite(string type)
    {
        var url = type switch
        {
            "Documentation" => Shared.WebsiteURL + "docs/guides/getting-started",
            "GitHub" => Shared.GitHubRepoURL,
            "Support" => Shared.WebsiteURL + "docs/contribute/support-me",
            "Help" => Shared.CommunityURL,
            _ => null,
        };
        if (url is null)
            return;

        try
        {
            logger.LogInformation("Opening page: {Url}", url);
            WindowsShell.Open(url);
        }
        catch (Exception ex)
        {
            snackbarService.Show(
                Loc.Instance["Snackbar.OpenLinkFailed.Title"],
                Loc.Instance["Snackbar.OpenLinkFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            logger.LogWarning(ex, "Failed to open page");
        }
    }

    [RelayCommand]
    private async Task ToggleRemoveProvisioned()
    {
        if (!IsInitialized)
            return;
        try
        {
            var newValue = !RemoveProvisioned;
            await SaveSettingAsync(x => x.Bloatware.RemoveProvisioned, newValue);
            RemoveProvisioned = newValue;
        }
        catch (Exception ex)
        {
            var saved = appOptionsMonitor.CurrentValue.Bloatware.RemoveProvisioned;
            if (RemoveProvisioned == saved)
                OnPropertyChanged(nameof(RemoveProvisioned));
            else
                RemoveProvisioned = saved;
            ReportSaveFailure(ex);
        }
    }

    [RelayCommand]
    private async Task ToggleShowCompletionNotification()
    {
        if (!IsInitialized)
            return;
        try
        {
            var newValue = !ShowSnackbarNotificationAfterAppliedSuccessfully;
            await SaveSettingAsync(x => x.Optimize.ShowCompletionNotification, newValue);
            ShowSnackbarNotificationAfterAppliedSuccessfully = newValue;
        }
        catch (Exception ex)
        {
            var saved = appOptionsMonitor.CurrentValue.Optimize.ShowCompletionNotification;
            if (ShowSnackbarNotificationAfterAppliedSuccessfully == saved)
                OnPropertyChanged(nameof(ShowSnackbarNotificationAfterAppliedSuccessfully));
            else
                ShowSnackbarNotificationAfterAppliedSuccessfully = saved;
            ReportSaveFailure(ex);
        }
    }

    [RelayCommand]
    private async Task ToggleSmoothScrolling()
    {
        if (!IsInitialized)
            return;
        try
        {
            var newValue = !SmoothScrolling;
            await SaveSettingAsync(x => x.Optimize.SmoothScrolling, newValue);
            SmoothScrolling = newValue;
            SmoothScrollBehavior.GlobalEnabled = SmoothScrolling;
        }
        catch (Exception ex)
        {
            var saved = appOptionsMonitor.CurrentValue.Optimize.SmoothScrolling;
            if (SmoothScrolling == saved)
                OnPropertyChanged(nameof(SmoothScrolling));
            else
                SmoothScrolling = saved;
            SmoothScrollBehavior.GlobalEnabled = saved;
            ReportSaveFailure(ex);
        }
    }

    [RelayCommand]
    private void OpenLatestRelease()
    {
        try
        {
            logger.LogInformation(
                "Opening latest release page: {Url}",
                UpdaterService.LatestReleaseUrl
            );
            WindowsShell.Open(UpdaterService.LatestReleaseUrl);
        }
        catch (Exception ex)
        {
            snackbarService.Show(
                Loc.Instance["Snackbar.OpenLinkFailed.Title"],
                Loc.Instance["Snackbar.OpenLinkFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            logger.LogError(ex, "Failed to open latest release page");
        }
    }

    #endregion Commands

    #region Property Changed

    partial void OnSelectedCultureNameChanged(string value)
    {
        if (!AreEditorsReady || _syncing || string.IsNullOrEmpty(value))
            return;

        Sync(() => AppearancePreview.ApplyCulture(value));
        _cultureEdit.Save(
            () => SaveSettingAsync(x => x.App.Language, value),
            () =>
                Sync(() =>
                {
                    SelectedCultureName = appOptionsMonitor.CurrentValue.App.Language;
                    AppearancePreview.ApplyCulture(SelectedCultureName);
                }),
            ReportSaveFailure
        );
    }

    partial void OnSelectedThemeChanged(ThemePreference value)
    {
        if (!AreEditorsReady || _syncing)
            return;

        App.ApplyAppearance(value, SelectedAccent);
        _themeEdit.Save(
            () => SaveSettingAsync(x => x.App.Theme, value),
            () =>
            {
                Sync(() => SelectedTheme = appOptionsMonitor.CurrentValue.App.Theme);
                App.ApplyAppearance(SelectedTheme, SelectedAccent);
            },
            ReportSaveFailure
        );
    }

    partial void OnSelectedAccentChanged(AccentMode value)
    {
        if (!AreEditorsReady || _syncing)
            return;

        App.ApplyAccentFor(ApplicationThemeManager.GetAppTheme(), value);
        _accentEdit.Save(
            () => SaveSettingAsync(x => x.App.Accent, value),
            () =>
            {
                Sync(() => SelectedAccent = appOptionsMonitor.CurrentValue.App.Accent);
                App.ApplyAccentFor(ApplicationThemeManager.GetAppTheme(), SelectedAccent);
            },
            ReportSaveFailure
        );
    }

    partial void OnSelectedMotionChanged(MotionMode value)
    {
        if (!AreEditorsReady || _syncing)
            return;

        AppearancePreview.ApplyMotion(value);
        _motionEdit.Save(
            () => SaveSettingAsync(x => x.App.Motion, value),
            () =>
                Sync(() =>
                {
                    SelectedMotion = appOptionsMonitor.CurrentValue.App.Motion;
                    AppearancePreview.ApplyMotion(SelectedMotion);
                }),
            ReportSaveFailure
        );
    }

    partial void OnShellTimeoutMsChanged(int value)
    {
        if (!AreEditorsReady || _syncing || value <= 0)
            return;

        _timeoutEdit.Save(
            () => SaveSettingAsync(x => x.Optimize.ShellTimeoutMs, value),
            () =>
                Sync(() => ShellTimeoutMs = appOptionsMonitor.CurrentValue.Optimize.ShellTimeoutMs),
            ReportSaveFailure
        );
    }

    #endregion Property Changed
}
