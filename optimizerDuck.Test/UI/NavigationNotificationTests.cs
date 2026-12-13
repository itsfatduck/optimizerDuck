using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using Wpf.Ui.Abstractions.Controls;
using static optimizerDuck.Test.UI.StaThread;
using NavigationViewContentPresenter = Wpf.Ui.Controls.NavigationViewContentPresenter;

namespace optimizerDuck.Test.UI;

public sealed class NavigationNotificationTests
{
    [Fact]
    public Task Navigation_OverlappingNotificationsDoNotBlockAndReloadBalancesVisits() =>
        WithPresenterAsync(
            async (presenter, window) =>
            {
                var visits = new List<string>();
                var pending = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var first = new AwarePage("first", visits) { OnEnter = () => pending.Task };
                var next = new AwarePage("next", visits);
                next.DataContext = next;

                Assert.True(presenter.Navigate(first));
                await IdleAsync();
                Assert.True(presenter.Navigate(next));
                await IdleAsync();
                Assert.Equal(["first.to", "next.to", "first.from"], visits);
                Assert.Same(next, presenter.Content);
                window.Content = null;
                await IdleAsync();
                pending.SetResult();
                window.Content = presenter;
                await IdleAsync();
                Assert.Equal(["first.to", "next.to", "first.from", "next.from", "next.to"], visits);

                var model = new AwarePage("model", visits);
                next = new AwarePage("view", visits) { DataContext = model };
                visits.Clear();
                Assert.True(presenter.Navigate(next));
                await IdleAsync();
                Assert.Equal(["view.to", "model.to", "next.from"], visits);
                window.Content = null;
                await IdleAsync();
                Assert.Equal(
                    ["view.to", "model.to", "next.from", "view.from", "model.from"],
                    visits
                );
            }
        );

    [Fact]
    public Task CanceledNavigation_DoesNotActivateRejectedPageOrDeactivateCurrent() =>
        WithPresenterAsync(
            async (presenter, _) =>
            {
                var visits = new List<string>();
                var first = new AwarePage("first", visits);
                var rejected = new AwarePage("rejected", visits);
                Assert.True(presenter.Navigate(first));
                await IdleAsync();
                presenter.Navigating += (_, e) => e.Cancel = e.Content == rejected;
                Assert.False(presenter.Navigate(rejected));
                await IdleAsync();
                Assert.Same(first, presenter.Content);
                Assert.Equal(["first.to"], visits);
            }
        );

    [Fact]
    public Task RapidNavigation_NotifiesOnlyAcceptedContentAndNeverLeavesTheSamePageTwice() =>
        WithPresenterAsync(
            async (presenter, _) =>
            {
                var visits = new List<string>();
                var first = new AwarePage("first", visits);
                var superseded = new AwarePage("old", visits);
                var current = new AwarePage("new", visits);
                Assert.True(presenter.Navigate(first));
                await IdleAsync();
                Assert.True(presenter.Navigate(superseded));
                Assert.True(presenter.Navigate(current));
                await IdleAsync();
                Assert.Same(current, presenter.Content);
                Assert.Equal(["first.to", "new.to", "first.from"], visits);
            }
        );

    [Fact]
    public Task Notifications_ObserveLateFailuresOnDispatcherAndIgnoreCanceledTasks() =>
        WithPresenterAsync(
            async (presenter, _) =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var failure = new InvalidOperationException("late notification");
                var reported = new List<Exception>();
                void Capture(object sender, DispatcherUnhandledExceptionEventArgs e)
                {
                    if (e.Exception == failure || e.Exception is OperationCanceledException)
                    {
                        reported.Add(e.Exception);
                        e.Handled = true;
                    }
                }

                dispatcher.UnhandledException += Capture;
                try
                {
                    var completion = new TaskCompletionSource(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var first = new AwarePage("first", []) { OnEnter = () => completion.Task };
                    var next = new AwarePage("next", [])
                    {
                        OnEnter = () => Task.FromCanceled(new CancellationToken(canceled: true)),
                    };
                    Assert.True(presenter.Navigate(first));
                    await IdleAsync();
                    Assert.True(presenter.Navigate(next));
                    await IdleAsync();
                    completion.SetException(failure);
                    await IdleAsync();
                    Assert.Same(failure, Assert.Single(reported));
                    Assert.Same(next, presenter.Content);
                }
                finally
                {
                    dispatcher.UnhandledException -= Capture;
                }
            }
        );

    [Fact]
    public Task Notification_CanNavigateAgainBeforeInitializationCompletes() =>
        WithPresenterAsync(
            async (presenter, _) =>
            {
                var visits = new List<string>();
                var gate = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var next = new AwarePage("next", visits);
                var first = new AwarePage("first", visits)
                {
                    OnEnter = () =>
                    {
                        Assert.True(presenter.Navigate(next));
                        return gate.Task;
                    },
                };
                try
                {
                    Assert.True(presenter.Navigate(first));
                    await IdleAsync();
                    Assert.Same(next, presenter.Content);
                    Assert.Equal(["first.to", "next.to", "first.from"], visits);
                }
                finally
                {
                    gate.TrySetResult();
                    await IdleAsync();
                }
            }
        );

    private static Task WithPresenterAsync(
        Func<NavigationViewContentPresenter, Window, Task> action
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new NavigationViewContentPresenter
            {
                TransitionDuration = 0,
                JournalOwnership = JournalOwnership.OwnsJournal,
            };
            var window = new Window
            {
                Content = presenter,
                Opacity = 0,
                ShowInTaskbar = false,
                ShowActivated = false,
                Width = 300,
                Height = 200,
            };
            try
            {
                window.Show();
                await IdleAsync();
                await action(presenter, window);
            }
            finally
            {
                window.Close();
            }
        });

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private sealed class AwarePage(string name, List<string> visits) : Page, INavigationAware
    {
        public Func<Task>? OnEnter { get; init; }

        public Task OnNavigatedToAsync()
        {
            VerifyAccess();
            visits.Add(name + ".to");
            return OnEnter?.Invoke() ?? Task.CompletedTask;
        }

        public Task OnNavigatedFromAsync()
        {
            VerifyAccess();
            visits.Add(name + ".from");
            return Task.CompletedTask;
        }
    }
}
