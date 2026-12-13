using System.Windows;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Services.Optimization;

namespace optimizerDuck.UI.ViewModels;

internal static class RestartPrompt
{
    internal static async Task<T> RunAsync<T>(Func<Task<T>> action)
        where T : IMutationResult
    {
        using var operation = OperationLifetime.Shared.Enter();
        try
        {
            var result = await action();
            if (result.ModifiedSystem && Application.Current is App app)
                app.HasPendingChanges = true;
            return result;
        }
        catch (RevertCancelledAfterMutationException)
        {
            if (Application.Current is App app)
                app.HasPendingChanges = true;
            throw;
        }
    }
}
