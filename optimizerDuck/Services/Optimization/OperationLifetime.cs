namespace optimizerDuck.Services.Optimization;

/// <summary>Closes admission and waits for active mutations to finish their bookkeeping.</summary>
internal sealed class OperationLifetime
{
    internal static OperationLifetime Shared { get; } = new();

    private readonly Lock _gate = new();
    private CancellationTokenSource _shutdown = new();
    private TaskCompletionSource? _drained;
    private TaskCompletionSource? _stopped;
    private int _active;

    internal bool IsStopping
    {
        get
        {
            lock (_gate)
                return _stopped is not null;
        }
    }

    internal Lease Enter(CancellationToken cancellationToken = default) =>
        TryEnter(cancellationToken)
        ?? throw new OperationCanceledException(new CancellationToken(true));

    internal Lease? TryEnter(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_stopped is not null)
                return null;

            var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _shutdown.Token
            );
            _active++;
            return new Lease(this, linked);
        }
    }

    internal Task StopAsync()
    {
        Task drained;
        TaskCompletionSource stopped;
        CancellationTokenSource shutdown;
        lock (_gate)
        {
            if (_stopped is not null)
                return _stopped.Task;

            stopped = _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
            drained =
                _active == 0
                    ? Task.CompletedTask
                    : (_drained = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            shutdown = _shutdown;
        }

        _ = CancelAndDrainAsync();
        return stopped.Task;

        async Task CancelAndDrainAsync()
        {
            try
            {
                await shutdown.CancelAsync().ConfigureAwait(false);
            }
            catch (AggregateException ex)
            {
                Serilog.Log.Warning(
                    ex,
                    "An operation cancellation callback failed during shutdown"
                );
            }
            await drained.ConfigureAwait(false);
            stopped.SetResult();
        }
    }

    internal void Reopen()
    {
        lock (_gate)
        {
            if (_stopped is null)
                return;
            if (!_stopped.Task.IsCompleted)
                throw new InvalidOperationException("Active operations are still draining.");

            _shutdown.Dispose();
            _shutdown = new();
            _stopped = null;
            _drained = null;
        }
    }

    internal sealed class Lease(OperationLifetime owner, CancellationTokenSource linked)
        : IDisposable
    {
        private readonly CancellationTokenSource _linked = linked;
        private int _disposed;

        internal CancellationToken Token { get; } = linked.Token;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _linked.Dispose();
            lock (owner._gate)
            {
                if (--owner._active == 0)
                    owner._drained?.TrySetResult();
            }
        }
    }
}
