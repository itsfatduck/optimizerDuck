using System.IO;
using optimizerDuck.Common.Helpers;

namespace optimizerDuck.Services.Revert;

/// <summary>Serializes a subject's system changes and undo journal across app instances.</summary>
internal static class RevertSubjectLock
{
    private static readonly AsyncLocal<FileStream?> Current = new();

    internal static Task RunAsync(
        Guid id,
        Func<Task> action,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            id,
            async () =>
            {
                await action().ConfigureAwait(false);
                return true;
            },
            cancellationToken
        );

    internal static async Task<T> RunAsync<T>(
        Guid id,
        Func<Task<T>> action,
        CancellationToken cancellationToken
    )
    {
        var directory = Path.Combine(Shared.RootDirectory, "RevertLocks");
        var path = Path.Combine(directory, $"{id:D}.lock");
        var previous = Current.Value;
        if (
            previous is { CanWrite: true }
            && StringComparer.OrdinalIgnoreCase.Equals(previous.Name, path)
        )
            return await action().ConfigureAwait(false);

        Directory.CreateDirectory(directory);
        using var lease = await OpenAsync(path, cancellationToken).ConfigureAwait(false);
        Current.Value = lease;
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            Current.Value = previous;
        }
    }

    private static async Task<FileStream> OpenAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        // The handle is the lock. Keeping the empty file lets waiters always open the same path.
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
