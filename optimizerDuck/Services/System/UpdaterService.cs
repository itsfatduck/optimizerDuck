using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Serialization;

namespace optimizerDuck.Services.System;

public class UpdaterService : IDisposable
{
    private const string Owner = "itsfatduck";
    private const string Repo = "optimizerDuck";

    /// <summary>The URL to the latest release page on GitHub.</summary>
    public const string LatestReleaseUrl = $"https://github.com/{Owner}/{Repo}/releases/latest";

    private readonly HttpClient _httpClient;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="UpdaterService"/> class.</summary>
    /// <param name="logger">The logger for update diagnostics.</param>
    public UpdaterService(ILogger<UpdaterService> logger)
    {
        _httpClient = HttpClientFactory.CreateClient(logger: logger);
        _httpClient.DefaultRequestHeaders.UserAgent.Add(BuildUserAgentHeader());
        _logger = logger;
    }

    /// <summary>
    ///     Builds the user agent header that identifies this build to the release host.
    /// </summary>
    /// <returns>The user agent header.</returns>
    internal static ProductInfoHeaderValue BuildUserAgentHeader()
    {
        return new ProductInfoHeaderValue("optimizerDuck", Shared.FileVersion);
    }

    private static string VersionLabel(string tag) =>
        tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;

    /// <summary>Parses the version a release tag names.</summary>
    /// <param name="tagName">The release tag, for example "v1.2.3".</param>
    /// <returns>The version the tag names, or <see langword="null" /> when it names none.</returns>
    internal static Version? ParseReleaseTag(string? tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
            return null;

        var text = VersionLabel(tagName);
        var suffix = text.IndexOf('-');
        if (suffix >= 0)
        {
            if (suffix == text.Length - 1)
                return null;

            text = text[..suffix];
        }

        return
            Version.TryParse(text, out var version)
            && version.Revision == -1
            && version.ToString() == text
            ? version
            : null;
    }

    /// <summary>Finds a completed upload for the release tag and Windows architecture.</summary>
    internal static GitHubAsset? FindExecutableAsset(
        GitHubRelease? release,
        Architecture architecture
    )
    {
        if (release?.Assets is not { Count: > 0 } assets || string.IsNullOrEmpty(release.TagName))
            return null;

        const string prefix = "optimizerDuck-Windows-";
        var version = VersionLabel(release.TagName);
        var name = architecture switch
        {
            Architecture.X64 => $"{prefix}x64-{version}.exe",
            Architecture.Arm64 => $"{prefix}arm64-{version}.exe",
            _ => null,
        };
        if (name is null)
            return null;

        return assets.FirstOrDefault(asset =>
            asset is { State: "uploaded", Size: > 0 } && asset.Name == name
        );
    }

    /// <summary>Checks the GitHub API for a newer version of the application.</summary>
    /// <returns>
    ///     The newer version string, or <see langword="null" /> when the running version is current or
    ///     the check could not determine a newer one.
    /// </returns>
    public async Task<string?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        _logger.LogInformation(
            "Checking for updates (Current version: {CurrentVersion})",
            Shared.FileVersion
        );

        try
        {
            using var responseMessage = await _httpClient.GetAsync(
                $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest",
                ct
            );
            responseMessage.EnsureSuccessStatusCode();
            var latestRelease = await responseMessage.Content.ReadFromJsonAsync(
                AppJsonContext.Default.GitHubRelease,
                ct
            );

            if (latestRelease == null || string.IsNullOrEmpty(latestRelease.TagName))
            {
                _logger.LogWarning("Could not retrieve latest release information");
                return null;
            }

            _logger.LogDebug(
                "Latest release version: {LatestReleaseTagName}",
                latestRelease.TagName
            );

            var latestVersion = ParseReleaseTag(latestRelease.TagName);
            if (latestVersion is null)
            {
                _logger.LogWarning(
                    "Could not parse latest release version: {LatestReleaseTagName}",
                    latestRelease.TagName
                );
                return null;
            }

            var currentVersion = Version.Parse(Shared.FileVersion);

            if (latestVersion > currentVersion)
            {
                if (FindExecutableAsset(latestRelease, CpuProvider.MapArchitecture()) == null)
                {
                    _logger.LogWarning(
                        "The latest release has no completed executable for this architecture"
                    );
                    return null;
                }

                var latestVersionStr = latestVersion.ToString();
                _logger.LogInformation(
                    "A new version ({LatestVersion}) is available!",
                    latestVersionStr
                );

                return latestVersionStr;
            }

            _logger.LogInformation("You are running the latest version");
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking for updates");
            return null;
        }
    }

    /// <summary>Releases the underlying <see cref="HttpClient"/> resources.</summary>
    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

/// <summary>
///     Represents a GitHub release fetched from the API. Used internally for deserialization.
/// </summary>
public class GitHubRelease
{
    /// <summary>Gets or sets the release tag name (e.g., "v1.2.0").</summary>
    [JsonPropertyName("tag_name")]
    public required string TagName { get; set; }

    /// <summary>Gets or sets the list of assets attached to this release.</summary>
    [JsonPropertyName("assets")]
    public required List<GitHubAsset> Assets { get; set; }

    /// <summary>Gets or sets the release body text (release notes).</summary>
    [JsonPropertyName("body")]
    public required string Body { get; set; }
}

/// <summary>Represents a downloadable asset attached to a GitHub release.</summary>
public class GitHubAsset
{
    /// <summary>Gets or sets the file name of the asset.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; set; }

    /// <summary>Gets or sets the browser-download URL for the asset.</summary>
    [JsonPropertyName("browser_download_url")]
    public required string BrowserDownloadUrl { get; set; }

    [JsonInclude]
    [JsonPropertyName("state")]
    internal string? State { get; set; }

    [JsonInclude]
    [JsonPropertyName("size")]
    internal long Size { get; set; }
}
