using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;

namespace optimizerDuck.UI.ViewModels.Dialogs;

/// <summary>
///     ViewModel for the bloatware removal progress dialog, exposing the active AppX package's
///     icon, concise metadata, and removal progress.
/// </summary>
public partial class BloatwareRemovingDialogViewModel : ProcessingViewModel
{
    private AppXPackage? _currentPackage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogo))]
    private BitmapSource? _logoImage;

    [ObservableProperty]
    private string _appName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPublisher))]
    private string _publisher = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersion))]
    private string _version = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArchitecture))]
    private string _architecture = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPackageFullName))]
    private string _packageFullName = string.Empty;

    [ObservableProperty]
    private AppRisk _risk = AppRisk.Unknown;

    [ObservableProperty]
    private bool _shouldVisibleRisk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepCounterText))]
    private int _currentStep;

    public bool HasLogo => LogoImage is not null;

    public bool HasPublisher => !string.IsNullOrWhiteSpace(Publisher);

    public bool HasVersion => !string.IsNullOrWhiteSpace(Version);

    public bool HasArchitecture => !string.IsNullOrWhiteSpace(Architecture);

    public bool HasPackageFullName => !string.IsNullOrWhiteSpace(PackageFullName);

    public bool HasMetadataPills => HasVersion || HasArchitecture || ShouldVisibleRisk;

    public RiskVisual? RiskVisual => _currentPackage?.RiskVisual;

    public string StepCounterText =>
        Total > 0 && CurrentStep > 0 ? $"{CurrentStep} / {Total}" : string.Empty;

    public int ProgressPercent =>
        Total > 0 ? (int)Math.Round(Math.Clamp((double)Value / Total, 0d, 1d) * 100d) : 0;

    public bool ShowProgressDetails => !IsIndeterminate && Total > 1;

    /// <summary>
    ///     Updates the dialog state to reflect the package currently being removed.
    /// </summary>
    public void SetCurrentPackage(AppXPackage package, int index, int total)
    {
        ArgumentNullException.ThrowIfNull(package);

        _currentPackage = package;
        Total = Math.Max(total, 0);
        CurrentStep = Total > 0 ? Math.Clamp(index + 1, 1, Total) : 0;
        IsIndeterminate = Total <= 1;
        Value = Total > 1 ? Math.Clamp(index, 0, Total) : 0;
        LogoImage = package.LogoImage;
        AppName = string.IsNullOrWhiteSpace(package.Name) ? package.PackageFullName : package.Name;
        Publisher = FormatPublisher(package.Publisher);
        Version = package.Version?.Trim() ?? string.Empty;
        Architecture = ExtractArchitecture(package.PackageFullName);
        PackageFullName = package.PackageFullName?.Trim() ?? string.Empty;
        Risk = package.Risk;
        ShouldVisibleRisk = package.ShouldVisibleRisk;
        OnPropertyChanged(nameof(RiskVisual));
        Message = Loc.Instance["BloatwareDialog.Removing", AppName, CurrentStep, Total];
    }

    /// <summary>
    ///     Advances the determinate progress bar once the current package removal finishes.
    /// </summary>
    public void MarkPackageCompleted(int completedCount, int total)
    {
        if (total > 1)
            Value = Math.Clamp(completedCount, 0, total);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (
            e.PropertyName
            is nameof(Value)
                or nameof(Total)
                or nameof(IsIndeterminate)
        )
        {
            OnPropertyChanged(nameof(StepCounterText));
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(ShowProgressDetails));
        }
        else if (
            e.PropertyName
            is nameof(Version)
                or nameof(Architecture)
                or nameof(ShouldVisibleRisk)
        )
        {
            OnPropertyChanged(nameof(HasMetadataPills));
        }
    }

    protected override void OnLanguageChanged(CultureInfo newCulture)
    {
        if (_currentPackage is not null)
            Message = Loc.Instance["BloatwareDialog.Removing", AppName, CurrentStep, Total];
    }

    /// <summary>
    ///     Extracts a readable publisher display name from an AppX X.509 distinguished name.
    ///     Prefers <c>O</c> when <c>CN</c> is an opaque Store publisher GUID.
    /// </summary>
    internal static string FormatPublisher(string? rawPublisher)
    {
        if (string.IsNullOrWhiteSpace(rawPublisher))
            return string.Empty;

        var trimmed = rawPublisher.Trim();
        string? commonName = null;
        string? organization = null;

        foreach (var segment in SplitDistinguishedNameSegments(trimmed))
        {
            var equalsIndex = segment.IndexOf('=');
            if (equalsIndex <= 0)
                continue;

            var key = segment[..equalsIndex].Trim();
            var value = UnquoteDistinguishedNameValue(segment[(equalsIndex + 1)..]);
            if (string.IsNullOrWhiteSpace(value))
                continue;

            if (key.Equals("CN", StringComparison.OrdinalIgnoreCase) && commonName is null)
                commonName = value;
            else if (key.Equals("O", StringComparison.OrdinalIgnoreCase) && organization is null)
                organization = value;
        }

        if (
            !string.IsNullOrEmpty(organization)
            && (string.IsNullOrEmpty(commonName) || Guid.TryParse(commonName, out _))
        )
            return organization;

        if (!string.IsNullOrEmpty(commonName))
            return commonName;

        if (!string.IsNullOrEmpty(organization))
            return organization;

        return trimmed;
    }

    /// <summary>
    ///     Extracts the normalized processor architecture token from an AppX <c>PackageFullName</c>.
    /// </summary>
    internal static string ExtractArchitecture(string? packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageFullName))
            return string.Empty;

        var match = CreateArchitectureRegex().Match(packageFullName);
        if (!match.Success)
            return string.Empty;

        return match.Groups[2].Value.ToLowerInvariant() switch
        {
            "x64" => "x64",
            "x86" => "x86",
            "arm64" => "ARM64",
            "arm" => "ARM",
            _ => string.Empty,
        };
    }

    [GeneratedRegex(@"_(\d+\.\d+\.\d+\.\d+)_([a-zA-Z0-9]+)_")]
    private static partial Regex CreateArchitectureRegex();

    private static IEnumerable<string> SplitDistinguishedNameSegments(string text)
    {
        var inQuotes = false;
        var segmentStart = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (ch == '"')
                inQuotes = !inQuotes;
            else if (ch == ',' && !inQuotes)
            {
                yield return text[segmentStart..i];
                segmentStart = i + 1;
            }
        }

        if (segmentStart <= text.Length)
            yield return text[segmentStart..];
    }

    private static string UnquoteDistinguishedNameValue(string rawValue)
    {
        var value = rawValue.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            value = value[1..^1].Trim();

        return value
            .Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\,", ",", StringComparison.Ordinal)
            .Trim();
    }
}
