using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Cleanup;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Dialogs;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.ViewModels;

public class DiskCleanupViewModelTests
{
    private static DiskCleanupViewModel NewViewModel(
        StubSnackbarService? snackbar = null,
        StubContentDialogService? dialog = null,
        DiskCleanupService? service = null
    )
    {
        var notifications = snackbar ?? new StubSnackbarService();
        var dialogs = dialog ?? new StubContentDialogService();
        return new(
            service ?? new DiskCleanupService(NullLogger<DiskCleanupService>.Instance),
            new ToolRunPresenter(
                TestRunner.New(),
                dialogs,
                notifications,
                NullLogger<ToolRunPresenter>.Instance
            ),
            notifications,
            dialogs,
            NullLogger<DiskCleanupViewModel>.Instance
        );
    }

    private const int SortBySize = 0;
    private const int SortByName = 1;
    private const int SortByPath = 2;

    [Theory]
    [InlineData(SortBySize, true)]
    [InlineData(SortBySize, false)]
    [InlineData(SortByName, true)]
    [InlineData(SortByName, false)]
    [InlineData(SortByPath, true)]
    [InlineData(SortByPath, false)]
    public async Task ScanCommand_SizesChange_AppliesCurrentSortAndClearsEmptySelection(
        int sortBy,
        bool selected
    )
    {
        var root = Directory.CreateTempSubdirectory("optimizerDuck_Scan_");
        try
        {
            var vm = NewViewModel();
            var empty = new CleanupItem
            {
                Id = "Empty",
                NameKey = "A",
                Path = root.CreateSubdirectory("Empty").FullName,
                Icon = SymbolRegular.Document24,
                SizeBytes = 9,
                IsSelected = true,
                IsScanned = true,
            };
            var files = new CleanupItem
            {
                Id = "Files",
                NameKey = "B",
                Path = root.CreateSubdirectory("Files").FullName,
                Icon = SymbolRegular.Document24,
                SizeBytes = 1,
                IsSelected = selected,
                IsScanned = true,
            };
            await File.WriteAllTextAsync(
                Path.Combine(files.Path, "sample"),
                "abc",
                TestContext.Current.CancellationToken
            );
            vm.CleanupItems.Add(empty);
            vm.CleanupItems.Add(files);
            vm.SelectedSortByIndex = sortBy;

            await vm.ScanCommand.ExecuteAsync(null);

            Assert.True(vm.IsAllScanned);
            Assert.Same(sortBy == SortBySize ? files : empty, vm.CleanupItems[0]);
            Assert.Equal(3, files.SizeBytes);
            Assert.False(empty.IsSelected);
            Assert.Equal(selected, files.IsSelected);
            Assert.Equal(selected ? 1 : 0, vm.SelectedCount);
            Assert.Equal(selected ? 3 : 0, vm.TotalSelectedSizeBytes);
            Assert.Equal(selected, vm.IsAllSelected);
            Assert.Equal(selected, vm.CanClean);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanCommand_FailedBinReadPreservesSelectionAndRetries()
    {
        var attempts = 0;
        var service = new DiskCleanupService(
            NullLogger<DiskCleanupService>.Instance,
            Path.GetTempPath(),
            () =>
                ++attempts switch
                {
                    1 => (null, AccessDenied),
                    2 => throw new IOException(),
                    _ => (new(600, 1), 0),
                }
        );
        var vm = NewViewModel(service: service);
        var bin = DiskCleanupService.GetCleanupItems().Single(item => item.Id == "RecycleBin");
        bin.SetScanResult(300, 2, hasErrors: false);
        vm.CleanupItems.Add(bin);

        for (var i = 0; i < 2; i++)
        {
            await vm.ScanCommand.ExecuteAsync(null);
            Assert.True(vm.HasScanErrors);
            Assert.False(vm.IsAllScanned);
            Assert.True(bin.IsSelected);
            Assert.False(bin.ShowActions);
            Assert.False(vm.CanClean);
            Assert.False(vm.IsScanning);
            Assert.Equal(0, vm.TotalSizeBytes);
            Assert.Equal(0, vm.TotalFileCount);
        }

        await vm.ScanCommand.ExecuteAsync(null);
        Assert.False(vm.HasScanErrors);
        Assert.True(vm.IsAllScanned);
        Assert.True(vm.CanClean);
        Assert.Equal(600, vm.TotalSelectedSizeBytes);
        Assert.Equal(1, vm.TotalSelectedFileCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Scan_BlocksOtherScansAndCleanupUntilTheReadFinishes(bool refreshFirst)
    {
        using var release = new ManualResetEventSlim();
        var reads = 0;
        var emptyCalls = 0;
        var token = TestContext.Current.CancellationToken;
        var service = new DiskCleanupService(
            NullLogger<DiskCleanupService>.Instance,
            Path.GetTempPath(),
            () =>
            {
                if (Interlocked.Increment(ref reads) > 1)
                    return (new(0, 0), 0);
                release.Wait(token);
                return (new(300, 1), 0);
            },
            () =>
            {
                emptyCalls++;
                return (true, 0);
            }
        );
        var dialogs = new StubContentDialogService();
        var vm = NewViewModel(dialog: dialogs, service: service);
        var bin = DiskCleanupService.GetCleanupItems().Single(item => item.Id == "RecycleBin");
        bin.SetScanResult(100, 1, hasErrors: false);
        vm.CleanupItems.Add(bin);

        Task Scan(bool row) =>
            row ? vm.RefreshItemCommand.ExecuteAsync(bin) : vm.ScanCommand.ExecuteAsync(null);

        var pending = Scan(refreshFirst);
        try
        {
            Assert.True(vm.IsScanning);
            Assert.True(bin.IsScanning);
            Assert.False(vm.CanClean);
            await Scan(!refreshFirst);
            await vm.CleanSelectedCommand.ExecuteAsync(null);
            await vm.CleanItemCommand.ExecuteAsync(bin);
            Assert.Empty(dialogs.Shown);
            Assert.Equal(0, emptyCalls);
        }
        finally
        {
            release.Set();
            await pending;
        }
        Assert.Equal(1, reads);
        Assert.Equal(300, vm.TotalSelectedSizeBytes);
        Assert.True(vm.CanClean);

        await Scan(!refreshFirst);
        Assert.Equal(2, reads);
        Assert.False(vm.IsScanning);
        Assert.False(bin.IsScanning);
        Assert.False(bin.IsSelected);
        Assert.Equal(0, vm.TotalSizeBytes);
    }

    [Fact]
    public async Task RefreshItemCommand_PreservesSelectionOfAnUnrelatedFailedItem()
    {
        var vm = NewViewModel();
        var empty = new CleanupItem
        {
            Id = "Empty",
            Path = Path.Combine(Path.GetTempPath(), $"optimizerDuck_Missing_{Guid.NewGuid():N}"),
            Icon = SymbolRegular.Document24,
            IsSelected = true,
        };
        var failed = DiskCleanupService.GetCleanupItems().Single(item => item.Id == "RecycleBin");
        failed.IsScanned = true;
        failed.IsSelected = true;
        vm.CleanupItems.Add(failed);
        vm.CleanupItems.Add(empty);

        await vm.RefreshItemCommand.ExecuteAsync(empty);

        Assert.False(empty.IsSelected);
        Assert.True(failed.IsSelected);
        Assert.Equal(0, vm.SelectedCount);
        Assert.False(vm.IsAllSelected);
    }

    [Fact]
    public async Task CleanItemCommand_IgnoresNullZeroSizeAndBusyStates()
    {
        var snackbar = new StubSnackbarService();
        var vm = NewViewModel(snackbar: snackbar);
        var missingDir = Path.Combine(
            Path.GetTempPath(),
            $"optimizerDuck_VmMissing_{Guid.NewGuid():N}"
        );
        var item = new CleanupItem
        {
            Id = "TempFiles",
            NameKey = "Temp Files",
            DescriptionKey = "Temp Description",
            Path = missingDir,
            Icon = SymbolRegular.Document24,
            SizeBytes = 1024,
            IsSelected = true,
            IsScanned = true,
        };

        await vm.CleanItemCommand.ExecuteAsync(null);
        Assert.False(vm.IsCleaning);
        Assert.False(vm.IsScanning);

        vm.IsCleaning = true;
        await vm.CleanItemCommand.ExecuteAsync(item);
        await vm.ScanCommand.ExecuteAsync(null);
        await vm.RefreshItemCommand.ExecuteAsync(item);
        Assert.True(item.IsSelected);
        Assert.Empty(snackbar.Shown);

        vm.IsCleaning = false;
        vm.IsScanning = true;
        await vm.CleanItemCommand.ExecuteAsync(item);
        await vm.RefreshItemCommand.ExecuteAsync(item);
        Assert.True(item.IsSelected);
        Assert.Empty(snackbar.Shown);

        vm.IsScanning = false;
        item.SizeBytes = 0;
        await vm.CleanItemCommand.ExecuteAsync(item);
        Assert.Empty(snackbar.Shown);
    }

    [Fact]
    public void IsCleaningAndIsScanning_NotifyCanCleanChanges()
    {
        var vm = NewViewModel();
        vm.CleanupItems.Add(
            new CleanupItem
            {
                Id = "TempFiles",
                NameKey = "Temp Files",
                DescriptionKey = "Temp Description",
                Path = string.Empty,
                Icon = SymbolRegular.Document24,
                SizeBytes = 512,
                IsSelected = true,
                IsScanned = true,
            }
        );

        Assert.True(vm.CanClean);

        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        vm.IsCleaning = true;
        Assert.False(vm.CanClean);
        Assert.Contains(nameof(DiskCleanupViewModel.CanClean), notified);

        notified.Clear();
        vm.IsCleaning = false;
        Assert.True(vm.CanClean);
        Assert.Contains(nameof(DiskCleanupViewModel.CanClean), notified);

        notified.Clear();
        vm.IsScanning = true;
        Assert.False(vm.CanClean);
        Assert.Contains(nameof(DiskCleanupViewModel.CanClean), notified);

        notified.Clear();
        vm.IsScanning = false;
        Assert.True(vm.CanClean);
        Assert.Contains(nameof(DiskCleanupViewModel.CanClean), notified);
    }

    [Fact]
    public async Task CleanItemCommand_TogglesCleaningAndScanningStatesAndClearsSelection()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"optimizerDuck_CleanItemVm_{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(tempRoot);
        var tempFile = Path.Combine(tempRoot, "stale.tmp");
        await File.WriteAllTextAsync(tempFile, "123456", TestContext.Current.CancellationToken);

        try
        {
            await RunInStaThreadAsync(async () =>
            {
                var snackbar = new StubSnackbarService();
                var vm = NewViewModel(
                    snackbar: snackbar,
                    dialog: StubContentDialogService.Accept()
                );
                var item = new CleanupItem
                {
                    Id = "TempFiles",
                    NameKey = "Temp Files",
                    DescriptionKey = "Temp Description",
                    Path = tempRoot,
                    Icon = SymbolRegular.Document24,
                    SizeBytes = 6,
                    FileCount = 1,
                    IsSelected = true,
                    IsScanned = true,
                };
                vm.CleanupItems.Add(item);

                var unrelated = new CleanupItem
                {
                    Id = "Other",
                    Path = Path.Combine(tempRoot, "Missing"),
                    Icon = SymbolRegular.Document24,
                    SizeBytes = 12,
                    IsSelected = true,
                    IsScanned = true,
                };
                vm.CleanupItems.Add(unrelated);

                var cleaningStates = new List<bool>();
                var scanningStates = new List<bool>();
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(DiskCleanupViewModel.IsCleaning))
                        cleaningStates.Add(vm.IsCleaning);
                    else if (e.PropertyName == nameof(DiskCleanupViewModel.IsScanning))
                        scanningStates.Add(vm.IsScanning);
                };

                await vm.CleanItemCommand.ExecuteAsync(item);

                Assert.False(File.Exists(tempFile));
                Assert.False(item.IsSelected);
                Assert.False(unrelated.IsSelected);
                Assert.False(vm.IsCleaning);
                Assert.False(vm.IsScanning);
                Assert.Equal(ControlAppearance.Success, Assert.Single(snackbar.Shown).Appearance);
                var record = Assert.IsType<ChangeRecord>(
                    ChangeRecordStore.TryRead(ToolSubjects.DiskCleanup.Id)
                );
                Assert.Equal("Success", record.Outcome);
                Assert.Equal(ChangeKind.Irreversible, Assert.Single(record.Steps).Kind);
                Assert.False(await RevertManager.IsAppliedAsync(ToolSubjects.DiskCleanup.Id));
                Assert.Equal([true, false], cleaningStates);
                Assert.Equal([true, false], scanningStates);
            });
        }
        finally
        {
            File.Delete(ChangeRecordStore.PathFor(ToolSubjects.DiskCleanup.Id));
            if (Directory.Exists(tempRoot))
            {
                try
                {
                    Directory.Delete(tempRoot, true);
                }
                catch { }
            }
        }
    }

    private const int AccessDenied = unchecked((int)0x80070005);

    [Theory]
    [InlineData(ContentDialogResult.None, false)]
    [InlineData(ContentDialogResult.Primary, true)]
    [InlineData(ContentDialogResult.Primary, false)]
    public Task CleanItemCommand_OnlyEmptiesTheNamedBinAfterExplicitConfirmation(
        ContentDialogResult result,
        bool cancel
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var decision = new TaskCompletionSource<ContentDialogResult>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var dialogs = new StubContentDialogService { Response = decision.Task };
            var reads = 0;
            var emptyCalls = 0;
            var service = new DiskCleanupService(
                NullLogger<DiskCleanupService>.Instance,
                Path.GetTempPath(),
                () =>
                {
                    reads++;
                    return emptyCalls == 0 ? (new(600, 1), 0) : (new(0, 0), 0);
                },
                () =>
                {
                    emptyCalls++;
                    return (true, 0);
                }
            );
            var vm = NewViewModel(dialog: dialogs, service: service);
            var bin = DiskCleanupService.GetCleanupItems().Single(item => item.Id == "RecycleBin");
            bin.SetScanResult(600, 1, hasErrors: false);
            vm.CleanupItems.Add(bin);
            bin.IsSelected = false;
            var history = ChangeRecordStore.PathFor(ToolSubjects.DiskCleanup.Id);
            var previousWrite = File.GetLastWriteTimeUtc(history);
            Assert.Empty(dialogs.Shown);
            Assert.Equal(0, emptyCalls);

            try
            {
                var pending = vm.CleanItemCommand.ExecuteAsync(bin);
                Assert.True(vm.IsCleaning);
                Assert.False(bin.IsCleaning);
                var prompt = Assert.Single(dialogs.Shown);
                Assert.Equal(ContentDialogButton.Close, prompt.DefaultButton);
                Assert.Equal(bin.Name, prompt.Title);
                var content = Assert.IsType<DiskCleanupConfirmationDialog>(prompt.Content);
                var confirmation = Assert.IsType<DiskCleanupConfirmationDialogViewModel>(
                    content.DataContext
                );
                var row = Assert.Single(confirmation.Items);
                Assert.Equal(bin.Name, row.Name);
                Assert.Equal(
                    Loc.Instance["DiskCleanup.Item.RecycleBin.Description"],
                    row.Description
                );
                Assert.Equal(600, row.SizeBytes);
                Assert.Equal(0, reads);
                Assert.Equal(0, emptyCalls);

                if (cancel)
                    vm.CleanItemCommand.Cancel();
                decision.SetResult(result);
                await pending;

                Assert.False(vm.IsCleaning);
                Assert.False(bin.IsSelected);
                var confirmed = !cancel && result == ContentDialogResult.Primary;
                Assert.Equal(confirmed ? 1 : 0, emptyCalls);
                Assert.Equal(confirmed ? 0 : 600, bin.SizeBytes);
                if (!confirmed)
                {
                    Assert.Equal(0, reads);
                    Assert.Equal(previousWrite, File.GetLastWriteTimeUtc(history));
                }
            }
            finally
            {
                if (File.Exists(history) && result == ContentDialogResult.Primary && !cancel)
                    File.Delete(history);
            }
        });

