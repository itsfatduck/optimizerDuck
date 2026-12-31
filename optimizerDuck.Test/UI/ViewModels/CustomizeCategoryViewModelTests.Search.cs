using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Pages;
using Ui = Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed partial class CustomizeCategoryViewModelTests
{
    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task Search_NoMatchesDuringLoad_ShowsFeedbackAfterLoadAndKeepsFocus(
        FlowDirection direction
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var setting = new TestSetting { FailRead = true, ToggleState = true };
            var vm = CreateViewModel(service, watcher, [setting]);
            var panel = LoadSearch(vm);
            panel.FlowDirection = direction;
            var search = Assert.Single(panel.Children.OfType<Ui.TextBox>());
            var notice = Assert.Single(panel.Children.OfType<Ui.TextBlock>());
            FocusManager.SetIsFocusScope(panel, true);
            FocusManager.SetFocusedElement(panel, search);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                search.SetCurrentValue(TextBox.TextProperty, "zz-no-match-zz");
                search.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                Assert.Equal("zz-no-match-zz", vm.SearchText);
                Assert.Equal(Visibility.Collapsed, notice.Visibility);

                await vm.OnNavigatedToAsync();
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Empty(vm.Sections);
                Assert.Equal(Visibility.Visible, notice.Visibility);
                Assert.True(Loc.Instance.TryGet("Common.Search.NoResults", out var message));
                Assert.Equal(message, notice.Text);
                Assert.Equal(TextWrapping.Wrap, notice.TextWrapping);
                Assert.Equal(direction, notice.FlowDirection);
                Assert.True(search.IsFocused);

                vm.SearchText = setting.Name;
                using var row = Assert.Single(Assert.Single(vm.Sections).Features);
                Assert.False(row.HasLoaded);
                Assert.Equal(Visibility.Collapsed, notice.Visibility);

                vm.SearchText = "zz-no-match-zz";
                await vm.OnNavigatedFromAsync();
                setting.FailRead = false;
                await vm.OnNavigatedToAsync();
                Assert.Equal(Visibility.Visible, notice.Visibility);

                search.SetCurrentValue(TextBox.TextProperty, "zz");
                search.TemplateButtonCommand.Execute(null);
                search.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Empty(vm.SearchText);
                Assert.Equal(Visibility.Collapsed, notice.Visibility);
                Assert.Same(row, Assert.Single(Assert.Single(vm.Sections).Features));
                Assert.True(row.IsEnabled);
                Assert.True(search.IsFocused);
                Assert.Equal(2, setting.Reads);
                Assert.Equal(0, setting.Applies);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Search_NoSupportedSettings_RequiresANonblankQuery(bool hasUnsupported) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var setting = new PendingSetting { OwnerType = typeof(FakeCategory) };
            var vm = CreateViewModel(service, watcher, hasUnsupported ? [setting] : []);
            var notice = Assert.Single(LoadSearch(vm).Children.OfType<Ui.TextBlock>());
            try
            {
                vm.SearchText = "zz-no-match-zz";
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Equal(Visibility.Collapsed, notice.Visibility);
                setting.Read.SetResult(true);
                await vm.OnNavigatedToAsync();
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Empty(vm.Sections);
                Assert.Equal(hasUnsupported, vm.HasUnsupportedSettings);
                Assert.Equal(Visibility.Visible, notice.Visibility);

                vm.SearchText = "   ";
                Assert.Equal(Visibility.Collapsed, notice.Visibility);
                vm.SearchText = string.Empty;
                Assert.Equal(Visibility.Collapsed, notice.Visibility);
                Assert.Equal(hasUnsupported, vm.HasUnsupportedSettings);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
                foreach (var item in vm.UnsupportedSections.SelectMany(section => section.Features))
                    item.Dispose();
            }
        });

    private static StackPanel LoadSearch(CustomizeCategoryViewModel vm)
    {
        var page = AppXaml.Load("UI/Pages/Customize/Categories/CustomizeCategoryPage.xaml");
        var ns = page.Name.Namespace;
        var ui = page.GetNamespaceOfPrefix("ui")!;
        var host = new XElement(
            ns + "StackPanel",
            page.Attribute(XNamespace.Xmlns + "x"),
            page.Attribute(XNamespace.Xmlns + "ui"),
            new XAttribute(
                XNamespace.Xmlns + "ext",
                "clr-namespace:optimizerDuck.Common.Extensions;assembly=optimizerDuck"
            )
        );
        AppXaml.AddResources(host, "SearchBoxStyle");
        host.Add(page.Descendants(ui + "TextBox").Single());
        var results = page.Descendants(ns + "ScrollViewer").Elements(ns + "StackPanel");
        host.Add(results.Elements(ui + "TextBlock").Single());
        var panel = (StackPanel)XamlReader.Parse(host.ToString());
        panel.DataContext = new { ViewModel = vm };
        return panel;
    }
}
