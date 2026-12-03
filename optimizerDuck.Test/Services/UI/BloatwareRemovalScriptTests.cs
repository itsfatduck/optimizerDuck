using optimizerDuck.Services.UI;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Services.UI;

public class BloatwareRemovalScriptTests
{
    private const string Bundle = "Test.Package_1.0.0.0_neutral_~_abc";
    private const string Main = "Test.Package_1.0.0.0_x64__abc";

    // Functions take precedence over cmdlets, so the script never reaches the real AppX commands.
    private const string Stubs = $$"""
        $global:packages = @('{{Bundle}}', '{{Main}}')
        $global:lookups = 0

        function Get-AppxPackage {
            [CmdletBinding()] param($PackageTypeFilter)
            $global:lookups++
            if ($lookupFails -and $global:lookups -gt 1) { throw 'lookup failed' }
            $global:packages | ForEach-Object {
                [PSCustomObject]@{ Name = 'Test.Package'; PackageFullName = $_ }
            }
        }

        function Remove-AppxPackage {
            [CmdletBinding()] param($Package)
            if ($Package -eq '{{Main}}') { throw 'removal refused' }
            $global:packages = @($global:packages | Where-Object {
                $_ -ne $Package -and -not $bundleRemovesMain
            })
        }

        """;

    [Fact]
    public async Task BuildRemovalScript_BundleAlsoRemovesMain_IsNotAFailure()
    {
        var (result, stdout) = await RunAsync(bundleRemovesMain: true);

        Assert.True(result.Succeeded, stdout);
        Assert.Contains($"Removed: {Bundle}", stdout);
        Assert.Contains($"Already removed: {Main}", stdout);
    }

    [Fact]
    public async Task BuildRemovalScript_PackageStillInstalled_IsAFailure()
    {
        var (result, _) = await RunAsync(bundleRemovesMain: false);

        var failure = Assert.Single(result.Failures);
        Assert.Contains(Main, failure);
        Assert.Contains("removal refused", failure);
    }

    [Fact]
    public async Task BuildRemovalScript_LookupFails_IsAFailure()
    {
        var (result, _) = await RunAsync(bundleRemovesMain: true, lookupFails: true);

        var failure = Assert.Single(result.Failures);
        Assert.Contains("removal refused", failure);
    }

    private static async Task<(BloatwareService.AppXRemovalResult Result, string Stdout)> RunAsync(
        bool bundleRemovesMain,
        bool lookupFails = false
    )
    {
        var script =
            $"$bundleRemovesMain = ${bundleRemovesMain}\n$lookupFails = ${lookupFails}\n"
            + Stubs
            + BloatwareService.BuildRemovalScript(Main, "Test.Package", removeProvisioned: false);

        var shell = await TestShell
            .New()
            .QueryPowerShellAsync(script, ct: TestContext.Current.CancellationToken);

        Assert.Equal(0, shell.ExitCode);
        return (BloatwareService.ParseRemovalOutput(shell.Stdout), shell.Stdout);
    }
}
