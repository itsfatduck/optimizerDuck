using System.Windows.Threading;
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

    [Fact]
    public Task RefreshTaskStateAsync_RunReadFinishesAfterToggle_KeepsNewerStateAsync() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new ContentDialogService();
            var snackbar = new FakeSnackbarService();
            var row = InventoryRow(@"\");
            row.IsEnabled = true;
            row.State = "Running";
            var started = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var release = new ManualResetEventSlim();
            var token = TestContext.Current.CancellationToken;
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
                        return ("Disabled", TaskEnabledState.Disabled);
                    started.SetResult();
                    release.Wait(token);
                    return ("Running", TaskEnabledState.Enabled);
                },
            };
            await vm.OnNavigatedToAsync();
            var oldRead = vm.RefreshTaskStateAsync(row);
            try
            {
                await started.Task.WaitAsync(token);
                await vm.ToggleTaskCommand.ExecuteAsync(row);
                release.Set();
                await oldRead;

                Assert.Equal(2, reads);
                Assert.False(row.IsEnabled);
                Assert.Equal("Disabled", row.State);
                Assert.Empty(snackbar.Shown);
            }
            finally
            {
                release.Set();
                await oldRead;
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
                call.Changes.Add("Fixture", "Toggle", true);
                return OpResult.Success();
            }

            (string?, TaskEnabledState) Read(string path)
            {
                verifiedPath = path;
                return enabled
                    ? ("Ready", TaskEnabledState.Enabled)
                    : ("Disabled", TaskEnabledState.Disabled);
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
                ScanAppsAsync = () => Task.FromResult(new List<StartupApp>()),
                ScanTasksAsync = () =>
                {
                    scans++;
                    return Task.FromResult<List<StartupTask>>([
                        new StartupTask
                        {
                            TaskName = "Fixture",
                            TaskPath = @"\Tools\",
                            IsEnabled = enabled,
                        },
                    ]);
                },
                SetTaskEnabledAsync = (call, _, target) => WriteAsync(call, target),
                ReadTaskState = Read,
            };
            ViewModel origin = fromStartup ? startup : scheduled;
            ViewModel destination = fromStartup ? scheduled : startup;
            await destination.OnNavigatedToAsync();
            if (expanding)
                scheduled.HideMicrosoftTasks = false;
            await destination.OnNavigatedFromAsync();
            await origin.OnNavigatedToAsync();
            var startupRow = Assert.Single(startup.Tasks);
            var scheduledRow = Assert.Single(scheduled.Tasks);
            try
            {
                var write = fromStartup
                    ? startup.ToggleTaskCommand.ExecuteAsync(startupRow)
                    : scheduled.ToggleTaskCommand.ExecuteAsync(scheduledRow);
                await origin.OnNavigatedFromAsync();
                var returning = destination.OnNavigatedToAsync();
                Assert.False(returning.IsCompleted);
                Assert.True(fromStartup ? scheduled.IsLoading : startup.IsLoading);
                if (expanding)
                {
                    Assert.False(scheduled.RunTaskCommand.CanExecute(scheduledRow));
                    Assert.False(scheduled.DeleteTaskCommand.CanExecute(scheduledRow));
                    folders.SetResult(new ScheduledTaskScan([], true));
                }
                Assert.Equal(2, scans);
                await (
                    fromStartup
                        ? scheduled.ToggleTaskCommand.ExecuteAsync(scheduledRow)
                        : startup.ToggleTaskCommand.ExecuteAsync(startupRow)
                );
                release.SetResult();
                await Task.WhenAll(write, returning);
                Assert.Equal(1, writes);
                Assert.Equal(3, scans);
                Assert.Equal(@"\Tools\Fixture", verifiedPath);
                Assert.Equal(!fromStartup, Assert.Single(startup.Tasks).IsEnabled);
                Assert.Equal(!fromStartup, Assert.Single(scheduled.Tasks).IsEnabled);
                Assert.Empty(snackbar.Shown);
            }
            finally
            {
                folders.TrySetResult(new ScheduledTaskScan([], true));
                release.TrySetResult();
                var subject = fromStartup
                    ? ToolSubjects.StartupManagerTasks
                    : ToolSubjects.ScheduledTasks;
                Cleanup(subject.Id);
            }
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
                ScanAppsAsync = () => Task.FromResult(new List<StartupApp>()),
                ScanTasksAsync = () =>
                    ReadAsync(new StartupTask { TaskName = "Fixture", TaskPath = "\\" }),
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
            await vm.OnNavigatedFromAsync();
            var returning = vm.OnNavigatedToAsync();
            Assert.True(vm.RunTaskCommand.CanExecute(direct));
            vm.HideMicrosoftTasks = true;
            pending.SetResult(new ScheduledTaskScan([child], true));
            await returning;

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
            Assert.False(vm.ToggleTaskCommand.CanExecute(old));
            Assert.False(vm.RunTaskCommand.CanExecute(old));
            Assert.False(vm.StopTaskCommand.CanExecute(old));
            Assert.False(vm.DeleteTaskCommand.CanExecute(old));
            Assert.Equal(
                Loc.Instance[
                    "Error.Unhandled.Message",
                    Loc.Instance["ScheduledTasks.Header.Title"]
                ],
                Assert.Single(snackbar.Shown).Message
            );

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
            Assert.Single(snackbar.Shown);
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
            Assert.Single(snackbar.Shown);
            Assert.False(vm.IsLoadingMore);
            vm.HideMicrosoftTasks = true;
            vm.HideMicrosoftTasks = false;
            await vm.OnNavigatedToAsync();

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
            await vm.OnNavigatedFromAsync();
            vm.InventoryRevisions.NotifyScheduledTasksChanged();
            pending.SetResult(new ScheduledTaskScan([InventoryRow(@"\Microsoft\Denied")], false));
            await waiting;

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

    private static ScheduledTaskModel InventoryRow(string path) =>
        new()
        {
            Name = "Fixture",
            Path = path,
            FullPath = path.TrimEnd('\\') + @"\Fixture",
        };

    private static ScheduledTasksViewModel Inventory(
        Func<ScheduledTaskScope, Task<ScheduledTaskScan>> scan,
        FakeSnackbarService? snackbar = null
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
        public List<(string Title, string Message)> Shown { get; } = [];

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
            Shown.Add((title, message));
        }
    }
}
