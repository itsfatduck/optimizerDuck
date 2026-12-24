using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using optimizerDuck.UI.Behaviors;
using optimizerDuck.UI.ViewModels;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui;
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
    public Task SelectedMotion_PreviewsOnlyActiveEditsAndRestoresLastSaveOnFailure() =>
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
                using var info = new SystemInfoService(NullLogger<SystemInfoService>.Instance);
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

                    Assert.Equal(ControlAppearance.Danger, Assert.Single(errors.Shown));
                    Assert.Equal(MotionMode.Off, settings.SelectedMotion);
                    Assert.False(Motion.GetIsEnabled(window));

                    settings.SelectedMotion = MotionMode.On;
                    await settings.OnNavigatedFromAsync();
                    await settings.OnNavigatedToAsync();
                    Assert.Equal(MotionMode.On, settings.SelectedMotion);
                    Assert.True(Motion.GetIsEnabled(window));
                    Assert.False(SmoothScrollBehavior.GlobalEnabled);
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
        public List<ControlAppearance> Shown { get; } = [];
        public TimeSpan DefaultTimeOut { get; set; }

        public SnackbarPresenter? GetSnackbarPresenter() => null;

        public void SetSnackbarPresenter(SnackbarPresenter contentPresenter) { }

        public void Show(
            string title,
            string message,
            ControlAppearance appearance,
            IconElement? icon,
            TimeSpan timeout
        ) => Shown.Add(appearance);
    }
}
