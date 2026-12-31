using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Controls;
using optimizerDuck.UI.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI;

public class WindowCloseCoordinatorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Progress_ReplacedBeforeReveal_DoesNotHideTheNextDialog(bool motion) =>
        RunInStaThreadAsync(() =>
        {
            var host = new AppDialogHost { IsDisableSiblingsEnabled = true };
            Motion.SetIsEnabled(host, motion);
            var progress = new ContentDialog { Content = new ProcessingDialog() };
            host.Content = progress;
            Assert.True(host.HasAnimatedProperties);
            Assert.True(host.IsHitTestVisible);

            host.Content = new ContentDialog();
            Assert.Equal(1, host.Opacity);
            Assert.False(host.HasAnimatedProperties);
            host.Content = null;
            Assert.Equal(1, host.Opacity);
            return Task.CompletedTask;
        });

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

            Task<bool> HandleRestart()
            {
                decisions.Add(pendingRestart);
                return Task.FromResult(true);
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
                () => Task.FromResult(true),
                () => closed = true
            );
            Assert.True(closed);
        });

    [Theory]
    [InlineData(ContentDialogResult.Primary, 5)]
    [InlineData(ContentDialogResult.Secondary, -1)]
    [InlineData(ContentDialogResult.Primary, -2)]
    [InlineData(ContentDialogResult.Secondary, 0)]
    [InlineData(ContentDialogResult.Primary, 0)]
    public Task RestartCommand_OnlyExitsOnSuccess(ContentDialogResult choice, int exitCode) =>
        RunInStaThreadAsync(async () =>
        {
            var host = new ContentDialogHost();
            var dialogs = new ContentDialogService();
            dialogs.SetDialogHost(host);
            var lifetime = new OperationLifetime();
            var coordinator = new WindowCloseCoordinator(lifetime);
            var called = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var closed = false;
            var request = coordinator.RequestCloseAsync(
                new CancelEventArgs(),
                () => App.TryRestartAsync(choice, FakeCommand, dialogs),
                () => closed = true
            );
            var token = TestContext.Current.CancellationToken;
            var command = await called.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            Assert.Contains(
                choice == ContentDialogResult.Primary ? "shutdown" : "explorer.exe",
                command
            );
            if (exitCode != 0)
            {
                var message = Assert.IsType<ContentDialog>(host.Content);
                Assert.Equal(Loc.Instance["Dialog.PendingChanges.RestartFailed"], message.Content);
                message.Hide();
            }
            await request.WaitAsync(TimeSpan.FromSeconds(15), token);
            Assert.Equal(exitCode == 0, closed);
            if (!closed)
            {
                using var operation = lifetime.Enter();
                Assert.False(operation.Token.IsCancellationRequested);
            }

            Task<ShellResult> FakeCommand(string text)
            {
                called.SetResult(text);
                return Task.FromResult(
                    new ShellResult
                    {
                        Command = text,
                        ExitCode = exitCode,
                        Stdout = "",
                        Stderr = "",
                        Duration = TimeSpan.Zero,
                    }
                );
            }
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
