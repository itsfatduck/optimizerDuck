using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using Wpf.Ui.TaskBar;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.Dialogs;

public sealed class ContentDialogIntegrationTests
{
    [Fact]
    public Task ReattachedProgress_CannotUpdateOrClearThePreviousWindow() =>
        RunInStaThreadAsync(async () =>
        {
            var first = ShowWindow();
            var second = ShowWindow();
            try
            {
                var host = new ContentDialogHost();
                first.Content = host;
                var service = new ContentDialogService();
                service.SetDialogHost(host);
                var updates = new List<(Window Window, TaskBarProgressState State)>();
                var progress = new ProcessingViewModel { Value = 1, Total = 3 };
                var content = new Border { DataContext = progress };
                _ = new ProcessingTaskbarProgressTracker(content, (window, state, _, _) =>
                    updates.Add((window, state))
                );
                var dialog = new ContentDialog { Content = content, IsFooterVisible = false };
                var task = service.ShowAsync(dialog, TestContext.Current.CancellationToken);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal((first, TaskBarProgressState.Normal), Assert.Single(updates));

                first.Content = null;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal((first, TaskBarProgressState.None), updates[^1]);
                updates.Clear();
                second.Content = host;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(task.IsCompleted);
                await Task.Run(() => progress.Value = 2, TestContext.Current.CancellationToken);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                dialog.Hide();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(task.IsCompletedSuccessfully);
                Assert.Equal(ContentDialogResult.None, await task);
                progress.Value = 1;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                Assert.Equal(
                    [
                        (second, TaskBarProgressState.Normal),
                        (second, TaskBarProgressState.Normal),
                        (second, TaskBarProgressState.None),
                    ],
                    updates
                );
            }
            finally
            {
                second.Close();
                first.Close();
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ProgressHandoff_LateReportsCannotClearTheNextRun(bool loadFirst, bool hideFirst) =>
        RunInStaThreadAsync(async () =>
        {
            var window = ShowWindow();
            try
            {
                var host = new ContentDialogHost();
                window.Content = host;
                var service = new ContentDialogService();
                service.SetDialogHost(host);
                var updates = new List<(int Run, TaskBarProgressState State)>();

                ContentDialog Progress(int run, ProcessingViewModel viewModel)
                {
                    var content = new Border { DataContext = viewModel };
                    _ = new ProcessingTaskbarProgressTracker(content, (_, state, _, _) =>
                        updates.Add((run, state))
                    );
                    return new ContentDialog { Content = content, IsFooterVisible = false };
                }

                var previous = new ProcessingViewModel { Value = 1, Total = 2 };
                var first = Progress(1, previous);
                var next = Progress(2, new ProcessingViewModel { Value = 1, Total = 2 });
                var oldTask = service.ShowAsync(first, TestContext.Current.CancellationToken);
                if (loadFirst)
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(loadFirst, first.IsLoaded);
                if (hideFirst)
                    first.Hide();

                var nextTask = service.ShowAsync(next, TestContext.Current.CancellationToken);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(oldTask.IsCompletedSuccessfully);
                Assert.Equal(ContentDialogResult.None, await oldTask);
                previous.Value = previous.Total;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(next, host.Content);
                Assert.False(nextTask.IsCompleted);
                Assert.Equal((2, TaskBarProgressState.Normal), updates[^1]);

                next.Hide();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(nextTask.IsCompletedSuccessfully);
                Assert.Equal(ContentDialogResult.None, await nextTask);
                Assert.Equal((2, TaskBarProgressState.None), updates[^1]);
                Assert.Equal(
                    loadFirst ? 1 : 0,
                    updates.Count(u => u == (1, TaskBarProgressState.None))
                );
                Assert.Single(updates, u => u == (2, TaskBarProgressState.None));
            }
            finally
            {
                window.Close();
            }
        });

    private static Window ShowWindow()
    {
        _ = PackUriHelper.UriSchemePack;
        var window = new Window
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            Width = 540,
            Height = 320,
            Opacity = 0,
        };
        window.Resources.MergedDictionaries.Add(new ThemesDictionary());
        window.Resources.MergedDictionaries.Add(new ControlsDictionary());
        window.Show();
        return window;
    }
}
