using System.Text.Json;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.System;

namespace optimizerDuck.Test.Services;

/// <summary>
///     Pins how the update check identifies itself and when a release counts as an update.
/// </summary>
public class UpdaterServiceTests
{
    private const string X64 = "optimizerDuck-Windows-x64-2.36.7.exe";
    private const string Arm64 = "optimizerDuck-Windows-arm64-2.36.7.exe";

    [Fact]
    public void BuildUserAgentHeader_NamesTheRunningBuild()
    {
        var header = UpdaterService.BuildUserAgentHeader();

        Assert.Equal("optimizerDuck", header.Product?.Name);
        Assert.Equal(Shared.FileVersion, header.Product?.Version);
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3-fix", "1.2.3")]
    [InlineData("v2.0", "2.0")]
    [InlineData("V2.36.8-hotfix", "2.36.8")]
    public void ParseReleaseTag_ReadsTheVersionItNames(string tag, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdaterService.ParseReleaseTag(tag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("latest")]
    [InlineData("v")]
    [InlineData("vv2.36.8")]
    [InlineData("2.36.7.0")]
    [InlineData("v2.36.7-")]
    public void ParseReleaseTag_WithoutAVersion_IsNothing(string? tag)
    {
        Assert.Null(UpdaterService.ParseReleaseTag(tag));
    }

    [Theory]
    [InlineData(Architecture.X64, X64)]
    [InlineData(Architecture.Arm64, Arm64)]
    [InlineData(Architecture.X86, null)]
    [InlineData(Architecture.Unknown, null)]
    public void FindExecutableAsset_UsesTheOsArchitectureInEitherOrder(
        Architecture architecture,
        string? expected
    )
    {
        var release = Release("v2.36.7", Asset(Arm64), Asset(X64));

        Assert.Equal(expected, UpdaterService.FindExecutableAsset(release, architecture)?.Name);
        release.Assets.Reverse();
        Assert.Equal(expected, UpdaterService.FindExecutableAsset(release, architecture)?.Name);
    }

    [Theory]
    [InlineData(Architecture.X64, Arm64)]
    [InlineData(Architecture.Arm64, X64)]
    [InlineData(Architecture.X64, "optimizerDuck-Source-2.36.7.zip")]
    [InlineData(Architecture.X64, "optimizerDuck.zip")]
    [InlineData(Architecture.X64, "notes.txt")]
    [InlineData(Architecture.X64, "optimizerDuck-Windows-x64-2.36.6.exe")]
    [InlineData(Architecture.X64, "optimizerDuck-Windows-x64-2.36.7-helper.exe")]
    [InlineData(Architecture.X64, "optimizerDuck-v2.36.7-win.exe")]
    [InlineData(Architecture.X64, "optimizerDuckUpdater.exe")]
    [InlineData(Architecture.X64, "optimizerDuck-Windows-X64-2.36.7.exe")]
    public void FindExecutableAsset_RejectsOtherAssets(Architecture architecture, string name)
    {
        var release = Release("v2.36.7", Asset(name));

        Assert.Null(UpdaterService.FindExecutableAsset(release, architecture));
    }

    [Theory]
    [InlineData("starter", 100)]
    [InlineData("failed", 100)]
    [InlineData("uploaded", 0)]
    [InlineData("uploaded", -1)]
    public void FindExecutableAsset_RejectsIncompleteUploads(string state, int size)
    {
        var release = Release("v2.36.7", Asset(X64, state, size));

        Assert.Null(UpdaterService.FindExecutableAsset(release, Architecture.X64));
    }

    [Fact]
    public void FindExecutableAsset_RequiresReleaseAndUploadMetadata()
    {
        const string url = "https://example.invalid/x64";
        var missingState = new
        {
            name = X64,
            size = 100,
            browser_download_url = url,
        };
        var missingSize = new
        {
            name = X64,
            state = "uploaded",
            browser_download_url = url,
        };

        Assert.Null(UpdaterService.FindExecutableAsset(null, Architecture.X64));
        Assert.Null(UpdaterService.FindExecutableAsset(Release("v2.36.7"), Architecture.X64));
        var release = Release("v2.36.7", missingState, missingSize);
        Assert.Null(UpdaterService.FindExecutableAsset(release, Architecture.X64));
    }

    [Theory]
    [InlineData("v2.36.7", X64)]
    [InlineData("V2.36.7", X64)]
    [InlineData("2.36.7-fix", "optimizerDuck-Windows-x64-2.36.7-fix.exe")]
    [InlineData("v2.36.7-fix", "optimizerDuck-Windows-x64-2.36.7-fix.exe")]
    [InlineData("v2.9.1", "optimizerDuck-Windows-x64-2.9.1.exe")]
    public void FindExecutableAsset_WithTheExecutable_FindsIt(string tag, string name)
    {
        var release = Release(tag, Asset(name));

        Assert.Equal(name, UpdaterService.FindExecutableAsset(release, Architecture.X64)?.Name);
    }

    [Fact]
    public void FindExecutableAsset_IgnoresInvalidEntriesBeforeTheMatchingUpload()
    {
        var release = Release("v2.36.7", null, Asset(X64, "starter"), Asset(X64));

        Assert.Same(
            release.Assets[2],
            UpdaterService.FindExecutableAsset(release, Architecture.X64)
        );
    }

    private static object Asset(string name, string state = "uploaded", int size = 100) =>
        new
        {
            name,
            state,
            size,
            browser_download_url = $"https://example.invalid/{name}",
        };

    private static GitHubRelease Release(string tag, params object?[] assets)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                tag_name = tag,
                body = "",
                assets,
            }
        );
        return Assert.IsType<GitHubRelease>(
            JsonSerializer.Deserialize(json, AppJsonContext.Default.GitHubRelease)
        );
    }
}
