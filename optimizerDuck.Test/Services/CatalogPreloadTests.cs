using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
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

    [Fact]
    public async Task Customize_SeparatePagesPreserveEachSettingAndItsHistory()
    {
        var registry = new CustomizeRegistry(NullLogger<CustomizeRegistry>.Instance);
        await registry.EnsurePreloadedAsync();

        var pages = registry.Categories;
        var settings = pages.SelectMany(page => page.Features).ToArray();
        var declared = typeof(Preferences)
            .Assembly.GetTypes()
            .Where(type =>
                type.IsNestedPublic
                && !type.IsAbstract
                && typeof(ICustomizeSetting).IsAssignableFrom(type)
            );
        Assert.Equal(
            declared.OrderBy(type => type.FullName),
            settings.Select(item => item.GetType()).OrderBy(type => type.FullName)
        );
        Assert.All(settings, setting =>
            Assert.Equal(
                setting.GetType().DeclaringType,
                Assert.IsAssignableFrom<BaseCustomizeSetting>(setting).OwnerType
            )
        );
        var routes = pages.Select(page =>
            page.GetType().GetCustomAttribute<CustomizeCategoryAttribute>()?.PageType
        );
        Assert.All(routes, route => Assert.NotNull(route));
        Assert.Distinct(routes);

        var alignment = pages
            .OfType<TaskbarSettings>()
            .Single()
            .Features.OfType<Preferences.TaskbarAlignment>()
            .Single();
        var hidden = pages
            .OfType<FileExplorerSettings>()
            .Single()
            .Features.OfType<Preferences.ShowHiddenFiles>()
            .Single();
        Assert.Equal(
            Guid.Parse("072f43f6-4e60-97e2-2c5d-daa95eca9bbe"),
            ToolSubjects.Customize(alignment).Id
        );
        Assert.Equal(
            Guid.Parse("02d7ba3b-058a-b80f-e4db-0677f1c34413"),
            ToolSubjects.Customize(hidden).Id
        );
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
