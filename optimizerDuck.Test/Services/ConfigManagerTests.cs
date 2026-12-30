using System.Text.Json.Nodes;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Test.UI;

namespace optimizerDuck.Test.Services;

public sealed class ConfigManagerTests : IDisposable
{
    private readonly OperationLifetime _lifetime = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory(
        "optimizerDuck-config-"
    );
    private string ConfigPath => Path.Combine(_root.FullName, "appsettings.json");

    [Fact]
    public async Task Prepare_FreshInstall_FollowsWindowsWithDuckAccent()
    {
        await PrepareAsync();
        using var root = ReadConfiguration();
        Assert.Equal("FollowWindows", root["App:Theme"]);
        Assert.Equal("OptimizerDuck", root["App:Accent"]);
    }

    [Theory]
    [InlineData("""{"App:Language":"vi-VN","App:Theme":"Dark"}""", ThemePreference.Dark)]
    [InlineData(
        """{"App:Language":"vi-VN","App:Theme":"HighContrast"}""",
        ThemePreference.HighContrast
    )]
    [InlineData("""{"App:Language":"vi-VN","App:Theme":"Light"}""", ThemePreference.Light)]
    [InlineData(
        """
        {
          "aPp:LANGUAGE": "vi-VN",
          "App:Theme": "Dark",
          "APP:Future:Mode": "flat",
          "APP": { "Theme": "Light", "Future": { "Mode": "nested", "Keep": [1, true] } },
          "app": { "AnotherField": 42 },
          "Plugin:keep": 17
        }
        """,
        ThemePreference.Light
    )]
    public async Task Prepare_LegacyKeysSurviveDefaults_NestedWinsAndOldFileIsPreserved(
        string original,
        ThemePreference theme
    )
    {
        await File.WriteAllTextAsync(ConfigPath, original, TestContext.Current.CancellationToken);
        var cache = await PrepareAsync();
        using var root = ReadConfiguration();
        var loaded = root.Get<AppSettings>()!;
        Assert.Equal("vi-VN", loaded.App.Language);
        Assert.Equal(theme, loaded.App.Theme);
        Assert.Equal(MotionMode.FollowWindows, loaded.App.Motion);
        Assert.Equal("FollowWindows", root["App:Motion"]);
        if (original.Contains("Plugin", StringComparison.Ordinal))
        {
            Assert.Equal("nested", root["App:Future:Mode"]);
            Assert.Equal("True", root["app:Future:Keep:1"]);
            Assert.Equal("42", root["App:AnotherField"]);
            Assert.Equal("17", root["Plugin:keep"]);
        }
        var backup = Assert.Single(_root.GetFiles("appsettings.json.legacy-*.bak"));
        Assert.Equal(
            original,
            await File.ReadAllTextAsync(backup.FullName, TestContext.Current.CancellationToken)
        );

        var manager = NewManager(root, cache);
        await manager.SetAsync("OPTIMIZE:ShellTimeoutMs", "32000");
        var expected = await File.ReadAllTextAsync(
            ConfigPath,
            TestContext.Current.CancellationToken
        );
        await PrepareAsync();
        Assert.Equal(
            expected,
            await File.ReadAllTextAsync(ConfigPath, TestContext.Current.CancellationToken)
        );
        Assert.Single(_root.GetFiles("*.bak"));
        Assert.Equal(32000, root.Get<AppSettings>()!.Optimize.ShellTimeoutMs);
        Assert.Equal("vi-VN", root["App:Language"]);
        if (original.Contains("Plugin", StringComparison.Ordinal))
            Assert.Equal("17", root["Plugin:keep"]);
    }

    [Fact]
    public async Task Motion_RoundTripsByNameWithoutChangingSmoothScrolling()
    {
        var cache = await PrepareAsync();
        using var root = ReadConfiguration();
        var manager = NewManager(root, cache);
        await manager.SetAsync(x => x.Optimize.SmoothScrolling, true);
        foreach (var mode in new[] { MotionMode.Off, MotionMode.On, MotionMode.FollowWindows })
        {
            await manager.SetAsync(x => x.App.Motion, mode);
            using var saved = ReadConfiguration();
            Assert.Equal(mode.ToString(), saved["App:Motion"]);
            var settings = saved.Get<AppSettings>()!;
            Assert.Equal(mode, settings.App.Motion);
            Assert.True(settings.Optimize.SmoothScrolling);
        }
    }

    [Theory]
    [InlineData("{\"App\":")]
    [InlineData("[]")]
    [InlineData("  ")]
    public async Task Prepare_PreservesUnreadableInputByteForByteBeforeRestoringDefaults(
        string original
    )
    {
        await File.WriteAllTextAsync(
            ConfigPath,
            original,
            System.Text.Encoding.Unicode,
            TestContext.Current.CancellationToken
        );
        var bytes = await File.ReadAllBytesAsync(ConfigPath, TestContext.Current.CancellationToken);
        await PrepareAsync();

        var backup = Assert.Single(_root.GetFiles("appsettings.json.corrupt-*.bak"));
        Assert.Equal(
            bytes,
            await File.ReadAllBytesAsync(backup.FullName, TestContext.Current.CancellationToken)
        );
        using var root = ReadConfiguration();
        Assert.Equal(new AppSettings().App.Language, root["App:Language"]);
        Assert.Empty(_root.GetFiles("*.tmp"));
    }

