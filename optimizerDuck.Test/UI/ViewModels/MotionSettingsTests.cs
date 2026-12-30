using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.Behaviors;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class MotionSettingsTests
{
    [Fact]
    public Task FollowWindows_TracksChangesOnlyUntilOverridden() =>
        StaThread.RunInStaThreadAsync(() =>
        {
            var toggle = new ToggleSwitch();
            var window = new Window { Content = toggle };
            var other = new Window();
            var key = SystemParameters.ClientAreaAnimationKey;
            try
            {
                window.Resources[key] = false;
                AppearancePreview.ApplyMotion(MotionMode.FollowWindows, window);
                Assert.False(Motion.GetIsEnabled(toggle));
                Assert.True(Motion.GetIsEnabled(other));

                window.Resources[key] = true;
                Assert.True(Motion.GetIsEnabled(toggle));
                AppearancePreview.ApplyMotion(MotionMode.On, window);
                window.Resources[key] = false;
                Assert.True(Motion.GetIsEnabled(toggle));

                AppearancePreview.ApplyMotion(MotionMode.Off, window);
                window.Resources[key] = true;
                Assert.False(Motion.GetIsEnabled(toggle));
                AppearancePreview.ApplyMotion(MotionMode.FollowWindows, window);
                Assert.True(Motion.GetIsEnabled(toggle));
                window.Resources[key] = false;
                Assert.False(Motion.GetIsEnabled(toggle));
            }
            finally
            {
                window.Close();
                other.Close();
            }

            return Task.CompletedTask;
        });

    [Fact]
    public Task Appearance_IndependentEdits_RestoreOnlyTheFailedChoice() =>
        RunWithSettingsAsync(
            async (settings, options, path, _, errors) =>
            {
                await settings.OnNavigatedToAsync();
                Assert.Equal(ThemePreference.FollowWindows, settings.SelectedTheme);
                Assert.Equal(AccentMode.OptimizerDuck, settings.SelectedAccent);

                settings.SelectedTheme = ThemePreference.Light;
                settings.SelectedAccent = AccentMode.Blue;
                await settings.PendingEdits;
                Assert.Equal(ThemePreference.Light, options.CurrentValue.App.Theme);
                Assert.Equal(AccentMode.Blue, options.CurrentValue.App.Accent);

                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    settings.SelectedAccent = AccentMode.Windows;
                    await settings.PendingEdits;
                }

                Assert.Equal(ControlAppearance.Danger, Assert.Single(errors.Shown).Appearance);
                Assert.Equal(AccentMode.Blue, settings.SelectedAccent);
                Assert.Equal(ThemePreference.Light, settings.SelectedTheme);

                settings.SelectedTheme = ThemePreference.Dark;
                await settings.OnNavigatedFromAsync();
                await settings.OnNavigatedToAsync();
                Assert.Equal(ThemePreference.Dark, settings.SelectedTheme);
                Assert.Equal(ApplicationTheme.Dark, settings.CurrentApplicationTheme);
                Assert.Equal(AccentMode.Blue, settings.SelectedAccent);

                settings.SelectedTheme = ThemePreference.FollowWindows;
                await settings.PendingEdits;
                Assert.Equal(ThemePreference.FollowWindows, options.CurrentValue.App.Theme);
                Assert.Equal(AccentMode.Blue, options.CurrentValue.App.Accent);
                Assert.True(ApplicationThemeManager.IsAppMatchesSystem());
            }
        );

    [Fact]
    public Task SelectedMotion_PreviewsOnlyActiveEditsAndRestoresLastSaveOnFailure() =>
        RunWithSettingsAsync(
            async (settings, options, path, window, errors) =>
            {
                settings.SelectedMotion = MotionMode.Off;
                await settings.OnNavigatedToAsync();
                Assert.Equal(MotionMode.FollowWindows, settings.SelectedMotion);
                Assert.True(Motion.GetIsEnabled(window));

                settings.SelectedMotion = MotionMode.Off;
                Assert.False(Motion.GetIsEnabled(window));
                await settings.PendingEdits;
                Assert.Equal(MotionMode.Off, options.CurrentValue.App.Motion);
                Assert.False(SmoothScrollBehavior.GlobalEnabled);

                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    settings.SelectedMotion = MotionMode.On;
                    await settings.PendingEdits;
                }

                Assert.Equal(ControlAppearance.Danger, Assert.Single(errors.Shown).Appearance);
                Assert.Equal(MotionMode.Off, settings.SelectedMotion);
                Assert.False(Motion.GetIsEnabled(window));

                settings.SelectedMotion = MotionMode.On;
                await settings.OnNavigatedFromAsync();
                await settings.OnNavigatedToAsync();
                Assert.Equal(MotionMode.On, settings.SelectedMotion);
                Assert.True(Motion.GetIsEnabled(window));
                Assert.False(SmoothScrollBehavior.GlobalEnabled);
            }
        );

    [Theory]
    [InlineData(
        nameof(SettingsViewModel.SmoothScrolling),
        nameof(SettingsViewModel.ToggleSmoothScrollingCommand)
    )]
    [InlineData(
        nameof(SettingsViewModel.ShowSnackbarNotificationAfterAppliedSuccessfully),
        nameof(SettingsViewModel.ToggleShowCompletionNotificationCommand)
    )]
    [InlineData(
        nameof(SettingsViewModel.RemoveProvisioned),
        nameof(SettingsViewModel.ToggleRemoveProvisionedCommand)
    )]
    public Task Toggle_WhenSavingFails_RestoresTheSwitchAndAllowsOneRetry(
        string property,
        string commandName
    ) =>
        RunWithSettingsAsync(
            async (settings, options, path, window, errors) =>
            {
                await settings.OnNavigatedToAsync();
                var toggle = new TestSwitch { DataContext = settings };
                toggle.SetBinding(
                    ToggleSwitch.IsCheckedProperty,
                    new Binding(property) { Mode = BindingMode.OneWay }
                );
                toggle.SetBinding(ToggleSwitch.CommandProperty, new Binding(commandName));
                toggle.SetBinding(
                    ToggleSwitch.IsBusyProperty,
                    new Binding($"{commandName}.{nameof(IAsyncRelayCommand.IsRunning)}")
                );
                window.Content = toggle;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(toggle.Command);
                var initial = Assert.IsType<bool>(toggle.IsChecked);
                var token = TestContext.Current.CancellationToken;
                var saved = await File.ReadAllTextAsync(path, token);
                var published = new List<AppSettings>();
                using var subscription = options.OnChange((value, _) => published.Add(value));

                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    await ClickAsync();

                Assert.Equal(saved, await File.ReadAllTextAsync(path, token));
                Assert.Empty(published);
                Assert.Equal(initial, toggle.IsChecked);
                var error = Assert.Single(errors.Shown);
                Assert.Equal(ControlAppearance.Danger, error.Appearance);
                Assert.Equal(Loc.Instance["Settings.Header.Title"], error.Title);
                var prefix = Loc.Instance[
                    "Optimization.Toggle.Snackbar.Error.Message",
                    string.Empty
                ];
                Assert.StartsWith(prefix, error.Message);
                Assert.NotEmpty(error.Message[prefix.Length..]);
                Assert.DoesNotContain("{0}", error.Message);

                await ClickAsync();
                Assert.Single(errors.Shown);
                Assert.NotEmpty(published);
                Assert.All(published, value =>
                {
                    Assert.Equal(settings.SmoothScrolling, value.Optimize.SmoothScrolling);
                    Assert.Equal(settings.RemoveProvisioned, value.Bloatware.RemoveProvisioned);
                    Assert.Equal(
                        settings.ShowSnackbarNotificationAfterAppliedSuccessfully,
                        value.Optimize.ShowCompletionNotification
                    );
                });
                Assert.Equal(!initial, toggle.IsChecked);

                async Task ClickAsync()
                {
                    toggle.PerformClick();
                    await Assert.IsAssignableFrom<Task>(command.ExecutionTask);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.False(toggle.IsBusy);
                    Assert.True(toggle.IsEnabled);
                    Assert.NotNull(toggle.GetBindingExpression(ToggleSwitch.IsCheckedProperty));
                    var current = options.CurrentValue;
                    Assert.Equal(current.Optimize.SmoothScrolling, settings.SmoothScrolling);
                    Assert.Equal(
                        current.Optimize.ShowCompletionNotification,
                        settings.ShowSnackbarNotificationAfterAppliedSuccessfully
                    );
                    Assert.Equal(current.Bloatware.RemoveProvisioned, settings.RemoveProvisioned);
                    Assert.Equal(settings.SmoothScrolling, SmoothScrollBehavior.GlobalEnabled);
                }
            }
        );

    private sealed class TestSwitch : ToggleSwitch
    {
        public void PerformClick() => OnClick();
    }

    private static Task RunWithSettingsAsync(
        Func<
            SettingsViewModel,
            IOptionsMonitor<AppSettings>,
            string,
            Window,
            SnackbarRecorder,
            Task
        > test
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("optimizerDuck-motion-");
            var scrolling = SmoothScrollBehavior.GlobalEnabled;
            var window = new Window();
            UiApplication.Current.MainWindow = window;
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
            UiApplication.Current.ApplySystemAccentColor = false;
            try
            {
                var path = Path.Combine(directory.FullName, "appsettings.json");
                var logger = NullLogger<ConfigManager>.Instance;
                var cache = await ConfigManager.PrepareConfigAsync(directory.FullName, logger);
                using var config = (ConfigurationRoot)
                    new ConfigurationBuilder().AddJsonFile(path).Build();
                var manager = new ConfigManager(config, logger, directory.FullName);
                manager.InitializeFromCache(cache);
                using var provider = new ServiceCollection()
                    .Configure<AppSettings>(config)
                    .BuildServiceProvider();
                var options = provider.GetRequiredService<IOptionsMonitor<AppSettings>>();
                window.Resources[SystemParameters.ClientAreaAnimationKey] = true;
                AppearancePreview.ApplyMotion(options.CurrentValue.App.Motion, window);
                using var info = TestSystemInfo.Create();
                var errors = new SnackbarRecorder();
                var settings = new SettingsViewModel(
                    manager,
                    options,
                    new OptimizationRegistry(NullLoggerFactory.Instance),
                    info,
                    new ContentDialogService(),
                    errors,
                    NullLogger<SettingsViewModel>.Instance
                );
                try
                {
                    await test(settings, options, path, window, errors);
                }
                finally
                {
                    await settings.OnNavigatedFromAsync();
                }
            }
            finally
            {
                SmoothScrollBehavior.GlobalEnabled = scrolling;
                UiApplication.Current.MainWindow = null;
                window.Close();
                directory.Delete(recursive: true);
            }
        });

    private sealed class SnackbarRecorder : ISnackbarService
    {
        public List<(string Title, string Message, ControlAppearance Appearance)> Shown { get; } =
        [];
        public TimeSpan DefaultTimeOut { get; set; }

        public SnackbarPresenter? GetSnackbarPresenter() => null;

        public void SetSnackbarPresenter(SnackbarPresenter contentPresenter) { }

        public void Show(
            string title,
            string message,
            ControlAppearance appearance,
            IconElement? icon,
            TimeSpan timeout
        ) => Shown.Add((title, message, appearance));
    }
}
