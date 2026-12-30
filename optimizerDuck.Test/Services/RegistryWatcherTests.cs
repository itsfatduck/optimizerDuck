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

        // A surviving registration suppresses changes for 300 ms after its first delivery.
        await Task.Delay(350, token);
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
