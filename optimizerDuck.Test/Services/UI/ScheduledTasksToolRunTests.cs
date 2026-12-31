using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.Services.OptimizationServices;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.Services.UI;

/// <summary>
///     Pins what a tool action on the scheduled tasks page does: its steps run under the tool's
///     subject, a failure names the failed step, and a second toggle starts no second run.
/// </summary>
public class ScheduledTasksToolRunTests
{
    [Fact]
    public async Task ToolRun_ThroughTheTaskProvider_RecordsChangeSkipAndIrreversible()
    {
        using var fixture = new TestScheduledTask();
        var fullPath = fixture.FullPath;
        var runner = TestRunner.New(NewRevertManager());
        var subject = ToolSubjects.ScheduledTasks;

        try
        {
            var first = await RunAsync(runner, subject, context =>
                ScheduledTaskService.DisableTask(context, fullPath)
            );

            Assert.Equal(OptimizationSuccessResult.Success, first.Status);
            var record = ChangeRecordStore.TryRead(subject.Id);
            Assert.NotNull(record);
            Assert.Equal(subject.Key, record!.OptimizationKey);
            Assert.Equal(ChangeKind.Change, Assert.Single(record.Steps).Kind);

            var second = await RunAsync(runner, subject, context =>
                ScheduledTaskService.DisableTask(context, fullPath)
            );

            Assert.Equal(OptimizationSuccessResult.NothingToDo, second.Status);
            Assert.Equal(
                ChangeKind.Skip,
                Assert.Single(ChangeRecordStore.TryRead(subject.Id)!.Steps).Kind
            );

            var third = await RunAsync(runner, subject, context =>
                ScheduledTaskService.DeleteTask(context, fullPath)
            );

            // A successful deletion leaves no undo steps.
            Assert.Equal(OptimizationSuccessResult.Success, third.Status);
            fixture.AssertMissing();
            var deleted = Assert.Single(ChangeRecordStore.TryRead(subject.Id)!.Steps);
            Assert.Equal(ChangeKind.Irreversible, deleted.Kind);
            Assert.Equal(
                nameof(OptimizationSuccessResult.Success),
                ChangeRecordStore.TryRead(subject.Id)!.Outcome
            );

            Assert.False(File.Exists(RevertPath(subject.Id)));
        }
        finally
        {
            Cleanup(subject.Id);
        }
    }

    [Fact]
    public async Task ToolRun_FailedStep_IsReportedAsAFailureWithThatStep()
    {
        var subject = new OperationSubject(Guid.NewGuid(), "ScheduledTasksTestTool", "Test tool");
        var runner = TestRunner.New(NewRevertManager());

        try
        {
            var result = await runner.RunAsync(
                new OperationRequest(
                    subject,
                    "Runner test tool",
                    NullLogger.Instance,
                    RevertPersistence.Disabled,
                    (_, context) =>
                    {
                        context.Changes.Add(
                            "Scheduled Task",
                            "disabled a task",
                            false,
                            null,
                            error: "access denied"
                        );
                        return Task.FromResult(context.Changes.ToApplyResult());
                    }
                ),
                new NoProgress(),
                TestContext.Current.CancellationToken
            );

            Assert.Equal(OptimizationSuccessResult.Failed, result.Status);
            var failed = Assert.Single(result.FailedSteps);
            Assert.Equal("Scheduled Task", failed.Name);
            Assert.Equal("access denied", failed.Error);
        }
        finally
        {
            Cleanup(subject.Id);
        }
    }

