using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Services.System;

namespace optimizerDuck.Test.Services;

public sealed class SystemInfoRecoveryTests
{
    private static readonly CpuInfo FixtureCpu = new()
    {
        Name = "Fixture AMD",
        Vendor = CpuVendor.Amd,
    };
    private static readonly WindowsInfo FixtureWindows = new() { BuildNumber = 26100 };
    private static readonly GpuInfo FixtureGpu = new() { Name = "Fixture GPU" };
    private static readonly SecurityInfo FixtureSecurity = new()
    {
        SecureBoot = SecureBootState.Enabled,
    };
    private static readonly SystemInfoService.ScanSources Known = new()
    {
        Cpu = () => Task.FromResult(FixtureCpu),
        Windows = () => Task.FromResult(FixtureWindows),
        Firmware = () => Task.FromResult(new FirmwareInfo { Mode = FirmwareMode.Uefi }),
        Gpus = () => Task.FromResult<IReadOnlyList<GpuInfo>>([FixtureGpu]),
        Memory = () => Task.FromResult(new MemoryInfo { TotalBytes = 1024, Modules = [] }),
        Storage = () =>
            Task.FromResult(
                new StorageInfo { Volumes = [new StorageVolume { DriveLetter = "T:" }] }
            ),
        Security = () => Task.FromResult(FixtureSecurity),
        Power = () => PowerInfo.Unknown,
    };

    [Fact]
    public async Task DeadlinePublishesCompletedSections_TickHarvestsAndRetriesOnlyMissingSections()
    {
        var clock = new ScanClock();
        var cpu = new TaskCompletionSource<CpuInfo>();
        var cpuCalls = 0;
        var gpuCalls = 0;
        var windowsCalls = 0;
        using var service = NewService(
            clock,
            Known with
            {
                Cpu = () =>
                {
                    cpuCalls++;
                    return cpu.Task;
                },
                Gpus = () =>
                    Task.FromResult<IReadOnlyList<GpuInfo>>(++gpuCalls == 1 ? [] : [FixtureGpu]),
                Windows = () =>
                {
                    windowsCalls++;
                    return Known.Windows();
                },
            }
        );
        var published = new List<SystemInfo>();
        service.SnapshotRefreshed += (_, snapshot) => published.Add(snapshot);

        var refresh = service.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(refresh.IsCompleted);
        clock.FireDeadline();
        var partial = await refresh;
        Assert.Same(partial, Assert.Single(published));
        Assert.Same(FixtureWindows, partial.Windows);
        Assert.Same(FixtureSecurity, partial.Security);
        Assert.Same(CpuInfo.Unknown, partial.Cpu);
        Assert.Empty(partial.Gpus);
        var condition = new AmdCpuCondition();
        Assert.Equal(ConditionState.Error, condition.Evaluate(partial).State);

        service.RefreshIncomplete();
        Assert.Same(partial, service.Snapshot);
        Assert.Equal(1, gpuCalls);

        clock.Advance(SystemInfoService.RetryInterval);
        for (var i = 0; i < 3; i++)
            service.RefreshIncomplete();
        Assert.Equal(1, cpuCalls);
        Assert.Equal(2, gpuCalls);
        Assert.Same(FixtureGpu, service.Snapshot.PrimaryGpu);

        await Task.Run(() => cpu.SetResult(FixtureCpu), TestContext.Current.CancellationToken);
        service.RefreshIncomplete();
        var recovered = await service.EnsureSnapshotAsync(TestContext.Current.CancellationToken);
        Assert.Same(service.Snapshot, recovered);
        Assert.Same(recovered, published[^1]);
        Assert.Same(FixtureCpu, recovered.Cpu);
        Assert.Equal(ConditionResult.Available, condition.Evaluate(recovered));
        Assert.Equal(1, windowsCalls);
        Assert.Equal(1, cpuCalls);
    }

