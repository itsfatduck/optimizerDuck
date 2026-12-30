using System.ComponentModel;
using System.Windows.Threading;
using optimizerDuck.Services.Optimization;

namespace optimizerDuck.Services.UI;

internal sealed class WindowCloseCoordinator(OperationLifetime lifetime)
{
    private bool _inProgress;
    private bool _allowClose;

    internal async Task RequestCloseAsync(
        CancelEventArgs args,
        Func<Task<bool>> handleRestart,
        Action close
    )
    {
        if (_allowClose)
            return;

        args.Cancel = true;
        if (_inProgress)
            return;

        _inProgress = true;
        try
        {
            await lifetime.StopAsync();
            // Leave the original Closing event before invoking a second close.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!await handleRestart())
            {
                lifetime.Reopen();
                return;
            }
            _allowClose = true;
            close();
        }
        catch
        {
            _allowClose = false;
            lifetime.Reopen();
            throw;
        }
        finally
        {
            _inProgress = false;
        }
    }
}