    [Theory]
    [InlineData(false, TaskEnabledState.Unknown)]
    [InlineData(true, TaskEnabledState.NotFound)]
    [InlineData(true, TaskEnabledState.Unknown, true)]
    [InlineData(true, TaskEnabledState.NotFound, false, true)]
    [InlineData(false, TaskEnabledState.Unknown, false, true)]
    [InlineData(true, TaskEnabledState.Enabled)]
    [InlineData(false, TaskEnabledState.Enabled)]
    public Task RequestExecution_ReconcilesStateDetailsAndSortAsync(
        bool run,
        TaskEnabledState observed,
        bool throws = false,
        bool rejected = false
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var row = InventoryRow(@"\");
            row.IsEnabled = true;
            row.State = run ? "Ready" : "Running";
            var now = new DateTime(2026, 1, 20, 10, 0, 0);
            row.LastRunTime = now.AddDays(-1);
            row.NextRunTime = now;
            row.LastRunResult = 123;
            var other = new ScheduledTaskModel
            {
                Name = "Other",
                Path = "\\",
                FullPath = @"\Other",
                State = "Ready",
                IsEnabled = true,
            };
            bool? requested = null;
            var vm = new ScheduledTasksViewModel(
                new ToolRunPresenter(
                    TestRunner.New(),
                    dialogs,
                    snackbar,
                    NullLogger<ToolRunPresenter>.Instance
                ),
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                SortByIndex = 3,
                InventoryRevisions = new CrossPageEventBus(),
                ScanTasksAsync = _ => Task.FromResult(new ScheduledTaskScan([row, other], true)),
                RequestExecution = (call, path, start) =>
                {
                    requested = start;
                    if (rejected)
                        return OpResult.Fail("Request rejected");
                    call.Changes.AddIrreversible(path, start ? "Run" : "Stop");
                    return OpResult.Success();
                },
                ReadTaskState = _ =>
                    throws
                        ? throw new UnauthorizedAccessException()
                        : new(
                            observed == TaskEnabledState.Enabled ? "Ready" : null,
                            observed,
                            now,
                            now.AddDays(1),
                            0
                        ),
            };
            try
            {
                await vm.OnNavigatedToAsync();
                Assert.Same(row, vm.Tasks[run ? 0 : 1]);
                var command = run ? vm.RunTaskCommand : vm.StopTaskCommand;
                await command.ExecuteAsync(row);
                Assert.Equal(run, requested);
                var notice = Assert.Single(snackbar.Shown);
                if (observed == TaskEnabledState.Enabled)
                {
                    Assert.Same(row, vm.Tasks[0]);
                    Assert.True(row.IsReady);
                    Assert.Equal(now, row.LastRunTime);
                    Assert.Equal(now.AddDays(1), row.NextRunTime);
                    Assert.Equal(0, row.LastRunResult);
                    var key = run
                        ? "ScheduledTasks.Snackbar.Run.Message"
                        : "ScheduledTasks.Snackbar.Stop.Message";
                    Assert.Equal(Loc.Instance[key, row.Name], notice.Message);
                    return;
                }

                Assert.True(row.IsLastRunEmpty);
                Assert.True(row.IsNextRunEmpty);
                Assert.True(row.IsLastResultEmpty);
                if (observed == TaskEnabledState.NotFound)
                {
                    Assert.Same(other, Assert.Single(vm.Tasks));
                    Assert.Equal(
                        rejected
                            ? "Request rejected"
                            : Loc.Instance["ScheduledTasks.Error.TaskNotFound", row.Name],
                        notice.Message
                    );
                    return;
                }

                Assert.Equal(
                    rejected
                        ? "Request rejected"
                        : Loc.Instance["Optimization.Apply.Error.Unknown", row.Name],
                    notice.Message
                );
                Assert.False(row.IsStateKnown);
                Assert.False(row.IsRunning);
                Assert.False(row.IsReady);
                Assert.Equal(Loc.Instance["Common.Unknown"], row.StateDisplay);
                Assert.False(vm.RunTaskCommand.CanExecute(row));
                Assert.False(vm.StopTaskCommand.CanExecute(row));
                Assert.False(vm.ToggleTaskCommand.CanExecute(row));
                Assert.False(vm.DeleteTaskCommand.CanExecute(row));
                Assert.True(vm.ToggleTaskCommand.CanExecute(other));
                Assert.True(vm.DeleteTaskCommand.CanExecute(other));
            }
            finally
            {
                Cleanup(ToolSubjects.ScheduledTasks.Id);
            }
        });

