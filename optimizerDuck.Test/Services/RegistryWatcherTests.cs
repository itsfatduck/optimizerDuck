using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Services.OptimizationServices;

namespace optimizerDuck.Test.Services;

public class RegistryWatcherTests : IDisposable
{
    private readonly TestRegistryKey _registry = new();
    private string TestRoot => _registry.Path;
    private string TestRootNative => _registry.NativePath;

    public void Dispose() => _registry.Dispose();

    [Fact]
    public void Watch_And_Unwatch_DoesNotThrow()
    {
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);

        var exception = Record.Exception(() => watcher.Watch(TestRoot));
        Assert.Null(exception);

        exception = Record.Exception(() => watcher.Unwatch(TestRoot));
        Assert.Null(exception);
    }

    [Fact]
    public async Task Watch_SamePathTwice_DoesNotDuplicate()
    {
        var token = TestContext.Current.CancellationToken;
        using var key = Registry.CurrentUser.CreateSubKey(TestRootNative);
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        var first = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var duplicate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        watcher.RegistryKeyChanged += (_, path) =>
        {
            if (!first.TrySetResult(path))
                duplicate.TrySetResult();
        };

        watcher.Watch(TestRoot);
        watcher.Watch(TestRoot);
        key.SetValue("TestValue", 42);

        Assert.Equal(TestRoot, await first.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
        await Assert.ThrowsAsync<TimeoutException>(() =>
            duplicate.Task.WaitAsync(TimeSpan.FromMilliseconds(500), token)
        );
    }

    [Fact]
    public void Watch_EmptyPath_DoesNotThrow()
    {
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);

        var exception = Record.Exception(() => watcher.Watch(""));
        Assert.Null(exception);
    }

    [Fact]
    public async Task RegistryChange_FiresEvent()
    {
        // Pre-create the key so the watcher opens it immediately
        using (Registry.CurrentUser.CreateSubKey(TestRootNative)) { }

        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        var tcs = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        watcher.RegistryKeyChanged += (_, path) => tcs.TrySetResult(path!);
        watcher.Watch(TestRoot);

        // Give the watcher thread time to start and block on RegNotifyChangeKeyValue
        await Task.Delay(500, TestContext.Current.CancellationToken);

        using var key = Registry.CurrentUser.OpenSubKey(TestRootNative, writable: true);
        Assert.NotNull(key);
        key.SetValue("TestValue", 42);

        var completed = await Task.WhenAny(
            tcs.Task,
            Task.Delay(5000, TestContext.Current.CancellationToken)
        );
        Assert.Equal(tcs.Task, completed);

        var firedPath = await tcs.Task;
        Assert.Equal(TestRoot, firedPath);
    }

    [Fact]
    public async Task RegistryChange_WriteFromSubscriber_ReportsTheFinalValue()
    {
        var token = TestContext.Current.CancellationToken;
        using var key = Registry.CurrentUser.CreateSubKey(TestRootNative);
        using var subscriber = Registry.CurrentUser.OpenSubKey(TestRootNative, writable: true);
        Assert.NotNull(subscriber);
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        var final = new TaskCompletionSource<object?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        watcher.RegistryKeyChanged += (_, _) =>
        {
            var value = subscriber.GetValue("Switch");
            if (value is 1)
                subscriber.SetValue("Switch", 0);
            else
                final.TrySetResult(value);
        };
        watcher.Watch(TestRoot);
        key.SetValue("Switch", 1);

        Assert.Equal(0, await final.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("rewatch")]
    [InlineData("dispose")]
    public async Task RegistryChange_BurstOnlyReachesTheOriginalActiveWatch(string action)
    {
        var token = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(5);
        using var key = Registry.CurrentUser.CreateSubKey(TestRootNative);
        using var clock = new BurstClock();
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance, clock);
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveries = 0;
        watcher.RegistryKeyChanged += (_, _) =>
        {
            if (Interlocked.Increment(ref deliveries) == 1)
                first.TrySetResult();
            else
                second.TrySetResult();
        };
        watcher.Watch(TestRoot);
        key.SetValue("Switch", 1);
        await first.Task.WaitAsync(timeout, token);

        clock.Advance(TimeSpan.FromMilliseconds(180));
        key.SetValue("Switch", 0);
        var pending = await clock.Scheduled.Task.WaitAsync(timeout, token);
        Assert.Equal(TimeSpan.FromMilliseconds(120), pending.Delay);
        Assert.Equal(1, Volatile.Read(ref deliveries));
        if (action == "keep")
        {
            clock.Advance(pending.Delay);
            pending.Fire();
            await second.Task.WaitAsync(timeout, token);
            Assert.Equal(2, Volatile.Read(ref deliveries));
            return;
        }

        if (action == "dispose")
            watcher.Dispose();
        else
        {
            watcher.Unwatch(TestRoot);
            watcher.Watch(TestRoot);
        }

        await clock.Stopped.Task.WaitAsync(timeout, token);
        pending.Fire();
        Assert.Equal(1, Volatile.Read(ref deliveries));
    }

    [Fact]
    public async Task RegistryChange_KeyCreatedBeforeRetry_RefreshesWithoutAnotherWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(5);
        using var clock = new BurstClock();
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance, clock);
        var changed = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        watcher.RegistryKeyChanged += (_, path) => changed.TrySetResult(path);
        watcher.Watch(TestRoot);
        var retry = await clock.Scheduled.Task.WaitAsync(timeout, token);

        using var key = Registry.CurrentUser.CreateSubKey(TestRootNative);
        key.SetValue("Switch", 1);
        clock.Advance(retry.Delay);
        retry.Fire();

        Assert.Equal(TestRoot, await changed.Task.WaitAsync(timeout, token));
    }

    private sealed class BurstClock : TimeProvider, ITimer
    {
        private long _ticks;
        public TaskCompletionSource<(TimeSpan Delay, Action Fire)> Scheduled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Stopped { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            Scheduled.TrySetResult((dueTime, () => callback(state)));
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => Stopped.TrySetResult();

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task RegistryChange_AfterUnwatch_DoesNotFire()
    {
        var token = TestContext.Current.CancellationToken;
        using var key = Registry.CurrentUser.CreateSubKey(TestRootNative);
        Assert.NotNull(key);
        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        using var control = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        var first = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var second = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var unexpected = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var fireCount = 0;
        watcher.RegistryKeyChanged += (_, path) =>
        {
            if (first.TrySetResult(path))
                return;
            Interlocked.Increment(ref fireCount);
            unexpected.TrySetResult();
        };
        watcher.Watch(TestRoot);

        key.SetValue("TestValue", 42);
        Assert.Equal(TestRoot, await first.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
        control.RegistryKeyChanged += (_, path) => second.TrySetResult(path);
        control.Watch(TestRoot);
        watcher.Unwatch(TestRoot);

        key.SetValue("TestValue", 99);
        Assert.Equal(TestRoot, await second.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
        await Assert.ThrowsAsync<TimeoutException>(() =>
            unexpected.Task.WaitAsync(TimeSpan.FromMilliseconds(500), token)
        );
        Assert.Equal(0, fireCount);
    }

    [Fact]
    public async Task MultipleWatchers_IndependentPaths_BothFire()
    {
        var pathA = TestRoot + @"\A";
        var pathANative = TestRootNative + @"\A";
        var pathB = TestRoot + @"\B";
        var pathBNative = TestRootNative + @"\B";

        // Pre-create both sub-keys so the watcher opens them immediately
        using (Registry.CurrentUser.CreateSubKey(pathANative)) { }
        using (Registry.CurrentUser.CreateSubKey(pathBNative)) { }

        using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        var tcsA = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var tcsB = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        watcher.RegistryKeyChanged += (_, path) =>
        {
            if (path == pathA)
                tcsA.TrySetResult(path!);
            if (path == pathB)
                tcsB.TrySetResult(path!);
        };

        watcher.Watch(pathA);
        watcher.Watch(pathB);

        // Give watcher threads time to block on RegNotifyChangeKeyValue, CI can be slower
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        using (var keyA = Registry.CurrentUser.OpenSubKey(pathANative, writable: true))
        {
            Assert.NotNull(keyA);
            keyA.SetValue("Val", 1);
        }

        using (var keyB = Registry.CurrentUser.OpenSubKey(pathBNative, writable: true))
        {
            Assert.NotNull(keyB);
            keyB.SetValue("Val", 2);
        }

        var completedA = await Task.WhenAny(
            tcsA.Task,
            Task.Delay(10000, TestContext.Current.CancellationToken)
        );
        var completedB = await Task.WhenAny(
            tcsB.Task,
            Task.Delay(10000, TestContext.Current.CancellationToken)
        );

        Assert.Equal(tcsA.Task, completedA);
        Assert.Equal(tcsB.Task, completedB);
    }

    [Fact]
    public void Dispose_CleansUpAllWatchers()
    {
        var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);

        watcher.Watch(TestRoot);
        watcher.Watch(TestRoot + @"\SubKey");

        var exception = Record.Exception(() => watcher.Dispose());
        Assert.Null(exception);
    }

    [Fact]
    public void Dispose_MultipleCalls_DoesNotThrow()
    {
        var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        watcher.Watch(TestRoot);

        watcher.Dispose();
        var exception = Record.Exception(() => watcher.Dispose());
        Assert.Null(exception);
    }

    [Fact]
    public void Watch_AfterDispose_ThrowsObjectDisposed()
    {
        var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
        watcher.Dispose();

        Assert.Throws<ObjectDisposedException>(() => watcher.Watch(TestRoot));
    }
}
