using Microsoft.Extensions.Logging;
using optimizerDuck.Services.Customize;
using optimizerDuck.Services.Optimization;

namespace optimizerDuck.Test.Services;

public class CatalogPreloadTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EnsurePreloadedAsync_SharesAttemptAndPreservesCategories(
        bool customize,
        bool failFirstAttempt
    )
    {
        var ct = TestContext.Current.CancellationToken;
        var failure = failFirstAttempt ? new InvalidOperationException("Warm-up failed.") : null;
        using var logger = new GatedPreloadLogger(failure);
        var (preload, getCategories, isPreloaded) = CreateCatalog(customize, logger);
        var startup = preload();
        Task navigation;
        try
        {
            await logger.Entered.WaitAsync(TimeSpan.FromSeconds(10), ct);
            navigation = preload();

            Assert.Same(startup, navigation);
            Assert.False(isPreloaded());
            Assert.Empty(getCategories());
        }
        finally
        {
            logger.Release();
        }

        if (failure is not null)
        {
            Assert.Same(
                failure,
                await Assert.ThrowsAsync<InvalidOperationException>(() => startup)
            );
            Assert.Same(
                failure,
                await Assert.ThrowsAsync<InvalidOperationException>(() => navigation)
            );
            Assert.False(isPreloaded());
            Assert.Empty(getCategories());
            await preload().WaitAsync(ct);
        }
        else
        {
            await navigation.WaitAsync(ct);
        }

        Assert.True(isPreloaded());
        var catalog = getCategories();
        Assert.NotEmpty(catalog);
        await preload().WaitAsync(ct);
        Assert.Same(catalog, getCategories());
    }

    private static (
        Func<Task> Preload,
        Func<object[]> Categories,
        Func<bool> IsPreloaded
    ) CreateCatalog(bool customize, GatedPreloadLogger logger)
    {
        if (customize)
        {
            var registry = new CustomizeRegistry(logger);
            return (
                registry.EnsurePreloadedAsync,
                () => registry.Categories,
                () => registry.IsPreloaded
            );
        }

        var optimization = new OptimizationRegistry(logger);
        return (
            optimization.EnsurePreloadedAsync,
            () => optimization.OptimizationCategories,
            () => optimization.IsPreloaded
        );
    }

    private sealed class GatedPreloadLogger(Exception? firstFailure)
        : ILogger<CustomizeRegistry>,
            ILoggerFactory
    {
        private readonly TaskCompletionSource _entered = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly TaskCompletionSource _release = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult();

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

        public void Dispose() { }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (!_entered.TrySetResult())
                return;

            _release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            if (firstFailure is not null)
                throw firstFailure;
        }
    }
}
