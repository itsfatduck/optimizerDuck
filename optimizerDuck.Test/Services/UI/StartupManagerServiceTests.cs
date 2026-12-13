using System.Buffers.Binary;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Services.UI;

namespace optimizerDuck.Test.Services.UI;

public class StartupManagerServiceTests
{
    [Fact]
    public async Task ToggleStartupApp_UnsupportedLocation_ReturnsFailure()
    {
        var service = new StartupManagerService(NullLogger<StartupManagerService>.Instance);
        var app = new StartupApp
        {
            Name = "Test App",
            Location = StartupAppLocation.RegistryHKCURun,
            PathOrKey = "NoBackslashHere",
        };

        var call = new OpCall { Logger = NullLogger.Instance };
        var result = await service.ToggleStartupApp(call, app, true);

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.False(Assert.Single(call.Changes.Changes).Ok);
    }

    [Theory]
    [InlineData(StartupAppLocation.RegistryHKCURun, true, "Run")]
    [InlineData(StartupAppLocation.RegistryHKLMRun, false, "Run")]
    [InlineData(StartupAppLocation.RegistryHKCURunOnce, true, "RunOnce")]
    [InlineData(StartupAppLocation.RegistryHKLMRunOnce, false, "RunOnce")]
    [InlineData(StartupAppLocation.RegistryHKLMRun32, false, "Run32")]
    [InlineData(StartupAppLocation.RegistryHKLMRunOnce32, false, "RunOnce32")]
    [InlineData(StartupAppLocation.UserStartupFolder, true, "StartupFolder")]
    [InlineData(StartupAppLocation.CommonStartupFolder, false, "StartupFolder")]
    public void AppStateTarget_RetainsHiveAndApprovalSubkey(
        StartupAppLocation location,
        bool userHive,
        string subkey
    )
    {
        var hive = userHive ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE";
        var app = new StartupApp
        {
            Name = "Fixture",
            Location = location,
            PathOrKey = $@"{hive}\Software\Microsoft\Windows\CurrentVersion\Run",
            OriginalValueNameOrFileName = "Entry",
        };
        var target = StartupManagerService.GetAppStateTarget(app);
        Assert.Equal(
            new RegistryItem(
                $@"{hive}\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\{subkey}",
                "Entry",
                null,
                RegistryValueKind.Binary
            ),
            target
        );
    }