    [Fact]
    public Task TaskState_UnknownWithEnabledFlag_StaysUnavailableAcrossScansAndActionsAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var unknown = new ScheduledTaskStatus("Unknown", TaskEnabledState.Enabled);
            var ready = new ScheduledTaskStatus("Ready", TaskEnabledState.Enabled);
            var scanStatus = unknown;
            var vm = new ScheduledTasksViewModel(
                new ToolRunPresenter(
                    TestRunner.New(),
                    dialogs,
                    snackbar,
                    NullLogger<ToolRunPresenter>.Instance
                ),
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanTasksAsync = _ =>
                {
                    var task = InventoryRow(@"\");
                    scanStatus.ApplyTo(task);
                    return Task.FromResult(new ScheduledTaskScan([task], true));
                },
                SetTaskEnabledAsync = (call, path, _) =>
                {
                    call.Changes.Add(path, "Disable", true);
                    return Task.FromResult(OpResult.Success());
                },
                ReadTaskState = _ => unknown,
            };

            void AssertUnknown()
            {
                var row = Assert.Single(vm.Tasks);
                Assert.False(row.IsStateKnown);
                Assert.Equal(Loc.Instance["Common.Unknown"], row.StateDisplay);
                Assert.False(vm.RunTaskCommand.CanExecute(row));
                Assert.False(vm.StopTaskCommand.CanExecute(row));
                Assert.False(vm.ToggleTaskCommand.CanExecute(row));
                Assert.False(vm.DeleteTaskCommand.CanExecute(row));
            }

            try
            {
                await vm.OnNavigatedToAsync();
                AssertUnknown();
                scanStatus = ready;
                await vm.RefreshCommand.ExecuteAsync(null);
                var task = Assert.Single(vm.Tasks);
                Assert.True(vm.ToggleTaskCommand.CanExecute(task));
                Assert.True(vm.DeleteTaskCommand.CanExecute(task));
                await vm.ToggleTaskCommand.ExecuteAsync(task);
                AssertUnknown();
                Assert.Equal(
                    Loc.Instance["Optimization.Apply.Error.Unknown", task.Name],
                    Assert.Single(snackbar.Shown).Message
                );

                await vm.RefreshCommand.ExecuteAsync(null);
                Assert.False(await vm.RefreshTaskStateAsync(Assert.Single(vm.Tasks)));
                AssertUnknown();
                scanStatus = unknown;
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();
                AssertUnknown();
            }
            finally
            {
                Cleanup(ToolSubjects.ScheduledTasks.Id);
            }
        });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public Task RefreshTaskStateAsync_UsesSelectedSortWithoutResettingUnchangedRowsAsync(
        int sort
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var first = InventoryRow(@"\");
            first.IsEnabled = true;
            first.State = "Ready";
            var second = new ScheduledTaskModel
            {
                Name = "Other",
                Path = "\\",
                FullPath = @"\Other",
                State = "Ready",
                IsEnabled = true,
            };
            var status =
                sort == 3
                    ? new ScheduledTaskStatus("Running", TaskEnabledState.Enabled)
                    : new ScheduledTaskStatus("Disabled", TaskEnabledState.Disabled);
            var vm = Inventory(
                _ => Task.FromResult(new ScheduledTaskScan([first, second], true)),
                readTaskState: _ => status
            );
            vm.SortByIndex = sort;
            await vm.OnNavigatedToAsync();
            Assert.Same(first, vm.Tasks[0]);
            var resets = 0;
            vm.Tasks.CollectionChanged += (_, _) => resets++;

            Assert.True(await vm.RefreshTaskStateAsync(first));
            Assert.Same(second, vm.Tasks[0]);
            Assert.Same(first, vm.Tasks[1]);
            Assert.Equal(sort == 3, first.IsRunning);
            Assert.Equal(sort == 1, first.IsDisabledState);
            Assert.Equal(1, resets);
            Assert.True(await vm.RefreshTaskStateAsync(first));
            Assert.Equal(1, resets);

            status = new("Ready", TaskEnabledState.Enabled);
            Assert.True(await vm.RefreshTaskStateAsync(first));
            Assert.True(first.IsReady);
            Assert.True(first.IsEnabled);
            Assert.Same(first, vm.Tasks[0]);
            Assert.Same(second, vm.Tasks[1]);
            Assert.Equal(2, resets);
        });

    [Fact]
    public Task RefreshTaskStateAsync_RunReadFinishesAfterToggle_KeepsNewerStateAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var row = InventoryRow(@"\");
            row.IsEnabled = true;
            row.State = "Running";
            var now = new DateTime(2026, 1, 20, 10, 0, 0);
            row.LastRunTime = now.AddDays(-1);
            row.NextRunTime = now;
            row.LastRunResult = 123;
            var started = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var release = new ManualResetEventSlim();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken
            );
            var token = deadline.Token;
            var reads = 0;
            var vm = new ScheduledTasksViewModel(
                new ToolRunPresenter(
                    TestRunner.New(),
                    dialogs,
                    snackbar,
                    NullLogger<ToolRunPresenter>.Instance
                ),
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                InventoryRevisions = new CrossPageEventBus(),
                ScanTasksAsync = _ => Task.FromResult(new ScheduledTaskScan([row], true)),
                SetTaskEnabledAsync = (call, _, _) =>
                {
                    call.Changes.Add("Fixture", "Disable", true);
                    return Task.FromResult(OpResult.Success());
                },
                ReadTaskState = _ =>
                {
                    if (Interlocked.Increment(ref reads) != 1)
                        return new("Disabled", TaskEnabledState.Disabled, now, null, 0);
                    started.SetResult();
                    release.Wait(token);
                    return new("Running", TaskEnabledState.Enabled, now.AddHours(-1), now, 42);
                },
            };
            await vm.OnNavigatedToAsync();
            try
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var oldRead = vm.RefreshTaskStateAsync(row);
                var toggle = Task.CompletedTask;
                try
                {
                    await started.Task.WaitAsync(token);
                    toggle = vm.ToggleTaskCommand.ExecuteAsync(row);
                    await toggle.WaitAsync(token);
                    token.ThrowIfCancellationRequested();
                }
                finally
                {
                    release.Set();
                    await Task.WhenAll(oldRead, toggle);
                }

                Assert.False(await oldRead);
                Assert.Equal(2, reads);
                Assert.False(row.IsEnabled);
                Assert.Equal("Disabled", row.State);
                Assert.Equal(now, row.LastRunTime);
                Assert.Null(row.NextRunTime);
                Assert.Equal(0, row.LastRunResult);
                Assert.Empty(snackbar.Shown);
            }
            finally
            {
                Cleanup(ToolSubjects.ScheduledTasks.Id);
            }
        });

    [Fact]
    public async Task RepeatedToggle_ForOneTask_StartsOneRun()
    {
        await RunInStaThreadAsync(async () =>
        {
            using var fixture = new TestScheduledTask();
            var fullPath = fixture.FullPath;
            var logger = new CapturingLogger<OperationRunner>();
            var viewModelLogger = new CapturingLogger<ScheduledTasksViewModel>();
            var snackbar = new FakeSnackbarService();
            var revertManager = NewRevertManager();
            var runner = TestRunner.New(revertManager, logger);
            var dialogs = new ContentDialogService();
            var revisions = new CrossPageEventBus();
            var release = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var viewModel = new ScheduledTasksViewModel(
                new ToolRunPresenter(
                    runner,
                    dialogs,
                    snackbar,
                    NullLogger<ToolRunPresenter>.Instance
                ),
                dialogs,
                snackbar,
                viewModelLogger
            )
            {
                InventoryRevisions = revisions,
                ScanTasksAsync = _ => Task.FromResult(new ScheduledTaskScan([fixture.Model], true)),
                SetTaskEnabledAsync = async (call, path, enable) =>
                {
                    Assert.Equal(fullPath, path);
                    await release.Task;
                    return await StartupManagerService.SetScheduledTaskEnabledAsync(
                        call,
                        path,
                        enable
                    );
                },
            };

            try
            {
                await viewModel.OnNavigatedToAsync();
                var task = Assert.Single(viewModel.Tasks);
                Assert.Equal(fullPath, task.FullPath);
                Assert.True(task.IsEnabled);

                var first = viewModel.ToggleTaskCommand.ExecuteAsync(task);
                var duplicate = Task.CompletedTask;
                try
                {
                    Assert.True(task.IsToggling);
                    duplicate = viewModel.ToggleTaskCommand.ExecuteAsync(task);
                    await duplicate.WaitAsync(
                        TimeSpan.FromSeconds(5),
                        TestContext.Current.CancellationToken
                    );
                }
                finally
                {
                    release.TrySetResult();
                    await Task.WhenAll(first, duplicate);
                }

                Assert.Equal(
                    TaskEnabledState.Disabled,
                    ScheduledTaskService.GetTaskEnabledState(fullPath)
                );
                Assert.Empty(snackbar.Shown);
                Assert.False(task.IsToggling);
                Assert.Single(logger.Started);
                Assert.Equal(1L, revisions.ScheduledTasksRevision);
                // The switch shows what Windows has, not what the dropped flip asked for.
                Assert.False(task.IsEnabled);
            }
            finally
            {
                Cleanup(ToolSubjects.ScheduledTasks.Id);
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task OnNavigatedToAsync_OtherPageIsToggling_WaitsAndReloadsCachedTaskAsync(
        bool fromStartup,
        bool expanding
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var revisions = new CrossPageEventBus();
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = new ToolRunPresenter(
                TestRunner.New(),
                dialogs,
                snackbar,
                NullLogger<ToolRunPresenter>.Instance
            );
            var release = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var folders = new TaskCompletionSource<ScheduledTaskScan>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var enabled = fromStartup;
            var writes = 0;
            var scans = 0;
            string? verifiedPath = null;

            async Task<OpResult> WriteAsync(OpCall call, bool target)
            {
                writes++;
                await release.Task;
                enabled = target;
                revisions.NotifyScheduledTasksChanged();
                call.Changes.Add("Fixture", "Toggle", true);
                return OpResult.Success();
            }

            ScheduledTaskStatus Read(string path)
            {
                verifiedPath = path;
                return enabled
                    ? new("Ready", TaskEnabledState.Enabled)
                    : new("Disabled", TaskEnabledState.Disabled);
            }

            var scheduled = new ScheduledTasksViewModel(
                presenter,
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanTasksAsync = scope =>
                {
                    if (scope == ScheduledTaskScope.MicrosoftDescendants)
                        return folders.Task;

                    scans++;
                    var row = InventoryRow(@"\Tools");
                    row.IsEnabled = enabled;
                    return Task.FromResult(new ScheduledTaskScan([row], true));
                },
                SetTaskEnabledAsync = (call, _, target) => WriteAsync(call, target),
                ReadTaskState = Read,
            };
            var startup = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                presenter,
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([])),
                ScanTasksAsync = () =>
                {
                    scans++;
                    return Task.FromResult(
                        new StartupScan<StartupTask>([
                            new StartupTask
                            {
                                TaskName = "Fixture",
                                TaskPath = @"\Tools\",
                                IsEnabled = enabled,
                            },
                        ])
                    );
                },
                SetTaskEnabledAsync = (call, _, target) => WriteAsync(call, target),
                ReadTaskState = Read,
            };
            ViewModel origin = fromStartup ? startup : scheduled;
            ViewModel destination = fromStartup ? scheduled : startup;
            await destination.OnNavigatedToAsync();
            var token = TestContext.Current.CancellationToken;
            try
            {
                var write = Task.CompletedTask;
                var leaving = Task.CompletedTask;
                var returning = Task.CompletedTask;
                var duplicate = Task.CompletedTask;
                try
                {
                    if (expanding)
                        scheduled.HideMicrosoftTasks = false;
                    leaving = destination.OnNavigatedFromAsync();
                    await leaving.WaitAsync(TimeSpan.FromSeconds(5), token);
                    await origin.OnNavigatedToAsync();
                    var startupRow = Assert.Single(startup.Tasks);
                    var scheduledRow = Assert.Single(scheduled.Tasks);
                    write = fromStartup
                        ? startup.ToggleTaskCommand.ExecuteAsync(startupRow)
                        : scheduled.ToggleTaskCommand.ExecuteAsync(scheduledRow);
                    leaving = origin.OnNavigatedFromAsync();
                    await leaving.WaitAsync(TimeSpan.FromSeconds(5), token);
                    returning = destination.OnNavigatedToAsync();
                    Assert.False(returning.IsCompleted);
                    Assert.True(fromStartup ? scheduled.IsLoading : startup.IsLoading);
                    if (expanding)
                    {
                        Assert.False(scheduled.RunTaskCommand.CanExecute(scheduledRow));
                        Assert.False(scheduled.DeleteTaskCommand.CanExecute(scheduledRow));
                        folders.SetResult(new ScheduledTaskScan([], true));
                    }
                    Assert.Equal(2, scans);
                    duplicate = fromStartup
                        ? scheduled.ToggleTaskCommand.ExecuteAsync(scheduledRow)
                        : startup.ToggleTaskCommand.ExecuteAsync(startupRow);
                    await duplicate.WaitAsync(TimeSpan.FromSeconds(5), token);
                }
                finally
                {
                    folders.TrySetResult(new ScheduledTaskScan([], true));
                    release.SetResult();
                    await Task.WhenAll(write, leaving, returning, duplicate);
                }

                Assert.Equal(1, writes);
                Assert.Equal(1L, revisions.ScheduledTasksRevision);
                Assert.Equal(3, scans);
                Assert.Equal(@"\Tools\Fixture", verifiedPath);
                Assert.Equal(!fromStartup, Assert.Single(startup.Tasks).IsEnabled);
                Assert.Equal(!fromStartup, Assert.Single(scheduled.Tasks).IsEnabled);
                Assert.Empty(snackbar.Shown);
            }
            finally
            {
                Cleanup(ToolSubjects.StartupManagerTasks.Id);
                Cleanup(ToolSubjects.ScheduledTasks.Id);
            }
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task InventoryScan_NonToolChangeAndUndo_RefreshBothPagesOnceAsync(bool startupFirst) =>
        RunInStaThreadAsync(async () =>
        {
            var revisions = new CrossPageEventBus();
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = new ToolRunPresenter(
                TestRunner.New(),
                dialogs,
                snackbar,
                NullLogger<ToolRunPresenter>.Instance
            );
            var enabled = true;
            var appReads = 0;
            var taskReads = 0;

            ScheduledTaskScan Scan()
            {
                taskReads++;
                return new(
                    [
                        new ScheduledTaskModel
                        {
                            Name = "Fixture",
                            Path = "\\",
                            FullPath = @"\Fixture",
                            IsEnabled = enabled,
                            HasBootTrigger = true,
                        },
                    ],
                    true
                );
            }

            var scheduled = new ScheduledTasksViewModel(
                presenter,
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanTasksAsync = _ => Task.FromResult(Scan()),
            };
            var startup = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                presenter,
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanAppsAsync = () =>
                {
                    appReads++;
                    return Task.FromResult(new StartupScan<StartupApp>([]));
                },
                ScanTasksAsync = () =>
                    Task.FromResult(StartupManagerService.BuildStartupTasks(Scan())),
            };
            ViewModel first = startupFirst ? startup : scheduled;
            ViewModel second = startupFirst ? scheduled : startup;
            async Task VisitAsync()
            {
                await first.OnNavigatedToAsync();
                await first.OnNavigatedFromAsync();
                await second.OnNavigatedToAsync();
                await second.OnNavigatedFromAsync();
                Assert.Equal(enabled, Assert.Single(startup.Tasks).IsEnabled);
                Assert.Equal(enabled, Assert.Single(scheduled.Tasks).IsEnabled);
            }

            await VisitAsync();
            enabled = false;
            revisions.NotifyScheduledTasksChanged();
            await VisitAsync();
            await VisitAsync();
            Assert.Equal(4, taskReads);

            enabled = true;
            revisions.NotifyScheduledTasksChanged();
            await VisitAsync();
            Assert.Equal(6, taskReads);
            Assert.Equal(1, appReads);
            Assert.Empty(snackbar.Shown);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InventoryScan_RepeatsAReadInvalidatedWhileInFlight(bool manualRefresh) =>
        RunInStaThreadAsync(async () =>
        {
            var revisions = new CrossPageEventBus();
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var presenter = new ToolRunPresenter(
                TestRunner.New(),
                dialogs,
                snackbar,
                NullLogger<ToolRunPresenter>.Instance
            );
            TaskCompletionSource? releaseRead = null;
            var taskExists = true;

            async Task<List<T>> ReadAsync<T>(T row)
            {
                List<T> snapshot = taskExists ? [row] : [];
                if (releaseRead is { } pendingRead)
                    await pendingRead.Task;
                return snapshot;
            }

            var scheduled = new ScheduledTasksViewModel(
                presenter,
                dialogs,
                snackbar,
                NullLogger<ScheduledTasksViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanTasksAsync = async _ => new ScheduledTaskScan(
                    await ReadAsync(
                        new ScheduledTaskModel
                        {
                            Name = "Fixture",
                            Path = "\\",
                            FullPath = "\\Fixture",
                        }
                    ),
                    Succeeded: true
                ),
            };
            var startup = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                presenter,
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                InventoryRevisions = revisions,
                ScanAppsAsync = () => Task.FromResult(new StartupScan<StartupApp>([])),
                ScanTasksAsync = async () =>
                    new StartupScan<StartupTask>(
                        await ReadAsync(new StartupTask { TaskName = "Fixture", TaskPath = "\\" })
                    ),
            };

            if (manualRefresh)
            {
                await scheduled.OnNavigatedToAsync();
                await startup.OnNavigatedToAsync();
            }

            releaseRead = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var loading = manualRefresh
                ? Task.WhenAll(
                    scheduled.RefreshCommand.ExecuteAsync(null),
                    startup.RefreshCommand.ExecuteAsync(null)
                )
                : Task.WhenAll(scheduled.OnNavigatedToAsync(), startup.OnNavigatedToAsync());
            taskExists = false;
            revisions.NotifyScheduledTasksChanged();
            releaseRead.SetResult();

            await loading;

            Assert.Empty(scheduled.Tasks);
            Assert.Empty(startup.Tasks);
        });

    [Fact]
    public Task Expansion_KeepsRowsUsableAndSharesOneReadAcrossTogglesAndVisits() =>
        RunInStaThreadAsync(async () =>
        {
            var direct = InventoryRow(@"\Microsoft");
            var child = InventoryRow(@"\Microsoft\Windows");
            var pending = new TaskCompletionSource<ScheduledTaskScan>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var scans = new List<ScheduledTaskScope>();
            var vm = Inventory(scope =>
            {
                scans.Add(scope);
                return scope == ScheduledTaskScope.Visible
                    ? Task.FromResult(new ScheduledTaskScan([direct], true))
                    : pending.Task;
            });

            await vm.OnNavigatedToAsync();
            var resets = 0;
            vm.Tasks.CollectionChanged += (_, _) => resets++;
            vm.HideMicrosoftTasks = false;
            Assert.True(vm.IsLoadingMore);
            Assert.False(vm.IsLoading);
            Assert.True(vm.ShowRefreshButton);
            Assert.Same(direct, Assert.Single(vm.Tasks));
            vm.HideMicrosoftTasks = true;
            vm.HideMicrosoftTasks = false;
            var leaving = vm.OnNavigatedFromAsync();
            var returning = Task.CompletedTask;
            try
            {
                await leaving.WaitAsync(
                    TimeSpan.FromSeconds(5),
                    TestContext.Current.CancellationToken
                );
                returning = vm.OnNavigatedToAsync();
                Assert.True(vm.RunTaskCommand.CanExecute(direct));
                vm.HideMicrosoftTasks = true;
            }
            finally
            {
                pending.SetResult(new ScheduledTaskScan([child], true));
                await Task.WhenAll(leaving, returning);
            }

            Assert.True(vm.HideMicrosoftTasks);
            Assert.False(vm.IsLoadingMore);
            Assert.Same(direct, Assert.Single(vm.Tasks));
            Assert.Equal(0, resets);
            vm.HideMicrosoftTasks = false;
            Assert.Equal([direct.FullPath, child.FullPath], vm.Tasks.Select(t => t.FullPath));
            Assert.Equal(
                [ScheduledTaskScope.Visible, ScheduledTaskScope.MicrosoftDescendants],
                scans
            );
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshAsync_ScanFailed_KeepsCachedTasksReadOnlyUntilReentryAsync(bool throws) =>
        RunInStaThreadAsync(async () =>
        {
            var snackbar = new FakeSnackbarService();
            var scans = 0;
            var vm = Inventory(
                _ =>
                {
                    if (++scans == 2)
                        return throws
                            ? throw new UnauthorizedAccessException()
                            : Task.FromResult(new ScheduledTaskScan([], false));
                    return Task.FromResult(new ScheduledTaskScan([InventoryRow(@"\Tools")], true));
                },
                snackbar
            );
            await vm.OnNavigatedToAsync();
            var old = Assert.Single(vm.Tasks);
            Assert.True(vm.ToggleTaskCommand.CanExecute(old));
            if (throws)
            {
                await vm.OnNavigatedFromAsync();
                vm.InventoryRevisions.NotifyScheduledTasksChanged();
                await vm.OnNavigatedToAsync();
            }
            else
                await vm.RefreshCommand.ExecuteAsync(null);

            Assert.Same(old, Assert.Single(vm.Tasks));
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            Assert.False(vm.ToggleTaskCommand.CanExecute(old));
            Assert.False(vm.RunTaskCommand.CanExecute(old));
            Assert.False(vm.StopTaskCommand.CanExecute(old));
            Assert.False(vm.DeleteTaskCommand.CanExecute(old));
            AssertTaskScanWarning(snackbar);

            await vm.OnNavigatedFromAsync();
            await vm.OnNavigatedToAsync();
            Assert.Equal(3, scans);
            var fresh = Assert.Single(vm.Tasks);
            Assert.NotSame(old, fresh);
            Assert.True(vm.ToggleTaskCommand.CanExecute(fresh));
            Assert.True(vm.RunTaskCommand.CanExecute(fresh));
            Assert.True(vm.StopTaskCommand.CanExecute(fresh));
            Assert.True(vm.DeleteTaskCommand.CanExecute(fresh));
            Assert.Single(snackbar.Shown);
        });

    [Fact]
    public Task EmptyScanFailure_RemainsDistinctUntilRefreshSucceedsAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var snackbar = new FakeSnackbarService();
            var reads = 0;
            var vm = Inventory(
                _ =>
                    ++reads == 1
                        ? Task.FromException<ScheduledTaskScan>(new IOException())
                        : Task.FromResult(new ScheduledTaskScan([], true)),
                snackbar
            );

            await vm.OnNavigatedToAsync();
            Assert.True(vm.IsScanIncomplete);
            Assert.False(vm.HasData);
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            AssertTaskScanWarning(snackbar);

            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.False(vm.IsScanIncomplete);
            Assert.Empty(vm.Tasks);
            Assert.Single(snackbar.Shown);
        });

    [Fact]
    public Task OnNavigatedToAsync_PartialScan_AllowsFreshRowsAndRetriesMissingFoldersAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var snackbar = new FakeSnackbarService();
            var scans = 0;
            var vm = Inventory(
                _ => Task.FromResult(new ScheduledTaskScan([InventoryRow(@"\Tools")], ++scans > 1)),
                snackbar
            );
            await vm.OnNavigatedToAsync();
            Assert.True(vm.ToggleTaskCommand.CanExecute(Assert.Single(vm.Tasks)));
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.RefreshCommand.CanExecute(null));
            AssertTaskScanWarning(snackbar);
            await vm.OnNavigatedFromAsync();
            await vm.OnNavigatedToAsync();
            Assert.Equal(2, scans);
            Assert.True(vm.ToggleTaskCommand.CanExecute(Assert.Single(vm.Tasks)));
            Assert.Single(snackbar.Shown);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Expansion_DiscardsResultsAfterRefreshOrRevisionChange(bool refresh) =>
        RunInStaThreadAsync(async () =>
        {
            var pending = new TaskCompletionSource<ScheduledTaskScan>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var scans = new List<ScheduledTaskScope>();
            var vm = Inventory(scope =>
            {
                scans.Add(scope);
                return scope switch
                {
                    ScheduledTaskScope.Visible => Task.FromResult(
                        new ScheduledTaskScan([InventoryRow(@"\")], true)
                    ),
                    ScheduledTaskScope.MicrosoftDescendants => pending.Task,
                    _ => Task.FromResult(new ScheduledTaskScan([], true)),
                };
            });

            await vm.OnNavigatedToAsync();
            vm.HideMicrosoftTasks = false;
            var publishedStaleRow = false;
            vm.Tasks.CollectionChanged += (_, _) =>
                publishedStaleRow |= vm.Tasks.Any(t => t.IsMicrosoftTask);
            if (!refresh)
                vm.InventoryRevisions.NotifyScheduledTasksChanged();
            var updated = refresh ? vm.RefreshCommand.ExecuteAsync(null) : vm.OnNavigatedToAsync();
            var stale = Assert.Single(vm.Tasks);
            Assert.True(vm.IsLoading);
            Assert.False(vm.IsLoadingMore);
            Assert.False(vm.ToggleTaskCommand.CanExecute(stale));
            Assert.False(vm.RunTaskCommand.CanExecute(stale));
            Assert.False(vm.StopTaskCommand.CanExecute(stale));
            Assert.False(vm.DeleteTaskCommand.CanExecute(stale));
            pending.SetResult(new ScheduledTaskScan([InventoryRow(@"\Microsoft\Deleted")], true));
            await updated;
            await vm.OnNavigatedToAsync();

            Assert.False(publishedStaleRow);
            Assert.Empty(vm.Tasks);
            Assert.False(vm.HideMicrosoftTasks);
            Assert.Equal(
                [
                    ScheduledTaskScope.Visible,
                    ScheduledTaskScope.MicrosoftDescendants,
                    ScheduledTaskScope.All,
                ],
                scans
            );
        });

    [Fact]
    public Task Expansion_RetriesIncompleteFoldersWithoutDuplicatingPartialResults() =>
        RunInStaThreadAsync(async () =>
        {
            var snackbar = new FakeSnackbarService();
            var reads = 0;
            var vm = Inventory(
                scope =>
                {
                    if (scope == ScheduledTaskScope.Visible)
                        return Task.FromResult(new ScheduledTaskScan([], true));
                    var first = InventoryRow(@"\Microsoft\One");
                    var result =
                        ++reads == 1
                            ? new ScheduledTaskScan([first], false)
                            : new ScheduledTaskScan([first, InventoryRow(@"\Microsoft\Two")], true);
                    return Task.FromResult(result);
                },
                snackbar
            );

            await vm.OnNavigatedToAsync();
            Assert.Empty(vm.Tasks);
            Assert.True(vm.ShowRefreshButton);
            Assert.True(vm.IsNotLoading);
            vm.HideMicrosoftTasks = false;
            Assert.Single(vm.Tasks);
            AssertTaskScanWarning(snackbar);
            Assert.False(vm.IsLoadingMore);
            Assert.True(vm.IsScanIncomplete);
            vm.HideMicrosoftTasks = true;
            Assert.Empty(vm.Tasks);
            Assert.False(vm.IsScanIncomplete);
            vm.HideMicrosoftTasks = false;
            await vm.OnNavigatedToAsync();

            Assert.False(vm.IsScanIncomplete);
            Assert.Equal(2, reads);
            Assert.Equal(
                [@"\Microsoft\One\Fixture", @"\Microsoft\Two\Fixture"],
                vm.Tasks.Select(t => t.FullPath)
            );
        });

    [Fact]
    public Task Expansion_WhileAway_DoesNotRescanOrPublishAnInvalidatedFolder() =>
        RunInStaThreadAsync(async () =>
        {
            var pending = new TaskCompletionSource<ScheduledTaskScan>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var scopes = new List<ScheduledTaskScope>();
            var snackbar = new FakeSnackbarService();
            var vm = Inventory(
                scope =>
                {
                    scopes.Add(scope);
                    return scope == ScheduledTaskScope.MicrosoftDescendants
                        ? pending.Task
                        : Task.FromResult(new ScheduledTaskScan([], true));
                },
                snackbar
            );
            await vm.OnNavigatedToAsync();
            vm.HideMicrosoftTasks = false;
            var waiting = vm.OnNavigatedToAsync();
            var leaving = vm.OnNavigatedFromAsync();
            try
            {
                await leaving.WaitAsync(
                    TimeSpan.FromSeconds(5),
                    TestContext.Current.CancellationToken
                );
                vm.InventoryRevisions.NotifyScheduledTasksChanged();
            }
            finally
            {
                pending.SetResult(
                    new ScheduledTaskScan([InventoryRow(@"\Microsoft\Denied")], false)
                );
                await Task.WhenAll(leaving, waiting);
            }

            Assert.Empty(vm.Tasks);
            Assert.Empty(snackbar.Shown);
            Assert.False(vm.IsLoadingMore);
            Assert.Equal(
                [ScheduledTaskScope.Visible, ScheduledTaskScope.MicrosoftDescendants],
                scopes
            );
            vm.HideMicrosoftTasks = true;
            await vm.OnNavigatedToAsync();
            Assert.Equal(ScheduledTaskScope.Visible, scopes[2]);
        });

    private static void AssertTaskScanWarning(FakeSnackbarService snackbar)
    {
        var notice = Assert.Single(snackbar.Shown);
        Assert.Equal(Loc.Instance["ScheduledTasks.Header.Title"], notice.Title);
        Assert.Equal(Loc.Instance["Common.Scan.Incomplete"], notice.Message);
        Assert.Equal(ControlAppearance.Caution, notice.Severity);
    }

    private static ScheduledTaskModel InventoryRow(string path) =>
        new()
        {
            Name = "Fixture",
            Path = path,
            FullPath = path.TrimEnd('\\') + @"\Fixture",
        };

    private static ScheduledTasksViewModel Inventory(
        Func<ScheduledTaskScope, Task<ScheduledTaskScan>> scan,
        FakeSnackbarService? snackbar = null,
        Func<string, ScheduledTaskStatus>? readTaskState = null
    )
    {
        var dialogs = new ContentDialogService();
        snackbar ??= new FakeSnackbarService();
        var presenter = new ToolRunPresenter(
            TestRunner.New(),
            dialogs,
            snackbar,
            NullLogger<ToolRunPresenter>.Instance
        );
        return new ScheduledTasksViewModel(
            presenter,
            dialogs,
            snackbar,
            NullLogger<ScheduledTasksViewModel>.Instance
        )
        {
            InventoryRevisions = new CrossPageEventBus(),
            ScanTasksAsync = scan,
            ReadTaskState = readTaskState ?? ScheduledTaskService.GetTaskStatus,
        };
    }

    private static Task<OptimizationResult> RunAsync(
        OperationRunner runner,
        OperationSubject subject,
        Func<OptimizationContext, OpResult> work
    )
    {
        return runner.RunAsync(
            new OperationRequest(
                subject,
                "Scheduled task test",
                NullLogger.Instance,
                RevertPersistence.Disabled,
                (_, context) =>
                    Task.Run(() =>
                    {
                        work(context);
                        return context.Changes.ToApplyResult();
                    })
            ),
            new NoProgress(),
            TestContext.Current.CancellationToken
        );
    }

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

    private sealed class NoProgress : IProgress<ProcessingProgress>
    {
        public void Report(ProcessingProgress value) { }
    }

    /// <summary>Records what a component logged, and the runs the lifecycle started.</summary>
    /// <typeparam name="T">The category the logger is created for.</typeparam>
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public List<string> Started { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            var message = formatter(state, exception);
            Messages.Add(
                $"{logLevel}: {message}{exception switch { null => "", _ => $" [{exception.GetType().Name}: {exception.Message}]" }}"
            );
            if (message.StartsWith("Starting run of", StringComparison.Ordinal))
                Started.Add(message);
        }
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
}
