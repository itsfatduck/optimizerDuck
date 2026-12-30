using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Win32;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Customize;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Behaviors;
using optimizerDuck.UI.Pages;
using optimizerDuck.UI.ViewModels.Pages;
using optimizerDuck.UI.ViewModels.Windows;
using optimizerDuck.UI.Windows;
using Serilog;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Parsing;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.DependencyInjection;
using Wpf.Ui.Extensions;

namespace optimizerDuck;

public class ScopeBlockTextFormatter : ITextFormatter
{
    private const string ContinuationIndent =
        "                                                                      ";

    public void Format(LogEvent logEvent, TextWriter output)
    {
        Span<char> tsBuf = stackalloc char[19];
        if (logEvent.Timestamp.TryFormat(tsBuf, out var tsLen, "yyyy-MM-dd HH:mm:ss"))
            output.Write(tsBuf[..tsLen]);
        else
            output.Write(logEvent.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));

        output.Write(" | ");

        ReadOnlySpan<char> ctxSpan = ReadOnlySpan<char>.Empty;
        if (logEvent.Properties.TryGetValue("SourceContext", out var sourceContext))
        {
            var raw = sourceContext is ScalarValue { Value: string s }
                ? s.AsSpan()
                : sourceContext.ToString().AsSpan();
            var lastDot = raw.LastIndexOf('.');
            ctxSpan = lastDot >= 0 ? raw[(lastDot + 1)..] : raw;
        }

        output.Write(ctxSpan);
        if (ctxSpan.Length < 35)
            output.Write(ContinuationIndent.AsSpan(0, 35 - ctxSpan.Length));

        output.Write(" | ");

        var levelText = logEvent.Level switch
        {
            LogEventLevel.Verbose => "VERBOSE",
            LogEventLevel.Debug => "DEBUG  ",
            LogEventLevel.Information => "INFO   ",
            LogEventLevel.Warning => "WARNING",
            LogEventLevel.Error => "ERROR  ",
            LogEventLevel.Fatal => "FATAL  ",
            _ => "UNKNOWN",
        };
        output.Write(levelText);
        output.Write(" | ");

        RenderWithoutQuotes(logEvent, output);
        output.WriteLine();

        foreach (var kvp in logEvent.Properties)
        {
            if (kvp.Key == "SourceContext")
                continue;

            var usedInMessage = false;
            foreach (var token in logEvent.MessageTemplate.Tokens)
            {
                if (token is PropertyToken pt && pt.PropertyName == kvp.Key)
                {
                    usedInMessage = true;
                    break;
                }
            }

            if (usedInMessage)
                continue;

            output.Write(ContinuationIndent);
            if (ctxSpan.Length > 35)
                output.Write(new string(' ', ctxSpan.Length - 35));
            output.Write(kvp.Key);
            output.Write(" = ");
            if (kvp.Value is ScalarValue sv)
                output.Write(sv.Value?.ToString() ?? string.Empty);
            else
                output.Write(kvp.Value.ToString());
            output.WriteLine();
        }

        if (logEvent.Exception != null)
        {
            output.WriteLine("Exception : ");
            output.Write("    ");
            output.WriteLine(logEvent.Exception);
        }
    }

    private static void RenderWithoutQuotes(LogEvent logEvent, TextWriter output)
    {
        foreach (var token in logEvent.MessageTemplate.Tokens)
        {
            if (
                token is PropertyToken pt
                && logEvent.Properties.TryGetValue(pt.PropertyName, out var value)
            )
            {
                if (value is ScalarValue { Value: string s })
                    output.Write(s);
                else
                    pt.Render(logEvent.Properties, output);
            }
            else
            {
                token.Render(logEvent.Properties, output);
            }
        }
    }
}

public partial class App : Application
{
    private IHost? _host;

    public IHost? AppHost => _host;
    private ILogger<App> _logger = null!;
    private readonly WindowCloseCoordinator _windowClose = new(OperationLifetime.Shared);
    private IContentDialogService? _contentDialogService = null;

