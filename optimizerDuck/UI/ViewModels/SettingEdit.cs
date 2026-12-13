namespace optimizerDuck.UI.ViewModels;

internal sealed class SettingEdit
{
    private int _revision;
    internal Task Pending { get; private set; } = Task.CompletedTask;

    internal void Save(Func<Task> write, Action restore, Action<Exception> report) =>
        Pending = SaveAsync(++_revision, write, restore, report);

    private async Task SaveAsync(
        int revision,
        Func<Task> write,
        Action restore,
        Action<Exception> report
    )
    {
        try
        {
            await write();
        }
        catch (Exception ex)
        {
            // An earlier failure must not undo a newer preview of the same setting.
            if (revision == _revision)
                restore();
            report(ex);
        }
    }
}
