using System.IO.Packaging;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.UI.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class ScheduledTaskRowsTests
{
    [Fact]
    public Task RefreshedStateUpdatesTheVisibleLabel() =>
        RunInStaThreadAsync(() =>
        {
            var task = CreateTask(0);
            var label = new TextBlock { DataContext = task };
            label.SetBinding(TextBlock.TextProperty, new Binding(nameof(task.StateDisplay)));
            Assert.Equal(task.StateDisplay, label.Text);

            task.State = "Running";
            task.NotifyStateChanged();
            Assert.Equal(task.StateDisplay, label.Text);
            return Task.CompletedTask;
        });

    [Fact]
    public Task PreparedRowsBindOnDemandAndDropUnusedTemplatesAfterLayout() =>
        RunInStaThreadAsync(async () =>
        {
            var tasks = new RangeObservableCollection<ScheduledTaskModel>();
            var window = CreateWindow(tasks);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var list = Assert.IsType<ScheduledTaskList>(window.Content);
                var first = list.PrepareRow();
                var spare = list.PrepareRow();
                var toggle = Assert.IsType<CheckBox>(list.ItemTemplate.FindName("Toggle", first));
                Assert.Null(toggle.CommandParameter);

                var original = CreateTask(0);
                tasks.ReplaceAll([original]);
                list.UsePreparedRows(new Queue<ContentPresenter>([first, spare]));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var generator = list.ItemContainerGenerator;
                Assert.Same(first, generator.ContainerFromIndex(0));
                Assert.Same(original, toggle.CommandParameter);
                Assert.True(toggle.IsChecked);
                Assert.True(original.IsEnabled);

                var next = CreateTask(1);
                tasks.ReplaceAll([next, .. Enumerable.Range(2, 174).Select(CreateTask)]);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var row = Assert.IsType<ContentPresenter>(generator.ContainerFromIndex(0));
                Assert.NotSame(spare, row);
                var current = Assert.IsType<CheckBox>(list.ItemTemplate.FindName("Toggle", row));
                Assert.Same(next, current.CommandParameter);
                Assert.False(current.IsChecked);
                Assert.False(next.IsEnabled);
                Assert.True(original.IsEnabled);
                Assert.Null(generator.ContainerFromIndex(174));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task ActionNameFollowsTheCurrentRowAndLanguage() =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var styles = new ResourceDictionary
            {
                Source = new Uri(
                    "pack://application:,,,/optimizerDuck;component/UI/Styles/FluentDesign.xaml"
                ),
            };
            var button = new Wpf.Ui.Controls.Button
            {
                ToolTip = "View details",
                DataContext = new { Name = "First" },
            };
            button.SetBinding(
                AutomationProperties.NameProperty,
                Assert.IsType<MultiBinding>(styles["ItemActionName"])
            );
            var peer = UIElementAutomationPeer.CreatePeerForElement(button);
            Assert.Equal("View details, First", peer.GetName());

            button.DataContext = new { Name = "Second" };
            button.ToolTip = "Xem chi tiết";
            Assert.Equal("Xem chi tiết, Second", peer.GetName());
            return Task.CompletedTask;
        });

    [Fact]
    public Task QueuedAutomationClickKeepsItsOriginalTargetAcrossReset() =>
        RunInStaThreadAsync(async () =>
        {
            var original = CreateTask(1);
            var tasks = new RangeObservableCollection<ScheduledTaskModel> { original };
            var window = CreateWindow(tasks);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var list = Assert.IsType<ScheduledTaskList>(window.Content);
                var row = Assert.IsType<ContentPresenter>(
                    list.ItemContainerGenerator.ContainerFromIndex(0)
                );
                var button = Assert.IsType<Button>(list.ItemTemplate.FindName("Action", row));
                var targets = new List<object>();
                button.Click += (_, _) => targets.Add(button.CommandParameter);
                var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(
                    peer.GetPattern(PatternInterface.Invoke)
                );

                invoke.Invoke();
                Assert.Empty(targets);
                var replacement = list.PrepareRow();
                tasks.ReplaceAll([CreateTask(2)]);
                list.UsePreparedRows(new Queue<ContentPresenter>([replacement]));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                Assert.Same(replacement, list.ItemContainerGenerator.ContainerFromIndex(0));
                Assert.Same(original, Assert.Single(targets));
            }
            finally
            {
                window.Close();
            }
        });

    private static Window CreateWindow(RangeObservableCollection<ScheduledTaskModel> tasks)
    {
        var list = new ScheduledTaskList
        {
            ItemsSource = tasks,
            Template = (ControlTemplate)
                XamlReader.Parse(
                    """
                    <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                     TargetType="ItemsControl">
                        <ScrollViewer CanContentScroll="True" HorizontalScrollBarVisibility="Disabled">
                            <ItemsPresenter Name="RowsHost" />
                        </ScrollViewer>
                    </ControlTemplate>
                    """
                ),
            ItemsPanel = (ItemsPanelTemplate)
                XamlReader.Parse(
                    """
                    <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                        <VirtualizingStackPanel />
                    </ItemsPanelTemplate>
                    """
                ),
            ItemTemplate = (DataTemplate)
                XamlReader.Parse(
                    """
                    <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                        <StackPanel Height="50">
                            <CheckBox Name="Toggle" Content="{Binding Name}"
                                      IsChecked="{Binding IsEnabled, Mode=TwoWay}" CommandParameter="{Binding}" />
                            <Button Name="Action" Content="Details" CommandParameter="{Binding}" />
                        </StackPanel>
                    </DataTemplate>
                    """
                ),
        };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        return new Window
        {
            Width = 300,
            Height = 220,
            Content = list,
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0,
        };
    }

    private static ScheduledTaskModel CreateTask(int id) =>
        new()
        {
            Name = $"Task {id}",
            Path = @"\",
            FullPath = $@"\Task {id}",
            State = "Ready",
            IsEnabled = id % 2 == 0,
        };
}