    [Fact]
    public async Task CallerCancellationDoesNotPublishOrRestartAnInFlightProbe()
    {
        var clock = new ScanClock();
        var security = new TaskCompletionSource<SecurityInfo>();
        var securityCalls = 0;
        using var service = NewService(
            clock,
            Known with
            {
                Security = () =>
                {
                    securityCalls++;
                    return security.Task;
                },
            }
        );
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var published = new List<SystemInfo>();
        service.SnapshotRefreshed += (_, snapshot) => published.Add(snapshot);
        var refresh = service.EnsureSnapshotAsync(caller.Token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        Assert.Same(SystemInfo.Unknown, service.Snapshot);
        Assert.Empty(published);

        var next = service.EnsureSnapshotAsync(TestContext.Current.CancellationToken);
        var joined = service.EnsureSnapshotAsync(TestContext.Current.CancellationToken);
        security.SetResult(FixtureSecurity);
        var recovered = await next;
        Assert.Same(recovered, await joined);
        Assert.Same(recovered, Assert.Single(published));
        Assert.Same(FixtureSecurity, recovered.Security);
        Assert.Equal(1, securityCalls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.EnsureSnapshotAsync(caller.Token)
        );
    }

    [Fact]
    public async Task LateFailedProbeRetainsPartialSnapshotAndRecoversAfterCooldown()
    {
        var clock = new ScanClock();
        var cpu = new TaskCompletionSource<CpuInfo>();
        var attempts = 0;
        using var service = NewService(
            clock,
            Known with
            {
                Cpu = () => ++attempts == 1 ? cpu.Task : Task.FromResult(FixtureCpu),
            }
        );
        var refresh = service.RefreshAsync(TestContext.Current.CancellationToken);
        clock.FireDeadline();
        var partial = await refresh;
        await Task.Run(
            () => cpu.SetException(new InvalidOperationException("Fixture WMI failure")),
            TestContext.Current.CancellationToken
        );
        service.RefreshIncomplete();
        Assert.Same(partial, service.Snapshot);
        Assert.Equal(1, attempts);

        clock.Advance(SystemInfoService.RetryInterval);
        service.RefreshIncomplete();
        service.RefreshIncomplete();
        Assert.Equal(2, attempts);
        Assert.Same(FixtureCpu, service.Snapshot.Cpu);
    }

    [Fact]
    public async Task ManualRefreshTimeoutNeverPublishesPreviousSecurityAsCurrent()
    {
        var clock = new ScanClock();
        var security = new TaskCompletionSource<SecurityInfo>();
        var probes = 0;
        using var service = NewService(
            clock,
            Known with
            {
                Security = () => ++probes == 1 ? Known.Security() : security.Task,
            }
        );
        Assert.Same(
            FixtureSecurity,
            (await service.RefreshAsync(TestContext.Current.CancellationToken)).Security
        );
        var refresh = service.RefreshAsync(TestContext.Current.CancellationToken);
        clock.FireDeadline();
        Assert.Same(SecurityInfo.Unknown, (await refresh).Security);
        await Task.Run(
            () => security.SetResult(FixtureSecurity),
            TestContext.Current.CancellationToken
        );
        service.RefreshIncomplete();
        Assert.Same(FixtureSecurity, service.Snapshot.Security);
        Assert.Equal(2, probes);
    }

    private static SystemInfoService NewService(
        ScanClock clock,
        SystemInfoService.ScanSources sources
    ) => new(NullLogger<SystemInfoService>.Instance, sources, clock);

    private sealed class ScanClock : TimeProvider
    {
        private long _ticks;
        private Deadline? _timer;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan duration) => _ticks += duration.Ticks;

        public void FireDeadline() => Assert.IsType<Deadline>(_timer).Fire();

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            Assert.Equal(TimeSpan.FromSeconds(20), dueTime);
            return _timer = new Deadline(callback, state);
        }

        private sealed class Deadline(TimerCallback callback, object? state) : ITimer
        {
            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) =>
                throw new NotSupportedException();

            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