    [Theory]
    [InlineData(0x02, true)]
    [InlineData(0x06, true)]
    [InlineData(0x03, false)]
    [InlineData(0x07, false)]
    public void ApprovedState_EquivalentFlagKeepsOriginalBytes_ChangeWritesOnce(
        int flag,
        bool enabled
    )
    {
        var path = $@"Software\TestOptimizerDuckStartup_{Guid.NewGuid():N}";
        using var key = Registry.CurrentUser.CreateSubKey(path);
        try
        {
            var data = new byte[12];
            data[0] = (byte)flag;
            data[4] = 0x12;
            key.SetValue("Entry", data, RegistryValueKind.Binary);
            var target = new RegistryItem($@"HKCU\{path}", "Entry", null, RegistryValueKind.Binary);

            var skip = new OpCall { Logger = NullLogger.Instance };
            Assert.True(
                StartupManagerService.SetAppState(skip, target, "Fixture", enabled, true).Ok
            );
            Assert.Equal(ChangeKind.Skip, Assert.Single(skip.Changes.Changes).Kind);
            Assert.Equal(data, Assert.IsType<byte[]>(key.GetValue("Entry")));

            var write = new OpCall { Logger = NullLogger.Instance };
            Assert.True(
                StartupManagerService.SetAppState(write, target, "Fixture", !enabled, true).Ok
            );
            Assert.True(write.Changes.HasConfirmedMutation);
            var updated = Assert.IsType<byte[]>(key.GetValue("Entry"));
            Assert.Equal(12, updated.Length);
            Assert.Equal(enabled ? 0x03 : 0x02, updated[0]);
            Assert.True(BinaryPrimitives.ReadInt64LittleEndian(updated.AsSpan(4)) > 0);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApprovedState_MissingFlagUsesTheLocationDefault(bool defaultEnabled)
    {
        var path = $@"Software\TestOptimizerDuckStartup_{Guid.NewGuid():N}";
        using var key = Registry.CurrentUser.CreateSubKey(path);
        try
        {
            var target = new RegistryItem($@"HKCU\{path}", "Entry", null, RegistryValueKind.Binary);
            var call = new OpCall { Logger = NullLogger.Instance };
            Assert.True(
                StartupManagerService
                    .SetAppState(call, target, "Fixture", defaultEnabled, defaultEnabled)
                    .Ok
            );
            Assert.Equal(ChangeKind.Skip, Assert.Single(call.Changes.Changes).Kind);
            Assert.Null(key.GetValue("Entry"));

            key.SetValue("Entry", "unrecognized", RegistryValueKind.String);
            var invalid = new OpCall { Logger = NullLogger.Instance };
            Assert.False(
                StartupManagerService
                    .SetAppState(invalid, target, "Fixture", defaultEnabled, defaultEnabled)
                    .Ok
            );
            Assert.False(invalid.Changes.HasConfirmedMutation);
            Assert.Equal("unrecognized", key.GetValue("Entry"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path);
        }
    }

    [Fact]
    public async Task ToggleStartupTask_MissingTask_ReturnsFailure()
    {
        // A toggle for a task that does not exist must report failure, never log success.
        var service = new StartupManagerService(NullLogger<StartupManagerService>.Instance);
        var call = new OpCall { Changes = new ChangeSet(), Logger = NullLogger.Instance };
        var task = new StartupTask
        {
            TaskName = $"optimizerDuck_Test_Missing_{Guid.NewGuid():N}",
            TaskPath = "\\",
        };

        var result = await service.ToggleStartupTask(call, task, true);

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);

        // The provider recorded what it found, and the service decided this list cannot act on it.
        Assert.Equal(ChangeKind.NotApplicable, Assert.Single(call.Changes.Changes).Kind);
    }

    /// <summary>
    ///     A package family name is the first and last segment of a package full name; the scanner
    ///     builds the state key Windows reports from it.
    /// </summary>
    [Theory]
    [InlineData(
        "Microsoft.WindowsTerminal_1.24.11911.0_x64__8wekyb3d8bbwe",
        "Microsoft.WindowsTerminal_8wekyb3d8bbwe"
    )]
    [InlineData(
        "1527c705-839a-4832-9118-54d4Bd6a0c89_10.0.19640.1000_neutral_neutral_cw5n1h2txyewy",
        "1527c705-839a-4832-9118-54d4Bd6a0c89_cw5n1h2txyewy"
    )]
    [InlineData("Name_1.0.0.0_x64__", null)]
    [InlineData("_1.0.0.0_x64__8wekyb3d8bbwe", null)]
    [InlineData("NoUnderscore", null)]
    [InlineData("", null)]
    public void PackageFamilyName_ReadsTheFirstAndLastSegment(string fullName, string? expected)
    {
        Assert.Equal(expected, StartupManagerService.PackageFamilyName(fullName));
    }

    /// <summary>
    ///     A manifest leaves its name as a resource when the package is localized, and this process
    ///     cannot resolve those, so the scanner falls through instead of showing the raw value.
    /// </summary>
    [Theory]
    [InlineData("Windows Terminal", "Windows Terminal")]
    [InlineData("  XBOX  ", "XBOX")]
    [InlineData("ms-resource:AppStoreName", null)]
    [InlineData("MS-RESOURCE:AppStoreName", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ReadDisplayName_KeepsTextAndRejectsAnUnresolvedResource(
        string? value,
        string? expected
    )
    {
        Assert.Equal(expected, StartupManagerService.ReadDisplayName(value));
    }
}
