using System.IO;
using System.Text.Json;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.UI;

namespace optimizerDuck.Test.Services.UI;

public class BloatwareServiceTests
{
    private const string PackageList = """
        [{"Name":"A.B","PackageFullName":"A.B_1.0.0.0_x64__abc","Publisher":"CN=X","Version":"1.0","InstallLocation":""}]
        """;

    private static ShellResult ScanResult(string stdout, int exitCode = 0, string stderr = "") =>
        new()
        {
            Command = "Get-AppxPackage",
            Stdout = stdout,
            Stderr = stderr,
            ExitCode = exitCode,
            Duration = TimeSpan.Zero,
        };

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(-2)]
    public void ParseInventory_FailedProcess_RejectsValidOutput(int exitCode)
    {
        var result = ScanResult(PackageList, exitCode, "Access denied");
        Assert.Throws<InvalidDataException>(() => BloatwareService.ParseInventory(result));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("not JSON")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    public void ParseInventory_MissingOrInvalidOutput_ThrowsJsonException(string stdout)
    {
        var result = ScanResult(stdout, stderr: "Read failed");
        Assert.ThrowsAny<JsonException>(() => BloatwareService.ParseInventory(result));
    }

    [Fact]
    public void ParseInventory_ValidArray_AcceptsEmptyResultsAndWarnings()
    {
        Assert.Empty(BloatwareService.ParseInventory(ScanResult("[]")));
        var packages = BloatwareService.ParseInventory(ScanResult(PackageList, stderr: "Warning"));
        Assert.Equal("A.B", Assert.Single(packages).Name);
    }

    [Theory]
    [InlineData("Microsoft.BingNews", "Microsoft.BingNews_4.53.33252.0_x64__8wekyb3d8bbwe", true)]
    [InlineData(
        "Microsoft.WindowsCalculator",
        "Microsoft.WindowsCalculator_11.2210.0.0_x64__8wekyb3d8bbwe",
        true
    )]
    [InlineData("Valid.App-Name_1", "Valid.App-Name_1_1.0.0.0_neutral__8wekyb3d8bbwe", true)]
    [InlineData("Evil$(whoami)", "Evil$(whoami)_1.0.0.0_x64__8wekyb3d8bbwe", false)]
    [InlineData("Evil;rmdir", "Evil;rmdir_1.0.0.0_x64__8wekyb3d8bbwe", false)]
    [InlineData("", "", false)]
    [InlineData("ValidName", "Invalid_Full_Name_Format", false)]
    public void IsValidPackage_ValidatesPackageIdentifiers(
        string name,
        string fullName,
        bool expected
    )
    {
        var package = new AppXPackage
        {
            Name = name,
            PackageFullName = fullName,
            Publisher = "Publisher",
            Version = "1.0.0.0",
            InstallLocation = @"C:\Program Files\WindowsApps\Test",
        };

        var result = BloatwareService.IsValidPackage(package);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ParsePackages_SingleObjectJson_ReturnsOnePackage()
    {
        // PowerShell's ConvertTo-Json emits a bare object for one package and an array
        // for several; the single-object shape must not deserialize to an empty list.
        const string json = """
            {"Name":"A.B","PackageFullName":"A.B_1.0.0.0_x64__abc","Publisher":"CN=X","Version":"1.0.0.0","InstallLocation":"","Risk":"Safe"}
            """;

        var packages = BloatwareService.ParsePackages(json);

        var package = Assert.Single(packages);
        Assert.Equal("A.B", package.Name);
        Assert.Equal(AppRisk.Unknown, package.Risk);
    }

    [Fact]
    public void ParsePackages_ArrayJson_ReturnsAllPackages()
    {
        const string json = """
            [{"Name":"A.B","PackageFullName":"A.B_1.0.0.0_x64__abc","Publisher":"CN=X","Version":"1.0.0.0","InstallLocation":"","Risk":"Safe"},
             {"Name":"Microsoft.WindowsCalculator","PackageFullName":"Microsoft.WindowsCalculator_1.0.0.0_x64__abc","Publisher":"CN=X","Version":"1.0.0.0","InstallLocation":""}]
            """;

        var packages = BloatwareService.ParsePackages(json);

        Assert.Equal(2, packages.Count);
        Assert.Equal(AppRisk.Caution, packages[1].Risk);
    }

    [Theory]
    [InlineData("Microsoft.BingNews", AppRisk.Safe)]
    [InlineData("mIcRoSoFt.bInGnEwS", AppRisk.Safe)]
    [InlineData("Contoso.Microsoft.BingNews", AppRisk.Unknown)]
    [InlineData("Microsoft.BingNews.Preview", AppRisk.Unknown)]
    [InlineData("Microsoft.WindowsCalculator", AppRisk.Caution)]
    [InlineData("Microsoft.WindowsCalculator.Preview", AppRisk.Unknown)]
    [InlineData("", AppRisk.Unknown)]
    public void ParsePackages_ClassifiesTheEntireNameAndIgnoresInputRisk(
        string name,
        AppRisk expected
    )
    {
        var json = $$"""
            {"Name":"{{name}}","PackageFullName":"","Publisher":"","Version":"","InstallLocation":"","Risk":"NotAValidRisk"}
            """;

        Assert.Equal(expected, Assert.Single(BloatwareService.ParsePackages(json)).Risk);
    }

    [Fact]
    public void ClassifyRisk_CautionWinsWhenListsOverlap()
    {
        var safe = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fixture.App" };
        var caution = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FIXTURE.APP" };

        Assert.Equal(AppRisk.Caution, BloatwareService.ClassifyRisk("Fixture.App", safe, caution));
    }

    [Fact]
    public void ResolveLogoPath_MultipleCandidates_ChecksVariantsInManifestOrder()
    {
        using var package = new LogoPackage();
        package.Write(
            "AppxManifest.xml",
            """
            <Package>
              <VisualElements Square44x44Logo="Assets/Badge.png" Square150x150Logo="Assets/Later.png" />
            </Package>
            """
        );
        package.Write(@"Assets\Later.png");
        package.Write(@"Assets\AppList.png");
        var nested = package.Write(@"Assets\en\Badge.targetsize-256.png");

        Assert.Equal(nested, package.Resolve());
        Assert.Equal([SearchOption.TopDirectoryOnly, SearchOption.AllDirectories], package.Scans);

        package.Scans.Clear();
        var direct = package.Write(@"Assets\Badge.scale-100.png");
        Assert.Equal(direct, package.Resolve());
        Assert.Equal(SearchOption.TopDirectoryOnly, Assert.Single(package.Scans));

        package.Scans.Clear();
        var exact = package.Write(@"Assets\Badge.png");
        Assert.Equal(exact, package.Resolve());
        Assert.Empty(package.Scans);
    }

    [Fact]
    public void ResolveLogoPath_MissingManifestLogos_ReusesScanAndPrefersDirectVariants()
    {
        using var package = new LogoPackage();
        package.Write(
            "AppxManifest.xml",
            """
            <Package>
              <VisualElements Square44x44Logo="Assets/Absent.png" Square150x150Logo="assets/Other.png" />
            </Package>
            """
        );
        package.Write(@"Assets\Logo.png");
        package.Write(@"Assets\en\Square44x44Logo.targetsize-256.png");
        package.Write(@"Assets\Square44x44Logo.targetsize-64.png");
        var best = package.Write(@"Assets\Square44x44Logo.targetsize-64_altform-unplated.PNG");

        Assert.Equal(best, package.Resolve());
        Assert.Equal([SearchOption.TopDirectoryOnly, SearchOption.AllDirectories], package.Scans);
    }

    [Fact]
    public void ResolveLogoPath_SameNameInTwoFolders_UsesManifestDirectory()
    {
        using var package = new LogoPackage();
        package.Write(
            "AppxManifest.xml",
            """
            <Package>
              <VisualElements Square44x44Logo="Images/Absent.png" Square150x150Logo="Assets/Badge.png" />
            </Package>
            """
        );
        package.Write(@"Images\Badge.targetsize-512.png");
        var expected = package.Write(@"Assets\Badge.scale-100.png");

        Assert.Equal(expected, package.Resolve());
        Assert.Equal(
            [
                SearchOption.TopDirectoryOnly,
                SearchOption.AllDirectories,
                SearchOption.TopDirectoryOnly,
            ],
            package.Scans
        );
    }

    [Fact]
    public void ResolveLogoPath_FallbackGroups_RanksByPriorityThenCountAndKeepsFirstTie()
    {
        using var package = new LogoPackage();
        package.Write(@"Assets\AppList.txt");
        package.Write(@"Assets\Banner.targetsize-256.png");
        package.Write(@"Assets\Banner.scale-100.png");
        package.Write(@"Assets\Banner.scale-200.png");
        package.Write(@"Assets\OtherSquare44x44.targetsize-512.png");
        package.Write(@"Assets\AnotherAppList.targetsize-256.png");
        package.Write(@"Assets\AnotherAppList.scale-200.jpg");
        package.Write(@"Assets\en\MainAppList.targetsize-64.jpg");
        var first = package.Write(@"Assets\en\MainAppList.targetsize-64.png");

        Assert.Equal(first, package.Resolve());
        Assert.Equal([SearchOption.TopDirectoryOnly, SearchOption.AllDirectories], package.Scans);
    }

    [Fact]
    public void ResolveLogoPath_PathOutsidePackage_UsesFallback()
    {
        using var package = new LogoPackage();
        package.Write(@"..\AppSibling\Badge.png");
        package.Write(
            "AppxManifest.xml",
            """<Package><Properties><Logo>../AppSibling/Badge.png</Logo></Properties></Package>"""
        );
        var fallback = package.Write(@"Assets\AppList.png");

        Assert.Equal(fallback, package.Resolve());
        Assert.Empty(package.Scans);
    }

    [Fact]
    public void ResolveLogoPath_MissingOrUnreadableAssets_ReturnsNull()
    {
        using var package = new LogoPackage();
        package.Write("AppxManifest.xml", "<Package/>");
        Assert.Null(package.Resolve());
        Assert.Empty(package.Scans);

        package.Write(@"Assets\Logo.png");
        Assert.Null(
            BloatwareService.ResolveLogoPath(package.Location, (_, _, _) =>
                throw new UnauthorizedAccessException()
            )
        );

        package.Write("AppxManifest.xml", "<invalid");
        Assert.Null(package.Resolve());
        Assert.Empty(package.Scans);
    }

    [Fact]
    public Task LoadFrozenBitmapImage_CorruptPackageLogo_ReturnsNull() =>
        StaThread.RunInStaThreadAsync(() =>
        {
            using var package = new LogoPackage();
            var corrupt = package.Write(@"Assets\AppList.png", "invalid image");

            Assert.Equal(corrupt, package.Resolve());
            Assert.Null(StartupManagerService.LoadFrozenBitmapImage(corrupt));
            return Task.CompletedTask;
        });

    private sealed class LogoPackage : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory(
            "optimizerDuck-icons-"
        );

        public string Location => Path.Combine(_root.FullName, "App");
        public List<SearchOption> Scans { get; } = [];

        public string Write(string relativePath, string content = "")
        {
            var path = Path.GetFullPath(Path.Combine(Location, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public string? Resolve() => BloatwareService.ResolveLogoPath(Location, Enumerate);

        private IEnumerable<string> Enumerate(string directory, string pattern, SearchOption scope)
        {
            Scans.Add(scope);
            var files = Directory.EnumerateFiles(directory, pattern, scope);
            foreach (var file in files.OrderDescending(StringComparer.Ordinal))
                yield return file;
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