    [Fact]
    public Task StopAsync_QueuedThemeChanges_DrainsWritesAndRejectsNewEditsUntilReopened() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var cache = await PrepareAsync();
            using var root = ReadConfiguration();
            var manager = NewManager(root, cache);
            var dispatcher = Dispatcher.CurrentDispatcher;
            var token = TestContext.Current.CancellationToken;
            var timeout = TimeSpan.FromSeconds(5);
            var lightOnDispatcher = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var darkOnDispatcher = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var releaseLight = new ManualResetEventSlim();
            using var releaseDark = new ManualResetEventSlim();
            using var listener = ChangeToken.OnChange(root.GetReloadToken, () =>
            {
                var isLight = root["App:Theme"] == "Light";
                var published = isLight ? lightOnDispatcher : darkOnDispatcher;
                if (published.TrySetResult(dispatcher.CheckAccess()))
                    (isLight ? releaseLight : releaseDark).Wait(timeout, token);
            });

            var first = manager.SetAsync(x => x.App.Theme, ThemePreference.Light);
            var second = manager.SetAsync(x => x.App.Theme, ThemePreference.Dark);
            var closing = _lifetime.StopAsync();
            var rejected = manager.RemoveAsync("App:Theme");
            try
            {
                Assert.False(await lightOnDispatcher.Task.WaitAsync(timeout, token));
                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.False(first.IsCompleted);
                Assert.False(darkOnDispatcher.Task.IsCompleted);
                Assert.False(closing.IsCompleted);

                releaseLight.Set();
                await first.WaitAsync(timeout, token);
                Assert.False(await darkOnDispatcher.Task.WaitAsync(timeout, token));
                Assert.False(second.IsCompleted);
                Assert.False(closing.IsCompleted);
            }
            finally
            {
                releaseLight.Set();
                releaseDark.Set();
                await Task.WhenAll(first, second, closing).WaitAsync(timeout, token);
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rejected);
            using var saved = ReadConfiguration();
            Assert.Equal("Dark", saved["App:Theme"]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                manager.SetAsync(x => x.App.Theme, ThemePreference.Light)
            );

            _lifetime.Reopen();
            await manager.RemoveAsync("App:Theme");
            Assert.Null(root["App:Theme"]);
        });

    [Fact]
    public async Task FailedReplacementDoesNotPolluteNextWriteOrPublishOptions()
    {
        var cache = await PrepareAsync();
        using var root = ReadConfiguration();
        using var provider = new ServiceCollection()
            .Configure<AppSettings>(root)
            .BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<AppSettings>>();
        var published = new List<string>();
        using var listener = monitor.OnChange(settings => published.Add(settings.App.Language));
        var manager = NewManager(root, cache);
        var before = await File.ReadAllBytesAsync(
            ConfigPath,
            TestContext.Current.CancellationToken
        );

        using (File.Open(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = await Record.ExceptionAsync(() =>
                manager.SetAsync(x => x.App.Language, "vi-VN")
            );
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        }
        Assert.Equal(
            before,
            await File.ReadAllBytesAsync(ConfigPath, TestContext.Current.CancellationToken)
        );
        Assert.Empty(published);
        Assert.Equal("en-US", monitor.CurrentValue.App.Language);
        Assert.Empty(_root.GetFiles("*.tmp"));

        await manager.SetAsync(x => x.Optimize.ShellTimeoutMs, 34000);
        Assert.NotEmpty(published);
        Assert.All(published, language => Assert.Equal("en-US", language));
        Assert.Equal(34000, monitor.CurrentValue.Optimize.ShellTimeoutMs);
        var notifications = published.Count;
        await manager.SetAsync(x => x.Optimize.ShellTimeoutMs, 34000);
        Assert.Equal(notifications, published.Count);
        await _lifetime
            .StopAsync()
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private Task<JsonObject> PrepareAsync() =>
        ConfigManager.PrepareConfigAsync(_root.FullName, NullLogger.Instance);

    private ConfigurationRoot ReadConfiguration() =>
        (ConfigurationRoot)
            new ConfigurationBuilder()
                .AddJsonFile(ConfigPath, optional: false, reloadOnChange: false)
                .Build();

    private ConfigManager NewManager(IConfiguration configuration, JsonObject cache)
    {
        var manager = new ConfigManager(
            configuration,
            NullLogger<ConfigManager>.Instance,
            _root.FullName,
            _lifetime
        );
        manager.InitializeFromCache(cache);
        return manager;
    }

    public void Dispose() => _root.Delete(recursive: true);
}