    [Fact]
    public Task CleanSelectedCommand_WarnsAboutPartialWindowsUpdateTotalsBeforeDeleting() =>
        RunInStaThreadAsync(async () =>
        {
            var root = Directory.CreateTempSubdirectory("optimizerDuck_Downloads_");
            try
            {
                var file = Path.Combine(root.FullName, "recent");
                await File.WriteAllTextAsync(file, "abc", TestContext.Current.CancellationToken);
                var item = new CleanupItem
                {
                    Id = "WindowsUpdate",
                    NameKey = "DiskCleanup.Item.WindowsUpdate",
                    DescriptionKey = "DiskCleanup.Item.WindowsUpdate.Description",
                    Path = root.FullName,
                    Icon = SymbolRegular.ArrowDownload24,
                };
                item.SetScanResult(3, 1, hasErrors: true);
                var dialogs = new StubContentDialogService();
                var vm = NewViewModel(dialog: dialogs);
                vm.CleanupItems.Add(item);
                Assert.True(vm.HasScanErrors);
                Assert.False(vm.IsAllScanned);
                Assert.Equal(3, vm.TotalSelectedSizeBytes);

                await vm.CleanSelectedCommand.ExecuteAsync(null);

                var dialog = Assert.Single(dialogs.Shown);
                var content = Assert.IsType<DiskCleanupConfirmationDialog>(dialog.Content);
                var confirmation = Assert.IsType<DiskCleanupConfirmationDialogViewModel>(
                    content.DataContext
                );
                Assert.Contains(
                    Loc.Instance["DiskCleanup.Scan.Incomplete"],
                    confirmation.SummaryText
                );
                var row = Assert.Single(confirmation.Items);
                Assert.Equal(item.Path, row.Path);
                Assert.Equal(item.Description, row.Description);
                Assert.True(File.Exists(file));
                Assert.True(item.IsSelected);
            }
            finally
            {
                root.Delete(recursive: true);
            }
        });

