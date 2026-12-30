using System.Windows.Controls;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;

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

    private static BloatwareViewModel NewViewModel(StubBloatwareService service)
    {
        var dialogs = new StubContentDialogService();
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
        );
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

    private sealed class StubBloatwareService(List<AppXPackage> packages)
        : BloatwareService(
            NullLogger<BloatwareService>.Instance,
            new StubOptionsMonitor(),
            TestShell.New()
        )
    {
        public List<AppXPackage> Packages { get; set; } = packages;

        public bool FailScan { get; set; }
        public Task<List<AppXPackage>>? PendingScan { get; set; }

        public override Task<List<AppXPackage>> GetAppXPackagesAsync() =>
            FailScan
                ? Task.FromException<List<AppXPackage>>(new InvalidOperationException())
                : PendingScan ?? Task.FromResult(Packages);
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
