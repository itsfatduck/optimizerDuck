using System.Windows.Threading;

namespace optimizerDuck.Test.UI;

internal static class StaThread
{
    internal static Task RunInStaThreadAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                var run = dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await action();
                    }
                    finally
                    {
                        dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
                    }
                });

                Dispatcher.Run();
                tcs.SetFromTask(run.Task.Unwrap());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
