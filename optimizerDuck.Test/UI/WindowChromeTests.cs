using System.Globalization;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using optimizerDuck.Services.Configuration;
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
    public Task CaptionButtons_AnnounceTheCurrentActionInTheSelectedLanguage() =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var originalCulture = Loc.CurrentCulture;
            var title = new TitleBar();
            var window = CreateWindow(LoadCaptionStyles());
            try
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("en-US"));
                var buttonType = typeof(TitleBarButton);
                var styles = window.Resources;
                var localizedStyle = Assert.IsType<Style>(styles[buttonType]);
                var controls = styles.MergedDictionaries.OfType<ControlsDictionary>().Single();
                Assert.Same(controls[buttonType], localizedStyle.BasedOn);
                window.Content = title;
                window.Show();
                await IdleAsync();

                AutomationPeer ButtonPeer(string part)
                {
                    var button = Assert.IsType<TitleBarButton>(
                        title.Template.FindName(part, title)
                    );
                    Assert.Same(localizedStyle, button.Style);
                    Assert.NotNull(button.Template);
                    var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                    Assert.NotNull(peer);
                    Assert.NotNull(peer.GetPattern(PatternInterface.Invoke));
                    return peer;
                }

                var minimize = ButtonPeer("PART_MinimizeButton");
                var maximize = ButtonPeer("PART_MaximizeButton");
                var close = ButtonPeer("PART_CloseButton");
                Assert.Equal("Minimize", minimize.GetName());
                Assert.Equal("Maximize", maximize.GetName());
                Assert.Equal("Close", close.GetName());

                window.WindowState = WindowState.Maximized;
                await IdleAsync();
                Assert.Equal("Restore", maximize.GetName());

                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("vi-VN"));
                await IdleAsync();
                Assert.Equal("Thu nhỏ", minimize.GetName());
                Assert.Equal("Khôi phục kích thước", maximize.GetName());
                Assert.Equal("Đóng", close.GetName());

                window.WindowState = WindowState.Normal;
                await IdleAsync();
                Assert.Equal("Phóng to", maximize.GetName());
            }
            finally
            {
                window.Close();
                Loc.Instance.ChangeCulture(originalCulture);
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

    private static ResourceDictionary LoadCaptionStyles()
    {
        // The implicit style needs its base in scope during parsing, before it shadows that key.
        var styles = AppXaml.Load("UI/Styles/FluentDesign.xaml");
        var ui = styles.GetNamespaceOfPrefix("ui");
        Assert.NotNull(ui);
        var caption = styles
            .Elements(styles.Name.Namespace + "Style")
            .Single(style => (string?)style.Attribute("TargetType") == "ui:TitleBarButton");
        styles.SetAttributeValue(
            XNamespace.Xmlns + "ext",
            "clr-namespace:optimizerDuck.Common.Extensions;assembly=optimizerDuck"
        );
        styles.ReplaceNodes(
            new XElement(
                styles.Name.Namespace + "ResourceDictionary.MergedDictionaries",
                new XElement(ui + "ThemesDictionary"),
                new XElement(ui + "ControlsDictionary")
            ),
            caption
        );
        return (ResourceDictionary)XamlReader.Parse(styles.ToString());
    }

    private static Window CreateWindow(ResourceDictionary? resources = null)
    {
        var window = new Window
        {
            Width = 500,
            Height = 220,
            Opacity = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        if (resources is not null)
            window.Resources = resources;
        else
        {
            window.Resources.MergedDictionaries.Add(new ThemesDictionary());
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());
        }
        return window;
    }

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
}
