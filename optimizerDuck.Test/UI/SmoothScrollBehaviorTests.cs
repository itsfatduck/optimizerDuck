using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using optimizerDuck.UI.Behaviors;
using optimizerDuck.UI.Pages;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class SmoothScrollBehaviorTests
{
    private const double RowHeight = 60;

    [Theory]
    [InlineData(ScrollUnit.Item)]
    [InlineData(ScrollUnit.Pixel)]
    public Task Toggle_KeepsPanelOwnershipAndOnlyAnimatesPixels(ScrollUnit unit) =>
        WithWindowAsync(async window =>
        {
            var list = new ListBox { ItemsSource = Enumerable.Range(0, 200) };
            VirtualizingPanel.SetScrollUnit(list, unit);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            window.Content = list;
            await IdleAsync();
            var first = list.ItemContainerGenerator.ContainerFromIndex(0);
            var panel = Assert.IsType<VirtualizingStackPanel>(VisualTreeHelper.GetParent(first));
            var viewer = Assert.IsType<ScrollViewer>(panel.ScrollOwner);
            var source = new Border { Tag = true };
            viewer.SetBinding(
                ScrollViewer.CanContentScrollProperty,
                new Binding(nameof(Border.Tag)) { Source = source }
            );
            SmoothScrollBehavior.SetIsEnabled(viewer, true);

            foreach (var enabled in new[] { false, true, false, true })
            {
                SmoothScrollBehavior.GlobalEnabled = enabled;
                await IdleAsync();
                Assert.True(viewer.CanContentScroll);
                Assert.True(
                    BindingOperations.IsDataBound(viewer, ScrollViewer.CanContentScrollProperty)
                );
                Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1));
                Assert.Equal(enabled && unit == ScrollUnit.Pixel, Wheel(viewer));
            }

            source.Tag = false;
            await IdleAsync();
            SmoothScrollBehavior.SetIsEnabled(viewer, false);
            Assert.False(viewer.CanContentScroll);
            Assert.True(
                BindingOperations.IsDataBound(viewer, ScrollViewer.CanContentScrollProperty)
            );
        });

    [Fact]
    public Task ScheduledTasks_ScrollingBackDoesNotRecycleTheSameRowRepeatedly() =>
        WithWindowAsync(async window =>
        {
            var list = new ListBox
            {
                ItemsSource = Enumerable
                    .Range(0, 100)
                    .Select(i => new { Id = i, Height = 70d + i % 3 * 20 }),
                ItemContainerStyle = new Style(typeof(ListBoxItem))
                {
                    Setters =
                    {
                        new Setter(FrameworkElement.HeightProperty, new Binding("Height")),
                    },
                },
            };
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            VirtualizingPanel.SetCacheLengthUnit(list, VirtualizationCacheLengthUnit.Page);
            VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(1));
            VirtualizingStackPanel.AddCleanUpVirtualizedItemHandler(
                list,
                ScheduledTasksPage.KeepCacheEdgeRow
            );
            window.Content = list;
            await IdleAsync();

            var generator = list.ItemContainerGenerator;
            var first = generator.ContainerFromIndex(0);
            var panel = Assert.IsType<VirtualizingStackPanel>(VisualTreeHelper.GetParent(first));
            var viewer = Assert.IsType<ScrollViewer>(panel.ScrollOwner);

            // Measure the prefix first so WPF need not correct an estimated jump mid-test.
            for (var offset = 100; offset <= 1800; offset += 100)
            {
                viewer.ScrollToVerticalOffset(offset);
                await IdleAsync();
            }

            var released = new List<object>();
            VirtualizingStackPanel.AddCleanUpVirtualizedItemHandler(list, (_, e) =>
            {
                if (!e.Cancel)
                    released.Add(e.Value);
            });
            for (var offset = 1780; offset >= 900; offset -= 20)
            {
                viewer.ScrollToVerticalOffset(offset);
                await IdleAsync();
                Assert.Equal(offset, viewer.VerticalOffset, 1d);
            }

            Assert.NotEmpty(released);
            Assert.Distinct(released);
            Assert.Null(generator.ContainerFromIndex(0));
            Assert.Null(generator.ContainerFromIndex(list.Items.Count - 1));
        });

    [Fact]
    public Task Wheel_NestedViewerOwnsInputAndStopsWhenDisabledOrUnloaded() =>
        WithWindowAsync(async window =>
        {
            var child = new Border { Height = 1800 };
            var inner = new ScrollViewer { Height = 120, Content = child };
            var outer = new ScrollViewer
            {
                Content = new StackPanel { Height = 800, Children = { inner } },
            };
            SmoothScrollBehavior.SetIsEnabled(outer, true);
            SmoothScrollBehavior.SetIsEnabled(inner, true);
            window.Content = outer;
            await IdleAsync();

            Assert.True(Wheel(child));
            SmoothScrollBehavior.GlobalEnabled = false;
            await FrameAsync();
            await IdleAsync();
            Assert.Equal(0, inner.VerticalOffset);
            Assert.Equal(0, outer.VerticalOffset);

            SmoothScrollBehavior.GlobalEnabled = true;
            Assert.True(Wheel(child));
            window.Content = null;
            await IdleAsync();
            window.Content = outer;
            await IdleAsync();
            Assert.True(Wheel(child));
            await WaitForOffsetAsync(inner, 48);
            Assert.Equal(0, outer.VerticalOffset);
            child.Height = 40;
            await IdleAsync();
            Assert.True(Wheel(child));
            await WaitForOffsetAsync(outer, 48);
        });

    [Theory]
    [InlineData(1, -480)]
    [InlineData(4, -120)]
    [InlineData(16, -30)]
    public Task Wheel_DifferentMessageSizes_AcceleratesByDistance(int count, int delta) =>
        WithWindowAsync(async window =>
        {
            var viewer = new ScrollViewer { Content = new Border { Height = 1800 } };
            SmoothScrollBehavior.SetIsEnabled(viewer, true);
            SmoothScrollBehavior.SetMultiplier(viewer, 1.3);
            window.Content = viewer;
            await IdleAsync();

            for (var i = 0; i < count; i++)
                Assert.True(Wheel(viewer, delta));

            await WaitForOffsetAsync(viewer, 206.4);
        });

    [Fact]
    public Task Wheel_AfterDirectionChange_FirstNotchHasNormalSpeed() =>
        WithWindowAsync(async window =>
        {
            var viewer = new ScrollViewer { Content = new Border { Height = 1800 } };
            SmoothScrollBehavior.SetIsEnabled(viewer, true);
            SmoothScrollBehavior.SetMultiplier(viewer, 1.3);
            window.Content = viewer;
            await IdleAsync();
            viewer.ScrollToVerticalOffset(240);
            await IdleAsync();

            for (var i = 0; i < 3; i++)
                Assert.True(Wheel(viewer));
            Assert.True(Wheel(viewer, 120));

            await WaitForOffsetAsync(viewer, 192);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Wheel_AfterReversingAtAnEdge_HandsTheNextNotchToTheParent(bool bottom) =>
        WithWindowAsync(async window =>
        {
            var child = new Border { Height = 900 };
            var inner = new Wpf.Ui.Controls.PassiveScrollViewer
            {
                Height = 120,
                Margin = new Thickness(0, 300, 0, 0),
                Content = child,
            };
            var outer = new ScrollViewer
            {
                Content = new StackPanel { Height = 900, Children = { inner } },
            };
            SmoothScrollBehavior.SetIsEnabled(inner, true);
            window.Content = outer;
            await IdleAsync();
            outer.ScrollToVerticalOffset(240);
            if (bottom)
                inner.ScrollToBottom();
            await IdleAsync();

            var outward = bottom ? -120 : 120;
            var start = outer.VerticalOffset;
            Assert.True(Wheel(child, -outward));
            Assert.True(Wheel(child, outward));
            Assert.False(Wheel(child, outward));
            child.RaiseEvent(
                new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, outward)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                }
            );
            await IdleAsync();

            Assert.Equal(bottom ? inner.ScrollableHeight : 0, inner.VerticalOffset);
            Assert.True(bottom ? outer.VerticalOffset > start : outer.VerticalOffset < start);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Wheel_AtVirtualEnd_FollowsMeasuredRowHeights(bool continueScrolling) =>
        WithWindowAsync(async window =>
        {
            var (list, viewer) = await ShowRowsAsync(window);
            var limit = viewer.ScrollableHeight;
            Assert.True(Wheel(viewer, -1200));

            var first = Assert.IsType<ListBoxItem>(
                list.ItemContainerGenerator.ContainerFromIndex(0)
            );
            first.Height += RowHeight;
            window.UpdateLayout();
            Assert.True(viewer.ScrollableHeight > limit);
            if (continueScrolling)
                Assert.True(Wheel(viewer));

            // The first extent is an estimate until the panel measures the last row.
            await WaitForOffsetAsync(viewer, limit + RowHeight);
            await IdleAsync();
            Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset, 0.5);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Wheel_ItemsChangeDuringScroll_KeepsOriginalEnd(bool replace) =>
        WithWindowAsync(async window =>
        {
            var (list, viewer) = await ShowRowsAsync(window);
            var limit = viewer.ScrollableHeight;
            Assert.True(Wheel(viewer, -1200));

            if (replace)
                list.Items[0] = new Size(0, RowHeight * 2);
            else
                list.Items.Add(new Size(6, RowHeight));
            window.UpdateLayout();
            Assert.True(viewer.ScrollableHeight > limit);
            await WaitForOffsetAsync(viewer, limit);
            await IdleAsync();
            Assert.Equal(RowHeight, viewer.ScrollableHeight - viewer.VerticalOffset, 0.5);
        });

    [Theory]
    [InlineData(7, false, 1.0)]
    [InlineData(6, true, 1.0)]
    [InlineData(6, true, 0.0001)]
    [InlineData(7, true, 0.0001)]
    [InlineData(5, true, 0.0001)]
    public Task Wheel_BeforeLayout_RespectsNewItemsOrOffset(
        int rowCount,
        bool scrollToTop,
        double smoothing
    ) =>
        WithWindowAsync(async window =>
        {
            var (list, viewer) = await ShowRowsAsync(window);
            var limit = viewer.ScrollableHeight;
            viewer.ScrollToVerticalOffset(limit - 1);
            await IdleAsync();
            SmoothScrollBehavior.SetSmoothing(viewer, smoothing);

            Assert.True(Wheel(viewer));
            await ChangeBeforeLayoutAsync(() =>
            {
                if (rowCount > list.Items.Count)
                    list.Items.Add(new Size(6, RowHeight));
                else if (rowCount < list.Items.Count)
                    list.Items.RemoveAt(list.Items.Count - 1);

                if (scrollToTop)
                    viewer.ScrollToVerticalOffset(0);
            });
            Assert.Equal(rowCount, list.Items.Count);
            Assert.Equal(scrollToTop ? 0 : limit, viewer.VerticalOffset, 0.5);
        });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public Task Wheel_FilterFromMiddle_RespectsJumpToTop(bool replace, bool wheelFirst) =>
        WithWindowAsync(async window =>
        {
            var (list, viewer) = await ShowRowsAsync(window);
            viewer.ScrollToVerticalOffset(40);
            await IdleAsync();
            SmoothScrollBehavior.SetSmoothing(viewer, 0.0001);

            if (wheelFirst)
                Assert.True(Wheel(viewer));
            var layout = ChangeBeforeLayoutAsync(() =>
            {
                if (replace)
                    list.Items[0] = new Size(0, 10);
                else
                    list.Items.RemoveAt(list.Items.Count - 1);

                viewer.ScrollToVerticalOffset(0);
            });
            if (!wheelFirst)
                Assert.True(Wheel(viewer));
            await layout;

            Assert.True(viewer.ScrollableHeight > 0);
            Assert.Equal(0, viewer.VerticalOffset, 0.5);
        });

    [Fact]
    public Task Wheel_AfterReturningToTop_DoesNotInheritThePreviousEnd() =>
        WithWindowAsync(async window =>
        {
            var (_, viewer) = await ShowRowsAsync(window);
            SmoothScrollBehavior.SetSmoothing(viewer, 1);
            viewer.ScrollToVerticalOffset(viewer.ScrollableHeight - 1);
            await IdleAsync();

            var accepted = false;
            void OnScrollChanged(object sender, ScrollChangedEventArgs e)
            {
                if (viewer.VerticalOffset != 0)
                    return;

                viewer.ScrollChanged -= OnScrollChanged;
                accepted = Wheel(viewer);
            }

            viewer.ScrollChanged += OnScrollChanged;
            try
            {
                Assert.True(Wheel(viewer));
                await FrameAsync(() => viewer.ScrollToVerticalOffset(0));
                await WaitForOffsetAsync(viewer, 48);
                Assert.True(accepted);
            }
            finally
            {
                viewer.ScrollChanged -= OnScrollChanged;
            }
        });

    [Fact]
    public Task Wheel_ViewportShrinks_KeepsOriginalEnd() =>
        WithWindowAsync(async window =>
        {
            var (list, viewer) = await ShowRowsAsync(window);
            var limit = viewer.ScrollableHeight;
            var height = viewer.ViewportHeight;
            Assert.True(Wheel(viewer, -1200));

            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Visible);
            window.UpdateLayout();
            Assert.True(viewer.ViewportHeight < height);
            await WaitForOffsetAsync(viewer, limit);
            await IdleAsync();
            Assert.Equal(limit, viewer.VerticalOffset, 0.5);
        });

    private static async Task<(ListBox List, ScrollViewer Viewer)> ShowRowsAsync(Window window)
    {
        var list = new ListBox
        {
            ItemContainerStyle = new Style(typeof(ListBoxItem))
            {
                Setters =
                {
                    new Setter(FrameworkElement.HeightProperty, new Binding(nameof(Size.Height))),
                },
            },
        };
        for (var i = 0; i < 6; i++)
            list.Items.Add(new Size(i, RowHeight));
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        window.Content = list;
        await IdleAsync();

        var first = list.ItemContainerGenerator.ContainerFromIndex(0);
        var panel = Assert.IsType<VirtualizingStackPanel>(VisualTreeHelper.GetParent(first));
        var viewer = Assert.IsType<ScrollViewer>(panel.ScrollOwner);
        SmoothScrollBehavior.SetIsEnabled(viewer, true);
        return (list, viewer);
    }

    [Fact]
    public Task ShrinkAndDetach_ReleaseOnlyTheAffectedAnimation() =>
        WithWindowAsync(async window =>
        {
            var content = new Border { Height = 1000 };
            var first = new ScrollViewer { Height = 100, Content = content };
            var second = new ScrollViewer
            {
                Height = 100,
                Content = new Border { Height = 1000 },
            };
            window.Content = new StackPanel { Children = { first, second } };
            SmoothScrollBehavior.SetIsEnabled(first, true);
            SmoothScrollBehavior.SetIsEnabled(second, true);
            await IdleAsync();

            Assert.True(Wheel(first));
            Assert.True(Wheel(second));
            content.Height = 40;
            await WaitForOffsetAsync(second, 48);
            Assert.Equal(0, first.ScrollableHeight);
            Assert.False(Wheel(first));
            content.Height = 1000;
            await IdleAsync();
            await FrameAsync();
            await IdleAsync();
            Assert.Equal(0, first.VerticalOffset);

            Assert.True(Wheel(first));
            Assert.True(Wheel(second));
            SmoothScrollBehavior.SetIsEnabled(first, false);
            await WaitForOffsetAsync(second, 96);
            Assert.Equal(0, first.VerticalOffset);
        });

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetKeyboardState(byte[] state);

    private static bool Wheel(UIElement element, int delta = -120)
    {
        // A routed wheel event reads Shift from the test's own STA input queue.
        Assert.True(SetKeyboardState(new byte[256]));
        Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
        };
        element.RaiseEvent(args);
        return args.Handled;
    }

    private static Task WithWindowAsync(Func<Window, Task> test) =>
        RunInStaThreadAsync(async () =>
        {
            var enabled = SmoothScrollBehavior.GlobalEnabled;
            var window = new Window
            {
                Width = 360,
                Height = 280,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            try
            {
                SmoothScrollBehavior.GlobalEnabled = true;
                window.Show();
                await test(window);
            }
            finally
            {
                SmoothScrollBehavior.GlobalEnabled = false;
                window.Close();
                SmoothScrollBehavior.GlobalEnabled = enabled;
            }
        });

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static async Task ChangeBeforeLayoutAsync(Action change)
    {
        await FrameAsync(change);
        await IdleAsync();
        await FrameAsync();
        await IdleAsync();
    }

    private static async Task FrameAsync(Action? beforeLayout = null)
    {
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRender(object? sender, EventArgs e)
        {
            if (frame.TrySetResult())
                beforeLayout?.Invoke();
        }
        CompositionTarget.Rendering += OnRender;
        try
        {
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            CompositionTarget.Rendering -= OnRender;
        }
    }

    private static async Task WaitForOffsetAsync(ScrollViewer viewer, double expected)
    {
        var timeout = Environment.TickCount64 + 5000;
        while (
            Math.Abs(viewer.VerticalOffset - expected) > 0.5 && Environment.TickCount64 < timeout
        )
            await FrameAsync();
        Assert.Equal(expected, viewer.VerticalOffset, 0.5);
    }
}
