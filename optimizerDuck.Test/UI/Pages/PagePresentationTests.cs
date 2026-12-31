using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using static optimizerDuck.Test.UI.StaThread;
using Ui = Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.Pages;

public sealed class PagePresentationTests
{
    private const string Dashboard = "UI/Pages/DashboardPage.xaml";

    [Theory]
    [InlineData(Dashboard, 26)]
    [InlineData("UI/Pages/SettingsPage.xaml", 24)]
    [InlineData("UI/Dialogs/LegalDialog.xaml", 20)]
    public Task GitHub_OnLivePaletteChanges_UsesTheMatchingBrandImage(string path, int height) =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart(path, view =>
                view.Descendants().Single(x => (string?)x.Attribute("CommandParameter") == "GitHub")
            );
            var card = Assert.IsType<Ui.CardAction>(page.Content);
            var icon = Assert.IsType<Ui.ImageIcon>(card.Icon);
            var theme = page.Resources.MergedDictionaries[0];

            foreach (var palette in new[] { "Dark", "Light", "HCBlack", "HCWhite", "HC1", "HC2" })
            {
                theme.Source = new Uri(
                    $"pack://application:,,,/Wpf.Ui;component/Resources/Theme/{palette}.xaml"
                );
                await LayoutAsync(page);
                var image = Assert.IsType<BitmapImage>(icon.Source);
                var color = palette is "Light" or "HCWhite" ? "Black" : "White";
                Assert.EndsWith($"GitHubLogo{color}.png", image.UriSource.AbsolutePath);
                Assert.Equal((double)height, icon.Height);
                Assert.True(image.IsFrozen);
            }
        });

    [Theory]
    [InlineData("UI/Dialogs/LegalDialog.xaml", 4)]
    [InlineData("UI/Pages/SettingsPage.xaml", 5)]
    public Task LinkCards_AlignImageAndSymbolIcons(string path, int count) =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart(path, view =>
            {
                var github = view.Descendants()
                    .Single(x => (string?)x.Attribute("CommandParameter") == "GitHub");
                var panel = Assert.IsType<XElement>(github.Parent);
                panel.Elements().Attributes("Click").Remove();
                foreach (var source in panel.Descendants().Attributes("Source"))
                    source.Value = source.Value.Replace(
                        "pack://application:,,,/Resources/",
                        "pack://application:,,,/optimizerDuck;component/Resources/"
                    );
                return panel;
            });
            await LayoutAsync(page);
            var cards = Descendants<Ui.CardAction>(page).ToArray();
            Assert.Equal(count, cards.Length);
            var labels = cards.Select(card =>
                Assert
                    .IsAssignableFrom<FrameworkElement>(card.Content)
                    .TranslatePoint(new Point(), page)
                    .X
            );
            var centers = cards.Select(card =>
            {
                var icon = Assert.IsAssignableFrom<FrameworkElement>(card.Icon);
                return icon.TranslatePoint(new Point(icon.ActualWidth / 2, 0), page).X;
            });
            Assert.InRange(labels.Max() - labels.Min(), 0, 1);
            Assert.InRange(centers.Max() - centers.Min(), 0, 1);
        });

    [Fact]
    public Task Dashboard_ChangingDirection_KeepsDriveTokensAndLaunchTargetsIntact() =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart(Dashboard, Items);
            using var service = TestSystemInfo.Create();
            var launches = new List<string>();
            var vm = CreateDashboard(service, launches);
            vm.RuntimeStorage = new StorageInfo
            {
                Volumes = [new() { DriveLetter = "Q:" }, new() { DriveLetter = "R:" }],
            };
            page.DataContext = new { ViewModel = vm };

            foreach (var flow in new[] { FlowDirection.RightToLeft, FlowDirection.LeftToRight })
            {
                page.FlowDirection = flow;
                await LayoutAsync(page);
                launches.Clear();
                foreach (var card in Descendants<Ui.CardAction>(page))
                {
                    var volume = Assert.IsType<StorageVolume>(card.CommandParameter);
                    Assert.Equal(flow, card.FlowDirection);
                    Assert.Equal(volume.DriveLetter, AutomationProperties.GetName(card));
                    var token = Descendants<Ui.TextBlock>(card)
                        .Single(block => block.Text == $"({volume.DriveLetter})");
                    Assert.Equal(FlowDirection.LeftToRight, token.FlowDirection);
                    Assert.Same(vm.SelectDiskCommand, card.Command);
                    vm.SelectDiskCommand.Execute(volume);
                }

                Assert.Equal([@"Q:\", @"R:\"], launches);
            }
        });

    [Theory]
    [InlineData(FlowDirection.LeftToRight)]
    [InlineData(FlowDirection.RightToLeft)]
    public Task SchedulerHeader_KeepsTheOpenButtonInPlaceWhenRefreshAppears(
        FlowDirection direction
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart("UI/Pages/ScheduledTasksPage.xaml", view =>
                view.Descendants(view.Name.Namespace + "WrapPanel").Single().Parent!
            );
            page.FlowDirection = direction;
            page.DataContext = new { ViewModel = new { ShowRefreshButton = false } };
            await LayoutAsync(page);
            var panel = Descendants<WrapPanel>(page).First();
            var open = Assert.IsType<Ui.Button>(panel.Children[0]);
            var refresh = Assert.IsType<Ui.Button>(panel.Children[1]);
            Assert.NotEqual(Visibility.Visible, refresh.Visibility);
            var before = open.TranslatePoint(default, page);

            page.DataContext = new { ViewModel = new { ShowRefreshButton = true } };
            await LayoutAsync(page);
            Assert.Equal(Visibility.Visible, refresh.Visibility);
            Assert.True(open.ActualWidth > 0 && refresh.ActualWidth > 0);
            Assert.Equal(before, open.TranslatePoint(default, page));
        });

    [Fact]
    public Task Dashboard_ReformatsVolumeSizesWhenLanguageChanges() =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart(Dashboard, Items);
            using var service = TestSystemInfo.Create();
            var vm = CreateDashboard(service, []);
            vm.RuntimeStorage = new StorageInfo
            {
                Volumes = [new() { DriveLetter = "Q:", TotalBytes = 1_610_612_736L }],
            };
            page.DataContext = new { ViewModel = vm };
            var original = Loc.CurrentCulture;
            try
            {
                await CheckSizeAsync("de-DE", "1,5");
                await CheckSizeAsync("en-US", "1.5");
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
            }

            async Task CheckSizeAsync(string name, string size)
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo(name));
                await LayoutAsync(page);
                Assert.Contains(Descendants<Ui.TextBlock>(page), text =>
                    text.Text.Contains(size, StringComparison.Ordinal)
                );
            }
        });

    [Fact]
    public Task UpdateNotice_UsesOneBackgroundAndKeepsReleaseSeparateFromDismissal() =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart(Dashboard, view =>
                view.Descendants().Single(x => x.Name.LocalName == "InfoBar").Parent!.Parent!
            );
            using var service = TestSystemInfo.Create();
            var launches = new List<string>();
            var vm = CreateDashboard(service, launches);
            vm.LatestVersion = "2.0";
            vm.IsUpdateInfoOpen = true;
            page.DataContext = new { ViewModel = vm };
            await LayoutAsync(page);

            var border = Assert.IsType<Border>(page.Content);
            var notice = Descendants<Ui.InfoBar>(border).Single();
            var inner = Assert.IsType<Border>(notice.Template.FindName("ContentBorder", notice));
            Assert.Same(
                page.FindResource("InfoBarInformationalSeverityBackgroundBrush"),
                border.Background
            );
            Assert.Equal((byte)0, Assert.IsType<SolidColorBrush>(inner.Background).Color.A);
            var actions = Assert.IsType<Grid>(border.Child).Children.OfType<Ui.Button>().ToArray();
            Assert.Same(vm.OpenLatestReleaseCommand, actions[0].Command);
            actions[0].Command!.Execute(null);
            Assert.True(vm.IsUpdateInfoOpen);
            Assert.Same(notice.TemplateButtonCommand, actions[1].Command);
            actions[1].Command!.Execute(null);
            await LayoutAsync(page);
            Assert.Equal(Visibility.Collapsed, border.Visibility);
            Assert.Equal(UpdaterService.LatestReleaseUrl, Assert.Single(launches));
        });

    [Fact]
    public Task LegacyActions_AfterLanguageAndItemChanges_AnnounceTheCurrentRecord() =>
        RunInStaThreadAsync(async () =>
        {
            var page = LoadPart("UI/Pages/Optimize/LegacyRevertsPage.xaml", Items);
            var original = Loc.CurrentCulture;
            ObservableCollection<LegacyRevertItem> records = [Item("Alpha"), Item("Beta")];
            var action = new RelayCommand(() => Assert.Fail());
            page.DataContext = new
            {
                ViewModel = new
                {
                    Items = records,
                    IsNotBusy = true,
                    OpenRevertFileCommand = action,
                    ClearRecordCommand = action,
                    RevertItemCommand = action,
                },
            };

            try
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("en-US"));
                await CheckRowsAsync();
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("vi-VN"));
                await CheckRowsAsync();
                records[0] = Item("Gamma");
                await CheckRowsAsync();
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
            }

            static LegacyRevertItem Item(string name) =>
                new(Guid.NewGuid(), name, name, default, 2);

            async Task CheckRowsAsync()
            {
                await LayoutAsync(page);
                var buttons = Descendants<Ui.Button>(page).ToArray();
                foreach (var item in records)
                {
                    Assert.Collection(
                        buttons.Where(button => ReferenceEquals(button.CommandParameter, item)),
                        button => CheckName(button, "Optimizer.Legacy.OpenFile.Tooltip"),
                        button => CheckName(button, "Optimizer.Legacy.ClearRecord.Tooltip"),
                        button => CheckName(button, "Optimizer.Legacy.Revert")
                    );

                    void CheckName(Ui.Button button, string key)
                    {
                        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                        Assert.NotNull(peer);
                        Assert.True(button.Focusable && button.IsTabStop);
                        Assert.Equal($"{Loc.Instance[key]}, {item.DisplayName}", peer.GetName());
                    }
                }
            }
        });

    private static DashboardViewModel CreateDashboard(
        SystemInfoService service,
        List<string> targets
    ) =>
        new(
            service,
            new SnackbarService(),
            NullLogger<DashboardViewModel>.Instance,
            new ContentDialogService(),
            _ => Task.FromResult<string?>(null),
            () => Task.FromResult((MemoryInfo.Unknown, StorageInfo.Unknown))
        )
        {
            Launch = targets.Add,
        };

    private static XElement Items(XElement view) =>
        view.Descendants(view.Name.Namespace + "ItemsControl").Single();

    private static Page LoadPart(string path, Func<XElement, XElement> select)
    {
        var view = AppXaml.Load(path);
        var page = new XElement(
            view.Name.Namespace + "Page",
            view.Attributes().Where(x => x.IsNamespaceDeclaration),
            select(view)
        );
        foreach (var ns in page.Attributes())
            if (ns.Value.StartsWith("clr-namespace:", StringComparison.Ordinal))
                ns.Value += ";assembly=optimizerDuck";
        AppXaml.AddResources(page, "TransparentButtonStyle");
        return (Page)XamlReader.Parse(page.ToString());
    }

    private static async Task LayoutAsync(Page page)
    {
        page.Measure(new Size(760, 640));
        page.Arrange(new Rect(0, 0, 760, 640));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        page.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                yield return match;
            foreach (var item in Descendants<T>(child))
                yield return item;
        }
    }
}
