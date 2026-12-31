using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using Wpf.Ui.Appearance;

namespace optimizerDuck.UI.ViewModels.Dialogs;

public partial class LegalDialogViewModel(
    ConfigManager configManager,
    IOptionsMonitor<AppSettings> appOptionsMonitor,
    ILogger<LegalDialogViewModel> logger
) : ViewModel, IDisposable
{
    private readonly SettingEdit _themeEdit = new();
    private readonly SettingEdit _accentEdit = new();
    private readonly SettingEdit _motionEdit = new();
    private readonly SettingEdit _cultureEdit = new();
    private bool _ready;
    private bool _syncing;

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

    [ObservableProperty]
    private ThemePreference _selectedTheme;

    [ObservableProperty]
    private AccentMode _selectedAccent;

    [ObservableProperty]
    private MotionMode _selectedMotion;

    [ObservableProperty]
    private string? _saveError;

    [ObservableProperty]
    private string _selectedCultureName = string.Empty;

    public ObservableCollection<LanguageOption> Languages { get; } = new(SupportedLanguages.All);

    internal Task PendingEdits =>
        Task.WhenAll(
            _cultureEdit.Pending,
            _themeEdit.Pending,
            _accentEdit.Pending,
            _motionEdit.Pending
        );

    protected override Task InitializeOnceAsync()
    {
        var settings = appOptionsMonitor.CurrentValue.App;
        SelectedCultureName = settings.Language;
        SelectedTheme = settings.Theme;
        SelectedAccent = settings.Accent;
        SelectedMotion = settings.Motion;
        CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme();
        ApplicationThemeManager.Changed += OnThemeChanged;
        _ready = true;
        return Task.CompletedTask;
    }

    private void OnThemeChanged(
        ApplicationTheme currentApplicationTheme,
        System.Windows.Media.Color systemAccent
    )
    {
        _ = UiThread.InvokeAsync(() =>
        {
            if (_ready && !_syncing)
                Sync(() => CurrentApplicationTheme = ApplicationThemeManager.GetAppTheme());
        });
    }

    public void Dispose()
    {
        _ready = false;
        ApplicationThemeManager.Changed -= OnThemeChanged;
    }

    partial void OnSelectedCultureNameChanged(string value)
    {
        if (!_ready || _syncing || string.IsNullOrEmpty(value))
            return;

        SaveError = null;
        Sync(() => AppearancePreview.ApplyCulture(value));
        _cultureEdit.Save(
            () => configManager.SetAsync(x => x.App.Language, value),
            () =>
                Sync(() =>
                {
                    SelectedCultureName = appOptionsMonitor.CurrentValue.App.Language;
                    AppearancePreview.ApplyCulture(SelectedCultureName);
                }),
            ReportSaveFailure
        );
    }

    partial void OnSelectedThemeChanged(ThemePreference value)
    {
        if (!_ready || _syncing)
            return;

        SaveError = null;
        App.ApplyAppearance(value, SelectedAccent);
        _themeEdit.Save(
            () => configManager.SetAsync(x => x.App.Theme, value),
            () =>
            {
                Sync(() => SelectedTheme = appOptionsMonitor.CurrentValue.App.Theme);
                App.ApplyAppearance(SelectedTheme, SelectedAccent);
            },
            ReportSaveFailure
        );
    }

    partial void OnSelectedAccentChanged(AccentMode value)
    {
        if (!_ready || _syncing)
            return;

        SaveError = null;
        App.ApplyAccentFor(ApplicationThemeManager.GetAppTheme(), value);
        _accentEdit.Save(
            () => configManager.SetAsync(x => x.App.Accent, value),
            () =>
            {
                Sync(() => SelectedAccent = appOptionsMonitor.CurrentValue.App.Accent);
                App.ApplyAccentFor(ApplicationThemeManager.GetAppTheme(), SelectedAccent);
            },
            ReportSaveFailure
        );
    }

    partial void OnSelectedMotionChanged(MotionMode value)
    {
        if (!_ready || _syncing)
            return;

        SaveError = null;
        AppearancePreview.ApplyMotion(value);
        _motionEdit.Save(
            () => configManager.SetAsync(x => x.App.Motion, value),
            () =>
            {
                Sync(() => SelectedMotion = appOptionsMonitor.CurrentValue.App.Motion);
                AppearancePreview.ApplyMotion(SelectedMotion);
            },
            ReportSaveFailure
        );
    }

    [RelayCommand]
    private void OpenWebsite(string type)
    {
        try
        {
            var url = type switch
            {
                "GitHub" => Shared.GitHubRepoURL,
                "Documentation" or "Docs" => Shared.WebsiteURL + "docs/guides/getting-started",
                "Discord" => Shared.DiscordInviteURL,
                _ => null,
            };
            if (url == null)
                return;
            WindowsShell.Open(url);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to open link {Type}", type);
        }
    }

    private void Sync(Action update)
    {
        _syncing = true;
        try
        {
            update();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ReportSaveFailure(Exception ex)
    {
        logger.LogError(ex, "Failed to save appearance");
        SaveError = Loc.Instance["Error.Unhandled.Message", ex.Message];
    }
}
