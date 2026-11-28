using System.Windows.Media;
using System.Windows.Media.Imaging;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui.Controls;
using Wpf.Ui.TaskBar;

namespace optimizerDuck.Test.UI.Dialogs;

public class BloatwareRemovingDialogTests
{
    [Theory]
    [InlineData(
        "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US",
        "Microsoft Corporation"
    )]
    [InlineData(
        "CN=9E2F88E3-2D4E-42A1-B65B-3A77C5B5A2D3, O=Spotify AB, L=Stockholm, C=SE",
        "Spotify AB"
    )]
    [InlineData(
        "CN=12345678-1234-1234-1234-1234567890AB, O=\"Contoso, Inc.\", C=US",
        "Contoso, Inc."
    )]
    [InlineData("TestMockPublisher", "TestMockPublisher")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void FormatPublisher_ReturnsReadablePublisher(string? rawPublisher, string expected)
    {
        var result = BloatwareRemovingDialogViewModel.FormatPublisher(rawPublisher);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Microsoft.BingNews_4.53.33252.0_x64__8wekyb3d8bbwe", "x64")]
    [InlineData("Microsoft.WindowsApp_1.0.0.0_x86__8wekyb3d8bbwe", "x86")]
    [InlineData("Microsoft.WindowsTerminal_1.18.0.0_arm64__8wekyb3d8bbwe", "ARM64")]
    [InlineData("Legacy.App_1.0.0.0_arm__8wekyb3d8bbwe", "ARM")]
    [InlineData("Valid.App-Name_1_1.0.0.0_neutral__8wekyb3d8bbwe", "")]
    [InlineData("Invalid_Full_Name_Format", "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void ExtractArchitecture_ReturnsNormalizedArchitecture(
        string? packageFullName,
        string expected
    )
    {
        var result = BloatwareRemovingDialogViewModel.ExtractArchitecture(packageFullName);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void SetCurrentPackage_SinglePackage_SetsIndeterminateAndLogoVisibility()
    {
        var viewModel = new BloatwareRemovingDialogViewModel();
        var withoutLogo = new AppXPackage
        {
            Name = "Microsoft.BingNews",
            PackageFullName = "Microsoft.BingNews_4.53.33252.0_x64__8wekyb3d8bbwe",
            Publisher = "CN=Microsoft Corporation, O=Microsoft Corporation",
            Version = "4.53.33252.0",
            InstallLocation = @"C:\Program Files\WindowsApps\BingNews",
            Risk = AppRisk.Safe,
            LogoImage = null,
        };

        viewModel.SetCurrentPackage(withoutLogo, 0, 1);

        Assert.True(viewModel.IsIndeterminate);
        Assert.False(viewModel.ShowProgressDetails);
        Assert.False(viewModel.HasLogo);
        Assert.Equal("Microsoft.BingNews", viewModel.AppName);
        Assert.Equal("Microsoft Corporation", viewModel.Publisher);
        Assert.Equal("4.53.33252.0", viewModel.Version);
        Assert.Equal("x64", viewModel.Architecture);
        Assert.Equal(withoutLogo.PackageFullName, viewModel.PackageFullName);
        Assert.Equal(AppRisk.Safe, viewModel.Risk);
        Assert.True(viewModel.ShouldVisibleRisk);
        Assert.NotNull(viewModel.RiskVisual);
        Assert.Equal(SymbolRegular.ShieldCheckmark24, viewModel.RiskVisual.Icon);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.RiskVisual.Display));
        Assert.Equal(
            Loc.Instance["BloatwareDialog.Removing", "Microsoft.BingNews", 1, 1],
            viewModel.Message
        );

        viewModel.MarkPackageCompleted(1, 1);
        Assert.True(viewModel.IsIndeterminate);
        Assert.Equal(0, viewModel.Value);

        var logo = BitmapSource.Create(
            1,
            1,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            new byte[] { 0, 0, 0, 255 },
            4
        );
        var withLogo = new AppXPackage
        {
            Name = "Microsoft.WindowsCalculator",
            PackageFullName = "Microsoft.WindowsCalculator_11.2210.0.0_x64__8wekyb3d8bbwe",
            Publisher = "CN=Microsoft Corporation",
            Version = "11.2210.0.0",
            InstallLocation = @"C:\Program Files\WindowsApps\Calc",
            Risk = AppRisk.Caution,
            LogoImage = logo,
        };

        viewModel.SetCurrentPackage(withLogo, 0, 1);

        Assert.True(viewModel.HasLogo);
        Assert.Same(logo, viewModel.LogoImage);
    }

    [Fact]
    public void SetCurrentPackage_MultiplePackages_UpdatesDeterminateProgressAndCompletesTaskbar()
    {
        var viewModel = new BloatwareRemovingDialogViewModel();
        var packages = new[]
        {
            CreatePackage("App.One", "App.One_1.0.0.0_x64__abc"),
            CreatePackage("App.Two", "App.Two_2.0.0.0_arm64__abc"),
            CreatePackage("App.Three", "App.Three_3.0.0.0_neutral__abc"),
        };

        viewModel.SetCurrentPackage(packages[0], 0, 3);
        Assert.False(viewModel.IsIndeterminate);
        Assert.True(viewModel.ShowProgressDetails);
        Assert.Equal("1 / 3", viewModel.StepCounterText);
        Assert.Equal(0, viewModel.ProgressPercent);

        viewModel.MarkPackageCompleted(1, 3);
        Assert.Equal(33, viewModel.ProgressPercent);

        viewModel.SetCurrentPackage(packages[1], 1, 3);
        Assert.Equal("2 / 3", viewModel.StepCounterText);
        Assert.Equal(33, viewModel.ProgressPercent);
        Assert.Equal("ARM64", viewModel.Architecture);

        viewModel.MarkPackageCompleted(2, 3);
        Assert.Equal(67, viewModel.ProgressPercent);

        viewModel.SetCurrentPackage(packages[2], 2, 3);
        Assert.Equal("3 / 3", viewModel.StepCounterText);
        Assert.Equal(67, viewModel.ProgressPercent);
        Assert.Equal(string.Empty, viewModel.Architecture);
        Assert.False(viewModel.HasArchitecture);

        viewModel.MarkPackageCompleted(3, 3);
        Assert.Equal(3, viewModel.Value);
        Assert.Equal(100, viewModel.ProgressPercent);

        var taskbarState = ProcessingDialog.MapProgress(
            viewModel.IsIndeterminate,
            viewModel.Value,
            viewModel.Total
        );
        Assert.Equal(TaskBarProgressState.None, taskbarState.State);
        Assert.Equal(0, taskbarState.Current);
        Assert.Equal(0, taskbarState.Total);
    }

    [Fact]
    public void SetCurrentPackage_EmptyName_FallsBackToPackageFullName()
    {
        var viewModel = new BloatwareRemovingDialogViewModel();
        var package = new AppXPackage
        {
            Name = "   ",
            PackageFullName = "Fallback.App_1.0.0.0_x64__8wekyb3d8bbwe",
            Publisher = "CN=Fallback",
            Version = "1.0.0.0",
            InstallLocation = string.Empty,
            Risk = AppRisk.Unknown,
        };

        viewModel.SetCurrentPackage(package, 0, 1);

        Assert.Equal(package.PackageFullName, viewModel.AppName);
        Assert.False(viewModel.ShouldVisibleRisk);
    }

    private static AppXPackage CreatePackage(string name, string fullName)
    {
        return new AppXPackage
        {
            Name = name,
            PackageFullName = fullName,
            Publisher = "CN=Test",
            Version = "1.0.0.0",
            InstallLocation = string.Empty,
            Risk = AppRisk.Safe,
        };
    }
}
