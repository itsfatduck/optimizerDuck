using System.ComponentModel;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;
using DynamicScrollBar = Wpf.Ui.Controls.DynamicScrollBar;
using DynamicScrollViewer = Wpf.Ui.Controls.DynamicScrollViewer;

namespace optimizerDuck.Test.UI;

public sealed class DynamicScrollViewerTests
{
    [Fact]
    public Task Scrolling_TracksEachAxisAndResetsOnUnloadWithoutRemovingBindings() =>
        WithViewerAsync(
            async (window, viewer) =>
            {
                Assert.Equal(1200, viewer.Timeout);
                var horizontal = Bar(viewer, "Horizontal");
                var vertical = Bar(viewer, "Vertical");
                Assert.Equal(1000, vertical.Timeout);
                var source = new Border { Tag = false };
                viewer.SetBinding(
                    DynamicScrollViewer.IsScrollingVerticallyProperty,
                    new Binding(nameof(Border.Tag)) { Source = source, Mode = BindingMode.OneWay }
                );
                viewer.Timeout = 9999;
                viewer.ScrollToHorizontalOffset(40);
                viewer.ScrollToVerticalOffset(100);
                await IdleAsync();
                Assert.False(viewer.IsScrollingHorizontally);
                Assert.True(viewer.IsScrollingVertically);
                Assert.True(vertical.IsInteracted);

                viewer.ScrollToHorizontalOffset(200);
                await IdleAsync();
                Assert.True(horizontal.IsScrolling);
                Assert.True(vertical.IsScrolling);

                window.Content = null;
                await IdleAsync();
                Assert.False(viewer.IsScrollingHorizontally);
                Assert.False(viewer.IsScrollingVertically);
                Assert.False(horizontal.IsInteracted);
                Assert.False(vertical.IsInteracted);

                window.Content = viewer;
                await IdleAsync();
                viewer.ScrollToVerticalOffset(300);
                await IdleAsync();
                Assert.True(viewer.IsScrollingVertically);
                viewer.Timeout = 0;
                Assert.False(viewer.IsScrollingVertically);
                Assert.True(
                    BindingOperations.IsDataBound(
                        viewer,
                        DynamicScrollViewer.IsScrollingVerticallyProperty
                    )
                );
                source.Tag = true;
                await IdleAsync();
                Assert.True(viewer.IsScrollingVertically);
            }
        );

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public Task NonPositiveTimeout_LeavesNeitherAxisPending(int timeout) =>
        WithViewerAsync(
            async (_, viewer) =>
            {
                viewer.Timeout = timeout;
                viewer.ScrollToHorizontalOffset(200);
                viewer.ScrollToVerticalOffset(200);
                await IdleAsync();
                Assert.Equal(200, viewer.HorizontalOffset);
                Assert.Equal(200, viewer.VerticalOffset);
                Assert.False(viewer.IsScrollingHorizontally);
                Assert.False(viewer.IsScrollingVertically);
            }
        );

    [Fact]
    public Task ChangingTimeout_ReschedulesBothAxesAndCancelsPendingBarHide() =>
        WithViewerAsync(
            async (_, viewer) =>
            {
                viewer.Timeout = 9999;
                var bar = Bar(viewer, "Vertical");
                bar.Timeout = 9999;
                viewer.ScrollToHorizontalOffset(100);
                viewer.ScrollToVerticalOffset(100);
                await IdleAsync();
                Assert.True(viewer.IsScrollingVertically);
                Assert.True(viewer.IsScrollingHorizontally);
                Assert.True(bar.IsInteracted);

                var vertical = WaitForResetAsync(
                    viewer,
                    DynamicScrollViewer.IsScrollingVerticallyProperty
                );
                var horizontal = WaitForResetAsync(
                    viewer,
                    DynamicScrollViewer.IsScrollingHorizontallyProperty
                );
                viewer.Timeout = 20;
                await Task.WhenAll(horizontal, vertical);
                Assert.True(bar.IsInteracted);

                viewer.Timeout = 9999;
                viewer.ScrollToVerticalOffset(300);
                await IdleAsync();
                bar.Timeout = 0;
                Assert.True(bar.IsInteracted);
                viewer.Timeout = 0;
                Assert.False(bar.IsInteracted);
            }
        );

    [Fact]
    public Task LargeTimeout_UsesTheLegacyOneSecondFallback() =>
        WithViewerAsync(
            async (_, viewer) =>
            {
                viewer.Timeout = 10000;
                viewer.ScrollToVerticalOffset(100);
                await IdleAsync();
                Assert.True(viewer.IsScrollingVertically);
                await WaitForResetAsync(viewer, DynamicScrollViewer.IsScrollingVerticallyProperty);
            }
        );

    private static DynamicScrollBar Bar(DynamicScrollViewer viewer, string axis) =>
        Assert.IsType<DynamicScrollBar>(viewer.Template.FindName($"PART_{axis}ScrollBar", viewer));

    private static async Task WaitForResetAsync(
        DependencyObject target,
        DependencyProperty property
    )
    {
        var reset = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var descriptor = DependencyPropertyDescriptor.FromProperty(property, target.GetType());
        void OnChanged(object? sender, EventArgs args)
        {
            if (!(bool)target.GetValue(property))
                reset.TrySetResult();
        }

        descriptor.AddValueChanged(target, OnChanged);
        try
        {
            await reset.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken
            );
        }
        finally
        {
            descriptor.RemoveValueChanged(target, OnChanged);
        }
    }

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static Task WithViewerAsync(Func<Window, DynamicScrollViewer, Task> test) =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var viewer = new DynamicScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Border { Width = 1200, Height = 900 },
                IsHitTestVisible = false,
            };
            var window = new Window
            {
                Content = viewer,
                Width = 320,
                Height = 200,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            try
            {
                window.Resources.MergedDictionaries.Add(new ThemesDictionary());
                window.Resources.MergedDictionaries.Add(new ControlsDictionary());
                window.Show();
                await IdleAsync();
                await test(window, viewer);
            }
            finally
            {
                window.Close();
            }
        });
}
