using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using optimizerDuck.UI.Behaviors;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class SmoothScrollBehaviorTests
{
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

    private static bool Wheel(UIElement element)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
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

    private static async Task FrameAsync()
    {
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRender(object? sender, EventArgs e) => frame.TrySetResult();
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
