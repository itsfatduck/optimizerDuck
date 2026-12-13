using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class DashboardViewModel : ViewModel
{
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<DashboardViewModel> _logger;
    private readonly ISnackbarService _snackbarService;
    private readonly SystemInfoService _systemInfoService;
    private readonly UpdaterService _updaterService;

    private readonly DispatcherTimer _updateTimer;
    private bool _ticking;

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasSystemInfoLoadFailed;
    private bool _isUpdateInfoOpen;

    [ObservableProperty]
    private string? _latestVersion;

    [ObservableProperty]
    private StorageInfo _runtimeStorage = StorageInfo.Unknown;

    [ObservableProperty]
    private MemoryInfo _runtimeMemory = MemoryInfo.Unknown;

    [ObservableProperty]
    private SystemInfo _systemInfo = SystemInfo.Unknown;

    [ObservableProperty]
    private string _windowsTitle = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _windowsEditionDisplay = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _installDateText = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _lastBootText = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _uptimeText = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _powerPlanText = Loc.Instance["Common.Unknown"];
    private bool _updateNotified;

    public DashboardViewModel(
        SystemInfoService systemInfoService,
        ISnackbarService snackbarService,
        ILogger<DashboardViewModel> logger,
        UpdaterService updaterService,
        IContentDialogService contentDialogService
    )
    {
        _systemInfoService = systemInfoService;
        _snackbarService = snackbarService;
        _logger = logger;
        _updaterService = updaterService;
        _contentDialogService = contentDialogService;

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _updateTimer.Tick += OnUpdateTick;

        CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
    }

    public bool IsUpdateInfoOpen
    {
        get => _isUpdateInfoOpen;
        set
        {
            if (_isUpdateInfoOpen == value)
                return;

            _isUpdateInfoOpen = value;
            OnPropertyChanged();

            if (!_isUpdateInfoOpen && _updateNotified)
                OpenLatestRelease();
        }
    }

    protected override async Task InitializeOnceAsync()
    {
        await LoadSystemInfoAsync(refresh: false);
        _systemInfoService.LogSummary();
        ApplicationThemeManager.Changed += OnThemeChanged;
        _ = CheckForUpdatesInBackgroundAsync();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var version = await _updaterService.CheckForUpdatesAsync(cts.Token);
            if (version is not null)
            {
                await UiThread.InvokeAsync(() =>
                {
                    _updateNotified = true;
                    IsUpdateInfoOpen = true;
                    LatestVersion = version;
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Background update check failed");
        }
    }

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        await base.OnNavigatedToAsync();

        if (IsLoading)
            return;

        ApplySnapshot(_systemInfoService.Snapshot);

        _updateTimer.Start();
    }

    /// <inheritdoc />
    public override Task OnNavigatedFromAsync()
    {
        _updateTimer.Stop();
        return base.OnNavigatedFromAsync();
    }

    protected override void OnLanguageChanged(CultureInfo newCulture)
    {
        ApplyDisplayTexts(SystemInfo);
    }

    #region Property Changed

    private void OnThemeChanged(ApplicationTheme currentApplicationTheme, Color systemAccent)
    {
        if (CurrentApplicationTheme != currentApplicationTheme)
            CurrentApplicationTheme = currentApplicationTheme;
    }

    #endregion Property Changed

    #region Commands

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadSystemInfoAsync();
    }

    [RelayCommand]
    private void SelectDisk(StorageVolume diskVolume)
    {
        if (diskVolume is null || string.IsNullOrWhiteSpace(diskVolume.DriveLetter))
            return;

        try
        {
            var drivePath = $"{diskVolume.DriveLetter}\\";

            Process.Start(new ProcessStartInfo { FileName = drivePath, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            _logger.LogError(
                ex,
                "Failed to open disk volume {DriveLetter}",
                diskVolume.DriveLetter
            );
        }
    }

    [RelayCommand]
    private void OpenAction(string action)
    {
        try
        {
            switch (action)
            {
                case "Discord":
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.DiscordInviteURL,
                            UseShellExecute = true,
                        }
                    );
                    break;

                case "GitHub":
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.GitHubRepoURL,
                            UseShellExecute = true,
                        }
                    );
                    break;

                case "Support":
                case "Contribute":
                    Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = Shared.ContributeURL,
                            UseShellExecute = true,
                        }
                    );
                    break;
            }
        }
        catch (Exception ex)
        {
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            _logger.LogError(ex, "Failed to open {Action} link", action);
        }
    }

    [RelayCommand]
    private void Run(string action)
    {
        try
        {
            switch (action)
            {
                case "Settings":
                    Process.Start(
                        new ProcessStartInfo { FileName = "ms-settings:", UseShellExecute = true }
                    );
                    break;

                case "TaskManager":
                    Process.Start(
                        new ProcessStartInfo { FileName = "taskmgr", UseShellExecute = true }
                    );
                    break;

                case "ControlPanel":
                    Process.Start(
                        new ProcessStartInfo { FileName = "control", UseShellExecute = true }
                    );
                    break;
            }
        }
        catch (Exception ex)
        {
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            _logger.LogError(ex, "Failed to run action {Action}", action);
        }
    }

    #endregion Commands

    #region Helpers

    private async Task LoadSystemInfoAsync(bool refresh = true)
    {
        if (IsLoading)
            return;

        IsLoading = true;
        HasSystemInfoLoadFailed = false;

        try
        {
            if (refresh)
                await _systemInfoService.RefreshAsync();
            else
                await _systemInfoService.EnsureSnapshotAsync();

            ApplySnapshot(_systemInfoService.Snapshot);
        }
        catch (Exception ex)
        {
            HasSystemInfoLoadFailed = true;
            _logger.LogError(ex, "Failed to load system information");
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    ///     Runs every two seconds, picking up recovered sections without waiting on WMI.
    /// </summary>
    private async void OnUpdateTick(object? sender, EventArgs e)
    {
        if (_ticking || IsLoading)
            return;
        _ticking = true;
        try
        {
            var (memory, storage) = await Task.Run(() =>
            {
                _systemInfoService.RefreshIncomplete();
                return (_systemInfoService.GetLiveMemory(), _systemInfoService.GetLiveStorage());
            });
            if (IsLoading)
                return;

            ApplySnapshot(_systemInfoService.Snapshot);
            RuntimeMemory = memory;
            RuntimeStorage = storage;
            UptimeText =
                Loc.Instance["Dashboard.SystemInfo.Uptime.Label"]
                + ": "
                + FormatUptime(TimeSpan.FromMilliseconds((double)Environment.TickCount64));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update runtime info");
        }
        finally
        {
            _ticking = false;
        }
    }

    private void ApplySnapshot(SystemInfo snapshot)
    {
        if (ReferenceEquals(SystemInfo, snapshot))
            return;

        SystemInfo = snapshot;
        RuntimeMemory = snapshot.Memory;
        RuntimeStorage = snapshot.Storage;
        ApplyDisplayTexts(snapshot);
    }

    private void ApplyDisplayTexts(SystemInfo snapshot)
    {
        var unknown = Loc.Instance["Common.Unknown"];
        WindowsTitle = snapshot.Windows switch
        {
            { IsWindows11: true } => "Windows 11",
            { IsWindows10: true } => "Windows 10",
            { BuildNumber: { } build } => $"Windows (build {build})",
            _ => unknown,
        };
        InstallDateText = snapshot.Windows.InstallDate?.ToString("yyyy-MM-dd") ?? unknown;
        LastBootText = snapshot.Windows.LastBootTime?.ToString("yyyy-MM-dd HH:mm") ?? unknown;
        WindowsEditionDisplay = FormatEditionDisplay(
            snapshot.Windows.EditionId,
            snapshot.Windows.Edition
        );
        PowerPlanText = FormatPowerPlan(snapshot.Power);
        UptimeText =
            Loc.Instance["Dashboard.SystemInfo.Uptime.Label"]
            + ": "
            + FormatUptime(TimeSpan.FromMilliseconds((double)Environment.TickCount64));
    }

    internal static string FormatEditionDisplay(string? rawEditionId, WindowsEdition edition)
    {
        var raw = string.IsNullOrWhiteSpace(rawEditionId) ? null : rawEditionId.Trim();
        if (raw is null)
            return edition == WindowsEdition.Unknown
                ? Loc.Instance["Common.Unknown"]
                : ResolveEditionFriendly(edition);
        if (edition == WindowsEdition.Unknown)
            return raw;
        var friendly = ResolveEditionFriendly(edition);
        return raw.Equals(friendly, StringComparison.OrdinalIgnoreCase)
            ? raw
            : $"{raw} ({friendly})";
    }

    private static string ResolveEditionFriendly(WindowsEdition edition)
    {
        var key = $"Enum.WindowsEdition.{edition}";
        var text = Loc.Instance[key];
        return text == key ? edition.ToString() : text;
    }

    private static string FormatPowerPlan(PowerInfo power)
    {
        // Live name from Windows; GUID fallback when the name is unreadable.
        var label = power.SchemeName ?? power.SchemeId?.ToString();
        if (string.IsNullOrWhiteSpace(label))
            return Loc.Instance["Common.Unknown"];
        return Loc.Instance["Dashboard.SystemInfo.PowerPlan", label];
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
            return Loc.Instance["Common.Unknown"];
        return uptime.TotalDays >= 1 ? $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m"
            : uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours}h {uptime.Minutes}m"
            : $"{uptime.Minutes}m {uptime.Seconds}s";
    }

    private void OpenLatestRelease()
    {
        try
        {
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
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenLinkFailed.Title"],
                Loc.Instance["Snackbar.OpenLinkFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            _logger.LogError(ex, "Failed to open latest release page");
        }
    }

    #endregion Helpers
}
