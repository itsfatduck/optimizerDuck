using optimizerDuck.Domain.Execution;
using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.UI;

public class BloatwareRemovalScriptTests
{
    private const string Bundle = "Test.Package_1.0.0.0_neutral_~_abc";
    private const string Main = "Test.Package_1.0.0.0_x64__abc";
    private const string OtherPublisher = "Test.Package_1.0.0.0_x64__def";
    private const string OtherVersion = "Test.Package_2.0.0.0_x64__abc";

    // Functions take precedence over cmdlets, so the script never reaches the real AppX commands.
    private const string Stubs = $$"""
        $global:packages = @(
            '{{Main}}', '{{OtherPublisher}}', '{{OtherVersion}}', '{{Bundle}}',
            'Test.Package_2.0.0.0_neutral_~_abc', 'Test.Package_1.0.0.0_neutral_~_def'
        )
        $global:provisioned = @('{{Bundle}}', '{{OtherPublisher}}', '{{OtherVersion}}')
        $global:bundleMembers = @([pscustomobject]@{ PackageFullName = '{{Main}}' })
        $global:calls = @()
        $global:lookups = 0

        function Get-AppxPackage {
            [CmdletBinding()] param($PackageTypeFilter)
            $global:lookups++
            if ($lookupFails -and $global:lookups -gt 1) { throw 'lookup failed' }
            $global:packages | ForEach-Object {
                $id = $_ -split '_'
                [PSCustomObject]@{
                    Name = $id[0]
                    PackageFullName = $_
                    PackageFamilyName = $id[0] + '_' + $id[4]
                    Version = $id[1]
                    IsBundle = $id[3] -eq '~'
                    Dependencies = if ($id[3] -eq '~') { $global:bundleMembers }
                }
            }
        }

        function Remove-AppxPackage {
            [CmdletBinding()] param($Package)
            $global:calls += "Installed: $Package"
            if ($Package -eq '{{Main}}' -and -not $allowMain) { throw 'removal refused' }
            $global:packages = @($global:packages | Where-Object {
                $_ -ne $Package -and -not ($bundleRemovesMain -and $_ -eq '{{Main}}')
            })
        }

        function Get-AppxProvisionedPackage {
            param([switch] $Online)
            if (-not $Online) { throw 'Wrong scope' }
            $global:provisioned | ForEach-Object {
                [PSCustomObject]@{ DisplayName = 'Test.Package'; PackageName = $_ }
            }
        }

        function Remove-AppxProvisionedPackage {
            [CmdletBinding()] param([switch] $Online, $PackageName)
            if (-not $Online) { throw 'Wrong scope' }
            $global:calls += "Provisioned: $PackageName"
        }

        """;

    [Fact]
    public async Task BuildRemovalScript_BundleAlsoRemovesMain_IsNotAFailure()
    {
        var (result, stdout) = await RunAsync(bundleRemovesMain: true);

        Assert.Empty(result.FailedSteps);
        Assert.Contains($"Removed: {Bundle}", stdout);
        Assert.Contains($"Already removed: {Main}", stdout);
    }

    [Fact]
    public async Task BuildRemovalScript_PackageStillInstalled_IsAFailure()
    {
        var (result, _) = await RunAsync(bundleRemovesMain: false);

        var failure = Assert.Single(result.FailedSteps);
        Assert.Contains(Main, failure.Error);
        Assert.Contains("removal refused", failure.Error);
    }

    [Fact]
    public async Task BuildRemovalScript_LookupFails_IsAFailure()
    {
        var (result, _) = await RunAsync(bundleRemovesMain: true, lookupFails: true);

        var failure = Assert.Single(result.FailedSteps);
        Assert.Contains("removal refused", failure.Error);
    }

    [Fact]
    public async Task BuildRemovalScript_OnlyRemovesSelectedVersionPublisherAndItsBundle()
    {
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: true,
            removeProvisioned: true,
            setup: $"$global:bundleMembers = @('{Main}')"
        );

        Assert.Empty(changes.FailedSteps);
        Assert.Equal(
            [$"Installed: {Bundle}", $"Installed: {Main}", $"Provisioned: {Bundle}"],
            RemovalCalls(stdout)
        );
        Assert.Contains($"Removed provisioned package: {Bundle}", stdout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Test.Package_1.0.0.0_arm64__abc")]
    public async Task BuildRemovalScript_UnverifiedBundleOnlyTargetsExactMain(string? member)
    {
        var members = member is null ? "$null" : $"@('{member}')";
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: false,
            removeProvisioned: true,
            setup: $"$allowMain = $true\n$global:bundleMembers = {members}"
        );

        Assert.Equal([$"Installed: {Main}"], RemovalCalls(stdout));
        Assert.Equal(ChangeKind.Refused, Assert.Single(changes.FailedSteps).Kind);
        Assert.DoesNotContain("Provisioned package not found", stdout);
    }

    [Fact]
    public async Task BuildRemovalScript_StaleSelectionLeavesOtherPackagesAndProvisioningAlone()
    {
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: false,
            removeProvisioned: true,
            setup: $"$global:packages = @($global:packages | Where-Object {{ $_ -ne '{Main}' }})"
        );

