using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.Services.UI;

/// <summary>
///     Pins what a tool run reports: a failure with nothing to retry goes to a snackbar, a retry
///     runs under the run's own subject, and a dialog that cannot be built never stops the run.
/// </summary>
/// <remarks>
///     Wpf.Ui's boxes resolve theme resources this host does not load, so a presenter that needs
///     one is exercised as the degraded path. Retries go through
///     <see cref="ToolRunPresenter.RetryAsync" />.
/// </remarks>
public class ToolRunPresenterTests
{
    private const string FailureTitle = "Error";

    [Fact]
    public Task RefreshAsync_StartupScanPending_BlocksTogglesUntilPublicationAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var scan = new TaskCompletionSource<StartupScan<StartupApp>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var app = new StartupApp
            {
                Name = "Fixture",
                Location = StartupAppLocation.RegistryHKCURun,
                PathOrKey = string.Empty,
            };
            var task = new StartupTask { TaskName = "Fixture", TaskPath = "\\" };
            var reads = 0;
            var writes = 0;
            Task<OpResult> UnexpectedWriteAsync()
            {
                writes++;
                return Task.FromResult(OpResult.Fail("Unexpected toggle during refresh"));
            }
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, new FakeSnackbarService()),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                ScanAppsAsync = () =>
                    ++reads == 1 ? Task.FromResult(new StartupScan<StartupApp>([app])) : scan.Task,
                ScanTasksAsync = () => Task.FromResult(new StartupScan<StartupTask>([task])),
                SetAppEnabledAsync = (_, _, _) => UnexpectedWriteAsync(),
                SetTaskEnabledAsync = (_, _, _) => UnexpectedWriteAsync(),
                InventoryRevisions = new CrossPageEventBus(),
            };
            await vm.OnNavigatedToAsync();
            Assert.True(vm.HasData);
            Assert.True(vm.ToggleAppCommand.CanExecute(app));
            Assert.True(vm.ToggleTaskCommand.CanExecute(task));
            var refresh = vm.RefreshCommand.ExecuteAsync(null);
            Assert.True(vm.IsLoading);
            Assert.False(vm.HasData);
            Assert.Same(app, Assert.Single(vm.Apps));
            Assert.Same(task, Assert.Single(vm.Tasks));
            Assert.False(vm.ToggleAppCommand.CanExecute(app));
            Assert.False(vm.ToggleTaskCommand.CanExecute(task));
            await vm.ToggleAppCommand.ExecuteAsync(app);
            await vm.ToggleTaskCommand.ExecuteAsync(task);
            scan.SetResult(new([app]));
            await refresh;

            Assert.False(app.IsEnabled);
            Assert.False(task.IsEnabled);
            Assert.Equal(0, writes);
            Assert.False(vm.IsLoading);
            Assert.True(vm.HasData);
            Assert.True(vm.ToggleAppCommand.CanExecute(app));
            Assert.True(vm.ToggleTaskCommand.CanExecute(task));
        });

    [Fact]
    public Task OnNavigatedToAsync_StartupTasksChanged_HidesOldRowsUntilPublicationAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var revisions = new CrossPageEventBus();
            var scan = new TaskCompletionSource<StartupScan<StartupTask>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var old = new StartupTask { TaskName = "Old", TaskPath = "\\" };
            var reads = 0;
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, new FakeSnackbarService()),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([])),
                ScanTasksAsync = () =>
                    ++reads == 1 ? Task.FromResult(new StartupScan<StartupTask>([old])) : scan.Task,
            };

            await vm.OnNavigatedToAsync();
            await vm.OnNavigatedFromAsync();
            revisions.NotifyScheduledTasksChanged();
            var visible = new List<bool>();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.HasData))
                    visible.Add(vm.HasData);
            };
            var returning = vm.OnNavigatedToAsync();
            Assert.True(vm.IsLoading);
            Assert.False(vm.HasData);
            Assert.Same(old, Assert.Single(vm.Tasks));
            Assert.False(Assert.Single(visible));

            scan.SetResult(new([new StartupTask { TaskName = "New", TaskPath = "\\" }]));
            await returning;
            Assert.True(vm.HasData);
            Assert.True(visible[^1]);
            Assert.Equal("New", Assert.Single(vm.Tasks).TaskName);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshAsync_StartupScanFailed_BlocksOnlyStaleRowsUntilReentryAsync(
        bool failApps
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var appReads = 0;
            var taskReads = 0;
            var writes = 0;
            Task<OpResult> WriteAsync()
            {
                writes++;
                return Task.FromResult(OpResult.Fail("Unexpected write to a cached row"));
            }

            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, snackbar),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () =>
                    ++appReads == 2 && failApps
                        ? throw new IOException()
                        : Task.FromResult(
                            new StartupScan<StartupApp>([
                                new()
                                {
                                    Name = "Fixture",
                                    Location = StartupAppLocation.RegistryHKCURun,
                                    PathOrKey = string.Empty,
                                },
                            ])
                        ),
                ScanTasksAsync = () =>
                    ++taskReads == 2 && !failApps
                        ? Task.FromException<StartupScan<StartupTask>>(new IOException())
                        : Task.FromResult(
                            new StartupScan<StartupTask>([
                                new() { TaskName = "Fixture", TaskPath = "\\" },
                            ])
                        ),
                SetAppEnabledAsync = (_, _, _) => WriteAsync(),
                SetTaskEnabledAsync = (_, _, _) => WriteAsync(),
                ReadTaskState = _ => new(null, TaskEnabledState.Unknown),
            };

            await vm.OnNavigatedToAsync();
            var app = Assert.Single(vm.Apps);
            var task = Assert.Single(vm.Tasks);
            await vm.RefreshCommand.ExecuteAsync(null);

            Assert.False(vm.IsLoading);
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            Assert.Equal(!failApps, vm.ToggleAppCommand.CanExecute(Assert.Single(vm.Apps)));
            Assert.Equal(failApps, vm.ToggleTaskCommand.CanExecute(Assert.Single(vm.Tasks)));
            if (failApps)
                Assert.Same(app, Assert.Single(vm.Apps));
            else
                Assert.Same(task, Assert.Single(vm.Tasks));
            await vm.ToggleAppCommand.ExecuteAsync(app);
            await vm.ToggleTaskCommand.ExecuteAsync(task);
            Assert.Equal(0, writes);
            AssertStartupScanWarning(snackbar);

            await vm.OnNavigatedFromAsync();
            await vm.OnNavigatedToAsync();
            Assert.Equal(failApps ? 3 : 2, appReads);
            Assert.Equal(failApps ? 2 : 3, taskReads);
            Assert.True(vm.ToggleAppCommand.CanExecute(Assert.Single(vm.Apps)));
            Assert.True(vm.ToggleTaskCommand.CanExecute(Assert.Single(vm.Tasks)));
            Assert.Empty(dialogs.ShownTitles);
            Assert.Single(snackbar.Shown);
        });

    [Fact]
    public Task StartupScan_EmptyFailure_RemainsDistinctUntilRefreshSucceedsAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var reads = 0;
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, snackbar),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([], ++reads > 1)),
                ScanTasksAsync = () => Task.FromResult(new StartupScan<StartupTask>([])),
            };

            await vm.OnNavigatedToAsync();
            Assert.True(vm.IsScanIncomplete);
            Assert.False(vm.HasData);
            Assert.False(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            AssertStartupScanWarning(snackbar);

            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.False(vm.IsScanIncomplete);
            Assert.False(vm.HasData);
            Assert.Single(snackbar.Shown);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task StartupScan_PartialResults_RetriesOnlyTheIncompleteSectionAsync(bool partialApps) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var appReads = 0;
            var taskReads = 0;
            static StartupApp App(string name) =>
                new()
                {
                    Name = name,
                    Location = StartupAppLocation.RegistryHKCURun,
                    PathOrKey = string.Empty,
                };
            static ScheduledTaskModel TaskRow(string name) =>
                new()
                {
                    Name = name,
                    Path = "\\",
                    FullPath = "\\" + name,
                    HasLogonTrigger = true,
                };

            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, snackbar),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () =>
                {
                    var complete = ++appReads != 1 || !partialApps;
                    return Task.FromResult(
                        new StartupScan<StartupApp>(
                            complete ? [App("A"), App("B")] : [App("A")],
                            complete
                        )
                    );
                },
                ScanTasksAsync = () =>
                {
                    var complete = ++taskReads != 1 || partialApps;
                    return Task.FromResult(
                        StartupManagerService.BuildStartupTasks(
                            new ScheduledTaskScan(
                                complete ? [TaskRow("A"), TaskRow("B")] : [TaskRow("A")],
                                complete
                            )
                        )
                    );
                },
            };

            await vm.OnNavigatedToAsync();
            Assert.Equal(1, appReads);
            Assert.Equal(1, taskReads);
            Assert.Equal(partialApps ? 1 : 2, vm.Apps.Count);
            Assert.Equal(partialApps ? 2 : 1, vm.Tasks.Count);
            Assert.True(vm.ToggleAppCommand.CanExecute(vm.Apps[0]));
            Assert.True(vm.ToggleTaskCommand.CanExecute(vm.Tasks[0]));
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            AssertStartupScanWarning(snackbar);

            await vm.OnNavigatedFromAsync();
            await vm.OnNavigatedToAsync();
            await vm.OnNavigatedToAsync();
            Assert.Equal(partialApps ? 2 : 1, appReads);
            Assert.Equal(partialApps ? 1 : 2, taskReads);
            Assert.Equal(["A", "B"], vm.Apps.Select(a => a.Name));
            Assert.Equal(["A", "B"], vm.Tasks.Select(t => t.TaskName));
            Assert.Single(snackbar.Shown);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public Task StartupAppToggle_UnconfirmedWrite_UsesObservedStateAsync(
        bool? observed,
        bool throws
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var app = new StartupApp
            {
                Name = "Fixture",
                Location = StartupAppLocation.RegistryHKCURun,
                PathOrKey = string.Empty,
            };
            var writes = 0;
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, snackbar),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([app])),
                ScanTasksAsync = () => Task.FromResult(new StartupScan<StartupTask>([])),
                SetAppEnabledAsync = (call, _, _) =>
                {
                    writes++;
                    call.Changes.Add("Fixture", "Enable", true);
                    return Task.FromResult(OpResult.Success());
                },
                ReadAppState = _ => throws ? throw new UnauthorizedAccessException() : observed,
            };
            try
            {
                await vm.OnNavigatedToAsync();
                await vm.ToggleAppCommand.ExecuteAsync(app);
                Assert.False(app.IsEnabled);
                Assert.Equal(observed.HasValue, app.IsStateKnown);
                Assert.Equal(observed.HasValue, vm.ToggleAppCommand.CanExecute(app));
                var key = observed.HasValue
                    ? "Optimization.Apply.Error.Failed"
                    : "Optimization.Apply.Error.Unknown";
                Assert.Equal(Loc.Instance[key, app.Name], Assert.Single(snackbar.Shown).Message);
                if (!app.IsStateKnown)
                    await vm.ToggleAppCommand.ExecuteAsync(app);
                Assert.Equal(1, writes);
            }
            finally
            {
                Cleanup(ToolSubjects.StartupManagerApps.Id);
            }
        });

    [Theory]
    [InlineData(null, true, true, false, 1, "Success", ChangeKind.Change)]
    [InlineData(null, true, false, false, null, "NothingToDo", ChangeKind.Skip)]
    [InlineData(2, false, false, false, 2, "NothingToDo", ChangeKind.Skip)]
    [InlineData(4, true, false, false, 4, "Failed", ChangeKind.Refused)]
    [InlineData(2, true, false, true, 2, "Failed", ChangeKind.Change)]
    public Task StartupAppToggle_RecordsOutcomeAndRestoresTheToggleOnFailure(
        int? before,
        bool isEnabled,
        bool manifestEnabled,
        bool denyWrite,
        int? after,
        string outcome,
        ChangeKind kind
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var id = ToolSubjects.StartupManagerApps.Id;
            var path = $@"Software\TestOptimizerDuckStartup_{Guid.NewGuid():N}";
            using var key = Registry.CurrentUser.CreateSubKey(path + @"\FixtureTask");
            using var identity = WindowsIdentity.GetCurrent();
            var deny = new RegistryAccessRule(
                identity.User!,
                RegistryRights.SetValue,
                AccessControlType.Deny
            );
            var acl = key.GetAccessControl();
            try
            {
                if (before is int state)
                    key.SetValue("State", state, RegistryValueKind.DWord);
                if (denyWrite)
                {
                    acl.AddAccessRule(deny);
                    key.SetAccessControl(acl);
                }

                var dialogs = new FakeContentDialogService();
                var snackbar = new FakeSnackbarService();
                var app = new StartupApp
                {
                    Name = "Fixture startup app",
                    Location = StartupAppLocation.UwpStartupTask,
                    PathOrKey = $@"HKEY_CURRENT_USER\{path}",
                    OriginalValueNameOrFileName = "FixtureTask",
                    ManifestEnabled = manifestEnabled,
                    IsEnabled = isEnabled,
                };

                var vm = new StartupManagerViewModel(
                    new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                    NewPresenter(dialogs, snackbar),
                    dialogs,
                    NullLogger<StartupManagerViewModel>.Instance
                )
                {
                    InventoryRevisions = new CrossPageEventBus(),
                    ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([app])),
                    ScanTasksAsync = () => Task.FromResult(new StartupScan<StartupTask>([])),
                };
                await vm.OnNavigatedToAsync();
                var toggle = new TestSwitch
                {
                    DataContext = app,
                    Command = vm.ToggleAppCommand,
                    CommandParameter = app,
                };
                toggle.SetBinding(
                    ToggleSwitch.IsCheckedProperty,
                    new Binding(nameof(app.IsEnabled)) { Mode = BindingMode.OneWay }
                );
                toggle.SetBinding(
                    ToggleSwitch.IsBusyProperty,
                    new Binding(nameof(vm.ToggleAppCommand.IsRunning))
                    {
                        Source = vm.ToggleAppCommand,
                    }
                );
                toggle.PerformClick();
                await Assert.IsAssignableFrom<Task>(vm.ToggleAppCommand.ExecutionTask);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(app.IsEnabled, toggle.IsChecked);
                Assert.True(toggle.IsEnabled);
                Assert.False(toggle.IsBusy);
                Assert.NotNull(toggle.GetBindingExpression(ToggleSwitch.IsCheckedProperty));

                var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(id));
                Assert.Equal(outcome, record.Outcome);
                Assert.Equal(kind, Assert.Single(record.Steps).Kind);
                Assert.Equal(after, key.GetValue("State"));
                Assert.False(await RevertManager.IsAppliedAsync(id));
                Assert.Empty(dialogs.ShownTitles);
                if (outcome == "Failed")
                {
                    Assert.Equal(isEnabled, app.IsEnabled);
                    var notice = Assert.Single(snackbar.Shown);
                    Assert.Equal(app.Name, notice.Title);
                    Assert.Equal(
                        kind == ChangeKind.Refused
                            ? Loc.Instance["Optimizer.Details.Step.Refused"]
                            : Loc.Instance["Optimization.Apply.Error.Failed", app.Name],
                        notice.Message
                    );
                }
                else
                {
                    Assert.Equal(!isEnabled, app.IsEnabled);
                    Assert.Empty(snackbar.Shown);
                }
            }
            finally
            {
                if (denyWrite)
                {
                    acl.RemoveAccessRuleSpecific(deny);
                    key.SetAccessControl(acl);
                }
                Registry.CurrentUser.DeleteSubKeyTree(path);
                Cleanup(id);
            }
        });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public Task ToggleAsync_StatusSortSelectedDuringFailedWrite_RestoresStartupOrderAsync(
        bool app,
        bool recordFailure
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var release = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            async Task<OpResult> DenyAsync(OpCall call)
            {
                await release.Task;
                if (recordFailure)
                    call.Changes.Add("Z", "Toggle", false, kind: ChangeKind.Refused);
                return OpResult.Fail("Denied");
            }

            static StartupApp App(string name) =>
                new()
                {
                    Name = name,
                    Location = StartupAppLocation.RegistryHKCURun,
                    PathOrKey = string.Empty,
                };
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, snackbar),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanAppsAsync = () =>
                    Task.FromResult(new StartupScan<StartupApp>([App("A"), App("Z")])),
                ScanTasksAsync = () =>
                    Task.FromResult(
                        new StartupScan<StartupTask>([
                            new() { TaskName = "A", TaskPath = "\\" },
                            new() { TaskName = "Z", TaskPath = "\\" },
                        ])
                    ),
                ReadAppState = _ => false,
                SetAppEnabledAsync = (call, _, _) => DenyAsync(call),
                SetTaskEnabledAsync = (call, _, _) => DenyAsync(call),
                ReadTaskState = _ => new("Disabled", TaskEnabledState.Disabled),
            };
            await vm.OnNavigatedToAsync();
            try
            {
                var pending = app
                    ? vm.ToggleAppCommand.ExecuteAsync(vm.Apps[1])
                    : vm.ToggleTaskCommand.ExecuteAsync(vm.Tasks[1]);
                vm.AppSortByIndex = 1;
                vm.TaskSortByIndex = 1;
                Assert.Equal("Z", app ? vm.Apps[0].Name : vm.Tasks[0].TaskName);
                release.SetResult();
                await pending;

                Assert.Equal("A", app ? vm.Apps[0].Name : vm.Tasks[0].TaskName);
                Assert.False(app ? vm.Apps[1].IsEnabled : vm.Tasks[1].IsEnabled);
                Assert.Single(snackbar.Shown);
            }
            finally
            {
                release.TrySetResult();
                var subject = app
                    ? ToolSubjects.StartupManagerApps
                    : ToolSubjects.StartupManagerTasks;
                Cleanup(subject.Id);
            }
        });

    [Theory]
    [InlineData(true, false, ChangeKind.Change, TaskEnabledState.Enabled)]
    [InlineData(false, true, ChangeKind.Change, TaskEnabledState.Disabled)]
    [InlineData(true, true, ChangeKind.Skip, TaskEnabledState.Disabled)]
    [InlineData(false, false, ChangeKind.Skip, TaskEnabledState.Enabled)]
    [InlineData(true, false, ChangeKind.NotApplicable, TaskEnabledState.NotFound)]
    [InlineData(false, true, ChangeKind.NotApplicable, TaskEnabledState.NotFound)]
    [InlineData(true, true, ChangeKind.Refused, TaskEnabledState.Enabled)]
    [InlineData(false, false, ChangeKind.Refused, TaskEnabledState.Disabled)]
    [InlineData(true, false, ChangeKind.Change, TaskEnabledState.Unknown)]
    [InlineData(false, true, ChangeKind.Change, TaskEnabledState.Unknown)]
    [InlineData(true, true, ChangeKind.Change, TaskEnabledState.NotFound)]
    [InlineData(false, false, ChangeKind.Change, TaskEnabledState.NotFound)]
    [InlineData(true, true, ChangeKind.Change, TaskEnabledState.Enabled)]
    [InlineData(false, false, ChangeKind.Change, TaskEnabledState.Disabled)]
    [InlineData(false, true, ChangeKind.Change, TaskEnabledState.Unknown, false)]
    [InlineData(true, false, ChangeKind.Change, TaskEnabledState.Unknown, false)]
    public Task ToggleTaskAsync_VerifiesTheRowAndRejectsDuplicatesAsync(
        bool startup,
        bool initial,
        ChangeKind kind,
        TaskEnabledState observed,
        bool refreshDuringWrite = true
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var revisions = new CrossPageEventBus();
            var subject = startup ? ToolSubjects.StartupManagerTasks : ToolSubjects.ScheduledTasks;
            var release = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var attempts = new List<bool>();
            async Task<OpResult> ApplyAsync(OpCall call, bool enable)
            {
                attempts.Add(enable);
                await release.Task;
                if (kind == ChangeKind.Refused)
                {
                    call.Changes.Add("Fixture", "Denied", false, kind: kind);
                    return OpResult.Fail("Denied");
                }
                call.Changes.Add("Fixture", "Toggle", true, kind: kind);
                return StartupManagerService.TaskToggleResult(call, "Fixture", OpResult.Success());
            }

            IAsyncRelayCommand command;
            IAsyncRelayCommand refresh;
            object row;
            object other;
            var scans = 0;
            if (startup)
            {
                var task = new StartupTask
                {
                    TaskName = "Fixture",
                    TaskPath = "\\",
                    IsEnabled = initial,
                };
                var second = new StartupTask { TaskName = "Other", TaskPath = "\\" };
                var vm = new StartupManagerViewModel(
                    new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                    presenter,
                    dialogs,
                    NullLogger<StartupManagerViewModel>.Instance
                )
                {
                    InventoryRevisions = revisions,
                    ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([])),
                    ScanTasksAsync = () =>
                        Task.FromResult(
                            new StartupScan<StartupTask>([
                                ++scans == 1
                                    ? task
                                    : new StartupTask
                                    {
                                        TaskName = task.TaskName,
                                        TaskPath = task.TaskPath,
                                    },
                                second,
                            ])
                        ),
                    SetTaskEnabledAsync = (call, _, enable) => ApplyAsync(call, enable),
                    ReadTaskState = _ =>
                        new(observed == TaskEnabledState.Enabled ? "Ready" : "Disabled", observed),
                };
                await vm.OnNavigatedToAsync();
                command = vm.ToggleTaskCommand;
                refresh = vm.RefreshCommand;
                row = task;
                other = second;
            }
            else
            {
                var task = new ScheduledTaskModel
                {
                    Name = "Fixture",
                    Path = "\\",
                    FullPath = @"\Fixture",
                    IsEnabled = initial,
                };
                var second = new ScheduledTaskModel
                {
                    Name = "Other",
                    Path = "\\",
                    FullPath = @"\Other",
                };
                var vm = new ScheduledTasksViewModel(
                    presenter,
                    dialogs,
                    snackbar,
                    NullLogger<ScheduledTasksViewModel>.Instance
                )
                {
                    InventoryRevisions = revisions,
                    ScanTasksAsync = _ =>
                        Task.FromResult(
                            new ScheduledTaskScan(
                                [
                                    ++scans == 1
                                        ? task
                                        : new ScheduledTaskModel
                                        {
                                            Name = task.Name,
                                            Path = task.Path,
                                            FullPath = task.FullPath,
                                        },
                                    second,
                                ],
                                true
                            )
                        ),
                    SetTaskEnabledAsync = (call, _, enable) => ApplyAsync(call, enable),
                    ReadTaskState = _ =>
                        new(observed == TaskEnabledState.Enabled ? "Ready" : "Disabled", observed),
                };
                await vm.OnNavigatedToAsync();
                command = vm.ToggleTaskCommand;
                refresh = vm.RefreshCommand;
                row = task;
                other = second;
            }

            try
            {
                var toggle = new TestSwitch
                {
                    DataContext = row,
                    Command = command,
                    CommandParameter = row,
                };
                toggle.SetBinding(
                    ToggleSwitch.IsCheckedProperty,
                    new Binding(nameof(StartupTask.IsEnabled)) { Mode = BindingMode.OneWay }
                );
                toggle.SetBinding(
                    ToggleSwitch.IsBusyProperty,
                    new Binding(nameof(StartupTask.IsToggling))
                );
                toggle.PerformClick();
                var pending = Assert.IsAssignableFrom<Task>(command.ExecutionTask);
                Assert.Equal(!initial, toggle.IsChecked);
                Assert.True(toggle.IsBusy);
                Assert.False(toggle.IsEnabled);
                Assert.True(command.CanExecute(other));
                await command.ExecuteAsync(row);
                var refreshing = refreshDuringWrite ? refresh.ExecuteAsync(null) : null;
                if (refreshing is not null)
                    Assert.False(refreshing.IsCompleted);
                Assert.Equal(1, scans);
                release.SetResult();
                await pending;
                if (refreshing is not null)
                    await refreshing;
                Assert.Equal(refreshDuringWrite ? 2 : 1, scans);
                if (!refreshDuringWrite)
                    Assert.False(command.CanExecute(row));
                await command.ExecuteAsync(row);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                Assert.Equal(!initial, Assert.Single(attempts));
                Assert.NotNull(toggle.GetBindingExpression(ToggleSwitch.IsCheckedProperty));
                Assert.False(toggle.IsBusy);
                Assert.Equal(observed != TaskEnabledState.Unknown, toggle.IsEnabled);
                Assert.Empty(dialogs.ShownTitles);
                Assert.Equal(
                    kind == ChangeKind.Refused ? 0L : 1L,
                    revisions.ScheduledTasksRevision
                );
                var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
                Assert.Equal(kind, Assert.Single(record.Steps).Kind);
                Assert.False(await RevertManager.IsAppliedAsync(subject.Id));
                if (kind is ChangeKind.NotApplicable or ChangeKind.Refused)
                {
                    Assert.Equal(initial, toggle.IsChecked);
                    Assert.Equal("Failed", record.Outcome);
                    var notice = Assert.Single(snackbar.Shown);
                    Assert.Equal(
                        kind == ChangeKind.NotApplicable
                            ? Loc.Instance["ScheduledTasks.Error.TaskNotFound", "Fixture"]
                            : Loc.Instance["Optimizer.Details.Step.Refused"],
                        notice.Message
                    );
                }
                else if (
                    observed is TaskEnabledState.Unknown or TaskEnabledState.NotFound
                    || (observed == TaskEnabledState.Enabled) == initial
                )
                {
                    Assert.Equal(initial, toggle.IsChecked);
                    var key = observed switch
                    {
                        TaskEnabledState.Unknown => "Optimization.Apply.Error.Unknown",
                        TaskEnabledState.NotFound => "ScheduledTasks.Error.TaskNotFound",
                        _ => "Optimization.Apply.Error.Failed",
                    };
                    Assert.Equal(
                        Loc.Instance[key, "Fixture"],
                        Assert.Single(snackbar.Shown).Message
                    );
                }
                else
                {
                    Assert.Equal(!initial, toggle.IsChecked);
                    Assert.Equal(
                        kind == ChangeKind.Skip ? "NothingToDo" : "Success",
                        record.Outcome
                    );
                    Assert.Empty(snackbar.Shown);
                }
            }
            finally
            {
                release.TrySetResult();
                Cleanup(subject.Id);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RunInlineAsync_RetryNeverReplacesAnotherConfirmation(bool busyDuringRetry) =>
        RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            var host = new ContentDialogHost();
            var confirmation = new ContentDialog { Title = "Delete another task?" };
            var dialogs = new FakeContentDialogService { Host = host };
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var dispatcher = Dispatcher.CurrentDispatcher;
            var request = NewRequest(subject, context =>
            {
                context.Changes.Add("Task", "Enable", false, error: "Denied", retry: async retry =>
                {
                    await dispatcher.InvokeAsync(() => host.Content = confirmation);
                    retry.Changes.Add("Task", "Enable", false, error: "Still denied");
                    return OpResult.Fail("Still denied");
                });
                return context.Changes.ToApplyResult();
            });

            try
            {
                if (!busyDuringRetry)
                    host.Content = confirmation;

                var success = await presenter.RunInlineAsync(request, failureTitle: FailureTitle);

                Assert.False(success);
                Assert.Same(confirmation, host.Content);
                if (busyDuringRetry)
                    Assert.Single(dialogs.ShownTitles);
                else
                    Assert.Empty(dialogs.ShownTitles);
                var notice = Assert.Single(snackbar.Shown);
                Assert.EndsWith(busyDuringRetry ? "Still denied" : "Denied", notice.Message);
            }
            finally
            {
                host.Content = null;
                Cleanup(subject.Id);
            }
        });

    [Fact]
    public Task RunInlineAsync_PartialFailure_ReportsDetailAndInvalidatesInventoryAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var revisions = new CrossPageEventBus();
            var request = NewRequest(subject, context =>
            {
                context.Changes.Add("Task", "Changed", true);
                context.Changes.Add("Task", "Failed", false, error: "Denied");
                return context.Changes.ToApplyResult();
            });

            try
            {
                var success = await presenter.RunInlineAsync(
                    request,
                    revisions.NotifyScheduledTasksChanged,
                    FailureTitle
                );
                Assert.False(success);
                Assert.Equal(1L, revisions.ScheduledTasksRevision);
                Assert.Empty(dialogs.ShownTitles);
                var notice = Assert.Single(snackbar.Shown);
                Assert.Equal(FailureTitle, notice.Title);
                Assert.Equal(
                    Loc.Instance["Optimization.Apply.Error.FailedWithSteps", request.DisplayName, 1]
                        + " Denied",
                    notice.Message
                );
            }
            finally
            {
                Cleanup(subject.Id);
            }
        });

    [Fact]
    public Task RunInlineAsync_TranslatesAccessDeniedButKeepsProviderTextInHistory() =>
        RunInStaThreadAsync(async () =>
        {
            var original = Loc.CurrentCulture;
            var subject = NewSubject();
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(new FakeContentDialogService(), snackbar);
            var request = NewRequest(subject, context =>
            {
                context.Changes.Add(
                    "Task",
                    "Enable",
                    false,
                    error: ServiceStrings.CommonErrorAccessDenied
                );
                return context.Changes.ToApplyResult();
            });

            try
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("vi-VN"));
                Assert.False(await presenter.RunInlineAsync(request, failureTitle: FailureTitle));
                var message = Assert.Single(snackbar.Shown).Message;
                Assert.Contains(Loc.Instance["Optimizer.Details.Step.Refused"], message);
                Assert.DoesNotContain(ServiceStrings.CommonErrorAccessDenied, message);
                var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
                Assert.Equal(
                    ServiceStrings.CommonErrorAccessDenied,
                    Assert.Single(record.Steps).Error
                );
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
                Cleanup(subject.Id);
            }
        });

    [Fact]
    public async Task RunAsync_RecordsTheRunEvenWhenTheProgressDialogCannotBeShown()
    {
        await RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
            var dialogs = new FakeContentDialogService { RejectProgress = true };
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var request = NewRequest(subject, context =>
            {
                context.Changes.Add("Scheduled Task", "disabled a task", true);
                return context.Changes.ToApplyResult();
            });

            try
            {
                var result = await presenter.RunAsync(request);

                Assert.Equal(OptimizationSuccessResult.Success, result.Status);
                Assert.Empty(snackbar.Shown);
                Assert.True(dialogs.ProgressRejected);

                var record = ChangeRecordStore.TryRead(subject.Id);
                Assert.NotNull(record);
                Assert.Equal(1, record!.ChangedCount);
            }
            finally
            {
                Cleanup(subject.Id);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryAsync_RecordsTheOutcomeAndSignalsOnlyAMutation(bool changesState)
    {
        await RunInStaThreadAsync(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            bool? retriedOnUiThread = null;
            var subject = NewSubject();
            var presenter = NewPresenter(new FakeContentDialogService(), new FakeSnackbarService());
            var request = NewRequest(subject, context =>
            {
                context.Changes.Add(
                    "Scheduled Task",
                    "disabled a task",
                    false,
                    null,
                    error: "access denied",
                    retry: retryCall =>
                    {
                        retriedOnUiThread = dispatcher.CheckAccess();
                        if (changesState)
                            retryCall.Changes.Add("Scheduled Task", "disabled a task", true);
                        else
                            retryCall.Changes.AddSkip("Scheduled Task", "already disabled");
                        return Task.FromResult(OpResult.Success());
                    }
                );
                return context.Changes.ToApplyResult();
            });

            try
            {
                var result = await presenter.RunAsync(request);
                Assert.Equal(OptimizationSuccessResult.Failed, result.Status);
                Assert.Single(result.FailedSteps);

                var notifications = 0;
                var retry = await presenter.RetryAsync(request, result.FailedSteps, () =>
                {
                    dispatcher.VerifyAccess();
                    notifications++;
                });
                Assert.False(retriedOnUiThread);
                Assert.Equal(changesState ? 1 : 0, notifications);

                var recovered = Assert.Single(retry.RecoveredSteps);
                Assert.Empty(retry.FailedSteps);
                Assert.Equal(2, recovered.Attempt);

                var record = ChangeRecordStore.TryRead(subject.Id);
                Assert.NotNull(record);
                Assert.Equal(changesState ? 1 : 0, record!.ChangedCount);
                Assert.Equal(0, record.FailedCount);
                Assert.False(File.Exists(RevertPath(subject.Id)));
            }
            finally
            {
                Cleanup(subject.Id);
            }
        });
    }

    [Fact]
    public async Task ReportAsync_FailureWithNothingToRetry_ReportsItInASnackbar()
    {
        await RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var request = NewRequest(subject, _ =>
                ApplyResult.False("the entry is no longer on this machine")
            );

            try
            {
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                var result = await presenter.RunAsync(request);
                Assert.Equal(OptimizationSuccessResult.Failed, result.Status);
                Assert.Empty(result.FailedSteps);
                Assert.Empty(snackbar.Shown);
                Assert.Equal(request.DisplayName, Assert.Single(dialogs.ShownTitles));
                dialogs.ShownTitles.Clear();

                var reported = await presenter.ReportAsync(request, result, FailureTitle, () =>
                    throw new InvalidOperationException("Failure reported a mutation.")
                );

                Assert.False(reported);
                var shown = Assert.Single(snackbar.Shown);
                Assert.Equal(FailureTitle, shown.Title);
                Assert.Equal(result.Message, shown.Message);
                Assert.Empty(dialogs.ShownTitles);
            }
            finally
            {
                Cleanup(subject.Id);
            }
        });
    }

    [Fact]
    public async Task ReportAsync_Success_ReportsNothing()
    {
        await RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            var dialogs = new FakeContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = NewPresenter(dialogs, snackbar);
            var request = NewRequest(subject, context => context.Changes.ToApplyResult());

            try
            {
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                var result = await presenter.RunAsync(request);
                Assert.Equal(OptimizationSuccessResult.NothingToDo, result.Status);
                Assert.Equal(request.DisplayName, Assert.Single(dialogs.ShownTitles));
                dialogs.ShownTitles.Clear();

                var reported = await presenter.ReportAsync(request, result, FailureTitle, () =>
                    throw new InvalidOperationException("A no-op reported a mutation.")
                );

                Assert.True(reported);
                Assert.Empty(snackbar.Shown);
                Assert.Empty(dialogs.ShownTitles);
            }
            finally
            {
                Cleanup(subject.Id);
            }
        });
    }

    private static void AssertStartupScanWarning(FakeSnackbarService snackbar)
    {
        var notice = Assert.Single(snackbar.Shown);
        Assert.Equal(Loc.Instance["StartupManager.Header.Title"], notice.Title);
        Assert.Equal(Loc.Instance["Common.Scan.Incomplete"], notice.Message);
        Assert.Equal(ControlAppearance.Caution, notice.Severity);
    }

    private static ToolRunPresenter NewPresenter(
        FakeContentDialogService dialogs,
        FakeSnackbarService snackbar
    ) =>
        new(
            TestRunner.New(NewRevertManager()),
            dialogs,
            snackbar,
            NullLogger<ToolRunPresenter>.Instance
        );

    private static OperationRequest NewRequest(
        OperationSubject subject,
        Func<OptimizationContext, ApplyResult> work
    ) =>
        new(
            subject,
            "Startup manager task",
            NullLogger.Instance,
            RevertPersistence.Disabled,
            (_, context) => Task.FromResult(work(context))
        );

    private static OperationSubject NewSubject() =>
        new(Guid.NewGuid(), "PresenterTestTool", "Presenter test tool");

    private static string RevertPath(Guid id) => Path.Combine(Shared.RevertDirectory, id + ".json");

    private static RevertManager NewRevertManager() =>
        new(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );

    private static void Cleanup(Guid id)
    {
        foreach (
            var path in new[]
            {
                ChangeRecordStore.PathFor(id),
                RevertPath(id),
                RevertPath(id) + ".tmp",
            }
        )
            if (File.Exists(path))
                File.Delete(path);
    }

    /// <summary>
    ///     Runs the action on a single-threaded apartment with a dispatcher, without which a dialog
    ///     cannot be touched.
    /// </summary>
    private static Task RunInStaThreadAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher)
            );
            var frame = new DispatcherFrame();
            Exception? failure = null;

            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    frame.Continue = false;
                }
            });

            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
            if (failure is null)
                tcs.SetResult();
            else
                tcs.SetException(failure);
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return tcs.Task;
    }

    private sealed class TestSwitch : ToggleSwitch
    {
        public void PerformClick() => OnClick();
    }

    private sealed class FakeSnackbarService : ISnackbarService
    {
        public List<(string Title, string Message, ControlAppearance Severity)> Shown { get; } = [];

        public TimeSpan DefaultTimeOut { get; set; } = TimeSpan.FromSeconds(3);

        public SnackbarPresenter? GetSnackbarPresenter() => null;

        public void SetSnackbarPresenter(SnackbarPresenter presenter) { }

        public void Show(
            string title,
            string message,
            ControlAppearance appearance,
            IconElement? icon,
            TimeSpan timeout
        )
        {
            Shown.Add((title, message, appearance));
        }
    }

    /// <summary>
    ///     Stands in for the dialog host a real shell provides, and records what was asked of it.
    /// </summary>
    private sealed class FakeContentDialogService : IContentDialogService
    {
        public ContentDialogHost? Host { get; init; }
        public List<string> ShownTitles { get; } = [];
        public bool RejectProgress { get; init; }
        public bool ProgressRejected { get; private set; }

        public Task<ContentDialogResult> ShowAsync(
            ContentDialog dialog,
            CancellationToken cancellationToken
        )
        {
            ShownTitles.Add(dialog.Title?.ToString() ?? string.Empty);
            if (RejectProgress && dialog.Content is optimizerDuck.UI.Dialogs.ProcessingDialog)
            {
                ProgressRejected = true;
                throw new InvalidOperationException("The progress host is unavailable.");
            }

            return Task.FromResult(
                Host is { Content: null } ? ContentDialogResult.Primary : ContentDialogResult.None
            );
        }

        public ContentPresenter? GetDialogHost() => null;

        public ContentDialogHost? GetDialogHostEx() => Host;

        public void SetDialogHost(ContentDialogHost dialogHost) { }

        public void SetDialogHost(ContentPresenter contentPresenter) { }

        public ContentPresenter? GetContentPresenter() => null;

        public void SetContentPresenter(ContentPresenter contentPresenter) { }
    }
}
