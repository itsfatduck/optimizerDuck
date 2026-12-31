using System.Collections.ObjectModel;
using System.IO;
using System.IO.Packaging;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.Pages;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;
using NavigationView = Wpf.Ui.Controls.NavigationView;
using NavigationViewItem = Wpf.Ui.Controls.NavigationViewItem;
using Rectangle = System.Windows.Shapes.Rectangle;
using WC = Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI;

public sealed class NavigationLifecycleTests
{
    [Fact]
    public Task CompiledNavigationStyles_ExposeBothMenuLayouts() =>
        RunInStaThreadAsync(() =>
        {
            _ = PackUriHelper.UriSchemePack;
            var resources = new ResourceDictionary
            {
                Source = new Uri(
                    "pack://application:,,,/optimizerDuck;component/UI/Styles/NavigationViewOverride.xaml"
                ),
            };

            Assert.True(resources.Contains("AdaptivePaneNavigationViewStyle"));
            Assert.True(resources.Contains("ScrollableTopNavigationViewStyle"));
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AppTemplate_PageWithoutScrollOverrideKeepsAFiniteViewport(bool top) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top);
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)
                nav.FindResource(
                    top ? "ScrollableTopNavigationViewStyle" : "AdaptivePaneNavigationViewStyle"
                );
            await nav.LoadAsync();
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            var page = Assert.IsType<FirstPage>(nav.Page);
            var viewer = new ScrollViewer { Content = new Border { Height = 2000 } };
            page.Content = viewer;
            nav.FlowDirection = FlowDirection.RightToLeft;
            await IdleAsync();

