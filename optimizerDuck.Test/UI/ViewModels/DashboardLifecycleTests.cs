using System.Windows.Data;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class DashboardLifecycleTests
{
    [Fact]
    public async Task Initialization_ConcurrentVisitsShareFailureAndCanRetry()
    {
        var vm = new PendingViewModel();
        var first = vm.OnNavigatedToAsync();
        var second = vm.OnNavigatedToAsync();

        Assert.False(vm.Ready);
        Assert.False(second.IsCompleted);
        Assert.Equal(1, vm.Attempts);
        vm.Pending.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);

        vm.Pending = new();
        var retry = vm.OnNavigatedToAsync();
        vm.Pending.SetResult();
        await retry;
        await vm.OnNavigatedToAsync();
        Assert.True(vm.Ready);
        Assert.Equal(2, vm.Attempts);
    }

    [Fact]
    public async Task Initialization_ImmediateReentrySharesOneAttemptAndCanceledAttemptCanRetry()
    {
        var vm = new PendingViewModel();
        Task? nested = null;
        vm.Starting = () => nested = vm.OnNavigatedToAsync();
        var visit = vm.OnNavigatedToAsync();
        Assert.NotNull(nested);
        Assert.Equal(1, vm.Attempts);
        vm.Pending.SetCanceled(TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => visit);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => nested);
        Assert.False(vm.Ready);
        vm.Pending = new();
        vm.Pending.SetResult();
        await vm.OnNavigatedToAsync();
        Assert.True(vm.Ready);
        Assert.Equal(2, vm.Attempts);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public Task FirstLoad_OnlyCurrentVisitStartsTimer(int returns) =>
        RunInStaThreadAsync(async () =>
        {
            var cpu = new TaskCompletionSource<CpuInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var scans = 0;
            using var service = TestSystemInfo.Create(() =>
            {
                scans++;
                return cpu.Task;
            });
            var vm = CreateDashboard(service);
            var visits = new List<Task> { vm.OnNavigatedToAsync() };
            try
            {
                await vm.OnNavigatedFromAsync();
                for (var i = 0; i < returns; i++)
                {
                    visits.Add(vm.OnNavigatedToAsync());
                    if (i + 1 < returns)
                        await vm.OnNavigatedFromAsync();
                }

                Assert.False(vm.IsPolling);
                cpu.SetResult(new CpuInfo { Name = "Loaded" });
                await Task.WhenAll(visits);
                Assert.Equal(returns > 0, vm.IsPolling);
                if (returns == 0)
                {
                    Assert.Same(SystemInfo.Unknown, vm.SystemInfo);
                    await vm.OnNavigatedToAsync();
                }

                Assert.Equal("Loaded", vm.SystemInfo.Cpu.Name);
                Assert.True(vm.IsPolling);
                Assert.Equal(1, scans);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task FirstLoad_FailedScanLeavesTimerStoppedAndNextVisitRetries() =>
        RunInStaThreadAsync(async () =>
        {
            var attempts = 0;
            using var service = TestSystemInfo.Create(power: () =>
                ++attempts == 1 ? throw new InvalidOperationException() : PowerInfo.Unknown
            );
            var vm = CreateDashboard(service);
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.True(vm.HasSystemInfoLoadFailed);
                Assert.False(vm.IsPolling);
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();
                Assert.Equal(2, attempts);
                Assert.False(vm.HasSystemInfoLoadFailed);
                Assert.True(vm.IsPolling);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PendingTick_CannotOverwriteRefreshOrNewVisit(bool refresh) =>
        RunInStaThreadAsync(async () =>
        {
            var tick = new TaskCompletionSource<(MemoryInfo, StorageInfo)>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var service = TestSystemInfo.Create();
            var vm = CreateDashboard(service, () => tick.Task);
            try
            {
                await vm.OnNavigatedToAsync();
                var pending = vm.UpdateRuntimeInfoAsync();
                Assert.False(pending.IsCompleted);
                if (refresh)
                    await vm.RefreshCommand.ExecuteAsync(null);
                else
                {
                    await vm.OnNavigatedFromAsync();
                    await vm.OnNavigatedToAsync();
                }

                var stale = new MemoryInfo { TotalBytes = 42, Modules = [] };
                tick.SetResult((stale, StorageInfo.Unknown));
                await pending;
                Assert.Same(vm.SystemInfo.Memory, vm.RuntimeMemory);
                Assert.True(vm.IsPolling);

                await vm.UpdateRuntimeInfoAsync();
                Assert.Same(stale, vm.RuntimeMemory);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task PendingRefresh_ReentrySharesTheScanAndRestartsPollingOnce() =>
        RunInStaThreadAsync(async () =>
        {
            var scan = new TaskCompletionSource<MemoryInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var calls = 0;
            var power = new PowerInfo { SchemeId = Guid.NewGuid(), SchemeName = "Initial" };
            using var service = TestSystemInfo.Create(
                power: () => power,
                memory: () => ++calls == 1 ? Task.FromResult(MemoryInfo.Unknown) : scan.Task
            );
            var vm = CreateDashboard(service);
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.Equal("Initial", vm.PowerPlanText);
                var refresh = vm.RefreshCommand.ExecuteAsync(null);
                Assert.False(vm.IsPolling);
                await vm.OnNavigatedFromAsync();
                power = new PowerInfo { SchemeId = Guid.NewGuid(), SchemeName = "Replacement" };
                var visit = vm.OnNavigatedToAsync();
                Assert.False(visit.IsCompleted);
                var memory = new MemoryInfo { TotalBytes = 2048, Modules = [] };
                scan.SetResult(memory);
                await Task.WhenAll(refresh, visit);
                Assert.Equal("Replacement", vm.PowerPlanText);
                Assert.Same(power, service.Snapshot.Power);
                Assert.Same(memory, vm.RuntimeMemory);
                Assert.True(vm.IsPolling);
                Assert.False(vm.IsLoading);
                Assert.Equal(2, calls);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task Refresh_FailureAfterLeavingDoesNotPoisonTheNextVisit() =>
        RunInStaThreadAsync(async () =>
        {
            var pending = new TaskCompletionSource<MemoryInfo>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var scans = 0;
            var reads = 0;
            using var service = TestSystemInfo.Create(
                power: () =>
                    ++scans == 3 ? throw new InvalidOperationException() : PowerInfo.Unknown,
                memory: () => ++reads == 2 ? pending.Task : Task.FromResult(MemoryInfo.Unknown)
            );
            var vm = CreateDashboard(service);
            try
            {
                await vm.OnNavigatedToAsync();
                var concurrentScan = service.RefreshAsync();
                var refresh = vm.RefreshCommand.ExecuteAsync(null);
                Assert.False(refresh.IsCompleted);
                await vm.OnNavigatedFromAsync();
                pending.SetResult(MemoryInfo.Unknown);
                await Task.WhenAll(concurrentScan, refresh);
                Assert.False(vm.IsPolling);
                Assert.Equal(3, scans);
                await vm.OnNavigatedToAsync();
                Assert.False(vm.HasSystemInfoLoadFailed);
                Assert.True(vm.IsPolling);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task Reentry_ReconcilesTheActivePowerPlanAndKeepsItAcrossTicks() =>
        RunInStaThreadAsync(async () =>
        {
            var originalId = Guid.NewGuid();
            var original = new PowerInfo { SchemeId = originalId, SchemeName = "Original" };
            var replacement = new PowerInfo
            {
                SchemeId = Guid.NewGuid(),
                SchemeName = "Replacement",
            };
            var power = original;
            var scans = 0;
            using var service = TestSystemInfo.Create(
                power: () => power,
                memory: () =>
                {
                    scans++;
                    return Task.FromResult(MemoryInfo.Unknown);
                }
            );
            var vm = CreateDashboard(service);
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.Equal("Original", vm.PowerPlanText);
                await VisitWithAsync(replacement, "Replacement");
                await VisitWithAsync(original, "Original");
                await VisitWithAsync(original with { SchemeName = " " }, originalId.ToString());
                await VisitWithAsync(PowerInfo.Unknown, Loc.Instance["Common.Unknown"]);
                Assert.Equal(1, scans);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }

            async Task VisitWithAsync(PowerInfo current, string expected)
            {
                await vm.OnNavigatedFromAsync();
                power = current;
                await vm.OnNavigatedToAsync();
                Assert.Equal(expected, vm.PowerPlanText);
                await vm.UpdateRuntimeInfoAsync();
                Assert.Equal(current, vm.SystemInfo.Power);
                Assert.Equal(expected, vm.PowerPlanText);
            }
        });

    [Fact]
    public Task MemoryTick_DistinguishesAnUnavailableSampleFromZeroFreeBytes() =>
        RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            var memory = new MemoryInfo { TotalBytes = 16L << 30, Modules = [] };
            var vm = CreateDashboard(service, () => Task.FromResult((memory, StorageInfo.Unknown)));
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.Equal(Loc.Instance["Common.Unknown"], vm.MemoryTotalText);
                await vm.UpdateRuntimeInfoAsync();
                Assert.False(vm.RuntimeMemory.HasUsage);
                Assert.Equal(0d, vm.RuntimeMemory.UsedPercent);
                Assert.Equal(
                    Loc.Instance[
                        "Dashboard.SystemInfo.Ram.Total",
                        16d.ToString("F1", Loc.CurrentCulture)
                    ],
                    vm.MemoryTotalText
                );

                memory = memory with { AvailableBytes = 0 };
                await vm.UpdateRuntimeInfoAsync();
                Assert.True(vm.RuntimeMemory.HasUsage);
                Assert.Equal(100d, vm.RuntimeMemory.UsedPercent);

                memory = memory with { AvailableBytes = 8L << 30 };
                await vm.UpdateRuntimeInfoAsync();
                Assert.Equal(50d, vm.RuntimeMemory.UsedPercent);

                memory = new MemoryInfo { TotalBytes = 16L << 30, Modules = [] };
                await vm.UpdateRuntimeInfoAsync();
                Assert.False(vm.RuntimeMemory.HasUsage);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task UpdateRuntimeInfoAsync_RepeatedScans_PublishesOnlyStorageChanges() =>
        RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            var volume = new StorageVolume
            {
                DriveLetter = "Q:",
                TotalBytes = 200,
                FreeBytes = 100,
            };
            var storage = new StorageInfo { Volumes = [volume] };
            var vm = CreateDashboard(service, () => Task.FromResult((MemoryInfo.Unknown, storage)));
            try
            {
                await vm.OnNavigatedToAsync();
                await vm.UpdateRuntimeInfoAsync();
                var original = vm.RuntimeStorage.Volumes;
                var updates = new List<StorageInfo>();
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(vm.RuntimeStorage))
                        updates.Add(vm.RuntimeStorage);
                };

                storage = new StorageInfo { Volumes = [volume with { }] };
                await vm.UpdateRuntimeInfoAsync();
                Assert.Same(original, vm.RuntimeStorage.Volumes);
                Assert.Empty(updates);

                await service.RefreshAsync(TestContext.Current.CancellationToken);
                var changed = volume with { FreeBytes = 60 };
                storage = new StorageInfo { Volumes = [changed] };
                await vm.UpdateRuntimeInfoAsync();
                Assert.Same(storage, Assert.Single(updates));

                var removable = new StorageVolume { DriveLetter = "R:", IsRemovable = true };
                storage = new StorageInfo { Volumes = [changed, removable] };
                await vm.UpdateRuntimeInfoAsync();
                Assert.Same(storage, vm.RuntimeStorage);
                storage = new StorageInfo { Volumes = [changed] };
                await vm.UpdateRuntimeInfoAsync();
                Assert.Same(storage, vm.RuntimeStorage);
                Assert.Equal(3, updates.Count);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task OnNavigatedToAsync_UpdateAvailable_OpensLinkOnlyOnReleaseCommand() =>
        RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            var links = new List<string>();
            var vm = CreateDashboard(service, launch: links.Add, updateVersion: "9.0.0");
            var notice = new InfoBar();
            notice.SetBinding(
                InfoBar.IsOpenProperty,
                new Binding(nameof(vm.IsUpdateInfoOpen)) { Source = vm, Mode = BindingMode.TwoWay }
            );
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.True(notice.IsOpen);
                Assert.Empty(links);
                vm.OpenLatestReleaseCommand.Execute(null);
                Assert.Equal(UpdaterService.LatestReleaseUrl, Assert.Single(links));
                notice.TemplateButtonCommand.Execute(null);
                Assert.False(vm.IsUpdateInfoOpen);
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();
                Assert.False(notice.IsOpen);
                Assert.Single(links);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task DashboardActions_OnlyOpenKnownDestinations() =>
        RunInStaThreadAsync(() =>
        {
            using var service = TestSystemInfo.Create();
            var targets = new List<string>();
            var vm = CreateDashboard(service, launch: targets.Add);

            foreach (var action in new[] { "Discord", "GitHub", "Support", "Contribute", "Other" })
                vm.OpenActionCommand.Execute(action);
            foreach (var action in new[] { "Settings", "TaskManager", "ControlPanel", "Other" })
                vm.RunCommand.Execute(action);

            Assert.Equal(
                [
                    Shared.DiscordInviteURL,
                    Shared.GitHubRepoURL,
                    Shared.ContributeURL,
                    Shared.ContributeURL,
                    "ms-settings:",
                    "taskmgr",
                    "control",
                ],
                targets
            );
            return Task.CompletedTask;
        });

    private static DashboardViewModel CreateDashboard(
        SystemInfoService service,
        Func<Task<(MemoryInfo, StorageInfo)>>? readRuntime = null,
        Action<string>? launch = null,
        string? updateVersion = null
    )
    {
        var snackbar = new SnackbarService();
        snackbar.SetSnackbarPresenter(new SnackbarPresenter());
        return new DashboardViewModel(
            service,
            snackbar,
            NullLogger<DashboardViewModel>.Instance,
            new ContentDialogService(),
            _ => Task.FromResult(updateVersion),
            readRuntime ?? (() => Task.FromResult((MemoryInfo.Unknown, StorageInfo.Unknown)))
        )
        {
            Launch = launch ?? (_ => throw new InvalidOperationException("Unexpected launch")),
        };
    }

    private sealed class PendingViewModel : ViewModel
    {
        public bool Ready => IsInitialized;
        public int Attempts { get; private set; }
        public Action? Starting { get; set; }
        public TaskCompletionSource Pending { get; set; } = new();

        protected override Task InitializeOnceAsync()
        {
            Attempts++;
            if (Attempts == 1)
                Starting?.Invoke();
            return Pending.Task;
        }
    }
}
