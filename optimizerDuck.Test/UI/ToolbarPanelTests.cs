using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using optimizerDuck.UI.Controls;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace optimizerDuck.Test.UI;

public class ToolbarPanelTests
{
    [Fact]
    public Task RightAlignedGroup_At125Percent_WrapsOnlyWhenAPixelIsMissing() =>
        RunInStaThreadAsync(() =>
        {
            var summary = new Border { Width = 256.8, Height = 36 };
            var action = new Border { Width = 186.4, Height = 32 };
            var group = new ToolbarPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { summary, action },
            };
            var bar = new ToolbarPanel { UseLayoutRounding = true, Children = { group } };
            VisualTreeHelper.SetRootDpi(bar, new DpiScale(1.25, 1.25));

            void Layout(double width)
            {
                bar.Measure(new Size(width, double.PositiveInfinity));
                bar.Arrange(new Rect(0, 0, width, bar.DesiredSize.Height));
                var bottom = action.TranslatePoint(new Point(0, action.ActualHeight), bar).Y;
                Assert.True(bottom <= bar.ActualHeight);
            }

            Layout(1064);
            Assert.Equal(36, bar.ActualHeight);
            Layout(442.4);
            Assert.True(action.TranslatePoint(default, bar).Y > summary.ActualHeight);
            Layout(443.2);
            Assert.Equal(36, bar.ActualHeight);
            return Task.CompletedTask;
        });

    [Fact]
    public Task RtlFilter_DisplaysTheSelectedLabelBeforeOpeningTheList() =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var styles = new ResourceDictionary
            {
                Source = new Uri(
                    "pack://application:,,,/optimizerDuck;component/UI/Styles/FluentDesign.xaml"
                ),
            };
            var safe = new ToolbarChoice { Icon = SymbolRegular.ShieldCheckmark24, Label = "آمن" };
            var filter = new ComboBox
            {
                FlowDirection = FlowDirection.RightToLeft,
                Items =
                {
                    new ToolbarChoice { Icon = SymbolRegular.Filter24, Label = "الكل" },
                    safe,
                },
                SelectedIndex = 0,
                ItemTemplate = Assert.IsType<DataTemplate>(styles["ToolbarChoiceTemplate"]),
            };
            filter.Resources.MergedDictionaries.Add(new ThemesDictionary());
            filter.Resources.MergedDictionaries.Add(new ControlsDictionary());
            filter.Measure(new Size(200, 36));
            filter.Arrange(new Rect(0, 0, 200, 36));

            async Task CheckLabelAsync(string expected)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                filter.UpdateLayout();
                var content = Assert.IsType<ContentPresenter>(
                    filter.Template.FindName("PART_ContentPresenter", filter)
                );
                var row = Assert.IsType<StackPanel>(VisualTreeHelper.GetChild(content, 0));
                var label = Assert.Single(row.Children.OfType<TextBlock>());
                Assert.Equal(expected, label.Text);
                Assert.True(label.ActualWidth > 0);
                Assert.Equal(safe.Icon, Assert.Single(row.Children.OfType<SymbolIcon>()).Symbol);
            }

            filter.SelectedIndex = 1;
            await CheckLabelAsync("آمن");
            safe.Label = "An toàn";
            await CheckLabelAsync("An toàn");
        });

    [Fact]
    public Task Arrange_WrappedFilter_KeepsItsContentWidth() =>
        RunInStaThreadAsync(() =>
        {
            var search = new TextBox
            {
                MinWidth = 160,
                MaxWidth = 240,
                Height = 32,
            };
            var filter = new ComboBox
            {
                Items = { "Name" },
                SelectedIndex = 0,
                MinWidth = 120,
            };
            var bar = new ToolbarPanel { Children = { search, filter } };
            bar.Measure(new Size(260, double.PositiveInfinity));
            bar.Arrange(new Rect(0, 0, 260, bar.DesiredSize.Height));

            Assert.True(filter.TranslatePoint(default, bar).Y > search.ActualHeight);
            Assert.Equal(filter.DesiredSize.Width, filter.ActualWidth);
            Assert.Equal(0, search.TranslatePoint(default, bar).X);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task LongFilters_WrapWithoutClippingSearchOrMovingWhileTyping(FlowDirection direction) =>
        RunInStaThreadAsync(() =>
        {
            var search = new TextBox
            {
                MinWidth = 160,
                MaxWidth = 240,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0),
            };
            var filter = new Border { Width = 310, Height = 32 };
            var toggle = new Border { Width = 280, Height = 40 };
            var bar = new ToolbarPanel
            {
                Children = { search, filter, toggle },
                FlowDirection = direction,
            };

            void Layout(double width)
            {
                bar.Measure(new Size(width, double.PositiveInfinity));
                bar.Arrange(new Rect(0, 0, width, bar.DesiredSize.Height));
            }

            Layout(1100);
            Assert.Equal(240, search.ActualWidth);
            Assert.Equal(248, filter.TranslatePoint(default, bar).X);

            Layout(570);
            Assert.Equal(240, search.ActualWidth);
            Assert.Equal(0, filter.TranslatePoint(default, bar).Y);
            Assert.True(toggle.TranslatePoint(default, bar).Y > search.ActualHeight);

            Layout(800);
            Assert.Equal(202, search.ActualWidth);
            Assert.Equal(0, toggle.TranslatePoint(default, bar).Y);
            search.Text = new string('W', 100);
            Layout(800);
            Assert.Equal(202, search.ActualWidth);
            Assert.Equal(0, toggle.TranslatePoint(default, bar).Y);

            toggle.Visibility = Visibility.Collapsed;
            Layout(570);
            Assert.Equal(32, bar.ActualHeight);
            Assert.Equal(240, search.ActualWidth);
            return Task.CompletedTask;
        });
}