            Assert.True(ScrollViewer.GetCanContentScroll(page));
            Assert.True(viewer.ScrollableHeight > 0);
            Assert.InRange(viewer.ViewportHeight, 1, nav.ActualHeight);
            var frame = Assert.IsType<ContentPresenter>(
                nav.Presenter.Template.FindName("PART_FrameCP", nav.Presenter)
            );
            Assert.Equal(FlowDirection.RightToLeft, frame.FlowDirection);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AppTemplate_SelectionIndicatorTracksMotionAndReversal(bool top) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top);
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)
                nav.FindResource(
                    top ? "ScrollableTopNavigationViewStyle" : "AdaptivePaneNavigationViewStyle"
                );
            var first = Item<FirstPage>("first");
            var second = Item<SecondPage>("second");
            nav.MenuItemsSource = new[] { first, second };
            WC.Motion.SetIsEnabled(nav, false);
            await nav.LoadAsync();
            var start = Indicator(first);
            var end = Indicator(second);

            Assert.True(nav.Navigate("first"));
            Assert.Equal(1, start.Opacity);
            Assert.False(start.HasAnimatedProperties);
            WC.Motion.SetIsEnabled(nav, true);
            Assert.False(start.HasAnimatedProperties);
            Assert.True(nav.Navigate("second"));
            var scale = Assert.IsType<ScaleTransform>(end.RenderTransform);
            Assert.True(end.HasAnimatedProperties);
            Assert.True(scale.HasAnimatedProperties);
            Assert.Equal(0.25, top ? scale.ScaleX : scale.ScaleY);
            Assert.Equal(1, top ? scale.ScaleY : scale.ScaleX);
            Assert.True(nav.GoBack());
            Assert.Equal(1, start.Opacity);
            Assert.Equal(0, end.Opacity);
            Assert.Equal(0.25, top ? scale.ScaleX : scale.ScaleY);

            Assert.True(nav.Navigate("second"));
            WC.Motion.SetIsEnabled(nav, false);
            Assert.Equal(0, start.Opacity);
            Assert.Equal(1, end.Opacity);
            Assert.Equal(1, top ? scale.ScaleX : scale.ScaleY);
            Assert.False(end.HasAnimatedProperties);
            Assert.False(scale.HasAnimatedProperties);
            WC.Motion.SetIsEnabled(nav, true);
            Assert.False(end.HasAnimatedProperties);
            Assert.True(nav.GoBack());
            second.Template = null;
            Assert.False(end.HasAnimatedProperties);
            Assert.False(scale.HasAnimatedProperties);
            await nav.UnloadAsync();
            Assert.False(start.HasAnimatedProperties);

            static Rectangle Indicator(NavigationViewItem item) =>
                Assert.IsType<Rectangle>(item.Template.FindName("PART_SelectionIndicator", item));
        });

    [Theory]
    [InlineData(false, FlowDirection.LeftToRight)]
    [InlineData(false, FlowDirection.RightToLeft)]
    [InlineData(true, FlowDirection.LeftToRight)]
    [InlineData(true, FlowDirection.RightToLeft)]
    public Task AppTemplate_SelectionKeepsTheFullHitArea(bool top, FlowDirection flow) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top) { FlowDirection = flow };
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)
                nav.FindResource(
                    top ? "ScrollableTopNavigationViewStyle" : "AdaptivePaneNavigationViewStyle"
                );
            var item = Item<FirstPage>("Dashboard");
            if (!top)
                item.Icon = new WC.SymbolIcon(WC.SymbolRegular.Home24);
            nav.MenuItems.Add(item);
            WC.Motion.SetIsEnabled(nav, false);
            await nav.LoadAsync();
            Assert.True(nav.Navigate("Dashboard"));
            await IdleAsync();

            var background = Assert.IsType<Border>(item.Template.FindName("MainBorder", item));
            var indicator = Assert.IsType<Rectangle>(
                item.Template.FindName("PART_SelectionIndicator", item)
            );
            Assert.Equal(top ? 48 : 40, item.ActualHeight, 1d);
            Assert.Equal(top ? 44 : 36, background.ActualHeight, 1d);
            Assert.Equal(top ? 16 : 3, indicator.ActualWidth, 1d);
            Assert.Equal(top ? 3 : 16, indicator.ActualHeight, 1d);
            Assert.Equal(1, indicator.Opacity);

            foreach (double y in new[] { 1, item.ActualHeight - 1 })
            {
                var point = item.TranslatePoint(new Point(item.ActualWidth / 2, y), nav);
                var hit = Assert.IsAssignableFrom<DependencyObject>(nav.InputHitTest(point));
                Assert.True(item.IsAncestorOf(hit));
            }
        });

    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task ScrollableTopPane_RevealsSelectionAfterResizeAndBack(FlowDirection flow) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top: true)
            {
                FlowDirection = flow,
                IsBackButtonVisible = WC.NavigationViewBackButtonVisible.Collapsed,
                Width = 600,
            };
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)nav.FindResource("ScrollableTopNavigationViewStyle");
            var first = Item<FirstPage>("first");
            var last = Item<SecondPage>("last");
            first.Width = 180;
            last.Width = 180;
            nav.MenuItemsSource = new[] { first, last };
            await nav.LoadAsync();
            Assert.True(nav.Navigate("first"));
            Assert.True(nav.Navigate("last"));
            await IdleAsync();

            nav.Width = 240;
            await IdleAsync();
            var menu = Assert.IsAssignableFrom<ItemsControl>(
                nav.Template.FindName("PART_MenuItemsItemsControl", nav)
            );
            var viewer = Assert.IsAssignableFrom<ScrollViewer>(menu.Parent);
            Assert.True(viewer.ScrollableWidth > 0);
            AssertVisible(last);
            Assert.True(nav.GoBack());
            await IdleAsync();
            AssertVisible(first);

            void AssertVisible(NavigationViewItem item)
            {
                Assert.Same(item, nav.SelectedItem);
                var bounds = item.TransformToAncestor(viewer)
                    .TransformBounds(new Rect(item.RenderSize));
                Assert.InRange(bounds.Left, -1, viewer.ViewportWidth - bounds.Width + 1);
            }
        });

    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task AdaptivePane_LeavesSpaceForKeyboardFocusAroundLongestLabel(FlowDirection flow) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation { FlowDirection = flow };
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)nav.FindResource("AdaptivePaneNavigationViewStyle");
            var item = Item<FirstPage>("Dashboard");
            item.Icon = new WC.SymbolIcon(WC.SymbolRegular.Home24);
            nav.MenuItems.Add(item);
            await nav.LoadAsync();

            var label = Assert.IsType<ContentPresenter>(
                item.Template.FindName("ElementContentPresenter", item)
            );
            Assert.True(label.IsVisible);
            Rect bounds = label
                .TransformToAncestor(item)
                .TransformBounds(new Rect(label.RenderSize));
            Assert.True(item.ActualWidth - bounds.Right >= 6);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AppTemplate_ExposesLocalizedNavigationCommands(bool top) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top);
            nav.Resources.MergedDictionaries.Add(LoadAppNavigationStyles());
            nav.Style = (Style)
                nav.FindResource(
                    top ? "ScrollableTopNavigationViewStyle" : "AdaptivePaneNavigationViewStyle"
                );
            await nav.LoadAsync();

            static string Name(ButtonBase? button) =>
                UIElementAutomationPeer
                    .CreatePeerForElement(Assert.IsType<WC.Button>(button))
                    .GetName();

            Assert.Equal(Loc.Instance["Sidebar.Back"], Name(nav.Back));
            if (!top)
                Assert.Equal(Loc.Instance["Sidebar.TogglePane"], Name(nav.Toggle));
        });

    private static ResourceDictionary LoadAppNavigationStyles()
    {
        // The app dictionary expects the WPF UI resources from App.xaml. Scope them to
        // this dictionary so the STA test doesn't need a process-wide Application.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "optimizerDuck.slnx")))
            root = root.Parent ?? throw new DirectoryNotFoundException("optimizerDuck.slnx");

        var styles = XElement.Load(
            Path.Combine(root.FullName, "optimizerDuck/UI/Styles/NavigationViewOverride.xaml")
        );
        styles.SetAttributeValue(
            XNamespace.Xmlns + "extensions",
            "clr-namespace:optimizerDuck.Common.Extensions;assembly=optimizerDuck"
        );
        styles.AddFirst(
            new XElement(
                styles.Name.Namespace + "ResourceDictionary.MergedDictionaries",
                new XElement(
                    XName.Get("ControlsDictionary", "http://schemas.lepo.co/wpfui/2022/xaml")
                )
            )
        );
        return (ResourceDictionary)XamlReader.Parse(styles.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Reload_RestoresPaneHooksRoutesAndBackNavigation(bool top) =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top);
            var a = Item<FirstPage>("a");
            var b = Item<SecondPage>("b");
            nav.MenuItems.Add(a);
            nav.FooterMenuItems.Add(b);
            await nav.LoadAsync();
            Assert.True(nav.Navigate("a"));
            await IdleAsync();
            Assert.True(nav.Navigate(typeof(SecondPage)));
            await IdleAsync();

            for (var i = 0; i < 2; i++)
            {
                await nav.UnloadAsync();
                a.IsPaneOpen = false;
                nav.OpenPane();
                Assert.False(a.IsPaneOpen);
                await nav.LoadAsync();
                Assert.Equal(2, nav.TypeCount);
                Assert.Same(b, nav.SelectedItem);
                Assert.True(nav.CanGoBack);
                nav.OpenPane();
                Assert.True(a.IsPaneOpen);
            }

            Assert.True(nav.GoBack());
            await IdleAsync();
            Assert.Same(a, nav.SelectedItem);
            Assert.True(nav.Navigate(b.Id));
            await IdleAsync();
            Assert.True(nav.Navigate("a"));
            await IdleAsync();
            Assert.Same(a, nav.SelectedItem);
        });

    [Fact]
    public Task TemplateChange_OldButtonsAndOldHostNoLongerActOnNavigation() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var item = Item<FirstPage>("first");
            nav.MenuItems.Add(item);
            await nav.LoadAsync();
            var oldBack = Assert.IsAssignableFrom<ButtonBase>(nav.Back);
            var oldToggle = Assert.IsAssignableFrom<ButtonBase>(nav.Toggle);
            Assert.True(nav.Navigate("first"));
            await IdleAsync();
            var page = nav.Page;
            nav.Template = (ControlTemplate)nav.FindResource("TopNavigationViewTemplate");
            oldBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            oldToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(0, nav.BackClicks);
            Assert.Equal(0, nav.ToggleClicks);
            nav.ApplyTemplate();
            await IdleAsync();
            oldBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            oldToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(0, nav.BackClicks);
            Assert.Equal(0, nav.ToggleClicks);
            Assert.Same(item, nav.SelectedItem);
            Assert.Same(page, nav.Page);

            nav.MenuItems.Remove(item);
            await IdleAsync();
            using var other = new TestNavigation();
            other.MenuItems.Add(item);
            await other.LoadAsync();
            item.IsPaneOpen = false;
            nav.OpenPane();
            Assert.False(item.IsPaneOpen);
            other.OpenPane();
            Assert.True(item.IsPaneOpen);
        });

    [Fact]
    public Task TemplateChangeDuringNavigation_PreservesRequestedPageAndDetachesOldButtons() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            nav.MenuItemsSource = new[] { Item<FirstPage>("one"), Item<SecondPage>("two") };
            await nav.LoadAsync();
            var initial = nav.Template;
            Assert.True(nav.Navigate("one"));
            await IdleAsync();
            Assert.True(nav.Navigate("two"));
            nav.Template = (ControlTemplate)nav.FindResource("TopNavigationViewTemplate");
            nav.ApplyTemplate();
            await IdleAsync();
            var page = Assert.IsType<SecondPage>(nav.Page);
            nav.Template = initial;
            nav.ApplyTemplate();
            await IdleAsync();
            Assert.Same(page, nav.Page);
            var toggle = Assert.IsAssignableFrom<ButtonBase>(nav.Toggle);
            var back = Assert.IsAssignableFrom<ButtonBase>(nav.Back);
            await nav.UnloadAsync();
            back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(0, nav.ToggleClicks);
            Assert.Equal(0, nav.BackClicks);
            await nav.LoadAsync();
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(1, nav.ToggleClicks);
            Assert.Equal(1, nav.BackClicks);
        });

    [Fact]
    public Task SourceChanges_UseCurrentItemsForIdTagAndType() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation(top: true);
            var a = Item<FirstPage>("a");
            var legacy = Item<LegacyRevertsPage>("legacy");
            var tabs = new ObservableCollection<NavigationViewItem> { a, legacy };
            nav.SetBinding(NavigationView.MenuItemsSourceProperty, new Binding());
            nav.DataContext = tabs;
            await nav.LoadAsync();
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            tabs.Remove(legacy);
            Assert.Same(a, nav.SelectedItem);
            Assert.False(nav.HasRoute(legacy));
            Assert.False(nav.Navigate(legacy.Id));
            Assert.False(nav.Navigate("legacy"));

            var next = Item<LegacyRevertsPage>("legacy");
            tabs.Add(next);
            Assert.True(nav.Navigate(typeof(LegacyRevertsPage)));
            await IdleAsync();
            Assert.Same(next, nav.SelectedItem);
            Assert.True(next.IsActive);
            var legacyPage = Assert.IsType<SecondPage>(nav.Page);
            tabs.Move(1, 0);
            Assert.Same(next, nav.MenuItems[0]);
            Assert.Same(next, nav.SelectedItem);
            Assert.True(next.IsActive);

            tabs.Remove(next);
            Assert.Null(nav.SelectedItem);
            Assert.False(next.IsActive);
            Assert.False(nav.HasRoute(next));
            Assert.False(nav.HasPage(next));
            Assert.False(nav.Navigate(next.Id));
            Assert.False(nav.Navigate("legacy"));
            Assert.Same(legacyPage, nav.Page);
            Assert.True(nav.CanGoBack);
            Assert.True(nav.GoBack());
            await IdleAsync();
            Assert.Same(a, nav.SelectedItem);
            Assert.True(a.IsActive);
            Assert.IsType<FirstPage>(nav.Page);
            Assert.False(nav.CanGoBack);
            Assert.False(nav.GoBack());

            var replacement = Item<FirstPage>("replaced");
            tabs[0] = replacement;
            Assert.False(nav.HasRoute(a));
            Assert.False(nav.Navigate("a"));
            Assert.True(nav.Navigate("replaced"));
            await IdleAsync();
            Assert.Same(replacement, nav.SelectedItem);
            tabs.Clear();
            Assert.Null(nav.SelectedItem);
            Assert.Equal(0, nav.TypeCount);
            Assert.Equal(0, nav.PageCount);
            Assert.False(nav.Navigate(replacement.Id));

            var final = Item<SecondPage>("final");
            nav.DataContext = new[] { final };
            tabs.Add(legacy);
            Assert.Same(final, Assert.Single(nav.MenuItems.Cast<object>()));
            Assert.True(nav.Navigate(final.Id));
            await IdleAsync();
            Assert.Same(final, nav.SelectedItem);
            nav.DataContext = null;
            Assert.Empty(nav.MenuItems);
            Assert.False(nav.HasRoute(final));
        });

    [Fact]
    public Task Append_MenuRoutesTakePrecedenceOverDirectRoutesAndFooterDuplicates() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            await nav.LoadAsync();
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            var first = Item<FirstPage>("same");
            nav.MenuItems.Add(first);
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            Assert.Same(first, nav.SelectedItem);

            var footer = Item<SecondPage>("second");
            var main = Item<SecondPage>("second");
            nav.FooterMenuItems.Add(footer);
            var another = Item<FirstPage>("another");
            nav.MenuItems.Add(another);
            Assert.True(nav.Navigate("another"));
            await IdleAsync();
            Assert.Same(another, nav.SelectedItem);
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            Assert.Same(first, nav.SelectedItem);

            nav.MenuItems.Add(main);
            Assert.True(nav.Navigate("second"));
            await IdleAsync();
            Assert.Same(main, nav.SelectedItem);
            nav.MenuItems.Remove(main);
            Assert.True(nav.Navigate(typeof(SecondPage)));
            await IdleAsync();
            Assert.Same(footer, nav.SelectedItem);
        });

    [Fact]
    public Task FooterSource_MoveInsertAndReplaceDoNotUseMainMenuIndices() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var first = Item<FirstPage>("first");
            var second = Item<SecondPage>("second");
            var items = new ObservableCollection<NavigationViewItem> { second };
            nav.FooterMenuItemsSource = items;
            await nav.LoadAsync();
            items.Insert(0, first);
            Assert.Same(first, nav.FooterMenuItems[0]);
            items.Move(0, 1);
            Assert.Same(first, nav.FooterMenuItems[1]);
            Assert.True(nav.Navigate(first.Id));
            await IdleAsync();
            items[1] = Item<FirstPage>("new");
            Assert.False(nav.HasRoute(first));
            Assert.False(nav.Navigate(first.Id));
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            Assert.Same(items[1], nav.SelectedItem);
            nav.FooterMenuItemsSource = null;
            items.Clear();
            items.Add(first);
            Assert.Empty(nav.FooterMenuItems);
            Assert.False(nav.HasRoute(first));
        });

    [Fact]
    public Task NestedMenuAndRouteChanges_DetachChildrenAndUpdateLookupBeforeReload() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var parent = Item<FirstPage>("parent");
            var items = new ObservableCollection<NavigationViewItem>();
            parent.MenuItemsSource = items;
            nav.MenuItems.Add(parent);
            await nav.LoadAsync();
            var child = Item<SecondPage>("nested");
            items.Add(child);
            Assert.Same(parent, child.NavigationViewItemParent);
            Assert.True(nav.Navigate("nested"));
            await IdleAsync();
            Assert.Same(child, nav.SelectedItem);
            await nav.UnloadAsync();
            child.TargetPageTag = "renamed";
            await nav.LoadAsync();
            Assert.Same(parent, child.NavigationViewItemParent);
            Assert.False(nav.Navigate("nested"));
            Assert.True(nav.Navigate(parent.Id));
            await IdleAsync();
            Assert.True(nav.Navigate("renamed"));
            await IdleAsync();
            items.Clear();
            Assert.Null(child.NavigationViewItemParent);
            Assert.False(nav.HasRoute(child));
            Assert.Null(nav.SelectedItem);
            Assert.True(nav.Navigate(typeof(FirstPage)));
            await IdleAsync();
            Assert.False(nav.CanGoBack);
        });

    [Fact]
    public Task RemoveMiddleRoute_KeepsUnrelatedHistoryAndDirectNavigation() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var first = Item<FirstPage>("first");
            var middle = Item<SecondPage>("middle");
            var last = Item<LegacyRevertsPage>("last");
            nav.MenuItemsSource = new[] { first, middle, last };
            await nav.LoadAsync();
            Assert.True(nav.Navigate("first"));
            await IdleAsync();
            Assert.True(nav.Navigate("middle"));
            await IdleAsync();
            Assert.True(nav.Navigate("last"));
            await IdleAsync();
            nav.MenuItemsSource = new[] { last, first };
            Assert.Same(last, nav.SelectedItem);
            Assert.True(nav.GoBack());
            await IdleAsync();
            Assert.Same(first, nav.SelectedItem);
            Assert.False(nav.CanGoBack);
            Assert.False(nav.Navigate(middle.Id));
            Assert.True(nav.Navigate(typeof(SecondPage)));
            await IdleAsync();
            Assert.False(nav.HasRoute(middle));
            var replacement = Item<SecondPage>("middle");
            nav.MenuItems.Add(replacement);
            Assert.True(nav.Navigate(typeof(SecondPage)));
            await IdleAsync();
            Assert.Same(replacement, nav.SelectedItem);
            nav.MenuItems.Remove(replacement);
            Assert.False(nav.HasRoute(replacement));
            Assert.True(nav.Navigate(typeof(SecondPage)));
            await IdleAsync();
            Assert.IsType<SecondPage>(nav.Page);
        });

    [Fact]
    public Task ChangingPageHeader_PreservesBindingAndRestoresCurrentMenuLabel() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var label = new TextBlock { Text = "Initial" };
            var item = Item<FirstPage>("a");
            item.SetBinding(ContentControl.ContentProperty, new Binding("Text") { Source = label });
            nav.MenuItems.Add(item);
            await nav.LoadAsync();
            Assert.True(nav.Navigate(item.Id));
            await IdleAsync();
            var page = Assert.IsType<FirstPage>(nav.Page);
            NavigationView.SetHeaderContent(page, "Header");
            Assert.Equal("Header", item.Content);
            Assert.True(BindingOperations.IsDataBound(item, ContentControl.ContentProperty));
            NavigationView.SetHeaderContent(page, null);
            Assert.Equal("Initial", item.Content);
            label.Text = "Translated";
            await IdleAsync();
            Assert.Equal("Translated", item.Content);
        });

    [Fact]
    public Task TransientPages_MappingTracksLiveContentAndOldPageCannotRenameCurrentItem() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var a = Item<FirstPage>("first");
            var b = Item<SecondPage>("second");
            nav.MenuItems.Add(a);
            nav.MenuItems.Add(b);
            await nav.LoadAsync();
            Assert.True(nav.Navigate("first"));
            await IdleAsync();
            var old = Assert.IsType<FirstPage>(nav.Page);
            for (var i = 0; i < 3; i++)
            {
                Assert.True(nav.Navigate("second"));
                await IdleAsync();
                Assert.True(nav.Navigate("first"));
                await IdleAsync();
            }

            Assert.NotSame(old, nav.Page);
            Assert.Equal(1, nav.PageCount);
            NavigationView.SetHeaderContent(old, "stale");
            Assert.Equal("first", a.Content);
            Assert.True(nav.ReplaceContent(new Border()));
            await IdleAsync();
            Assert.Equal(0, nav.PageCount);
        });

    [Fact]
    public Task RemoveItem_UnloadsAndDisconnectsTheMenuItem() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            await nav.LoadAsync();
            var item = Item<FirstPage>("temporary");
            nav.MenuItems.Add(item);
            await IdleAsync();
            Assert.True(item.IsLoaded);
            var unloaded = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            item.Unloaded += (_, _) => unloaded.TrySetResult();
            nav.MenuItems.Remove(item);
            await unloaded.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken
            );
            Assert.False(item.IsLoaded);
            Assert.False(nav.HasRoute(item));
            item.IsPaneOpen = false;
            nav.OpenPane();
            Assert.False(item.IsPaneOpen);
        });

    [Fact]
    public Task RemoveItem_LiveNavigationReleasesDetachedMenuItem() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            // Keep the real template off-screen so native UI Automation clients cannot retain its peers.
            var weak = AddAndRemoveItem(nav);
            await IdleAsync();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await IdleAsync();
            GC.Collect();
            Assert.False(weak.IsAlive);
            GC.KeepAlive(nav);
        });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddAndRemoveItem(TestNavigation nav)
    {
        var item = Item<FirstPage>("temporary");
        nav.MenuItems.Add(item);
        nav.ApplyTemplate();
        nav.Measure(new Size(900, 600));
        nav.Arrange(new Rect(0, 0, 900, 600));
        item.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        item.IsPaneOpen = false;
        nav.OpenPane();
        Assert.True(item.IsPaneOpen);
        nav.MenuItems.Remove(item);
        item.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        nav.UpdateLayout();
        Assert.False(nav.HasRoute(item));
        return new WeakReference(item);
    }

    private static NavigationViewItem Item<T>(string tag) =>
        new()
        {
            TargetPageType = typeof(T),
            TargetPageTag = tag,
            Content = tag,
        };

    private static async Task IdleAsync() =>
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    [Fact]
    public Task FrameCancellation_KeepsPreviousSelectionHistoryAndHeaderOwner() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var first = Item<FirstPage>("first");
            var rejected = Item<SecondPage>("rejected");
            nav.MenuItemsSource = new[] { first, rejected };
            await nav.LoadAsync();
            Assert.True(nav.Navigate("first"));
            await IdleAsync();
            var page = Assert.IsType<FirstPage>(nav.Page);
            nav.Presenter.Navigating += (_, e) => e.Cancel = e.Content is SecondPage;
            Assert.False(nav.Navigate("rejected"));
            await IdleAsync();
            Assert.Same(page, nav.Page);
            Assert.Same(first, nav.SelectedItem);
            Assert.False(nav.CanGoBack);
            NavigationView.SetHeaderContent(page, "Active");
            Assert.Equal("Active", first.Content);
        });

    [Fact]
    public Task ReentrantNavigation_AcceptedInnerRequestKeepsItsSelection() =>
        RunInStaThreadAsync(async () =>
        {
            using var nav = new TestNavigation();
            var first = Item<FirstPage>("first");
            var second = Item<SecondPage>("second");
            nav.MenuItemsSource = new[] { first, second };
            await nav.LoadAsync();
            nav.Navigating += (_, e) =>
            {
                if (e.Page is FirstPage)
                    Assert.True(nav.Navigate("second"));
            };

            Assert.False(nav.Navigate("first"));
            await IdleAsync();
            Assert.Same(second, nav.SelectedItem);
            Assert.IsType<SecondPage>(nav.Page);
            Assert.False(nav.CanGoBack);
        });

    private sealed class FirstPage : Page;

    private sealed class SecondPage : Page;

    private sealed class TestNavigation : NavigationView, IDisposable, IServiceProvider
    {
        private readonly Window _window;

        public TestNavigation(bool top = false)
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            Resources.MergedDictionaries.Add(new ThemesDictionary());
            Resources.MergedDictionaries.Add(new ControlsDictionary());
            Style = (Style)FindResource("DefaultNavigationViewStyle");
            PaneDisplayMode = top
                ? WC.NavigationViewPaneDisplayMode.Top
                : WC.NavigationViewPaneDisplayMode.Left;
            TransitionDuration = 0;
            SetServiceProvider(this);
            _window = new Window
            {
                Width = 900,
                Height = 600,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
        }

        public int TypeCount => PageTypeNavigationViewsDictionary.Count;
        public int PageCount => PageToNavigationItemDictionary.Count;
        public WC.NavigationViewContentPresenter Presenter => NavigationViewContentPresenter;
        public object Page => NavigationViewContentPresenter.Content;
        public ButtonBase? Back => BackButton;
        public ButtonBase? Toggle => ToggleButton;
        public int BackClicks { get; private set; }
        public int ToggleClicks { get; private set; }

        public object GetService(Type serviceType) =>
            serviceType == typeof(FirstPage) ? new FirstPage() : new SecondPage();

        public bool HasRoute(NavigationViewItem item) =>
            PageTypeNavigationViewsDictionary.ContainsValue(item)
            || PageIdOrTargetTagNavigationViewsDictionary.ContainsValue(item);

        public bool HasPage(NavigationViewItem item) =>
            PageToNavigationItemDictionary.ContainsValue(item);

        public void OpenPane() => OnPaneOpened();

        public async Task LoadAsync()
        {
            _window.Content = this;
            _window.Show();
            await IdleAsync();
        }

        public async Task UnloadAsync()
        {
            _window.Content = null;
            await IdleAsync();
        }

        protected override void OnBackButtonClick(object sender, RoutedEventArgs e) => BackClicks++;

        protected override void OnToggleButtonClick(object sender, RoutedEventArgs e) =>
            ToggleClicks++;

        public void Dispose() => _window.Close();
    }
}
