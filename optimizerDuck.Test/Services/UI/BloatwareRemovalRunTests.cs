using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;

namespace optimizerDuck.Test.Services.UI;

public class BloatwareRemovalRunTests
{
    [Fact]
    public async Task RemoveAppXPackageAsync_AlreadyCancelled_DoesNotSubmitScript()
    {
        var service = new TestService(() =>
            throw new InvalidOperationException("Unexpected launch.")
        );
        var call = new OpCall
        {
            Logger = NullLogger.Instance,
            CancellationToken = new CancellationToken(canceled: true),
        };
        var package = new AppXPackage
        {
            Name = "Fixture",
            PackageFullName = "Fixture_1.0.0.0_x64__fixture",
            InstallLocation = string.Empty,
            Publisher = "Fixture",
            Version = "1.0.0.0",
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RemoveAppXPackageAsync(call, package, removeProvisioned: true)
        );
        Assert.Empty(call.Changes.Changes);
    }

    [Theory]
    [InlineData(
        "No installed package found for Fixture\nAppX removal finished.",
        0,
        false,
        OptimizationSuccessResult.NothingToDo,
        false,
        false
    )]
    [InlineData(
        "Removed: Fixture\nAppX removal finished.",
        0,
        false,
        OptimizationSuccessResult.Success,
        true,
        false
    )]
    [InlineData(
        "Removed: Fixture\nAppX removal finished.",
        0,
        false,
        OptimizationSuccessResult.Success,
        true,
        true
    )]
    [InlineData(
        "Removed: Fixture\nFailed removing provisioned package: Fixture. Error: denied\nAppX removal finished.",
        0,
        false,
        OptimizationSuccessResult.PartialSuccess,
        true,
        false
    )]
    [InlineData("", 0, false, OptimizationSuccessResult.Failed, false, false)]
    [InlineData(
        "Removed: Fixture",
        -1,
        false,
        OptimizationSuccessResult.PartialSuccess,
        true,
        false
    )]
    [InlineData(
        "Removed: Fixture",
        -1,
        true,
        OptimizationSuccessResult.PartialSuccess,
        true,
        false
    )]
    public async Task RemoveAppXPackageAsync_PersistsOnlyObservedEffects(
        string stdout,
        int exitCode,
        bool cancel,
        OptimizationSuccessResult status,
        bool modified,
        bool startupFirst
    )
    {
        var id = ToolSubjects.AppX.Id;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var fixtureInstalled = true;
        var service = new TestService(() =>
        {
            if (stdout.StartsWith("Removed:", StringComparison.Ordinal))
                fixtureInstalled = false;
            if (cancel)
                cancellation.Cancel();
            return (
                new ShellResult
                {
                    Command = "Fixture",
                    Stdout = stdout,
                    Stderr = !cancel && exitCode != 0 ? "Fixture shell timeout" : string.Empty,
                    ExitCode = exitCode,
                    Duration = TimeSpan.Zero,
                },
                cancel
            );
        });
        var request = new OperationRequest(
            ToolSubjects.AppX,
            "Fixture",
            NullLogger.Instance,
            RevertPersistence.Disabled,
            async (_, context) =>
            {
                await service.RemoveAppXPackageAsync(
                    context,
                    new AppXPackage
                    {
                        Name = "Fixture",
                        PackageFullName = "Fixture_1.0.0.0_x64__fixture",
                        InstallLocation = string.Empty,
                        Publisher = "Fixture",
                        Version = "1.0.0.0",
                    },
                    removeProvisioned: true
                );
                return context.Changes.ToApplyResult();
            }
        );

        var revisions = new CrossPageEventBus();
        var dialogs = new ContentDialogService();
        var snackbar = new SnackbarService();
        var presenter = new ToolRunPresenter(
            TestRunner.New(),
            dialogs,
            snackbar,
            NullLogger<ToolRunPresenter>.Instance
        );
        var bloatware = new BloatwareViewModel(
            service,
            presenter,
            dialogs,
            NullLogger<BloatwareViewModel>.Instance
        )
        {
            InventoryRevisions = revisions,
        };
        var scheduled = new ScheduledTasksViewModel(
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
                        fixtureInstalled
                            ?
                            [
                                new()
                                {
                                    Name = "Fixture",
                                    Path = "\\",
                                    FullPath = "\\Fixture",
                                },
                            ]
                            : [],
                        Succeeded: true
                    )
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
            ScanAppsAsync = () =>
                Task.FromResult(
                    new StartupScan<StartupApp>(
                        fixtureInstalled
                            ?
                            [
                                new()
                                {
                                    Name = "Fixture",
                                    Location = StartupAppLocation.UwpStartupTask,
                                    PathOrKey = "Fixture",
                                },
                            ]
                            : []
                    )
                ),
            ScanTasksAsync = () =>
                Task.FromResult(
                    new StartupScan<StartupTask>(
                        fixtureInstalled ? [new() { TaskName = "Fixture", TaskPath = "\\" }] : []
                    )
                ),
        };