        Assert.Empty(RemovalCalls(stdout));
        Assert.False(changes.HasConfirmedMutation);
        Assert.Equal(ChangeKind.Skip, Assert.Single(changes.Changes).Kind);
    }

    [Fact]
    public async Task BuildRemovalScript_UnrelatedProvisioningDoesNotMatchByDisplayName()
    {
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: false,
            removeProvisioned: true,
            setup: $"""
            $allowMain = $true
            $global:packages = @('{Main}', '{OtherPublisher}', '{OtherVersion}')
            $global:provisioned = @('{OtherPublisher}')
            """
        );

        Assert.Empty(changes.FailedSteps);
        Assert.Equal([$"Installed: {Main}"], RemovalCalls(stdout));
        Assert.Contains("Provisioned package not found", stdout);
    }

    [Theory]
    [InlineData(OtherVersion)]
    [InlineData("Test.Package_2.0.0.0_neutral_~_abc")]
    public async Task BuildRemovalScript_DifferentProvisionedVersionIsReportedAndLeftAlone(
        string provisioned
    )
    {
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: false,
            removeProvisioned: true,
            setup: $"""
            $allowMain = $true
            $global:packages = @('{Main}', 'Test.Package_2.0.0.0_neutral_~_abc')
            $global:provisioned = @('{OtherPublisher}', '{provisioned}')
            """
        );

        Assert.Equal([$"Installed: {Main}"], RemovalCalls(stdout));
        Assert.True(changes.HasConfirmedMutation);
        Assert.Equal(ChangeKind.Refused, Assert.Single(changes.FailedSteps).Kind);
        Assert.DoesNotContain("Provisioned package not found", stdout);
    }

    [Fact]
    public async Task BuildRemovalScript_AmbiguousProvisioningIsRefused()
    {
        var (changes, stdout) = await RunAsync(
            bundleRemovesMain: true,
            removeProvisioned: true,
            setup: $"$global:provisioned += '{Main}'"
        );

        Assert.Equal([$"Installed: {Bundle}", $"Installed: {Main}"], RemovalCalls(stdout));
        Assert.Equal(ChangeKind.Refused, Assert.Single(changes.FailedSteps).Kind);
    }

    private static string[] RemovalCalls(string stdout) =>
        stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(line =>
                line.StartsWith("Installed: ", StringComparison.Ordinal)
                || line.StartsWith("Provisioned: ", StringComparison.Ordinal)
            )
            .ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildRemovalScript_UsesProvisionedOptionWithoutExecutingIdentity(
        bool removeProvisioned
    )
    {
        const string unusual = "Test’Package";
        const string fullName = unusual + "_1.0.0.0_x64__abc";
        const string stub = """
            $fixture = 'Test' + [char]0x2019 + 'Package'
            $identity = $fixture + '_1.0.0.0_x64__abc'
            function Get-AppxPackage {
                [CmdletBinding()] param($PackageTypeFilter)
                if (-not $global:gone) {
                    [pscustomobject] @{ Name = $fixture; PackageFullName = $identity }
                }
            }
            function Remove-AppxPackage {
                [CmdletBinding()] param($Package)
                if ($Package -ne $identity) { throw 'Wrong package' }
                $global:gone = $true
                throw 'Already gone'
            }
            function Get-AppxProvisionedPackage {
                param([switch] $Online)
                [pscustomobject] @{ DisplayName = $fixture; PackageName = $identity }
            }
            function Remove-AppxProvisionedPackage {
                [CmdletBinding()] param([switch] $Online, $PackageName)
                if (-not $Online -or $PackageName -ne $identity) { throw 'Wrong scope' }
            }
            """;
        var script =
            stub + "\n" + BloatwareService.BuildRemovalScript(fullName, unusual, removeProvisioned);
        var shell = await TestShell
            .New()
            .QueryPowerShellAsync(script, ct: TestContext.Current.CancellationToken);
        var changes = new ChangeSet();
        Assert.Equal(0, shell.ExitCode);
        Assert.True(BloatwareService.RecordRemovalOutput(changes, unusual, shell.Stdout));
        Assert.Empty(changes.FailedSteps);
        Assert.Equal(removeProvisioned, changes.HasConfirmedMutation);
        if (removeProvisioned)
            Assert.Contains($"Removed provisioned package: {fullName}", shell.Stdout);
        else
            Assert.Contains(
                "Skipping provisioned package removal (disabled by user)",
                shell.Stdout
            );
    }

    private static async Task<(ChangeSet Result, string Stdout)> RunAsync(
        bool bundleRemovesMain,
        bool lookupFails = false,
        bool removeProvisioned = false,
        string setup = ""
    )
    {
        var script =
            $"$bundleRemovesMain = ${bundleRemovesMain}\n$lookupFails = ${lookupFails}\n"
            + Stubs
            + $"\n{setup}\n& {{\n"
            + BloatwareService.BuildRemovalScript(Main, "Test.Package", removeProvisioned)
            + "\n}\n$global:calls";

        var shell = await TestShell
            .New()
            .QueryPowerShellAsync(script, ct: TestContext.Current.CancellationToken);

        Assert.Equal(0, shell.ExitCode);
        var changes = new ChangeSet();
        Assert.True(BloatwareService.RecordRemovalOutput(changes, "Test.Package", shell.Stdout));
        return (changes, shell.Stdout);
    }
}
