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
    private readonly Func<CancellationToken, Task<string?>> _checkForUpdates;
    private readonly Func<Task<(MemoryInfo, StorageInfo)>> _readRuntimeInfo;
    private readonly DispatcherTimer _updateTimer;
    private Task? _refresh;
    private int _generation;
    private bool _active;
    private bool _ticking;

    internal bool IsPolling => _updateTimer.IsEnabled;

    internal Action<string> Launch { get; init; } = WindowsShell.Open;

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasSystemInfoLoadFailed;

    [ObservableProperty]
    private bool _isUpdateInfoOpen;

    [ObservableProperty]
    private string? _latestVersion;

    [ObservableProperty]
    private StorageInfo _runtimeStorage = StorageInfo.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemoryTotalText))]
    private MemoryInfo _runtimeMemory = MemoryInfo.Unknown;

    public string MemoryTotalText =>
        RuntimeMemory.TotalBytes > 0
            ? Loc.Instance[
                "Dashboard.SystemInfo.Ram.Total",
                RuntimeMemory.TotalGB.ToString("F1", Loc.CurrentCulture)
            ]
            : Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _cpuCountsText = Loc.Instance["Common.Unknown"];

    [ObservableProperty]
    private string _gpuMemoryText = Loc.Instance["Common.Unknown"];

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
        : this(
            systemInfoService,
            snackbarService,
            logger,
            contentDialogService,
            updaterService.CheckForUpdatesAsync,
            () =>
                Task.Run(() =>
                {
                    systemInfoService.RefreshIncomplete();
                    return (systemInfoService.GetLiveMemory(), systemInfoService.GetLiveStorage());
                })
        ) { }

    internal DashboardViewModel(
        SystemInfoService systemInfoService,
        ISnackbarService snackbarService,
        ILogger<DashboardViewModel> logger,
        IContentDialogService contentDialogService,
        Func<CancellationToken, Task<string?>> checkForUpdates,
        Func<Task<(MemoryInfo, StorageInfo)>> readRuntimeInfo
    )
    {
        _systemInfoService = systemInfoService;
        _snackbarService = snackbarService;
        _logger = logger;
        _checkForUpdates = checkForUpdates;
        _readRuntimeInfo = readRuntimeInfo;
        _contentDialogService = contentDialogService;

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _updateTimer.Tick += OnUpdateTick;

        CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
    }

    protected override async Task InitializeOnceAsync()
    {
        await _systemInfoService.EnsureSnapshotAsync();
        _systemInfoService.LogSummary();
        _ = CheckForUpdatesInBackgroundAsync();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var version = await _checkForUpdates(cts.Token);
            if (version is not null)
            {
                LatestVersion = version;
                ShowPendingUpdate();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Background update check failed");
        }
    }

    private void ShowPendingUpdate()
    {
        if (!_active || _updateNotified || LatestVersion is null)
            return;

        _updateNotified = true;
        IsUpdateInfoOpen = true;
    }

    /// <inheritdoc />
    public override Task OnNavigatedToAsync()
    {
        if (!_active)
        {
            _active = true;
            CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
            ApplicationThemeManager.Changed += OnThemeChanged;
        }

        ShowPendingUpdate();
        return LoadSystemInfoAsync(refresh: false);
    }

    /// <inheritdoc />
    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        _generation++;
        _updateTimer.Stop();
        IsLoading = false;
        ApplicationThemeManager.Changed -= OnThemeChanged;
        return base.OnNavigatedFromAsync();
    }

    protected override void OnLanguageChanged(CultureInfo newCulture)
    {
        ApplyDisplayTexts(SystemInfo);
        OnPropertyChanged(nameof(MemoryTotalText));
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
    private Task RefreshAsync() =>
        _active && !IsLoading ? LoadSystemInfoAsync(refresh: true) : Task.CompletedTask;

    [RelayCommand]
    private void SelectDisk(StorageVolume diskVolume)
    {
        if (diskVolume is null || string.IsNullOrWhiteSpace(diskVolume.DriveLetter))
            return;

        OpenTarget($"{diskVolume.DriveLetter}\\");
    }

    [RelayCommand]
    private void OpenAction(string action) =>
        OpenTarget(
            action switch
            {
                "Discord" => Shared.DiscordInviteURL,
                "GitHub" => Shared.GitHubRepoURL,
                "Support" or "Contribute" => Shared.ContributeURL,
                _ => null,
            }
        );

    [RelayCommand]
    private void Run(string action) =>
        OpenTarget(
            action switch
            {
                "Settings" => "ms-settings:",
                "TaskManager" => "taskmgr",
                "ControlPanel" => "control",
                _ => null,
            }
        );

    private void OpenTarget(string? target)
    {
        if (target is null)
            return;

        try
        {
            Launch(target);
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
            _logger.LogError(ex, "Failed to open {Target}", target);
        }
    }

    #endregion Commands

    #region Helpers

    private async Task LoadSystemInfoAsync(bool refresh)
    {
        // The snapshot belongs to the service. Only the current visit can publish it or start polling.
        var generation = ++_generation;
        _updateTimer.Stop();
        var pendingRefresh = _refresh is { IsCompleted: false } running ? running : null;
        var cached = !_systemInfoService.Snapshot.IsUnknown;
        IsLoading = refresh || !IsInitialized || pendingRefresh is not null;
        HasSystemInfoLoadFailed = false;

        try
        {
            if (refresh && IsInitialized)
            {
                pendingRefresh = _systemInfoService.RefreshAsync();
                _refresh = pendingRefresh;
            }
            else
                await base.OnNavigatedToAsync();

            if (pendingRefresh is not null)
                await pendingRefresh;
            else if (cached && generation == _generation)
                await _systemInfoService.RefreshPowerAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load system information");
            if (generation != _generation)
                return;

            HasSystemInfoLoadFailed = true;
            _snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(5)
            );
            return;
        }
        finally
        {
            if (_refresh == pendingRefresh)
                _refresh = null;
            if (generation == _generation)
                IsLoading = false;
        }

        if (generation != _generation)
            return;

        ApplySnapshot(_systemInfoService.Snapshot);
        if (generation == _generation)
            _updateTimer.Start();
    }

    /// <summary>
    ///     Runs every two seconds, picking up recovered sections without waiting on WMI.
    /// </summary>
    private async void OnUpdateTick(object? sender, EventArgs e) => await UpdateRuntimeInfoAsync();

    internal async Task UpdateRuntimeInfoAsync()
    {
        if (_ticking || !IsPolling)
            return;

        var generation = _generation;
        _ticking = true;
        try
        {
            var live = await _readRuntimeInfo();
            if (generation != _generation)
                return;

            ApplySnapshot(_systemInfoService.Snapshot, live);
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

    private void ApplySnapshot(
        SystemInfo snapshot,
        (MemoryInfo Memory, StorageInfo Storage)? live = null
    )
    {
        var previous = SystemInfo;
        if (!ReferenceEquals(previous, snapshot))
        {
            SystemInfo = snapshot;
            ApplyDisplayTexts(snapshot);
        }
        else if (live is null)
            return;

        var (memory, storage) = live
            ?? (
                ReferenceEquals(previous.Memory, snapshot.Memory) ? RuntimeMemory : snapshot.Memory,
                ReferenceEquals(previous.Storage, snapshot.Storage)
                    ? RuntimeStorage
                    : snapshot.Storage
            );
        RuntimeMemory = memory;
        if (!RuntimeStorage.Volumes.SequenceEqual(storage.Volumes))
            RuntimeStorage = storage;
        UptimeText = FormatUptime(TimeSpan.FromMilliseconds((double)Environment.TickCount64));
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
        CpuCountsText = FormatCpuCounts(snapshot.Cpu);
        GpuMemoryText = FormatGpuMemory(snapshot.PrimaryGpu);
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

    internal static string FormatCpuCounts(CpuInfo cpu)
    {
        var loc = Loc.Instance;
        var counts = new List<string>(2);
        if (cpu.CoreCount > 0)
            counts.Add(loc["Dashboard.SystemInfo.Cpu.Cores", cpu.CoreCount]);
        if (cpu.ThreadCount > 0)
            counts.Add(loc["Dashboard.SystemInfo.Cpu.Threads", cpu.ThreadCount]);
        return counts.Count > 0 ? string.Join(" / ", counts) : loc["Common.Unknown"];
    }

    internal static string FormatGpuMemory(GpuInfo? gpu)
    {
        if (gpu?.VramMB is > 0)
            return Loc.Instance["Dashboard.SystemInfo.Gpu.Memory", Gigabytes(gpu.VramMB.Value)];
        if (gpu?.SharedMemoryMB is > 0)
            return Loc.Instance[
                "Dashboard.SystemInfo.Gpu.SharedMemory",
                Gigabytes(gpu.SharedMemoryMB.Value)
            ];
        return Loc.Instance["Common.Unknown"];

        static string Gigabytes(int mb) => (mb / 1024.0).ToString("F1", Loc.CurrentCulture);
    }

    private static string FormatPowerPlan(PowerInfo power)
    {
        if (power.SchemeId is not { } id)
            return Loc.Instance["Common.Unknown"];
        return string.IsNullOrWhiteSpace(power.SchemeName) ? id.ToString() : power.SchemeName;
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
            return Loc.Instance["Common.Unknown"];
        return uptime.TotalDays >= 1 ? $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m"
            : uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours}h {uptime.Minutes}m"
            : $"{uptime.Minutes}m {uptime.Seconds}s";
    }

    [RelayCommand]
    private void OpenLatestRelease()
    {
        try
        {
            Launch(UpdaterService.LatestReleaseUrl);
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
