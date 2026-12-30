using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Dialogs;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.ViewModels;

public class BloatwareViewModelTests
{
    private static AppXPackage MakePackage(string name, AppRisk risk, bool isSelected = false) =>
        new()
        {
            Name = name,
            PackageFullName = $"{name}_1.0.0.0_x64__8wekyb3d8bbwe",
            Publisher = "CN=Test",
            Version = "1.0.0.0",
            InstallLocation = string.Empty,
            Risk = risk,
            IsSelected = isSelected,
        };

    private static BloatwareViewModel NewViewModel(
        StubBloatwareService service,
        IContentDialogService? dialogService = null
    )
    {
        var dialogs = dialogService ?? new StubContentDialogService();
        return new(
            service,
            new ToolRunPresenter(
                TestRunner.New(),
                dialogs,
                new SnackbarService(),
                NullLogger<ToolRunPresenter>.Instance
            ),
            dialogs,
            NullLogger<BloatwareViewModel>.Instance
        )
        {
            Lifetime = new OperationLifetime(),
        };
    }

    [Fact]
    public async Task ApplyFilter_ResetsAndRestoresSelectedCountAndCanExecute()
    {
        var safePkg = MakePackage("SafeApp", AppRisk.Safe);
        var cautionPkg = MakePackage("CautionApp", AppRisk.Caution);
        var service = new StubBloatwareService([safePkg, cautionPkg]);
        var vm = NewViewModel(service);

        await vm.RefreshCommand.ExecuteAsync(null);
        safePkg.IsSelected = true;

        Assert.Equal(1, vm.SelectedCount);
        Assert.True(vm.HasSelectedItems);
        Assert.True(vm.RemoveSelectedCommand.CanExecute(null));

        // Filter to Caution only — SafeApp leaves the visible collection.
        vm.SelectedRiskFilterIndex = 2;

        Assert.Single(vm.AppxPackages);
        Assert.Equal(0, vm.SelectedCount);
        Assert.False(vm.HasSelectedItems);
        Assert.False(vm.RemoveSelectedCommand.CanExecute(null));

        // Switch back to All — SafeApp is visible and selected again.
        vm.SelectedRiskFilterIndex = 0;

        Assert.Equal(2, vm.AppxPackages.Count);
        Assert.Equal(1, vm.SelectedCount);
        Assert.True(vm.HasSelectedItems);
        Assert.True(vm.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Refresh_DetachesOldSelectionListenersAndResetsCount()
    {
        var oldPkg = MakePackage("OldApp", AppRisk.Safe, isSelected: true);
        var newPkg = MakePackage("NewApp", AppRisk.Safe, isSelected: false);
        var service = new StubBloatwareService([oldPkg]);
        var vm = NewViewModel(service);

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, vm.SelectedCount);

        service.Packages = [newPkg];
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(0, vm.SelectedCount);
        Assert.False(vm.HasSelectedItems);

        // Mutating a cleared item must not corrupt the refreshed view model's count.
        oldPkg.IsSelected = false;

        Assert.Equal(0, vm.SelectedCount);
        Assert.False(vm.HasSelectedItems);
    }

    [Fact]
    public async Task SelectAllSafe_LeavesPackagesWithOnlyAPartialNameMatchUnselected()
    {
        const string json = """
            [{"Name":"Microsoft.BingNews","PackageFullName":"","Publisher":"","Version":"","InstallLocation":""},
             {"Name":"Contoso.Microsoft.BingNews","PackageFullName":"","Publisher":"","Version":"","InstallLocation":""},
             {"Name":"Microsoft.WindowsCalculator","PackageFullName":"","Publisher":"","Version":"","InstallLocation":""}]
            """;
        var vm = NewViewModel(new StubBloatwareService(BloatwareService.ParsePackages(json)));
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.SelectAllSafeCommand.Execute(null);

        Assert.Equal(
            "Microsoft.BingNews",
            Assert.Single(vm.AppxPackages, package => package.IsSelected).Name
        );
    }

    [Fact]
    public async Task OnNavigatedToAsync_FirstScanFails_RetriesOnReentry()
    {
        var service = new StubBloatwareService([]) { FailScan = true };
        var vm = NewViewModel(service);

        await vm.OnNavigatedToAsync();
        Assert.True(vm.HasLoadFailed);
        Assert.False(vm.HasData);
        Assert.False(vm.IsLoading);

        await vm.OnNavigatedFromAsync();
        service.FailScan = false;
        await vm.OnNavigatedToAsync();
        Assert.False(vm.HasLoadFailed);
        Assert.False(vm.HasData);
        Assert.False(vm.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task RefreshCommand_FailedScan_KeepsRowsReadOnlyUntilRetrySucceeds()
    {
        var package = MakePackage("Fixture", AppRisk.Safe, isSelected: true);
        var service = new StubBloatwareService([package]);
        var vm = NewViewModel(service);
        await vm.OnNavigatedToAsync();

        service.FailScan = true;
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.HasLoadFailed);
        Assert.True(vm.HasData);
        Assert.Same(package, Assert.Single(vm.AppxPackages));
        Assert.True(vm.HasSelectedItems);
        Assert.False(vm.CanSelectPackages);
        Assert.False(vm.SelectAllSafeCommand.CanExecute(null));
        Assert.False(vm.RemoveSelectedCommand.CanExecute(null));
        await vm.RemoveSelectedCommand.ExecuteAsync(null);

        service.FailScan = false;
        service.Packages = [MakePackage("Next", AppRisk.Safe)];
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.False(vm.HasLoadFailed);
        Assert.True(vm.CanSelectPackages);
        Assert.False(vm.HasSelectedItems);
        Assert.Equal("Next", Assert.Single(vm.AppxPackages).Name);
        vm.SelectAllSafeCommand.Execute(null);
        Assert.Equal(1, vm.SelectedCount);
        Assert.True(vm.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task RefreshCommand_PendingScan_KeepsRowsAndBlocksCommands()
    {
        var package = MakePackage("Fixture", AppRisk.Safe, isSelected: true);
        var service = new StubBloatwareService([package]);
        var vm = NewViewModel(service);
        await vm.OnNavigatedToAsync();
        var scan = new TaskCompletionSource<List<AppXPackage>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        service.PendingScan = scan.Task;
        var refresh = vm.RefreshCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoading);
        Assert.False(vm.HasData);
        Assert.Same(package, Assert.Single(vm.AppxPackages));
        Assert.False(vm.CanSelectPackages);
        Assert.False(vm.RemoveSelectedCommand.CanExecute(null));
        Assert.False(vm.SelectAllSafeCommand.CanExecute(null));
        scan.SetResult([]);
        await refresh;
        Assert.False(vm.IsLoading);
        Assert.False(vm.HasLoadFailed);
        Assert.False(vm.HasData);
        Assert.Empty(vm.AppxPackages);
    }

    [Fact]
    public async Task FilterAndSort_UnchangedRows_TracksSelectionWithoutReset()
    {
        var package = MakePackage("Fixture", AppRisk.Safe);
        var service = new StubBloatwareService([package]);
        var vm = NewViewModel(service);
        await vm.RefreshCommand.ExecuteAsync(null);
        var resets = 0;
        vm.AppxPackages.CollectionChanged += (_, _) => resets++;

        vm.SelectedRiskFilterIndex = 1;
        vm.SelectedSortByIndex = 1;
        vm.SelectAllSafeCommand.Execute(null);
        Assert.Equal(0, resets);
        Assert.Equal(1, vm.SelectedCount);

        vm.SelectedRiskFilterIndex = 2;
        Assert.True(vm.HasData);
        Assert.Empty(vm.AppxPackages);
        Assert.Equal(1, resets);
        var hasDataChanged = false;
        vm.PropertyChanged += (_, e) => hasDataChanged |= e.PropertyName == nameof(vm.HasData);
        service.Packages = [];
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(hasDataChanged);
        Assert.False(vm.HasData);
        Assert.Equal(1, resets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Confirmation_ExplainsNewUserScopeOnlyWhenEnabled(bool removeProvisioned) =>
        RunInStaThreadAsync(async () =>
        {
            const string key = "Settings.Bloatware.RemoveProvisioned.Description";
            var view = AppXaml.Load("UI/Dialogs/BloatwareConfirmationDialog.xaml");
            var notice = view.Descendants()
                .Single(element => (string?)element.Attribute("Text") == $"{{ext:Loc {key}}}");
            var host = new XElement(
                view.Name.Namespace + "Border",
                view.Attribute(XNamespace.Xmlns + "ui"),
                view.Attribute(XNamespace.Xmlns + "ext")
            );
            AppXaml.AddResources(host);
            host.Add(notice);
            var xaml = host.ToString()
                .Replace(
                    "clr-namespace:optimizerDuck.Common.Extensions",
                    "clr-namespace:optimizerDuck.Common.Extensions;assembly=optimizerDuck"
                );
            var border = (Border)XamlReader.Parse(xaml);
            border.DataContext = new BloatwareConfirmationDialogViewModel(
                [MakePackage("Fixture", AppRisk.Safe)],
                removeProvisioned
            );
            await Dispatcher.Yield(DispatcherPriority.DataBind);

            var text = Assert.IsType<Wpf.Ui.Controls.TextBlock>(border.Child);
            Assert.Equal(Loc.Instance[key], text.Text);
            Assert.Equal(
                removeProvisioned
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed,
                text.Visibility
            );
            Assert.Equal(System.Windows.TextWrapping.Wrap, text.TextWrapping);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RemovePackages_CancelDuringProgress_KeepsOnlyTheFirstConfirmedRemoval(
        bool removeProvisioned
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var first = MakePackage("First", AppRisk.Safe);
            var second = MakePackage("Second", AppRisk.Safe);
            var selection = new BloatwareConfirmationDialogViewModel(
                [first, second],
                removeProvisioned
            );
            var service = new StubBloatwareService([first, second]);
            var vm = NewViewModel(service);
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken
            );
            var context = new OpCall
            {
                Logger = NullLogger.Instance,
                CancellationToken = cancellation.Token,
            };
            var progress = new BloatwareRemovingDialogViewModel();
            progress.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(progress.AppName) && progress.AppName == second.Name)
                    cancellation.Cancel();
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                vm.RemovePackagesAsync(context, selection, progress, Dispatcher.CurrentDispatcher)
            );

            Assert.Equal(second.Name, progress.AppName);
            var script = Assert.Single(service.Scripts);
            Assert.Equal(removeProvisioned, script.Contains("Remove-AppxProvisionedPackage"));
            var step = Assert.Single(context.Changes.Changes);
            Assert.Equal(ChangeKind.Irreversible, step.Kind);
            Assert.Equal(first.Name, step.Name);
        });

    [Fact]
    public Task ConfirmRemoval_PrimaryFollowedByRestartStopsTheRemoval() =>
        RunInStaThreadAsync(async () =>
        {
            var token = TestContext.Current.CancellationToken;
            var dialogs = new ContentDialogService();
            var host = new ContentDialogHost();
            dialogs.SetDialogHost(host);
            var package = MakePackage("Fixture", AppRisk.Safe, isSelected: true);
            var service = new StubBloatwareService([package]);
            var vm = NewViewModel(service, dialogs);
            await vm.OnNavigatedToAsync();
            var confirmation = new ContentDialog { Title = "Remove?" };
            var restart = new ContentDialog { Title = "Restart?" };
            Task<ContentDialogResult>? choice = null;
            confirmation.Closed += (_, _) => choice = dialogs.ShowAsync(restart, token);
            var approved = vm.ConfirmRemovalAsync(confirmation, [package], visit: 0, token);
            Assert.Same(confirmation, host.Content);
            confirmation.Hide(ContentDialogResult.Primary);

            Assert.False(await approved.WaitAsync(TimeSpan.FromSeconds(10), token));
            Assert.Same(restart, host.Content);
            Assert.NotNull(choice);
            Assert.False(choice.IsCompleted);
            Assert.Empty(service.Scripts);
            restart.Hide(ContentDialogResult.Primary);
            Assert.Equal(
                ContentDialogResult.Primary,
                await choice.WaitAsync(TimeSpan.FromSeconds(10), token)
            );
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshAfterRemoval_PartialCancellationOnlySkipsScanDuringShutdown(bool stopping) =>
        RunInStaThreadAsync(async () =>
        {
            var service = new StubBloatwareService([MakePackage("Previous", AppRisk.Safe)]);
            var vm = NewViewModel(service);
            await vm.OnNavigatedToAsync();
            service.Packages = [];
            if (stopping)
                await vm.Lifetime.StopAsync();

            var removal = new OptimizationResult
            {
                Status = OptimizationSuccessResult.PartialSuccess,
                ModifiedSystem = true,
                Message = "Interrupted",
                Exception = new OperationCanceledException(),
            };
            await vm.RefreshAfterRemovalAsync(
                removal,
                visit: 0,
                new CancellationToken(canceled: true)
            );
            Assert.Equal(stopping ? 1 : 2, service.ScanCount);
            Assert.Equal(stopping, vm.HasLoadFailed);
            Assert.True(vm.IsRemovalFailureOpen);
            Assert.Equal(removal.Message, vm.RemovalFailure);
            if (!stopping)
                Assert.Empty(vm.AppxPackages);
        });

    [Fact]
    public Task RefreshAfterRemoval_LateFailureCannotDismissPendingRestart() =>
        RunInStaThreadAsync(async () =>
        {
            var token = TestContext.Current.CancellationToken;
            var dialogs = new ContentDialogService();
            var host = new ContentDialogHost();
            dialogs.SetDialogHost(host);
            var service = new StubBloatwareService([MakePackage("Fixture", AppRisk.Safe)]);
            var vm = NewViewModel(service, dialogs);
            await vm.OnNavigatedToAsync();
            var scan = new TaskCompletionSource<List<AppXPackage>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            service.PendingScan = scan.Task;
            var removal = new OptimizationResult
            {
                Status = OptimizationSuccessResult.PartialSuccess,
                FailedSteps = [new() { Name = "Fixture" }],
            };
            var refresh = vm.RefreshAfterRemovalAsync(removal, visit: 0, token);
            Assert.True(vm.IsLoading);
            var restart = new ContentDialog { Title = "Restart?" };
            var coordinator = new WindowCloseCoordinator(vm.Lifetime);
            var closed = false;
            var choice = ContentDialogResult.None;
            var closing = coordinator.RequestCloseAsync(
                new CancelEventArgs(),
                async () =>
                {
                    choice = await dialogs.ShowAsync(restart, token);
                    return true;
                },
                () => closed = true
            );
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(restart, host.Content);

            scan.SetResult([]);
            await refresh.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.Same(restart, host.Content);
            Assert.False(closed);
            Assert.False(closing.IsCompleted);
            Assert.True(vm.IsRemovalFailureOpen);
            Assert.Equal(
                Loc.Instance["Bloatware.Remove.Failed.Message", "Fixture"],
                vm.RemovalFailure
            );

            restart.Hide(ContentDialogResult.Primary);
            await closing.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.True(closed);
            Assert.Equal(ContentDialogResult.Primary, choice);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshAfterRemoval_OnlyShowsModalOnOriginalVisit(bool leave) =>
        RunInStaThreadAsync(async () =>
        {
            var token = TestContext.Current.CancellationToken;
            var dialogs = new ContentDialogService();
            var host = new ContentDialogHost();
            dialogs.SetDialogHost(host);
            var service = new StubBloatwareService([]);
            var vm = NewViewModel(service, dialogs);
            await vm.OnNavigatedToAsync();
            var scan = new TaskCompletionSource<List<AppXPackage>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            service.PendingScan = scan.Task;
            var removal = new OptimizationResult
            {
                Status = OptimizationSuccessResult.Failed,
                Message = "Failure details",
            };
            var refresh = vm.RefreshAfterRemovalAsync(removal, visit: 0, token);
            if (leave)
            {
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();
            }
            scan.SetResult([]);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            if (leave)
            {
                Assert.Null(host.Content);
                Assert.True(vm.IsRemovalFailureOpen);
                Assert.Equal(removal.Message, vm.RemovalFailure);
            }
            else
            {
                var dialog = Assert.IsType<ContentDialog>(host.Content);
                Assert.Equal(removal.Message, dialog.Content);
                Assert.False(vm.IsRemovalFailureOpen);
                dialog.Hide();
            }
            await refresh.WaitAsync(TimeSpan.FromSeconds(10), token);
        });

    private sealed class StubBloatwareService(List<AppXPackage> packages)
        : BloatwareService(
            NullLogger<BloatwareService>.Instance,
            new StubOptionsMonitor(),
            TestShell.New()
        )
    {
        public List<AppXPackage> Packages { get; set; } = packages;
        public List<string> Scripts { get; } = [];

        public bool FailScan { get; set; }
        public int ScanCount { get; private set; }
        public Task<List<AppXPackage>>? PendingScan { get; set; }

        internal override Task<(ShellResult Result, bool Cancelled)> ExecuteRemovalAsync(
            string script,
            OpCall call
        )
        {
            Scripts.Add(script);
            var result = new ShellResult
            {
                ExitCode = 0,
                Command = "Fixture",
                Stdout = "Removed: First\nAppX removal finished.",
                Stderr = string.Empty,
                Duration = TimeSpan.Zero,
            };
            return Task.FromResult((result, false));
        }

        public override Task<List<AppXPackage>> GetAppXPackagesAsync()
        {
            ScanCount++;
            return FailScan
                ? Task.FromException<List<AppXPackage>>(new InvalidOperationException())
                : PendingScan ?? Task.FromResult(Packages);
        }
    }

    private sealed class StubOptionsMonitor : IOptionsMonitor<AppSettings>
    {
        public AppSettings CurrentValue { get; } = new();

        public AppSettings Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<AppSettings, string?> listener) => null;
    }

    private sealed class StubContentDialogService : IContentDialogService
    {
        public Task<ContentDialogResult> ShowAsync(
            ContentDialog dialog,
            CancellationToken cancellationToken
        ) => Task.FromResult(ContentDialogResult.None);

        public ContentPresenter? GetDialogHost() => null;

        public ContentDialogHost? GetDialogHostEx() => null;

        public void SetDialogHost(ContentDialogHost dialogHost) { }

        public void SetDialogHost(ContentPresenter contentPresenter) { }

        public ContentPresenter? GetContentPresenter() => null;

        public void SetContentPresenter(ContentPresenter contentPresenter) { }
    }
}
