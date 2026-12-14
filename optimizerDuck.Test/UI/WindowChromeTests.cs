using System.IO.Packaging;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class WindowChromeTests
{
    [Fact]
    public Task Chrome_ReattachesToTheCurrentWindowAndUpdatesMaximizedPadding() =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var title = new TitleBar();
            var border = new ClientAreaBorder { Child = title };
            var first = CreateWindow();
            var second = CreateWindow();
            try
            {
                first.Content = border;
                first.Show();
                second.Show();
                await IdleAsync();
                Assert.True(title.IsLoaded);
                Assert.False(title.IsMaximized);
                Assert.Equal(default, border.Padding);

                first.Content = null;
                await IdleAsync();
                Assert.False(title.IsLoaded);
                first.WindowState = WindowState.Maximized;
                await IdleAsync();
                Assert.False(title.IsMaximized);

                second.Content = border;
                await IdleAsync();
                second.WindowState = WindowState.Maximized;
                await IdleAsync();
                Assert.True(title.IsMaximized);
                Assert.True(double.IsFinite(border.Padding.Left) && border.Padding.Left > 0);
                Assert.Equal(border.WindowChromeNonClientFrameThickness, border.Padding);
                second.WindowState = WindowState.Normal;
                await IdleAsync();
                Assert.False(title.IsMaximized);
                Assert.Equal(default, border.Padding);
            }
            finally
            {
                second.Close();
                first.Close();
            }
        });

    [Fact]
    public Task ClientAreaBorder_UsesWholeDevicePixelsAtEachMonitorScale() =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var border = new ClientAreaBorder();
            foreach (var dpi in new[] { 96, 110, 120, 144, 192, 96 })
            {
                var scale = dpi / 96d;
                VisualTreeHelper.SetRootDpi(border, new DpiScale(scale, scale));
                var padding = border.PaddedBorderThickness;
                var frame = border.WindowChromeNonClientFrameThickness;
                Assert.Equal(Math.Round(padding.Left * scale), padding.Left * scale, 8);
                Assert.Equal(Math.Round(frame.Left * scale), frame.Left * scale, 8);
                Assert.Equal(Math.Round(frame.Top * scale), frame.Top * scale, 8);
            }
            return Task.CompletedTask;
        });

    private static Window CreateWindow()
    {
        var window = new Window
        {
            Width = 500,
            Height = 220,
            Opacity = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Resources.MergedDictionaries.Add(new ThemesDictionary());
        window.Resources.MergedDictionaries.Add(new ControlsDictionary());
        return window;
    }

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
}
