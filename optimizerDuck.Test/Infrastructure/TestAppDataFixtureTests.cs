using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;

namespace optimizerDuck.Test.Infrastructure;

public class TestAppDataFixtureTests
{
    [Fact]
    public void ToolRecordsAndRevertCleanupUseTheTestHostsTemporaryDirectory()
    {
        var root = TestAppDataFixture.RootPath;
        Assert.Equal(
            Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            Path.GetDirectoryName(root)
        );
        Assert.Equal(root, Shared.RootDirectory);
        Assert.Equal(Path.Combine(root, "Revert"), Shared.RevertDirectory);
        Assert.Equal(
            Path.Combine(root, "History", $"{ToolSubjects.ScheduledTasks.Id}.json"),
            ChangeRecordStore.PathFor(ToolSubjects.ScheduledTasks.Id)
        );
    }

    [Fact]
    public void RemoveOrphanedTempFiles_LeavesAnotherRunsBackupIntact()
    {
        var revert = Path.Combine(TestAppDataFixture.RootPath, "Revert");
        Assert.Equal(revert, Shared.RevertDirectory);
        var otherRun = Directory.CreateTempSubdirectory("optimizerDuck-other-run-");
        try
        {
            const string backup = """{"OptimizationName":"Sample startup task"}""";
            var fileName = $"{ToolSubjects.StartupManagerTasks.Id}.json.tmp";
            var outside = Path.Combine(otherRun.CreateSubdirectory("Revert").FullName, fileName);
            var inside = Path.Combine(revert, fileName);
            File.WriteAllText(outside, backup);
            Directory.CreateDirectory(revert);
            File.WriteAllText(inside, backup);

            RevertManager.RemoveOrphanedTempFiles(NullLogger.Instance);

            Assert.False(File.Exists(inside));
            Assert.Equal(backup, File.ReadAllText(outside));
        }
        finally
        {
            otherRun.Delete(recursive: true);
        }
    }
}