        var first = startupFirst ? (ViewModel)startup : scheduled;
        var second = startupFirst ? (ViewModel)scheduled : startup;
        await first.OnNavigatedToAsync();
        await second.OnNavigatedToAsync();
        var oldScheduledTask = Assert.Single(scheduled.Tasks);
        var oldStartupTask = Assert.Single(startup.Tasks);
        var oldApp = Assert.Single(startup.Apps);

        try
        {
            var result = await bloatware.RunRemovalAsync(request, cancellation.Token);
            await first.OnNavigatedToAsync();
            await second.OnNavigatedToAsync();
            if (modified)
            {
                Assert.Empty(scheduled.Tasks);
                Assert.Empty(startup.Tasks);
                Assert.Empty(startup.Apps);
            }
            else
            {
                Assert.Same(oldScheduledTask, Assert.Single(scheduled.Tasks));
                Assert.Same(oldStartupTask, Assert.Single(startup.Tasks));
                Assert.Same(oldApp, Assert.Single(startup.Apps));
            }
            var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(id));
            Assert.Equal(status, result.Status);
            Assert.Equal(status.ToString(), record.Outcome);
            Assert.Equal(modified, result.ModifiedSystem);
            Assert.Equal(modified, record.Steps.Any(step => step.Kind == ChangeKind.Irreversible));
            Assert.Equal(
                status
                    is OptimizationSuccessResult.Failed
                        or OptimizationSuccessResult.PartialSuccess,
                record.Steps.Any(step => !step.Ok)
            );
            Assert.False(await RevertManager.IsAppliedAsync(id));
            if (status == OptimizationSuccessResult.NothingToDo)
                Assert.Equal(ChangeKind.Skip, Assert.Single(record.Steps).Kind);
            if (cancel)
                Assert.IsType<OperationCanceledException>(result.Exception);
            if (!cancel && exitCode != 0)
                Assert.Contains(record.Steps, step =>
                    step.NativeErrorCode == exitCode
                    && step.Error!.Contains("Fixture shell timeout")
                );
        }
        finally
        {
            File.Delete(ChangeRecordStore.PathFor(id));
        }
    }

    private sealed class TestService(Func<(ShellResult, bool)> execute)
        : BloatwareService(
            NullLogger<BloatwareService>.Instance,
            new TestSettings(),
            TestShell.New()
        )
    {
        internal override Task<(ShellResult Result, bool Cancelled)> ExecuteRemovalAsync(
            string script,
            OpCall call
        ) => Task.FromResult(execute());
    }

    private sealed class TestSettings : IOptionsMonitor<AppSettings>
    {
        public AppSettings CurrentValue { get; } = new();

        public AppSettings Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<AppSettings, string?> listener) => null;
    }
}
