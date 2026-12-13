using optimizerDuck.Domain.Execution;
using optimizerDuck.Services.UI;

namespace optimizerDuck.Test.Services.UI;

public class BloatwareRemovalParsingTests
{
    [Theory]
    [InlineData("Removed: Test.Package", ChangeKind.Irreversible, true)]
    [InlineData("Removed provisioned package: Test.Package", ChangeKind.Irreversible, true)]
    [InlineData("Already removed: Test.Package", ChangeKind.Skip, true)]
    [InlineData("No installed package found for Test.Package", ChangeKind.Skip, true)]
    [InlineData("Provisioned package not found", ChangeKind.Skip, true)]
    [InlineData("Skipping provisioned package removal (disabled by user)", ChangeKind.Skip, true)]
    [InlineData("Failed: Test.Package. Error: in use", ChangeKind.Refused, false)]
    [InlineData(
        "Failed removing provisioned package: Test.Package. Error: denied",
        ChangeKind.Refused,
        false
    )]
    public void RecordRemovalOutput_RecordsTheEffect(string line, ChangeKind kind, bool ok)
    {
        var changes = new ChangeSet();
        Assert.True(
            BloatwareService.RecordRemovalOutput(
                changes,
                "Test",
                $"Searching provisioned package...\r\n{line}\r\nAppX removal finished.\r\n"
            )
        );

        var step = Assert.Single(changes.Changes);
        Assert.Equal(kind, step.Kind);
        Assert.Equal(ok, step.Ok);
        Assert.Equal(line, ok ? step.Description : step.Error);
    }

    [Fact]
    public void RecordRemovalOutput_MissingCompletionPreservesConfirmedRemoval()
    {
        var changes = new ChangeSet();
        Assert.False(
            BloatwareService.RecordRemovalOutput(changes, "Test", "Removed: Test.Package")
        );
        Assert.True(changes.HasConfirmedMutation);
    }
}
