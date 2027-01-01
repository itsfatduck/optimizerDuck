using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Services.System;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.ViewModels;

public class StartupManagerViewModelTests
{
    private static readonly StartupTask Updater = new()
    {
        TaskName = "Browser maintenance",
        TaskPath = @"\Vendor\",
        Description = "Keeps the browser current",
        ActionSummary = @"""C:\Program Files\Vendor\updater.exe"" --wake --system",
    };

    private static readonly StartupTask Backup = new()
    {
        TaskName = "Archive",
        TaskPath = @"\",
        ActionSummary = @"D:\Tools\backup.exe --wake",
        IsEnabled = true,
    };

    private static readonly StartupTask Scanner = new()
    {
        TaskName = "Scan",
        TaskPath = @"\Microsoft\Windows\Scan\",
        ActionSummary = @"C:\Windows\System32\scan.exe --wake",
    };

    private static readonly StartupTask WithoutAction = new()
    {
        TaskName = "No action",
        TaskPath = @"\",
        ActionSummary = null,
    };

    private static readonly StartupTask EmptyAction = new()
    {
        TaskName = "Empty action",
        TaskPath = @"\",
        ActionSummary = string.Empty,
    };

    [Theory]
    [InlineData("--wake --system")]
    [InlineData("updater.exe")]
    [InlineData(@"program files\vendor")]
    [InlineData("  UPDATER.EXE  ")]
    public Task TaskSearchText_MatchesCommandOnly_ShowsTheTask(string search) =>
        WithTasksAsync(vm =>
        {
            vm.TaskSearchText = search;

            Assert.Equal([Updater], vm.Tasks);
            Assert.True(vm.HasResults);
        });

    [Theory]
    [InlineData("maintenance")]
    [InlineData("keeps the browser")]
    [InlineData(@"\vendor\")]
    public Task TaskSearchText_MatchesNameDescriptionOrFolder_StillShowsTheTask(string search) =>
        WithTasksAsync(vm =>
        {
            vm.TaskSearchText = search;

            Assert.Contains(Updater, vm.Tasks);
        });

    [Fact]
    public Task TaskSearchText_TasksWithoutCommand_AreFilteredWithoutFailing() =>
        WithTasksAsync(vm =>
        {
            vm.TaskSearchText = "action";
            Assert.Equal([EmptyAction, WithoutAction], vm.Tasks);

            vm.TaskSearchText = "not there";
            Assert.Empty(vm.Tasks);
            Assert.False(vm.HasResults);
        });

    [Fact]
    public Task TaskSearchText_MatchesSeveralCommands_KeepsSortOrderAndMicrosoftFilter() =>
        WithTasksAsync(vm =>
        {
            vm.TaskSearchText = "--wake";
            Assert.Equal([Backup, Updater], vm.Tasks);

            vm.TaskSortByIndex = 2;
            vm.HideMicrosoftTasks = false;
            Assert.Equal([Backup, Scanner, Updater], vm.Tasks);

            vm.TaskSearchText = string.Empty;
            Assert.Equal(5, vm.Tasks.Count);
        });

    private static Task WithTasksAsync(Action<StartupManagerViewModel> assert) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new ContentDialogService();
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                new ToolRunPresenter(
                    TestRunner.New(),
                    dialogs,
                    new SnackbarService(),
                    NullLogger<ToolRunPresenter>.Instance
                ),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([])),
                ScanTasksAsync = () =>
                    Task.FromResult(
                        new StartupScan<StartupTask>([
                            Updater,
                            Backup,
                            Scanner,
                            WithoutAction,
                            EmptyAction,
                        ])
                    ),
                HideMicrosoftTasks = true,
            };
            await vm.OnNavigatedToAsync();
            Assert.Equal(4, vm.Tasks.Count);

            assert(vm);
        });
}
