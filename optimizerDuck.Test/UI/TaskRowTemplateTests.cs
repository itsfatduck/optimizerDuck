using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.Controls;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace optimizerDuck.Test.UI;

public sealed class TaskRowTemplateTests
{
    [Fact]
    public Task TaskToggle_OnlyShowsAnOnOrOffStateForAVerifiedRow() =>
        RunInStaThreadAsync(async () =>
        {
            var resources = LoadTaskToggleStyles();
            var row = new StartupTask
            {
                TaskName = "Fixture",
                TaskPath = @"\",
                IsEnabled = true,
            };
            var toggle = new ToggleSwitch
            {
                Resources = resources,
                Style = Assert.IsType<Style>(resources["TaskToggleStyle"]),
                DataContext = row,
            };
            await LayoutAsync(toggle);
            Assert.True(toggle.IsChecked);

            row.IsStateKnown = false;
            await LayoutAsync(toggle);
            Assert.Null(toggle.IsChecked);
            var label = Assert.IsType<TextBlock>(VisualTreeHelper.GetChild(toggle, 0));
            Assert.Equal(Loc.Instance["Common.Unknown"], label.Text);

            toggle.DataContext = new StartupTask { TaskName = "Other", TaskPath = @"\" };
            await LayoutAsync(toggle);
            Assert.False(toggle.IsChecked);

            var app = new StartupApp
            {
                Name = "Fixture",
                Location = StartupAppLocation.RegistryHKCURun,
                PathOrKey = string.Empty,
                IsStateKnown = false,
            };
            toggle.IsBusy = false;
            toggle.DataContext = app;
            await LayoutAsync(toggle);
            Assert.Null(toggle.IsChecked);
            Assert.Equal(
                Loc.Instance["Common.Unknown"],
                Assert.IsType<TextBlock>(VisualTreeHelper.GetChild(toggle, 0)).Text
            );
            app.IsStateKnown = true;
            await LayoutAsync(toggle);
            Assert.False(toggle.IsChecked);
        });

    [Fact]
    public Task ToggleReservesSpaceForBothLabelsAfterLanguageChanges() =>
        RunInStaThreadAsync(async () =>
        {
            var resources = LoadStyles();
            var toggle = new ToggleSwitch
            {
                Style = Assert.IsType<Style>(resources["DefaultUiToggleSwitchStyle"]),
                Resources = resources,
                ContentTemplate = Assert.IsType<DataTemplate>(
                    resources["ToggleStateLabelTemplate"]
                ),
                OffContent = "Desligado",
                OnContent = "Ligado",
            };

            async Task<double> ReadAsync(bool value, string expected)
            {
                toggle.IsChecked = value;
                await LayoutAsync(toggle);
                var content = Assert.IsType<ContentPresenter>(
                    toggle.Template.FindName("ContentPresenter", toggle)
                );
                var grid = Assert.IsType<Grid>(VisualTreeHelper.GetChild(content, 0));
                var label = Assert.Single(grid.Children.OfType<TextBlock>(), text =>
                    text.Visibility == Visibility.Visible
                );
                Assert.Equal(expected, label.Text);
                return toggle.DesiredSize.Width;
            }

            var width = await ReadAsync(false, "Desligado");
            Assert.Equal(width, await ReadAsync(true, "Ligado"));
            toggle.OffContent = "Tắt";
            toggle.OnContent = "Bật";
            var updated = await ReadAsync(false, "Tắt");
            Assert.True(updated < width);
            Assert.Equal(updated, await ReadAsync(true, "Bật"));
        });

    [Fact]
    public Task TaskBadgeRestoresTheUnderlyingStatusWhenOverridesAreRemoved() =>
        RunInStaThreadAsync(async () =>
        {
            var resources = LoadStyles();
            var badge = new TaskStateBadge
            {
                Resources = resources,
                State = "Ready",
                IsReady = true,
            };

            async Task CheckAsync(SymbolRegular expected)
            {
                await LayoutAsync(badge);
                var icon = Assert.IsType<SymbolIcon>(badge.Template.FindName("StateIcon", badge));
                Assert.Equal(expected, icon.Symbol);
            }

            await CheckAsync(SymbolRegular.CheckmarkCircle24);
            badge.IsRunning = true;
            await CheckAsync(SymbolRegular.Play24);
            badge.IsEnabledState = true;
            await CheckAsync(SymbolRegular.CheckmarkCircle24);
            badge.IsDisabledState = true;
            await CheckAsync(SymbolRegular.Dismiss24);
            badge.IsDisabledState = false;
            badge.IsEnabledState = false;
            await CheckAsync(SymbolRegular.Dismiss24);
            badge.IsEnabledState = null;
            await CheckAsync(SymbolRegular.Play24);
            badge.IsRunning = false;
            badge.IsReady = false;
            await CheckAsync(SymbolRegular.Circle24);
        });

    private static ResourceDictionary LoadTaskToggleStyles()
    {
        var styles = AppXaml.Load("UI/Styles/FluentDesign.xaml");
        var key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        styles
            .Elements()
            .Where(element =>
                (string?)element.Attribute(key) != "ControlGap"
                && (string?)element.Attribute("TargetType") != "ui:ToggleSwitch"
            )
            .Remove();
        styles.SetAttributeValue(
            XNamespace.Xmlns + "ext",
            "clr-namespace:optimizerDuck.Common.Extensions;assembly=optimizerDuck"
        );
        XNamespace ui = "http://schemas.lepo.co/wpfui/2022/xaml";
        styles.AddFirst(
            new XElement(
                styles.Name.Namespace + "ResourceDictionary.MergedDictionaries",
                new XElement(ui + "ThemesDictionary"),
                new XElement(ui + "ControlsDictionary")
            )
        );
        return (ResourceDictionary)XamlReader.Parse(styles.ToString());
    }

    private static ResourceDictionary LoadStyles()
    {
        _ = Application.Current;
        _ = PackUriHelper.UriSchemePack;
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new ThemesDictionary());
        resources.MergedDictionaries.Add(new ControlsDictionary());
        resources.MergedDictionaries.Add(
            new ResourceDictionary
            {
                Source = new Uri(
                    "pack://application:,,,/optimizerDuck;component/UI/Styles/FluentDesign.xaml"
                ),
            }
        );
        return resources;
    }

    private static async Task LayoutAsync(FrameworkElement element)
    {
        element.Measure(new Size(320, 60));
        element.Arrange(new Rect(element.DesiredSize));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
    }
}
