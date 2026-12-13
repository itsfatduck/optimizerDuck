using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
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
    public Task StartupRefresh_BlocksTogglesUntilTheSnapshotIsPublished() =>
        RunInStaThreadAsync(async () =>
        {
            var dialogs = new FakeContentDialogService();
            var scan = new TaskCompletionSource<List<StartupApp>>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var vm = new StartupManagerViewModel(
                new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                NewPresenter(dialogs, new FakeSnackbarService()),
                dialogs,
                NullLogger<StartupManagerViewModel>.Instance
            )
            {
                ScanAppsAsync = () => scan.Task,
                ScanTasksAsync = () => Task.FromResult(new List<StartupTask>()),
            };
            var app = new StartupApp
            {
                Name = "Fixture",
                Location = StartupAppLocation.RegistryHKCURun,
                PathOrKey = string.Empty,
            };
            vm.AddScannedApps([app]);
            Assert.True(vm.CanToggleApp);
            var refresh = vm.RefreshCommand.ExecuteAsync(null);
            Assert.True(vm.IsLoading);
            Assert.False(vm.CanToggleApp);
            var pending = vm.PendingAppToggle;
            app.IsEnabled = true;
            scan.SetResult([app]);
            await refresh;

            Assert.Same(pending, vm.PendingAppToggle);
            Assert.False(app.IsEnabled);
            Assert.False(vm.IsLoading);
            Assert.True(vm.CanToggleApp);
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
                var vm = new StartupManagerViewModel(
                    new StartupManagerService(NullLogger<StartupManagerService>.Instance),
                    NewPresenter(dialogs, snackbar),
                    dialogs,
                    NullLogger<StartupManagerViewModel>.Instance
                );
                var app = new StartupApp
                {
                    Name = "Fixture startup app",
                    Location = StartupAppLocation.UwpStartupTask,
                    PathOrKey = $@"HKEY_CURRENT_USER\{path}",
                    OriginalValueNameOrFileName = "FixtureTask",
                    ManifestEnabled = manifestEnabled,
                    IsEnabled = isEnabled,
                };

                vm.AddScannedApps([app]);
                app.IsEnabled = !isEnabled;
                await vm.PendingAppToggle;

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

    [Fact]
    public async Task RunAsync_ReportsTheRunEvenWhenNoBoxCanBeBuilt()
    {
        await RunInStaThreadAsync(async () =>
        {
            var subject = NewSubject();
            var dialogs = new FakeContentDialogService();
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

                // The box could not be built here, and the action still ran and was classified.
                Assert.Equal(OptimizationSuccessResult.Success, result.Status);
                Assert.Empty(snackbar.Shown);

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
                    notifications++
                );
                Assert.Equal(changesState ? 1 : 0, notifications);

                var recovered = Assert.Single(retry.RecoveredSteps);
                Assert.Empty(retry.FailedSteps);
                Assert.Equal(2, recovered.Attempt);

                // The retry landed in its run's record, and persisted no revert data.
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
                var result = await presenter.RunAsync(request);
                Assert.Equal(OptimizationSuccessResult.Failed, result.Status);
                Assert.Empty(result.FailedSteps);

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
                var result = await presenter.RunAsync(request);
                Assert.Equal(OptimizationSuccessResult.NothingToDo, result.Status);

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

    /// <summary>
    ///     Stands in for the dialog host a real shell provides, and records what was asked of it.
    /// </summary>
    private sealed class FakeContentDialogService : IContentDialogService
    {
        public List<string> ShownTitles { get; } = [];

        public Task<ContentDialogResult> ShowAsync(
            ContentDialog dialog,
            CancellationToken cancellationToken
        )
        {
            ShownTitles.Add(dialog.Title?.ToString() ?? string.Empty);
            return Task.FromResult(ContentDialogResult.None);
        }

        public ContentPresenter? GetDialogHost() => null;

        public ContentDialogHost? GetDialogHostEx() => null;

        public void SetDialogHost(ContentDialogHost dialogHost) { }

        public void SetDialogHost(ContentPresenter contentPresenter) { }

        public ContentPresenter? GetContentPresenter() => null;

        public void SetContentPresenter(ContentPresenter contentPresenter) { }
    }
}