    private ThemePreference _theme;
    private AccentMode _accent;
    private int _refreshQueued;
    private bool _hasPendingChanges;

    public bool HasPendingChanges
    {
        get => _hasPendingChanges;
        set
        {
            if (_hasPendingChanges == value)
                return;
            _hasPendingChanges = value;
            Dispatcher.InvokeAsync(() =>
            {
                if (Current.MainWindow is MainWindow mw)
                    mw.UpdatePendingIndicator(value);
            });
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        UiApplication.Current.ApplySystemAccentColor = false;
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _ = SafeFireAndForgetAsync(() => OnStartupAsync(e));
    }

    internal static void ApplyAppearance(ThemePreference theme, AccentMode accent)
    {
        if (Current is App app)
            app._theme = theme;

        if (theme == ThemePreference.FollowWindows)
            ApplicationThemeManager.ApplySystemTheme(updateAccent: false);
        else
        {
            var mode = theme switch
            {
                ThemePreference.Dark => ApplicationTheme.Dark,
                ThemePreference.HighContrast => ApplicationTheme.HighContrast,
                _ => ApplicationTheme.Light,
            };
            if (
                mode == ApplicationTheme.HighContrast
                || mode != ApplicationThemeManager.GetAppTheme()
            )
                ApplicationThemeManager.Apply(mode, updateAccent: false);
        }

        ApplyAccentFor(ApplicationThemeManager.GetAppTheme(), accent);
    }

    private void OnWindowsColorsChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (
            e.Category
            is not (
                UserPreferenceCategory.General
                or UserPreferenceCategory.Color
                or UserPreferenceCategory.VisualStyle
                or UserPreferenceCategory.Accessibility
            )
        )
            return;

        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
            return;

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (
                _theme is ThemePreference.FollowWindows or ThemePreference.HighContrast
                || _accent == AccentMode.Windows
            )
                ApplyAppearance(_theme, _accent);
        });
    }

    internal static void ApplyAccentFor(
        ApplicationTheme theme,
        AccentMode accent = AccentMode.OptimizerDuck
    )
    {
        if (Current is App app)
            app._accent = accent;
        RefreshAccentBrushes(UiApplication.Current.Resources, theme, accent);
    }

    internal static void RefreshAccentBrushes(
        ResourceDictionary resources,
        ApplicationTheme theme,
        AccentMode accent = AccentMode.OptimizerDuck
    )
    {
        if (accent == AccentMode.Windows || theme == ApplicationTheme.HighContrast)
        {
            ApplicationAccentColorManager.ApplySystemAccent(resources, theme);
            return;
        }

        var (primary, secondary, tertiary) = (accent, theme) switch
        {
            (AccentMode.Blue, ApplicationTheme.Dark) => (
                Color.FromRgb(118, 212, 255),
                Color.FromRgb(96, 205, 255),
                Color.FromRgb(67, 182, 237)
            ),
            (AccentMode.Blue, _) => (
                Color.FromRgb(0, 103, 192),
                Color.FromRgb(0, 94, 174),
                Color.FromRgb(0, 79, 146)
            ),
            (_, ApplicationTheme.Dark) => (
                Color.FromRgb(255, 202, 84),
                Color.FromRgb(255, 186, 50),
                Color.FromRgb(246, 167, 27)
            ),
            _ => (Color.FromRgb(168, 74, 0), Color.FromRgb(153, 73, 0), Color.FromRgb(136, 65, 0)),
        };
        ApplicationAccentColorManager.Apply(
            resources,
            theme,
            primary,
            primary,
            secondary,
            tertiary
        );
    }

    private static async Task SafeFireAndForgetAsync(Func<Task> taskFactory)
    {
        try
        {
            await taskFactory();
        }
        catch (Exception ex)
        {
            try
            {
                await HandleStartupErrorStaticAsync(ex);
            }
            catch { }
        }
    }

    private static async Task HandleStartupErrorStaticAsync(Exception ex)
    {
        LogExceptionToFile("App.Startup", ex);

        try
        {
            Log.Logger?.Fatal(ex, "Fatal error during startup");
            await Log.CloseAndFlushAsync();
        }
        catch
        {
            // ignore logging failures during fatal startup handling
        }

        await OperationLifetime.Shared.StopAsync();
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            System.Windows.MessageBox.Show(
                $"Failed to start optimizerDuck.{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                "optimizerDuck",
                System.Windows.MessageBoxButton.OK,
                MessageBoxImage.Error
            );
            Application.Current.Shutdown(-1);
        });
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString());
        LogExceptionToFile("AppDomain.UnhandledException", ex);
        Log.Logger?.Fatal(
            ex,
            "Unhandled AppDomain exception. IsTerminating={IsTerminating}",
            e.IsTerminating
        );
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogExceptionToFile("UnobservedTaskException", e.Exception);
        Log.Logger?.Error(e.Exception, "Unobserved task exception");
        e.SetObserved();
    }

    private void OnDispatcherUnhandledException(
        object sender,
        System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e
    )
    {
        LogExceptionToFile("DispatcherUnhandledException", e.Exception);
        Log.Logger?.Error(e.Exception, "Unhandled UI dispatcher exception");

        // The exception is swallowed below, so the user is told about it here.
        try
        {
            _host?.Services.GetService<UserErrorSurface>()?.TryReport(e.Exception);
        }
        catch (Exception ex)
        {
            Log.Logger?.Warning(ex, "Could not report the unhandled exception to the user");
        }

        e.Handled = true;
    }

    private static void LogExceptionToFile(string category, Exception ex)
    {
        try
        {
            var crashDir = Path.Combine(Shared.RootDirectory, "Crashes");
            Directory.CreateDirectory(crashDir);
            var crashFile = Path.Combine(
                crashDir,
                $"crash_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.log"
            );
            File.WriteAllText(
                crashFile,
                $"""
                [{category}] {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}
                Type: {ex.GetType().FullName}
                Message: {ex.Message}
                StackTrace:
                {ex.StackTrace}

                {(ex.InnerException is not null ? $"Inner: {ex.InnerException}" : "")}
                """
            );
        }
        catch
        {
            // cannot do anything if crash logging itself fails
        }
    }

    private async Task OnStartupAsync(StartupEventArgs e)
    {
        Directory.CreateDirectory(Shared.RootDirectory);
        Directory.CreateDirectory(Shared.ResourcesDirectory);
        Directory.CreateDirectory(Shared.DownloadsDirectory);
        Directory.CreateDirectory(Shared.AssetsDirectory);
        Directory.CreateDirectory(Shared.RevertDirectory);

        var logPath = Path.Combine(Shared.RootDirectory, "optimizerDuck.log");
        Log.Logger = new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Verbose()
#else
            .MinimumLevel.Information()
#endif
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                new ScopeBlockTextFormatter(),
                logPath,
                rollingInterval: RollingInterval.Infinite,
                buffered: true,
                flushToDiskInterval: TimeSpan.FromSeconds(2),
                fileSizeLimitBytes: 10 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 3
            )
            .CreateLogger();

        using var bootstrapLoggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(
            Log.Logger,
            dispose: false
        );
        var initialConfigCache = await ConfigManager.PrepareConfigAsync(
            Shared.RootDirectory,
            bootstrapLoggerFactory.CreateLogger(typeof(ConfigManager))
        );

        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(
            new HostApplicationBuilderSettings { DisableDefaults = true }
        );
        builder.Configuration.AddJsonFile(
            Path.Combine(Shared.RootDirectory, "appsettings.json"),
            optional: false,
            reloadOnChange: false
        );
        // A singleton must never capture a per-operation ChangeSet.
        builder.ConfigureContainer(
            new DefaultServiceProviderFactory(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }
            )
        );
        builder.Services.AddSerilog(Log.Logger, dispose: false);
        builder.Services.AddOptimizerApplication(builder.Configuration);

        _host = builder.Build();

        await _host.StartAsync();

        var config = _host.Services.GetRequiredService<ConfigManager>();
        config.InitializeFromCache(initialConfigCache);

        var appOptionsMonitor = _host.Services.GetRequiredService<IOptionsMonitor<AppSettings>>();

        WmiHelper.Initialize();

        var appSettings = appOptionsMonitor.CurrentValue;

        SmoothScrollBehavior.GlobalEnabled = appSettings.Optimize.SmoothScrolling;

        await Dispatcher.InvokeAsync(() =>
        {
            Loc.Instance.ChangeCulture(new CultureInfo(appSettings.App.Language));
        });

        _logger = _host.Services.GetRequiredService<ILogger<App>>();
        _logger.LogInformation(
            "\n{Logo}\nVersion: {Version}\n\n",
            Shared.RawLogo,
            Shared.FileVersion
        );
        _logger.LogInformation("Loaded language: {Language}", appSettings.App.Language);

        var optimizationRegistry = _host.Services.GetRequiredService<OptimizationRegistry>();

        await Dispatcher.InvokeAsync(() =>
        {
            ApplyAppearance(appSettings.App.Theme, appSettings.App.Accent);
            SystemEvents.UserPreferenceChanged += OnWindowsColorsChanged;

            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            mainWindow.Closing += MainWindow_Closing;
            mainWindow.Show();
        });

        _logger.LogInformation("Preloading optimizations and customize settings...");
        var customizeRegistry = _host.Services.GetRequiredService<CustomizeRegistry>();
        try
        {
            await Task.WhenAll(
                    optimizationRegistry.EnsurePreloadedAsync(),
                    customizeRegistry.EnsurePreloadedAsync()
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Catalog warm-up failed; navigation can retry.");
        }

        RevertManager.RemoveOrphanedTempFiles(_logger);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnWindowsColorsChanged;
        try
        {
            if (_host != null)
            {
                try
                {
                    _host.StopAsync().Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex)
                {
                    LogExceptionToFile("App.OnExit.StopAsync", ex);
                }
                _host.Dispose();
            }

            WmiHelper.DisposeScopes();
            Log.CloseAndFlush();
        }
        catch (Exception ex)
        {
            LogExceptionToFile("App.OnExit", ex);
        }

        base.OnExit(e);
    }

    protected async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        try
        {
            await _windowClose.RequestCloseAsync(e, HandlePendingRestartAsync, Shutdown);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to finish closing the application.");
        }
    }

    private async Task<bool> HandlePendingRestartAsync()
    {
        if (!HasPendingChanges)
            return true;

        _contentDialogService ??= _host!.Services.GetRequiredService<IContentDialogService>();

        var result = await _contentDialogService.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = Loc.Instance["Dialog.PendingChanges.Title"],
                Content = Loc.Instance["Dialog.PendingChanges.Content"],
                CloseButtonText = Loc.Instance["Dialog.PendingChanges.CloseButton"],
                PrimaryButtonText = Loc.Instance["Dialog.PendingChanges.PrimaryButton"],
                SecondaryButtonText = Loc.Instance["Dialog.PendingChanges.SecondaryButton"],
            }
        );

        if (result == ContentDialogResult.None)
            return true;

        var shell = _host!.Services.GetRequiredService<ShellService>();
        return await TryRestartAsync(
            result,
            command => shell.QueryCMDAsync(command),
            _contentDialogService
        );
    }

    internal static async Task<bool> TryRestartAsync(
        ContentDialogResult choice,
        Func<string, Task<ShellResult>> run,
        IContentDialogService dialogs
    )
    {
        var command = choice switch
        {
            ContentDialogResult.Primary => "shutdown /r /t 0",
            ContentDialogResult.Secondary => "taskkill /f /im explorer.exe && start explorer.exe",
            _ => throw new ArgumentOutOfRangeException(nameof(choice)),
        };
        var result = await run(command);
        if (result.ExitCode == 0)
            return true;

        await dialogs.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = Loc.Instance["Dialog.PendingChanges.Title"],
                Content = Loc.Instance["Dialog.PendingChanges.RestartFailed"],
                CloseButtonText = Loc.Instance["Button.Close"],
            }
        );
        return false;
    }
}
