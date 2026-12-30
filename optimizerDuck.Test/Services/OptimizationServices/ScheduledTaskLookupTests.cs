using System.IO;
using System.Runtime.InteropServices;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Test.Services.OptimizationServices;

public class ScheduledTaskLookupTests
{
    [Fact]
    public void ReadTaskState_FailedReadbackStaysUnknownUntilRetrySucceeds()
    {
        var attempts = 0;
        (string? State, bool Enabled)? Query(string _) =>
            ++attempts switch
            {
                1 => ("Disabled", false),
                2 => throw new UnauthorizedAccessException(),
                3 => throw new COMException("Scheduler unavailable"),
                _ => ("Ready", true),
            };

        const string path = @"\Vendor\Jobs\Nightly";
        var before = ScheduledTaskService.ReadTaskState(path, null, Query);
        var denied = ScheduledTaskService.ReadTaskState(path, null, Query);
        var unavailable = ScheduledTaskService.ReadTaskState(path, null, Query);
        var retry = ScheduledTaskService.ReadTaskState(path, null, Query);

        Assert.Equal(TaskEnabledState.Disabled, before.Enabled);
        Assert.Equal(TaskEnabledState.Unknown, denied.Enabled);
        Assert.Null(denied.State);
        Assert.Equal(TaskEnabledState.Unknown, unavailable.Enabled);
        Assert.Null(unavailable.State);
        Assert.Equal(TaskEnabledState.Enabled, retry.Enabled);
        Assert.Equal("Ready", retry.State);
    }

    [Theory]
    [InlineData("Root task", @"\", "Root task")]
    [InlineData(@"\Root task", @"\", "Root task")]
    [InlineData(@"\Vendor\Jobs\Nightly", @"\Vendor\Jobs", "Nightly")]
    public void OpenTask_MissingTask_UsesItsOwnFolderAndName(
        string path,
        string expectedFolder,
        string expectedName
    )
    {
        var result = ScheduledTaskService.OpenTask(path, (folder, name) =>
        {
            Assert.Equal(expectedFolder, folder);
            Assert.Equal(expectedName, name);
            throw new FileNotFoundException();
        });

        Assert.Null(result);
    }

    [Fact]
    public void OpenTask_MissingFolder_ReportsMissing()
    {
        var task = ScheduledTaskService.OpenTask(@"\Deleted\Task", (_, _) =>
            throw new DirectoryNotFoundException()
        );

        Assert.Null(task);
    }

    [Fact]
    public void OpenTask_AccessDenied_PropagatesToTheCaller()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            ScheduledTaskService.OpenTask(@"\Vendor\Task", (_, _) =>
                throw new UnauthorizedAccessException()
            )
        );
    }

    [Fact]
    public void OpenTask_SchedulerOffline_PreservesTheNativeFailure()
    {
        var failure = new COMException("Scheduler unavailable", unchecked((int)0x800706BA));

        var actual = Assert.Throws<COMException>(() =>
            ScheduledTaskService.OpenTask(@"\Vendor\Task", (_, _) => throw failure)
        );

        Assert.Same(failure, actual);
    }

    [Fact]
    public void OpenTask_AmbiguousNull_CannotConfirmAbsence()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ScheduledTaskService.OpenTask(@"\Vendor\Task", (_, _) => null!)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"\")]
    [InlineData(@"\Vendor\")]
    public void OpenTask_NoTaskName_DoesNotOpenAnotherTask(string path)
    {
        Assert.Throws<ArgumentException>(() =>
            ScheduledTaskService.OpenTask(path, (_, _) => throw new InvalidOperationException())
        );
    }
}
