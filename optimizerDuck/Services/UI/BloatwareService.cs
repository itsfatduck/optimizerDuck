using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.System.Primitives;
using AppXPackage = optimizerDuck.Domain.Optimizations.Models.Bloatware.AppXPackage;

namespace optimizerDuck.Services.UI;

public partial class BloatwareService(
    ILogger<BloatwareService> logger,
    IOptionsMonitor<AppSettings> appOptionsMonitor,
    ShellService shellService
)
{
    private static readonly ConcurrentDictionary<string, BitmapSource?> LogoCache = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly Regex ScaleRegex = CreateScaleRegex();
    private static readonly Regex TargetSizeRegex = CreateTargetSizeRegex();
    private static readonly string[] SupportedImageExtensions = [".png", ".jpg", ".jpeg", ".ico"];

    [GeneratedRegex(@"(?:^|[._])scale-(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex CreateScaleRegex();

    [GeneratedRegex(@"(?:^|[._])targetsize-(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex CreateTargetSizeRegex();

    /// <summary>
    ///     Gets all removable AppX packages on the system.
    /// </summary>
    /// <returns>A list of <see cref="AppXPackage" />.</returns>
    public virtual async Task<List<AppXPackage>> GetAppXPackagesAsync()
    {
        var result = await shellService
            .QueryPowerShellAsync(
                """
                $ErrorActionPreference = 'Stop'
                $packages = @(
                    Get-AppxPackage |
                    Where-Object {
                        $_.NonRemovable -eq $false -and
                        $_.IsFramework -eq $false
                    } |
                    ForEach-Object {
                        [PSCustomObject]@{
                            Name            = $_.Name
                            PackageFullName = $_.PackageFullName
                            Publisher       = $_.Publisher
                            Version         = $_.Version.ToString()
                            InstallLocation = if ($_.InstallLocation) { $_.InstallLocation } else { "" }
                        }
                    }
                )
                ConvertTo-Json -InputObject $packages -Depth 2 -Compress
                """
            )
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(result.Stderr))
            logger.LogWarning("Get-AppxPackage stderr: {Error}", result.Stderr);

        var apps = ParseInventory(result);

        if (apps.Count == 0)
        {
            logger.LogInformation("No removable AppX packages found");
            return [];
        }

        apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        await Parallel
            .ForEachAsync(
                apps,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8),
                },
                (app, _) =>
                {
                    if (string.IsNullOrWhiteSpace(app.InstallLocation))
                        return ValueTask.CompletedTask;

                    try
                    {
                        var manifestLogo = ResolveLogo(app.InstallLocation);
                        if (manifestLogo != null)
                            app.LogoImage = manifestLogo;
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug(ex, "Could not load the logo for {Package}", app.Name);
                    }

                    return ValueTask.CompletedTask;
                }
            )
            .ConfigureAwait(false);

#if DEBUG
        // Mock AppX package with unusual characters for testing warning dialog in UI
        apps.Add(
            new AppXPackage
            {
                Name = "Test.MockUnusualPackage$(whoami)",
                PackageFullName =
                    "Test.MockUnusualPackage$(whoami)_1.0.0.0_neutral__invalid!format",
                Publisher = "CN=TestMockPublisher",
                Version = "1.0.0.0",
                InstallLocation = string.Empty,
                Risk = AppRisk.Caution,
            }
        );
#endif
        logger.LogInformation("Found {AppCount} AppX packages", apps.Count);

        return apps;
    }

    private const string RemovalFinished = "AppX removal finished.";

    // Only markers emitted by the script certify a mutation or an already absent package.
    internal static bool RecordRemovalOutput(ChangeSet changes, string name, string stdout)
    {
        var finished = false;
        foreach (var raw in stdout.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (
                line.StartsWith("Removed:", StringComparison.Ordinal)
                || line.StartsWith("Removed provisioned package:", StringComparison.Ordinal)
            )
                changes.AddIrreversible(name, line.ToString());
            else if (
                line.StartsWith("Failed:", StringComparison.Ordinal)
                || line.StartsWith("Failed removing provisioned package:", StringComparison.Ordinal)
            )
                changes.Add(
                    name,
                    "Remove AppX package",
                    false,
                    error: line.ToString(),
                    kind: ChangeKind.Refused
                );
            else if (
                line.StartsWith("Already removed:", StringComparison.Ordinal)
                || line.StartsWith("No installed package found for ", StringComparison.Ordinal)
                || line.SequenceEqual("Provisioned package not found")
                || line.SequenceEqual("Skipping provisioned package removal (disabled by user)")
            )
                changes.AddSkip(name, line.ToString());
            else if (line.SequenceEqual(RemovalFinished))
                finished = true;
        }
        return finished;
    }

    internal static List<AppXPackage> ParseInventory(ShellResult result)
    {
        if (result.ExitCode != 0)
            throw new InvalidDataException($"Get-AppxPackage exited with code {result.ExitCode}.");

        return ParsePackages(result.Stdout);
    }

    internal static List<AppXPackage> ParsePackages(string stdout)
    {
        var json = stdout.AsSpan().TrimStart();
        List<AppXPackage> packages;
        if (json.StartsWith('['))
            packages = JsonSerializer.Deserialize(json, AppJsonContext.Default.ListAppXPackage)
                ?? throw new JsonException("Missing AppX package list.");
        else
        {
            var package = JsonSerializer.Deserialize(json, AppJsonContext.Default.AppXPackage)
                ?? throw new JsonException("Missing AppX package.");
            packages = [package];
        }

        foreach (var package in packages)
        {
            if (
                package is null
                || package.Name is null
                || package.PackageFullName is null
                || package.Publisher is null
            )
                throw new JsonException("Invalid AppX package.");
            package.SetRisk(ClassifyRisk(package.Name, Shared.SafeApps, Shared.CautionApps));
        }

        return packages;
    }

    internal static AppRisk ClassifyRisk(
        string name,
        IReadOnlySet<string> safe,
        IReadOnlySet<string> caution
    ) =>
        caution.Contains(name) ? AppRisk.Caution
        : safe.Contains(name) ? AppRisk.Safe
        : AppRisk.Unknown;

    private static readonly Regex AppXNameValidationRegex = CreateAppXNameValidationRegex();

    private static readonly Regex AppXPackageFullNameValidationRegex =
        CreateAppXPackageFullNameValidationRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._\-]+$")]
    private static partial Regex CreateAppXNameValidationRegex();

    [GeneratedRegex(
        @"^[a-zA-Z0-9._\-]+_[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+_[a-zA-Z0-9_]+__[a-zA-Z0-9_]+$"
    )]
    private static partial Regex CreateAppXPackageFullNameValidationRegex();

    /// <summary>
    ///     Validates whether an AppX package has standard, safe identifiers.
    /// </summary>
    public static bool IsValidPackage(AppXPackage package)
    {
        if (string.IsNullOrWhiteSpace(package.PackageFullName))
            return false;

        var nameValid =
            string.IsNullOrEmpty(package.Name) || AppXNameValidationRegex.IsMatch(package.Name);
        var fullNameValid = AppXPackageFullNameValidationRegex.IsMatch(package.PackageFullName);
        return nameValid && fullNameValid;
    }

    internal bool RemoveProvisioned => appOptionsMonitor.CurrentValue.Bloatware.RemoveProvisioned;

    internal async Task RemoveAppXPackageAsync(
        OpCall call,
        AppXPackage package,
        bool removeProvisioned
    )
    {
        call.CancellationToken.ThrowIfCancellationRequested();
        var name = string.IsNullOrWhiteSpace(package.Name) ? package.PackageFullName : package.Name;
        if (string.IsNullOrWhiteSpace(package.PackageFullName))
        {
            call.Changes.AddSkip(name, "No package identity was available.");
            return;
        }

        var script = BuildRemovalScript(package.PackageFullName, package.Name, removeProvisioned);
        var (result, cancelled) = await ExecuteRemovalAsync(script, call).ConfigureAwait(false);
        var finished = RecordRemovalOutput(call.Changes, name, result.Stdout);
        if (!cancelled && finished && result.ExitCode == 0)
            return;

        var error =
            cancelled ? "AppX removal was interrupted."
            : result.ExitCode != 0 ? "The AppX removal process failed."
            : "The AppX removal process did not report completion.";
        call.Changes.Add(
            name,
            "Remove AppX package",
            false,
            error: string.IsNullOrWhiteSpace(result.Stderr)
                ? error
                : $"{error} {result.Stderr.Trim()}",
            nativeErrorCode: result.ExitCode == 0 || cancelled ? null : result.ExitCode
        );
        if (cancelled)
            call.CancellationToken.ThrowIfCancellationRequested();
    }

    internal virtual Task<(ShellResult Result, bool Cancelled)> ExecuteRemovalAsync(
        string script,
        OpCall call
    ) => shellService.RunPowerShellWithResultAsync(script, call);

    /// <summary>
    ///     Builds the removal script, treating package identifiers as data even after unusual
    ///     identifiers have been explicitly approved.
    /// </summary>
    internal static string BuildRemovalScript(
        string packageFullName,
        string name,
        bool removeProvisioned
    )
    {
        var fullNameData = Convert.ToBase64String(Encoding.UTF8.GetBytes(packageFullName));
        var nameData = Convert.ToBase64String(Encoding.UTF8.GetBytes(name));
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $pkgFull = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{fullNameData}}'))
            $name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{nameData}}'))

            $inventory = @(Get-AppxPackage -PackageTypeFilter Main,Bundle)
            $selected = @($inventory | Where-Object { $_.PackageFullName -eq $pkgFull })
            if ($selected.Count -eq 0) {
                Write-Output "No installed package found for $pkgFull"
                Write-Output '{{RemovalFinished}}'
                return
            }
            if ($selected.Count -ne 1) { throw 'Ambiguous AppX package identity.' }

            $main = $selected[0]
            $related = @($inventory | Where-Object {
                $main.PackageFamilyName -and $main.Version -and
                $_.PackageFamilyName -eq $main.PackageFamilyName -and $_.Version -eq $main.Version
            })
            $bundle = @($related | Where-Object { $_.IsBundle })
            $installed = $selected
            if (-not $main.IsBundle -and $bundle.Count -eq 1 -and $related.Count -eq 2) {
                $linked = $bundle[0].Dependencies | Where-Object {
                    $_.PackageFullName -eq $pkgFull -or ($_ -is [string] -and $_ -eq $pkgFull)
                }
                if ($linked) { $installed = $bundle + $selected }
            }

            foreach ($p in $installed) {
                try {
                    Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop
                    Write-Output "Removed: $($p.PackageFullName)"
                } catch {
                    $reason = $_.Exception.Message
                    # A bundle takes its main package with it. A failed lookup counts as installed.
                    $remaining = try {
                        Get-AppxPackage -PackageTypeFilter Main,Bundle -ErrorAction Stop |
                            Where-Object { $_.PackageFullName -eq $p.PackageFullName }
                    } catch { $p }

                    if ($remaining) {
                        Write-Output "Failed: $($p.PackageFullName). Error: $reason"
                    } else {
                        Write-Output "Already removed: $($p.PackageFullName)"
                    }
                }
            }

            """;

        if (removeProvisioned)
            script += """
                Write-Output "Searching provisioned package..."

                $provisioned = @(Get-AppxProvisionedPackage -Online)
                $prov = @($provisioned | Where-Object {
                    $_.DisplayName -eq $name -and $installed.PackageFullName -contains $_.PackageName
                })
                if ($prov.Count -eq 0) {
                    $sameFamily = $provisioned | Where-Object {
                        $id = $_.PackageName -split '_'
                        $id.Count -eq 5 -and ($id[0] + '_' + $id[4]) -eq $main.PackageFamilyName
                    }
                    if ($sameFamily) {
                        Write-Output "Failed removing provisioned package: $pkgFull. Package identity mismatch."
                    } else {
                        Write-Output "Provisioned package not found"
                    }
                } elseif ($prov.Count -gt 1) {
                    Write-Output "Failed removing provisioned package: $pkgFull. Ambiguous package identity."
                } else {
                    $p = $prov[0]
                    try {
                        Remove-AppxProvisionedPackage -Online -PackageName $p.PackageName -ErrorAction Stop | Out-Null
                        Write-Output "Removed provisioned package: $($p.PackageName)"
                    } catch {
                        Write-Output "Failed removing provisioned package: $($p.PackageName). Error: $($_.Exception.Message)"
                    }
                }

                """;
        else
            script += """
                Write-Output "Skipping provisioned package removal (disabled by user)"
                """;

        return script + $"\nWrite-Output '{RemovalFinished}'";
    }

    private static BitmapSource? ResolveLogo(string installLocation)
    {
        if (string.IsNullOrWhiteSpace(installLocation))
            return null;

        if (LogoCache.TryGetValue(installLocation, out var cachedLogo))
            return cachedLogo;

        var resolvedPath = ResolveLogoPath(installLocation, Directory.EnumerateFiles);
        var resolved =
            resolvedPath != null ? StartupManagerService.LoadFrozenBitmapImage(resolvedPath) : null;
        LogoCache[installLocation] = resolved;
        return resolved;
    }

    internal static string? ResolveLogoPath(
        string installLocation,
        Func<string, string, SearchOption, IEnumerable<string>> enumerateFiles
    )
    {
        try
        {
            var root = Path.GetFullPath(installLocation + Path.DirectorySeparatorChar);
            var directories = new Dictionary<string, ILookup<string, string>>(
                StringComparer.OrdinalIgnoreCase
            );

            foreach (var candidate in GetLogoCandidates(root))
            {
                var resource = candidate.Replace('/', '\\').TrimStart('\\');
                if (string.IsNullOrWhiteSpace(resource) || resource.Contains(':'))
                    continue;

                var exact = Path.GetFullPath(resource, root);
                if (!exact.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (File.Exists(exact))
                    return exact;

                var extension = Path.GetExtension(exact);
                if (
                    !string.IsNullOrWhiteSpace(extension)
                    && !SupportedImageExtensions.Contains(
                        extension,
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                    continue;

                var directory = Path.GetDirectoryName(exact) ?? root;
                var name = LogoBaseName(exact);
                var size = GuessLogicalBaseSize(name);
                if (!directories.TryGetValue(directory, out var variants))
                {
                    if (!Directory.Exists(directory))
                        continue;

                    var direct = Images(directory, SearchOption.TopDirectoryOnly)
                        .Where(path =>
                            LogoBaseName(path).Equals(name, StringComparison.OrdinalIgnoreCase)
                        )
                        .MaxBy(path => ScoreLogo(path, size));
                    if (direct != null)
                        return direct;

                    variants = Images(directory, SearchOption.AllDirectories)
                        .ToLookup(LogoBaseName, StringComparer.OrdinalIgnoreCase);
                    directories.Add(directory, variants);
                }

                var best = variants[name]
                    .MaxBy(path =>
                        (
                            string.Equals(
                                Path.GetDirectoryName(path),
                                directory,
                                StringComparison.OrdinalIgnoreCase
                            ),
                            ScoreLogo(path, size)
                        )
                    );
                if (best != null)
                    return best;
            }

            if (!directories.TryGetValue(Path.Combine(root, "Assets"), out var assets))
                return null;

            var group = assets.MaxBy(g => (FallbackPriority(g.Key), g.Count()));
            if (group == null)
                return null;

            var preferredSize = GuessLogicalBaseSize(group.Key);
            return group.MaxBy(path => ScoreLogo(path, preferredSize));
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or XmlException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return null;
        }

        IEnumerable<string> Images(string directory, SearchOption scope) =>
            enumerateFiles(directory, "*.*", scope)
                .Where(path =>
                    SupportedImageExtensions.Contains(
                        Path.GetExtension(path),
                        StringComparer.OrdinalIgnoreCase
                    )
                );
    }

    private static int FallbackPriority(string name) =>
        name.Contains("applist", StringComparison.OrdinalIgnoreCase) ? 2
        : name.Contains("square44x44", StringComparison.OrdinalIgnoreCase) ? 2
        : name.Contains("square150x150", StringComparison.OrdinalIgnoreCase) ? 1
        : name.Contains("storelogo", StringComparison.OrdinalIgnoreCase) ? -1
        : 0;

    private static IEnumerable<string> GetLogoCandidates(string installLocation)
    {
        foreach (var candidate in GetManifestLogoCandidates(installLocation))
            yield return candidate;

        if (!Directory.Exists(Path.Combine(installLocation, "Assets")))
            yield break;

        yield return @"Assets\AppList.png";
        yield return @"Assets\Square44x44Logo.png";
        yield return @"Assets\SmallTile.png";
        yield return @"Assets\MedTile.png";
        yield return @"Assets\Square150x150Logo.png";
        yield return @"Assets\Logo.png";
        yield return @"Assets\StoreLogo.png";
    }

    private static IEnumerable<string> GetManifestLogoCandidates(string installLocation)
    {
        var manifest = Path.Combine(installLocation, "AppxManifest.xml");
        if (!File.Exists(manifest))
            return [];

        var candidates = new List<string>();
        var doc = XDocument.Load(manifest);
        var root = doc.Root;
        if (root == null)
            return candidates;

        var ns = root.Name.Namespace;
        var visualElements = root.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "VisualElements");
        var defaultTile = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "DefaultTile");
        var properties = root.Element(ns + "Properties");

        if (visualElements != null)
        {
            AddAttr(candidates, visualElements, "Square44x44Logo");
            AddAttr(candidates, visualElements, "Square150x150Logo");
            AddAttr(candidates, visualElements, "Wide310x150Logo");
            AddAttr(candidates, visualElements, "Square310x310Logo");
        }

        if (defaultTile != null)
        {
            AddAttr(candidates, defaultTile, "Square71x71Logo");
            AddAttr(candidates, defaultTile, "Square310x310Logo");
            AddAttr(candidates, defaultTile, "Wide310x150Logo");
            AddAttr(candidates, defaultTile, "Square44x44Logo");
            AddAttr(candidates, defaultTile, "Square150x150Logo");
        }

        var packageLogo = properties?.Element(ns + "Logo")?.Value;
        if (!string.IsNullOrWhiteSpace(packageLogo))
            candidates.Add(packageLogo);

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string LogoBaseName(string path)
    {
        return StripKnownQualifiersRegex()
            .Replace(Path.GetFileNameWithoutExtension(path), string.Empty)
            .TrimEnd('.', '_');
    }

    [GeneratedRegex(@"(?:[._](?:scale|targetsize)-\d+|_[^._]+)+$", RegexOptions.IgnoreCase)]
    private static partial Regex StripKnownQualifiersRegex();

    private static int GuessLogicalBaseSize(string baseName)
    {
        if (
            baseName.Contains("applist", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains("square44x44", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains("smalltile", StringComparison.OrdinalIgnoreCase)
        )
            return 44;

        if (
            baseName.Contains("medtile", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains("square150x150", StringComparison.OrdinalIgnoreCase)
        )
            return 150;

        if (
            baseName.Contains("widetile", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains("wide310x150", StringComparison.OrdinalIgnoreCase)
        )
            return 150;

        if (
            baseName.Contains("large", StringComparison.OrdinalIgnoreCase)
            || baseName.Contains("square310x310", StringComparison.OrdinalIgnoreCase)
        )
            return 310;

        if (baseName.Contains("storelogo", StringComparison.OrdinalIgnoreCase))
            return 50;

        return 64;
    }

    private static int ScoreLogo(string path, int logicalBaseSize)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var targetSize = TryGetQualifierNumber(TargetSizeRegex, name);
        var scale = TryGetQualifierNumber(ScaleRegex, name);

        var resolvedPixelSize = targetSize
            ?? (scale.HasValue ? logicalBaseSize * scale.Value / 100 : logicalBaseSize);

        var score = Math.Min(resolvedPixelSize * 5, 1500);

        if (resolvedPixelSize >= 256)
            score += 600;
        else if (resolvedPixelSize >= 96)
            score += 400;
        else if (resolvedPixelSize >= 64)
            score += 200;
        else if (resolvedPixelSize >= 48)
            score += 100;

        if (targetSize.HasValue)
            score += Math.Min(targetSize.Value * 3, 800);

        if (scale.HasValue)
            score += Math.Min(scale.Value * 2, 800);

        if (name.Contains("_altform-unplated", StringComparison.OrdinalIgnoreCase))
            score += 200;
        if (name.Contains("_altform-lightunplated", StringComparison.OrdinalIgnoreCase))
            score += 180;

        if (name.Contains("storelogo", StringComparison.OrdinalIgnoreCase))
            score -= 500;

        return score;
    }

    private static int? TryGetQualifierNumber(Regex regex, string text)
    {
        var match = regex.Match(text);
        if (!match.Success)
            return null;

        return int.TryParse(match.Groups[1].Value, out var value) ? value : null;
    }

    private static void AddAttr(List<string> list, XElement el, string name)
    {
        var val = el.Attribute(name)?.Value;
        if (!string.IsNullOrWhiteSpace(val))
            list.Add(val);
    }
}
