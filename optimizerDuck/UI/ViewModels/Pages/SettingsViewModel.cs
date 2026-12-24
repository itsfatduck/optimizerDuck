using System.Collections.ObjectModel;
using System.Diagnostics;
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
    private readonly SettingEdit _motionEdit = new();
    private readonly SettingEdit _cultureEdit = new();
    private readonly SettingEdit _timeoutEdit = new();
    private bool _active;
    private bool _syncing;
    private int _navigation;

    internal Task PendingEdits =>
        Task.WhenAll(
            _themeEdit.Pending,
            _motionEdit.Pending,
            _cultureEdit.Pending,
            _timeoutEdit.Pending
        );

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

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
        await base.OnNavigatedToAsync();
        await PendingEdits;
        if (navigation != _navigation)
            return;

        var settings = appOptionsMonitor.CurrentValue;
        Sync(() =>
        {
            SelectedCultureName = settings.App.Language;
            SelectedMotion = settings.App.Motion;
            ShellTimeoutMs = settings.Optimize.ShellTimeoutMs;
            ShowSnackbarNotificationAfterAppliedSuccessfully = settings
                .Optimize
                .ShowCompletionNotification;
            SmoothScrolling = settings.Optimize.SmoothScrolling;
            SmoothScrollBehavior.GlobalEnabled = SmoothScrolling;
            RemoveProvisioned = settings.Bloatware.RemoveProvisioned;
            CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
        });

        _active = true;
        ApplicationThemeManager.Changed -= OnThemeChanged;
        ApplicationThemeManager.Changed += OnThemeChanged;
    }

    public override Task OnNavigatedFromAsync()
    {
        _navigation++;
        _active = false;
        ApplicationThemeManager.Changed -= OnThemeChanged;
        return base.OnNavigatedFromAsync();
    }

    private void OnThemeChanged(ApplicationTheme theme, Color systemAccent) =>
        _ = UiThread.InvokeAsync(() =>
        {
            if (_active && !_syncing)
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
            Process.Start(
                new ProcessStartInfo { FileName = Shared.RootDirectory, UseShellExecute = true }
            );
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
        if (result == ContentDialogResult.Primary)
            OptimizationService.ClearDownloads(logger);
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
        try
        {
            switch (type)
            {
                case "Documentation":
                    logger.LogInformation(
                        "Opening page: {Url}",
                        Shared.WebsiteURL + "docs/guides/getting-started"
                    );
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.WebsiteURL + "docs/guides/getting-started",
                            UseShellExecute = true,
                        }
                    );
                    break;

                case "GitHub":
                    logger.LogInformation("Opening page: {Url}", Shared.GitHubRepoURL);
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.GitHubRepoURL,
                            UseShellExecute = true,
                        }
                    );
                    break;

                case "Acknowledgements":
                    logger.LogInformation("Opening page: {Url}", Shared.AcknowledgementsURL);
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.AcknowledgementsURL,
                            UseShellExecute = true,
                        }
                    );
                    break;

                case "Help":
                    logger.LogInformation("Opening page: {Url}", Shared.CommunityURL);
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.CommunityURL,
                            UseShellExecute = true,
                        }
                    );
                    break;
            }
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
            await configManager.SetAsync(
                x => x.Bloatware.RemoveProvisioned,
                !appOptionsMonitor.CurrentValue.Bloatware.RemoveProvisioned
            );
            RemoveProvisioned = appOptionsMonitor.CurrentValue.Bloatware.RemoveProvisioned;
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
            var newValue = !appOptionsMonitor.CurrentValue.Optimize.ShowCompletionNotification;
            await configManager.SetAsync(x => x.Optimize.ShowCompletionNotification, newValue);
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
            var newValue = !appOptionsMonitor.CurrentValue.Optimize.SmoothScrolling;
            await configManager.SetAsync(x => x.Optimize.SmoothScrolling, newValue);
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
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = UpdaterService.LatestReleaseUrl,
                    UseShellExecute = true,
                }
            );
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
        if (!_active || _syncing || string.IsNullOrEmpty(value))
            return;

        Sync(() => AppearancePreview.ApplyCulture(value));
        _cultureEdit.Save(
            () => configManager.SetAsync(x => x.App.Language, value),
            () =>
                Sync(() =>
                {
                    SelectedCultureName = appOptionsMonitor.CurrentValue.App.Language;
                    AppearancePreview.ApplyCulture(SelectedCultureName);
                }),
            ReportSaveFailure
        );
    }

    partial void OnCurrentApplicationThemeChanged(ApplicationTheme value)
    {
        if (!_active || _syncing || value == ApplicationTheme.Unknown)
            return;

        Sync(() => AppearancePreview.ApplyTheme(value));
        _themeEdit.Save(
            () => configManager.SetAsync(x => x.App.Theme, value),
            () =>
                Sync(() =>
                {
                    CurrentApplicationTheme = appOptionsMonitor.CurrentValue.App.Theme;
                    AppearancePreview.ApplyTheme(CurrentApplicationTheme);
                }),
            ReportSaveFailure
        );
    }

    partial void OnSelectedMotionChanged(MotionMode value)
    {
        if (!_active || _syncing)
            return;

        AppearancePreview.ApplyMotion(value);
        _motionEdit.Save(
            () => configManager.SetAsync(x => x.App.Motion, value),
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
        if (!_active || _syncing || value <= 0)
            return;

        _timeoutEdit.Save(
            () => configManager.SetAsync(x => x.Optimize.ShellTimeoutMs, value),
            () =>
                Sync(() => ShellTimeoutMs = appOptionsMonitor.CurrentValue.Optimize.ShellTimeoutMs),
            ReportSaveFailure
        );
    }

    #endregion Property Changed
}
