using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using optimizerDuck.Domain.Execution;
using optimizerDuck.UI.Behaviors;
using optimizerDuck.UI.ViewModels.Dialogs;
using static optimizerDuck.Test.UI.StaThread;
using Motion = Wpf.Ui.Controls.Motion;
using PassiveScrollViewer = Wpf.Ui.Controls.PassiveScrollViewer;

namespace optimizerDuck.Test.UI.Dialogs;

public sealed class DialogListTests
{
    [Fact]
    public Task Result_AfterRecycling_KeepsExpandedDetailsOnTheirOwnStep() =>
        RunInStaThreadAsync(async () =>
        {
            var changes = Enumerable
                .Range(1, 40)
                .Select(i => new Change
                {
                    Index = i,
                    Name = i == 40 ? new string('N', 150) : "Test",
                    Error = i == 40 ? new string('E', 180) : null,
                    Detail =
                        i == 40
                            ? new RegistryKeyCreateDetail { Target = new string('T', 160) }
                            : null,
                    Description = i > 24 ? new string('A', 180) : $"Step {i}",
                    ErrorDetail = $"Error {i}",
                });
            var model = new OptimizationResultDialogViewModel(changes);
            var window = CreateWindow(model);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var (list, scroll) = CheckList(window);
                var width = list.ActualWidth;
                var first = Descendant<Expander>(list.ItemContainerGenerator.ContainerFromIndex(0));
                first.SetCurrentValue(Expander.IsExpandedProperty, true);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(model.FailedSteps[0].IsErrorDetailExpanded);

                scroll.ScrollToBottom();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
                var last = Descendant<Expander>(CheckLastRow(list, scroll));
                Assert.Equal(width, list.ActualWidth);
                Assert.Same(model.FailedSteps[39], last.DataContext);
                Assert.False(last.IsExpanded);

                var viewport = Descendant<ScrollContentPresenter>(scroll);
                var step = model.FailedSteps[39];
                foreach (var text in new[] { step.Name, step.Detail, step.Fields.First().Value })
                {
                    var label = Descendant<TextBlock>(list, block => block.Text == text);
                    AssertFits(label, viewport);
                }

                scroll.ScrollToTop();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var restored = Descendant<Expander>(
                    list.ItemContainerGenerator.ContainerFromIndex(0)
                );
                Assert.True(restored.IsExpanded);
                Assert.Equal("Error 1", Descendant<TextBox>(restored).Text);

                window.DataContext = new OptimizationResultDialogViewModel(changes);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var fresh = Descendant<Expander>(list.ItemContainerGenerator.ContainerFromIndex(0));
                Assert.False(fresh.IsExpanded);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Details_LongStepAndPath_WrapInsideTheRecord() =>
        RunInStaThreadAsync(async () =>
        {
            var step = new ChangeRecordStepViewModel(
                new Change
                {
                    Index = 1,
                    Name = new string('N', 130),
                    Description = "Step",
                    Detail = new RegistryKeyCreateDetail { Target = new string('T', 130) },
                }
            );
            var view = AppXaml.Load("UI/Dialogs/OptimizationDetailsDialog.xaml");
            var ns = view.Name.Namespace;
            var items = view.Descendants(ns + "ItemsControl")
                .Single(x => (string?)x.Attribute("ItemsSource") == "{Binding Steps}");
            var host = new XElement(
                ns + "Border",
                view.Attribute(XNamespace.Xmlns + "ui"),
                view.Attribute(XNamespace.Xmlns + "x")
            );
            AppXaml.AddResources(host);
            var resources = host.Descendants(ns + "ResourceDictionary").First();
            resources.Add(view.Elements(ns + "UserControl.Resources").Elements());
            host.Add(items);
            var list = (Border)XamlReader.Parse(host.ToString());
            list.DataContext = new { Steps = new[] { step }, HasRecord = true };
            await Dispatcher.Yield(DispatcherPriority.DataBind);
            list.Measure(new Size(420, double.PositiveInfinity));
            list.Arrange(new Rect(0, 0, 420, list.DesiredSize.Height));

            foreach (var text in new[] { step.Name, step.Fields.First().Value })
            {
                var label = Descendant<TextBlock>(list, block => block.Text == text);
                AssertFits(label, list);
                Assert.True(label.ActualHeight > label.FontSize * 2);
            }
        });

    private static void AssertFits(FrameworkElement element, FrameworkElement viewport)
    {
        var right = element.TranslatePoint(new Point(element.ActualWidth, 0), viewport).X;
        Assert.True(element.ActualWidth > 0);
        Assert.InRange(right, 0, viewport.ActualWidth + 1);
    }

    private static (ItemsControl List, PassiveScrollViewer Scroll) CheckList(Window window)
    {
        var list = Descendant<ItemsControl>(window);
        var scroll = Descendant<PassiveScrollViewer>(list);
        var panel = Descendant<VirtualizingStackPanel>(scroll);
        Assert.Same(scroll, ((IScrollInfo)panel).ScrollOwner);
        Assert.True(SmoothScrollBehavior.GetIsEnabled(scroll));
        Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(list));
        Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(list));
        Assert.Equal(40, list.Items.Count);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(39));
        Assert.True(scroll.ActualWidth > 0);
        return (list, scroll);
    }

    private static ContentPresenter CheckLastRow(ItemsControl list, PassiveScrollViewer scroll)
    {
        var last = Assert.IsType<ContentPresenter>(
            list.ItemContainerGenerator.ContainerFromIndex(39)
        );
        var viewport = Descendant<ScrollContentPresenter>(scroll);
        var bottom = last.TranslatePoint(new Point(0, last.ActualHeight), viewport).Y;
        Assert.InRange(Math.Abs(viewport.ActualHeight - bottom), 0, 1);
        Assert.InRange(Math.Abs(scroll.ScrollableHeight - scroll.VerticalOffset), 0, 1);
        return last;
    }

    private static Window CreateWindow(OptimizationResultDialogViewModel model)
    {
        var view = AppXaml.Load("UI/Dialogs/OptimizationResultDialog.xaml");
        view.Attributes().Where(a => !a.IsNamespaceDeclaration).Remove();
        view.Descendants()
            .Attributes("KeyDown")
            .Where(a => a.Value == "PreventRetryFromErrorDetail")
            .Remove();
        AppXaml.AddResources(view);
        var xaml = view.ToString(SaveOptions.OmitDuplicateNamespaces);
        foreach (var ns in new[] { "UI.ViewModels.Dialogs", "Common.Extensions" })
            xaml = xaml.Replace(
                $"clr-namespace:optimizerDuck.{ns}",
                $"clr-namespace:optimizerDuck.{ns};assembly=optimizerDuck"
            );
        var content = (UserControl)XamlReader.Parse(xaml);
        content.HorizontalAlignment = HorizontalAlignment.Left;
        var window = new Window
        {
            Content = content,
            DataContext = model,
            ShowActivated = false,
            ShowInTaskbar = false,
            Width = 900,
            Height = 600,
            Opacity = 0,
        };
        Motion.SetIsEnabled(window, false);
        return window;
    }

    private static T Descendant<T>(DependencyObject parent, Func<T, bool>? match = null)
        where T : DependencyObject
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(parent);
        while (pending.TryDequeue(out var node))
        {
            if (node is T target && (match is null || match(target)))
                return target;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                pending.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        throw new InvalidOperationException(typeof(T).Name);
    }
}
