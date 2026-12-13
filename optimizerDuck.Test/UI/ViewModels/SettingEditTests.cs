using optimizerDuck.UI.ViewModels;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class SettingEditTests
{
    [Fact]
    public async Task FailedOlderPreviewCannotUndoNewerChoice()
    {
        var edit = new SettingEdit();
        var firstWrite = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var previews = new List<string>();
        var errors = new List<Exception>();
        edit.Save(() => firstWrite.Task, () => previews.Add("outdated rollback"), errors.Add);
        var older = edit.Pending;
        edit.Save(() => Task.CompletedTask, () => previews.Add("unexpected rollback"), errors.Add);
        firstWrite.SetException(new IOException("Fixture write failed"));
        await older;
        Assert.Empty(previews);
        Assert.Single(errors);

        edit.Save(
            () => Task.FromException(new IOException("Latest write failed")),
            () => previews.Add("restored durable setting"),
            errors.Add
        );
        await edit.Pending;
        Assert.Equal("restored durable setting", Assert.Single(previews));
        Assert.Equal(2, errors.Count);
    }
}
