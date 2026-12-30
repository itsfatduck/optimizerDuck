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
    private readonly SettingEdit _cultureEdit = new();
    private bool _ready;
    private bool _syncing;

    [ObservableProperty]
    private ApplicationTheme _currentApplicationTheme = ApplicationTheme.Unknown;

    [ObservableProperty]
    private ThemePreference _selectedTheme;

    [ObservableProperty]
    private string _selectedCultureName = string.Empty;

    public ObservableCollection<LanguageOption> Languages { get; } = new(SupportedLanguages.All);

    protected override Task InitializeOnceAsync()
    {
        SelectedCultureName = appOptionsMonitor.CurrentValue.App.Language;
        SelectedTheme = appOptionsMonitor.CurrentValue.App.Theme;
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

        App.ApplyAppearance(value, appOptionsMonitor.CurrentValue.App.Accent);
        _themeEdit.Save(
            () => configManager.SetAsync(x => x.App.Theme, value),
            () =>
            {
                Sync(() => SelectedTheme = appOptionsMonitor.CurrentValue.App.Theme);
                App.ApplyAppearance(SelectedTheme, appOptionsMonitor.CurrentValue.App.Accent);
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

    private void ReportSaveFailure(Exception ex) =>
        logger.LogError(ex, "Failed to save appearance");
}
