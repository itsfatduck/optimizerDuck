using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.UI;

namespace optimizerDuck.Test.UI;

public class WindowCloseCoordinatorTests
{
    [Fact]
    public Task Closing_LeavesDispatcherResponsiveAndDecidesRestartAfterDrain() =>
        RunInStaThreadAsync(async () =>
        {
            var lifetime = new OperationLifetime();
            using var operation = lifetime.Enter();
            var coordinator = new WindowCloseCoordinator(lifetime);
            var window = new Window();
            var requests = new List<Task>();
            var closed = false;
            var pendingRestart = false;
            var decisions = new List<bool>();
            window.Closed += (_, _) => closed = true;
            window.Closing += (_, args) =>
                requests.Add(coordinator.RequestCloseAsync(args, HandleRestart, window.Close));

            window.Close();
            window.Close();
            await Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            {
                Assert.False(closed);
                Assert.Empty(decisions);
                pendingRestart = true;
                operation.Dispose();
            });
            await requests[0];

            Assert.True(closed);
            Assert.True(Assert.Single(decisions));

            Task HandleRestart()
            {
                decisions.Add(pendingRestart);
                return Task.CompletedTask;
            }
        });

    [Fact]
    public Task RestartFailure_ReopensAdmissionAndAllowsRetry() =>
        RunInStaThreadAsync(async () =>
        {
            var lifetime = new OperationLifetime();
            var coordinator = new WindowCloseCoordinator(lifetime);
            var args = new CancelEventArgs();
            var closed = false;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                coordinator.RequestCloseAsync(
                    args,
                    () => throw new InvalidOperationException("Restart failed"),
                    () => closed = true
                )
            );

            Assert.True(args.Cancel);
            Assert.False(closed);
            using (var operation = lifetime.Enter())
                Assert.False(operation.Token.IsCancellationRequested);

            await coordinator.RequestCloseAsync(
                args,
                () => Task.CompletedTask,
                () => closed = true
            );
            Assert.True(closed);
        });

    private static Task RunInStaThreadAsync(Func<Task> action)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await action();
                    result.SetResult();
                }
                catch (Exception ex)
                {
                    result.SetException(ex);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return result.Task;
    }
}
