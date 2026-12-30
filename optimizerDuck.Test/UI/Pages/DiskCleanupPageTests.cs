using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using optimizerDuck.Domain.Optimizations.Models.Cleanup;
using optimizerDuck.Services.Configuration;
using static optimizerDuck.Test.UI.StaThread;
using Ui = Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.Pages;

public sealed class DiskCleanupPageTests
{
    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task Resize_AtNarrowAndWideWidths_KeepsCleanupSeparateFromSelection(
        FlowDirection direction
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var item = CreateItem();
            var list = CreateList(item);
            list.FlowDirection = direction;

            foreach (var width in new[] { 936, 406, 936 })
            {
                await LayoutAsync(list, width);
                var check = Part<CheckBox>(list, "SelectItem");
                var clean = Part<Ui.SplitButton>(list, "CleanAction");
                var details = Part<StackPanel>(list, "Details");
                var size = Part<StackPanel>(list, "SizeSummary");

                Assert.Equal(item.Name, AutomationProperties.GetName(check));
                Assert.Equal(item.Description, AutomationProperties.GetHelpText(check));
                Assert.Contains(item.Name, AutomationProperties.GetName(clean));
                Assert.Same(item, clean.CommandParameter);

                Rect Bounds(FrameworkElement element) =>
                    element.TransformToAncestor(list).TransformBounds(new Rect(element.RenderSize));

                Assert.True(Bounds(check).Contains(Bounds(details)));
                Assert.False(Bounds(details).IntersectsWith(Bounds(clean)));
                Assert.False(Bounds(size).IntersectsWith(Bounds(clean)));
                Assert.True(Bounds(clean).Left >= 0 && Bounds(clean).Right <= width);
                Assert.True(Bounds(size).Left >= 0 && Bounds(size).Right <= width);
            }
        });

    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task Clean_InNarrowBusyRow_SecondClickDoesNotReachSelection(FlowDirection direction) =>
        RunInStaThreadAsync(async () =>
        {
            var item = CreateItem();
            var list = CreateList(item);
            list.FlowDirection = direction;
            var window = new Window
            {
                Width = 440,
                Height = 480,
                Content = list,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
            };

            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var clean = Part<Ui.SplitButton>(list, "CleanAction");
                var actions = Part<Grid>(list, "Actions");
                var press = clean.TranslatePoint(new Point(8, clean.ActualHeight / 2), list);
                item.IsCleaning = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(actions, list.InputHitTest(press));
                item.IsCleaning = false;
                item.IsScanning = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(actions, list.InputHitTest(press));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Refresh_SelectedItemIsNowEmpty_AllowsDeselectingAndReadingThePath() =>
        RunInStaThreadAsync(async () =>
        {
            var item = CreateItem();
            var list = CreateList(item);
            await LayoutAsync(list, 844);
            var check = Part<CheckBox>(list, "SelectItem");
            var clean = Part<Ui.SplitButton>(list, "CleanAction");
            Assert.True(check.IsChecked);
            Assert.Equal(Visibility.Visible, clean.Visibility);

            item.IsScanning = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(Visibility.Hidden, clean.Visibility);
            item.SizeBytes = 0;
            item.IsScanning = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(Visibility.Hidden, clean.Visibility);
            Assert.Equal(
                Loc.Instance["DiskCleanup.EmptySize"],
                Part<Ui.TextBlock>(list, "ItemSize").Text
            );
            Assert.True(check.IsEnabled);

            check.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(item.IsSelected);
            Assert.False(check.IsEnabled);
            Assert.Null(check.ToolTip);
            var path = Part<Ui.TextBlock>(list, "ItemPath");
            Assert.Equal(item.Path, path.ToolTip);
            Assert.True(path.IsEnabled);
            Assert.True(path.IsHitTestVisible);
            Assert.InRange(path.ActualWidth, 1, Part<StackPanel>(list, "Details").ActualWidth - 1);

            item.SizeBytes = 4096;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(check.IsEnabled);
            Assert.Equal(item.FormattedSize, Part<Ui.TextBlock>(list, "ItemSize").Text);
            Assert.Equal(Visibility.Visible, clean.Visibility);
        });

    [Fact]
    public Task ScanWarning_DistinguishesUnavailablePartialAndVerifiedEmpty() =>
        RunInStaThreadAsync(async () =>
        {
            var item = CreateItem();
            var list = CreateList(item);
            item.SetScanResult(0, 0, hasErrors: true);
            await LayoutAsync(list, 406);
            var warning = Part<Ui.TextBlock>(list, "ScanWarning");
            var summary = Part<StackPanel>(list, "SizeSummary");
            var size = Part<Ui.TextBlock>(list, "ItemSize");
            var clean = Part<Ui.SplitButton>(list, "CleanAction");
            Assert.Equal(Visibility.Visible, warning.Visibility);
            Assert.Equal(Loc.Instance["DiskCleanup.Scan.Unavailable"], warning.Text);
            Assert.Equal(Visibility.Hidden, summary.Visibility);
            Assert.Equal(Visibility.Hidden, clean.Visibility);

            item.SetScanResult(3, 1, hasErrors: true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(Loc.Instance["DiskCleanup.Scan.Partial"], warning.Text);
            Assert.Equal(Visibility.Visible, summary.Visibility);
            Assert.Equal(Visibility.Visible, clean.Visibility);
            Assert.Equal(item.FormattedSize, size.Text);

            item.SetScanResult(0, 1, hasErrors: true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(item.FormattedSize, size.Text);
            Assert.Equal(Visibility.Visible, Part<Ui.TextBlock>(list, "ItemFileCount").Visibility);

            item.SetScanResult(0, 0, hasErrors: false);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(Visibility.Collapsed, warning.Visibility);
            Assert.Equal(Visibility.Visible, summary.Visibility);
            Assert.Equal(Loc.Instance["DiskCleanup.EmptySize"], size.Text);
            Assert.Equal(Visibility.Hidden, clean.Visibility);
        });

    private static T Part<T>(ItemsControl list, string name)
    {
        var presenter = Assert.IsType<ContentPresenter>(
            list.ItemContainerGenerator.ContainerFromIndex(0)
        );
        return Assert.IsType<T>(list.ItemTemplate.FindName(name, presenter));
    }

    private static async Task LayoutAsync(ItemsControl list, double width)
    {
        list.Measure(new Size(width, 480));
        list.Arrange(new Rect(0, 0, width, 480));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        list.UpdateLayout();
    }

    private static CleanupItem CreateItem() =>
        new()
        {
            Id = "OldWindowsInstallation",
            NameKey = "DiskCleanup.Item.OldWindowsInstallation",
            DescriptionKey = "DiskCleanup.Item.OldWindowsInstallation.Description",
            Path = @"C:\Sample\Cleanup",
            IsCommand = true,
            Icon = Ui.SymbolRegular.Storage24,
            IsSelected = true,
            IsScanned = true,
            SizeBytes = 16384,
            FileCount = 17,
        };

    private static ItemsControl CreateList(CleanupItem item)
    {
        var page = AppXaml.Load("UI/Pages/DiskCleanupPage.xaml");
        var ns = page.Name.Namespace;
        var list = page.Descendants(ns + "ItemsControl").Single();
        foreach (var prefix in new[] { "x", "ui", "cleanup", "ext" })
        {
            var uri = page.GetNamespaceOfPrefix(prefix)!.NamespaceName;
            if (uri.StartsWith("clr-namespace:", StringComparison.Ordinal))
                uri += ";assembly=optimizerDuck";
            list.SetAttributeValue(XNamespace.Xmlns + prefix, uri);
        }
        list.SetAttributeValue("Name", "ThisPage");
        AppXaml.AddResources(list);
        var control = (ItemsControl)XamlReader.Parse(list.ToString());
        control.DataContext = new
        {
            ViewModel = new
            {
                CleanupItems = new[] { item },
                CleanItemCommand = new RelayCommand(() => Assert.Fail()),
                OpenFolderCommand = new RelayCommand(() => Assert.Fail()),
                RefreshItemCommand = new RelayCommand(() => Assert.Fail()),
            },
        };
        return control;
    }
}
