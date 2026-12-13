using optimizerDuck.Services.Optimization;

namespace optimizerDuck.Test.Services;

public class OperationLifetimeTests
{
    [Fact]
    public async Task ShutdownCancelsAllOperationsAndWaitsForEachLease()
    {
        var lifetime = new OperationLifetime();
        using var first = lifetime.Enter(TestContext.Current.CancellationToken);
        using var second = lifetime.Enter(TestContext.Current.CancellationToken);
        var cancelled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        using var registration = first.Token.Register(() => cancelled.TrySetResult());

        var drain = lifetime.StopAsync();
        Assert.Same(drain, lifetime.StopAsync());
        Assert.Throws<OperationCanceledException>(() =>
            lifetime.Enter(TestContext.Current.CancellationToken)
        );
        await cancelled.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken
        );

        first.Dispose();
        first.Dispose();
        Assert.False(drain.IsCompleted);
        second.Dispose();
        await drain.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Throws<OperationCanceledException>(() =>
            lifetime.Enter(TestContext.Current.CancellationToken)
        );

        lifetime.Reopen();
        using var resumed = lifetime.Enter(TestContext.Current.CancellationToken);
        Assert.False(resumed.Token.IsCancellationRequested);
    }

    [Fact]
    public void CallerCancellationLeavesOtherOperationsRunning()
    {
        var lifetime = new OperationLifetime();
        using var caller = new CancellationTokenSource();
        using var first = lifetime.Enter(caller.Token);
        using var second = lifetime.Enter(TestContext.Current.CancellationToken);

        caller.Cancel();

        Assert.True(first.Token.IsCancellationRequested);
        Assert.False(second.Token.IsCancellationRequested);
    }
}
