using System.IO.Packaging;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Wpf.Ui;
using Wpf.Ui.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class SnackbarLifecycleTests
{
    [Fact]
    public Task LoadedPresenter_ServiceReusesTheVisibleSnackbarAfterLayout() =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var presenter = new SnackbarPresenter();
            var window = new Window
            {
                Content = presenter,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
                Width = 500,
                Height = 200,
            };
            try
            {
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var service = new SnackbarService();
                service.SetSnackbarPresenter(presenter);
                void Show(string title) =>
                    service.Show(
                        title,
                        title,
                        ControlAppearance.Primary,
                        null,
                        Timeout.InfiniteTimeSpan
                    );
                Show("first");
                var shared = Assert.IsType<Snackbar>(presenter.Content);
                var reopened = NextOpen(shared);
                Show("second");
                Show("third");
                await WaitAsync(reopened);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(shared, presenter.Content);
                Assert.True(shared.IsShown);
                Assert.True(shared.IsLoaded);
                Assert.Equal("third", shared.Title);
                await WaitAsync(presenter.HideCurrent());
                Assert.Null(presenter.Content);
                Assert.False(shared.IsShown);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Timeout_ClosesOnceAndReleasesContent() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var snackbar = new Snackbar(presenter) { Timeout = TimeSpan.Zero };
            var events = new List<string>();
            snackbar.Opened += (_, _) => events.Add("open");
            snackbar.Closed += (_, _) => events.Add("close");

            await snackbar.ShowAsync(true);

            Assert.Equal(["open", "close"], events);
            Assert.False(snackbar.IsShown);
            Assert.Null(presenter.Content);
        });

    [Fact]
    public Task SuccessiveShows_SupersededRequestCannotOpenTheSameInstance() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var snackbar = Create(presenter);
            var first = presenter.ImmediatelyDisplay(snackbar);
            var reopened = NextOpen(snackbar);
            var superseded = presenter.ImmediatelyDisplay(snackbar);
            var current = presenter.ImmediatelyDisplay(snackbar);
            try
            {
                await WaitAsync(reopened);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(first.IsCompletedSuccessfully);
                Assert.True(superseded.IsCompletedSuccessfully);
                Assert.False(current.IsCompleted);
                Assert.True(snackbar.IsShown);
                Assert.Same(snackbar, presenter.Content);
            }
            finally
            {
                Unload(presenter);
            }

            await WaitAsync(Task.WhenAll(first, superseded, current));
        });

    [Fact]
    public Task ImmediateDisplay_InterruptsCurrentAndPreservesFifoAfterHide() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var first = Create(presenter);
            var second = Create(presenter);
            var third = Create(presenter);
            var immediate = Create(presenter);
            var showImmediate = NextOpen(immediate);
            var showSecond = NextOpen(second);
            var showThird = NextOpen(third);

            first.Show();
            second.Show();
            third.Show();
            Assert.Same(first, presenter.Content);

            var display = immediate.ShowAsync(true);
            await WaitAsync(showImmediate);
            Assert.False(first.IsShown);
            Assert.False(second.IsShown);
            await WaitAsync(presenter.HideCurrent());
            await WaitAsync(showSecond);
            Assert.Same(second, presenter.Content);
            await WaitAsync(presenter.HideCurrent());
            await WaitAsync(showThird);
            Assert.Same(third, presenter.Content);

            Unload(presenter);
            await WaitAsync(display);
            Assert.Null(presenter.Content);
        });

    [Fact]
    public Task Unload_AbandonsQueueAndReloadAcceptsFreshItems() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var first = Create(presenter);
            var queued = Create(presenter);
            first.Show();
            queued.Show();

            Unload(presenter);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Null(presenter.Content);
            Assert.False(first.IsShown);
            Assert.False(queued.IsShown);

            presenter.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var fresh = Create(presenter);
            fresh.Show();
            Assert.Same(fresh, presenter.Content);
            await WaitAsync(presenter.HideCurrent());
            Assert.Null(presenter.Content);
        });

    [Fact]
    public Task Unload_DuringHideCannotRemoveNewContentAfterReload() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var first = Create(presenter);
            first.Show();
            var hide = presenter.HideCurrent();
            Assert.False(first.IsShown);

            Unload(presenter);
            Assert.Null(presenter.Content);
            presenter.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var next = Create(presenter);
            next.Show();
            await WaitAsync(hide);

            Assert.Same(next, presenter.Content);
            Assert.True(next.IsShown);
            Unload(presenter);
        });

    [Fact]
    public Task PresenterReplacement_ShowsOnNewHostWithDefaultTimeout() =>
        RunInStaThreadAsync(() =>
        {
            var service = new SnackbarService();
            var old = new SnackbarPresenter();
            var current = new SnackbarPresenter();
            service.SetSnackbarPresenter(old);
            service.Show("old", "first", ControlAppearance.Primary, null, TimeSpan.Zero);
            service.SetSnackbarPresenter(current);
            service.Show("new", "second", ControlAppearance.Primary, null, TimeSpan.Zero);

            var snackbar = Assert.IsType<Snackbar>(current.Content);
            Assert.Equal("new", snackbar.Title);
            Assert.Equal(TimeSpan.FromSeconds(5), snackbar.Timeout);
            Assert.NotSame(old.Content, current.Content);
            Unload(old);
            Unload(current);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ProtectedCancellation_RespectsSourceOwnershipAndWorksBeforeFirstShow() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new DerivedPresenter();
            var source = presenter.Source;
            var first = Create(presenter);
            first.Show();
            Assert.Same(first, presenter.Content);
            source.Cancel();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Null(presenter.Content);

            using var supplied = new CancellationTokenSource();
            presenter.Source = supplied;
            var request = presenter.ImmediatelyDisplay(Create(presenter));
            supplied.Cancel();
            await WaitAsync(request);
            Assert.Null(presenter.Content);
            Unload(presenter);
            Assert.True(supplied.Token.IsCancellationRequested);
        });

    [Fact]
    public Task HideDuringTransition_StopsThePendingShowAndResumesQueuedWork() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var old = Create(presenter);
            var canceled = Create(presenter);
            var queued = Create(presenter);
            var shown = NextOpen(queued);
            var opened = NextOpen(canceled);
            old.Show();
            queued.Show();
            var display = presenter.ImmediatelyDisplay(canceled);
            await WaitAsync(presenter.HideCurrent());
            await WaitAsync(Task.WhenAll(shown, display));

            Assert.False(opened.IsCompleted);
            Assert.Same(queued, presenter.Content);
            Assert.True(queued.IsShown);
            Unload(presenter);
        });

    [Fact]
    public Task SuppliedSource_CannotCancelTheReplacementDuringItsTransition() =>
        RunInStaThreadAsync(async () =>
        {
            using var source = new CancellationTokenSource();
            var presenter = new DerivedPresenter { Source = source };
            var shared = Create(presenter);
            var old = presenter.ImmediatelyDisplay(shared);
            var replacement = presenter.ImmediatelyDisplay(shared);
            source.Cancel();
            await WaitAsync(old);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            try
            {
                Assert.False(replacement.IsCompleted);
                Assert.Same(shared, presenter.Content);
            }
            finally
            {
                Unload(presenter);
            }

            await WaitAsync(replacement);
        });

    [Fact]
    public Task Display_PreservesBindingAndDoesNotClearReentrantShow() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var source = new System.Windows.Controls.Border();
            var property = System.Windows.Controls.ContentPresenter.ContentProperty;
            presenter.SetBinding(property, new Binding("Tag") { Source = source });
            var first = Create(presenter);
            var next = Create(presenter);
            var opened = NextOpen(next);
            first.Closed += (_, _) => next.Show(true);

            first.Show();
            var hiding = presenter.HideCurrent();
            await WaitAsync(Task.WhenAll(hiding, opened));
            Assert.True(next.IsShown);
            Assert.Same(next, presenter.Content);
            await WaitAsync(presenter.HideCurrent());
            Assert.Null(presenter.Content);
            Assert.True(BindingOperations.IsDataBound(presenter, property));
            source.Tag = first;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(first, presenter.Content);
        });

    [Fact]
    public Task InvalidTimeout_PropagatesAndReleasesPresenterForTheNextDisplay() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new SnackbarPresenter();
            var invalid = new Snackbar(presenter) { Timeout = TimeSpan.FromMilliseconds(-2) };
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => invalid.ShowAsync(true));
            Assert.Null(presenter.Content);
            Assert.False(invalid.IsShown);
            var fresh = Create(presenter);
            fresh.Show();
            Assert.True(fresh.IsShown);
            Unload(presenter);
        });

    [Fact]
    public Task ProtectedReset_EndsOnlyTheCurrentDisplayAndRestoresStyledContent() =>
        RunInStaThreadAsync(async () =>
        {
            var presenter = new DerivedPresenter();
            var property = System.Windows.Controls.ContentPresenter.ContentProperty;
            var source = new System.Windows.Controls.Border
            {
                Tag = new System.Windows.Controls.Border(),
            };
            var style = new Style(typeof(SnackbarPresenter));
            style.Setters.Add(
                new Setter(property, new Binding(nameof(source.Tag)) { Source = source })
            );
            presenter.Style = style;
            var host = new System.Windows.Controls.Border
            {
                Child = presenter,
                DataContext = new object(),
            };
            var size = new Size(500, 200);
            host.Measure(size);
            Assert.Same(source.Tag, presenter.GetValue(property));

            var pending = presenter.Source;
            var active = Create(presenter);
            var display = presenter.ImmediatelyDisplay(active);
            var fallback = new System.Windows.Controls.Border();
            source.Tag = fallback;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            host.Measure(size);
            Assert.Same(active, presenter.Content);
            presenter.Reset();
            await WaitAsync(display);
            Assert.True(pending.IsCancellationRequested);
            Assert.NotSame(pending, presenter.Source);
            host.Measure(size);
            Assert.Null(presenter.Content);
            Assert.Same(fallback, presenter.GetValue(property));
            Assert.Same(host.DataContext, presenter.DataContext);
            Assert.Same(style, presenter.Style);
            Unload(presenter);
        });

    private sealed class DerivedPresenter : SnackbarPresenter
    {
        public void Reset() => ResetCancellationTokenSource();

        public CancellationTokenSource Source
        {
            get => CancellationTokenSource;
            set => CancellationTokenSource = value;
        }
    }

    private static Snackbar Create(SnackbarPresenter presenter) =>
        new(presenter) { Timeout = Timeout.InfiniteTimeSpan };

    private static Task NextOpen(Snackbar snackbar)
    {
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        snackbar.Opened += (_, _) => opened.TrySetResult();
        return opened.Task;
    }

    private static Task WaitAsync(Task task) =>
        task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    private static void Unload(SnackbarPresenter presenter) =>
        presenter.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
}