    [Theory]
    [InlineData(null, null, false, "Failed", ControlAppearance.Danger, 0)]
    [InlineData(0, 0, false, "NothingToDo", ControlAppearance.Secondary, 0)]
    [InlineData(2, 2, false, "Failed", ControlAppearance.Danger, 1)]
    [InlineData(2, 1, false, "PartialSuccess", ControlAppearance.Caution, 1)]
    [InlineData(2, 1, true, "PartialSuccess", ControlAppearance.Caution, 1)]
    [InlineData(2, 0, true, "Success", ControlAppearance.Success, 1)]
    public Task CleanItemCommand_PresentsRecycleBinOutcomeAndPersistsNativeFailure(
        int? before,
        int? after,
        bool emptySucceeded,
        string outcome,
        ControlAppearance appearance,
        int expectedEmptyCalls
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var id = ToolSubjects.DiskCleanup.Id;
            var emptyCalls = 0;
            RecycleBinService.RecycleBinTotals? Totals(int? count) =>
                count is { } n ? new RecycleBinService.RecycleBinTotals(n * 600L, n) : null;

            var service = new DiskCleanupService(
                NullLogger<DiskCleanupService>.Instance,
                Path.GetTempPath(),
                () =>
                    emptyCalls == 0
                        ? (Totals(before), before is null ? AccessDenied : 0)
                        : (Totals(after), 0),
                () =>
                {
                    emptyCalls++;
                    return (emptySucceeded, emptySucceeded ? 0 : AccessDenied);
                }
            );
            var snackbar = new StubSnackbarService();
            var vm = NewViewModel(
                snackbar: snackbar,
                dialog: StubContentDialogService.Accept(),
                service: service
            );
            var item = DiskCleanupService.GetCleanupItems().Single(item => item.Id == "RecycleBin");
            item.IsSelected = true;
            item.IsScanned = true;
            item.SizeBytes = 9_999;
            vm.CleanupItems.Add(item);

            try
            {
                await vm.CleanItemCommand.ExecuteAsync(item);

                var notice = Assert.Single(snackbar.Shown);
                Assert.Equal(appearance, notice.Appearance);
                var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(id));
                Assert.Equal(outcome, record.Outcome);
                Assert.Equal(expectedEmptyCalls, emptyCalls);
                Assert.Equal(after.GetValueOrDefault() * 600L, item.SizeBytes);
                Assert.False(await RevertManager.IsAppliedAsync(id));
                Assert.Equal(outcome is "Failed" or "PartialSuccess", item.IsSelected);
                Assert.Equal(item.IsSelected && after > 0 ? 1 : 0, vm.SelectedCount);

                if (outcome == "NothingToDo")
                    Assert.Equal(ChangeKind.Skip, Assert.Single(record.Steps).Kind);
                if (before is null || (!emptySucceeded && expectedEmptyCalls > 0))
                    Assert.Contains(record.Steps, step =>
                        !step.Ok
                        && step.Kind == ChangeKind.Refused
                        && step.NativeErrorCode == AccessDenied
                    );
                if (outcome is "PartialSuccess" or "Success")
                {
                    Assert.Contains(record.Steps, step =>
                        step.Ok && step.Kind == ChangeKind.Irreversible
                    );
                    Assert.Contains(
                        CleanupItem.FormatBytes((before!.Value - after!.Value) * 600L),
                        notice.Message
                    );
                }
            }
            finally
            {
                File.Delete(ChangeRecordStore.PathFor(id));
            }
        });

    private static Task RunInStaThreadAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher)
            );
            var frame = new DispatcherFrame();

            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await action();
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
                finally
                {
                    frame.Continue = false;
                }
            });

            Dispatcher.PushFrame(frame);
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private sealed class StubSnackbarService : ISnackbarService
    {
        public List<(string Title, string Message, ControlAppearance Appearance)> Shown { get; } =
        [];
        public TimeSpan DefaultTimeOut { get; set; } = TimeSpan.FromSeconds(3);

        public SnackbarPresenter? GetSnackbarPresenter() => null;

        public void SetSnackbarPresenter(SnackbarPresenter presenter) { }

        public void Show(
            string title,
            string message,
            ControlAppearance appearance,
            IconElement? icon,
            TimeSpan timeout
        ) => Shown.Add((title, message, appearance));
    }

    private sealed class StubContentDialogService : IContentDialogService
    {
        public List<ContentDialog> Shown { get; } = [];
        public Task<ContentDialogResult> Response { get; init; } =
            Task.FromResult(ContentDialogResult.None);

        public static StubContentDialogService Accept() =>
            new() { Response = Task.FromResult(ContentDialogResult.Primary) };

        public Task<ContentDialogResult> ShowAsync(
            ContentDialog dialog,
            CancellationToken cancellationToken
        )
        {
            Shown.Add(dialog);
            return Response.WaitAsync(cancellationToken);
        }

        public ContentPresenter? GetDialogHost() => null;

        public ContentDialogHost? GetDialogHostEx() => null;

        public void SetDialogHost(ContentDialogHost dialogHost) { }

        public void SetDialogHost(ContentPresenter contentPresenter) { }

        public ContentPresenter? GetContentPresenter() => null;

        public void SetContentPresenter(ContentPresenter contentPresenter) { }
    }
}
