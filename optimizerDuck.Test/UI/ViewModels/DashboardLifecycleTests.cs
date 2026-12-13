using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Services.System;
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
            using var service = CreateService(() =>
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
            using var service = CreateService(
                () => Task.FromResult(CpuInfo.Unknown),
                () => ++attempts == 1 ? throw new InvalidOperationException() : PowerInfo.Unknown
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
            using var service = CreateService(() => Task.FromResult(CpuInfo.Unknown));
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
            using var service = CreateService(
                () => Task.FromResult(CpuInfo.Unknown),
                memory: () => ++calls == 1 ? Task.FromResult(MemoryInfo.Unknown) : scan.Task
            );
            var vm = CreateDashboard(service);
            try
            {
                await vm.OnNavigatedToAsync();
                var refresh = vm.RefreshCommand.ExecuteAsync(null);
                Assert.False(vm.IsPolling);
                await vm.OnNavigatedFromAsync();
                var visit = vm.OnNavigatedToAsync();
                Assert.False(visit.IsCompleted);
                var memory = new MemoryInfo { TotalBytes = 2048, Modules = [] };
                scan.SetResult(memory);
                await Task.WhenAll(refresh, visit);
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
            using var service = CreateService(
                () => Task.FromResult(CpuInfo.Unknown),
                () => ++scans == 3 ? throw new InvalidOperationException() : PowerInfo.Unknown,
                () => ++reads == 2 ? pending.Task : Task.FromResult(MemoryInfo.Unknown)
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

    private static DashboardViewModel CreateDashboard(
        SystemInfoService service,
        Func<Task<(MemoryInfo, StorageInfo)>>? readRuntime = null
    )
    {
        var snackbar = new SnackbarService();
        snackbar.SetSnackbarPresenter(new SnackbarPresenter());
        return new DashboardViewModel(
            service,
            snackbar,
            NullLogger<DashboardViewModel>.Instance,
            new ContentDialogService(),
            _ => Task.FromResult<string?>(null),
            readRuntime ?? (() => Task.FromResult((MemoryInfo.Unknown, StorageInfo.Unknown)))
        );
    }

    private static SystemInfoService CreateService(
        Func<Task<CpuInfo>> cpu,
        Func<PowerInfo>? power = null,
        Func<Task<MemoryInfo>>? memory = null
    ) =>
        new(
            NullLogger<SystemInfoService>.Instance,
            new SystemInfoService.ScanSources
            {
                Cpu = cpu,
                Windows = () => Task.FromResult(WindowsInfo.Unknown),
                Firmware = () => Task.FromResult(FirmwareInfo.Unknown),
                Gpus = () => Task.FromResult<IReadOnlyList<GpuInfo>>([]),
                Memory = memory ?? (() => Task.FromResult(MemoryInfo.Unknown)),
                Storage = () => Task.FromResult(StorageInfo.Unknown),
                Security = () => Task.FromResult(SecurityInfo.Unknown),
                Power = power ?? (() => PowerInfo.Unknown),
            },
            TimeProvider.System
        );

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
