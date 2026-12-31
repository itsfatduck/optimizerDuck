using System.Buffers.Binary;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.ScheduledTask;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Services.UI;

namespace optimizerDuck.Test.Services.UI;

public class StartupManagerServiceTests
{
    [Fact]
    public void ReadPackageManifest_UsesPackagePathOnlyWhenMissingFromInstallFolder()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var external = folder.CreateSubdirectory("external").FullName;
            File.WriteAllText(Path.Combine(folder.FullName, "AppxManifest.xml"), "<Package/>");
            Assert.Equal(
                "<Package/>",
                StartupManagerService.ReadPackageManifest(external, "example", name =>
                {
                    Assert.Equal("example", name);
                    return folder.FullName;
                })
            );
            Assert.Equal(
                "<Package/>",
                StartupManagerService.ReadPackageManifest(folder.FullName, "example", _ =>
                    throw new InvalidOperationException()
                )
            );
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void ReadPackageManifest_OnlySkipsPackagesWindowsCannotFind()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Null(StartupManagerService.ReadPackageManifest(missing, "removed", _ => null));
        Assert.Throws<DirectoryNotFoundException>(() =>
            StartupManagerService.ReadPackageManifest(missing, "installed", _ => missing)
        );
        Assert.Throws<UnauthorizedAccessException>(() =>
            StartupManagerService.ReadPackageManifest(missing, "denied", _ =>
                throw new UnauthorizedAccessException()
            )
        );
    }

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

    [Theory]
    [InlineData(0x02, true)]
    [InlineData(0x03, false)]
    [InlineData(0x06, true)]
    [InlineData(0x07, false)]
    [InlineData(0x08, null)]
    [InlineData(0x102, null)]
    public void DecodeAppState_ApprovalOnlyUsesRecognizedFlags(int flag, bool? expected)
    {
        var data = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(data, flag);
        var read = new RegistryValueRead(RegistryReadState.Present, RegistryValueKind.Binary, data);
        Assert.Equal(
            expected,
            StartupManagerService.DecodeAppState(read, RegistryValueKind.Binary, true)
        );
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(-1, null)]
    [InlineData(5, null)]
    public void DecodeAppState_PackagedAppOnlyUsesRecognizedStates(int value, bool? expected)
    {
        var read = new RegistryValueRead(RegistryReadState.Present, RegistryValueKind.DWord, value);
        Assert.Equal(
            expected,
            StartupManagerService.DecodeAppState(read, RegistryValueKind.DWord, true)
        );
    }

    [Theory]
    [InlineData(RegistryValueKind.Binary, true)]
    [InlineData(RegistryValueKind.Binary, false)]
    [InlineData(RegistryValueKind.DWord, true)]
    [InlineData(RegistryValueKind.DWord, false)]
    public void DecodeAppState_OnlyMissingValuesUseTheDefault(RegistryValueKind kind, bool fallback)
    {
        bool? Decode(RegistryValueRead read) =>
            StartupManagerService.DecodeAppState(read, kind, fallback);

        Assert.Equal(fallback, Decode(new(RegistryReadState.Missing)));
        Assert.Null(Decode(new(RegistryReadState.Error)));
        Assert.Null(Decode(new(RegistryReadState.Present, RegistryValueKind.String, "2")));
        Assert.Null(
            Decode(new(RegistryReadState.Present, RegistryValueKind.Binary, new byte[] { 2, 0, 0 }))
        );
    }

    [Fact]
    public void WriteIfUnchanged_PolicyArrivesAfterPreflight_PreservesThePolicy()
    {
        var path = $@"Software\TestOptimizerDuckStartup_{Guid.NewGuid():N}";
        using var key = Registry.CurrentUser.CreateSubKey(path);
        try
        {
            var target = new RegistryItem($@"HKCU\{path}", "State", 1, RegistryValueKind.DWord);
            key.SetValue("State", 2, RegistryValueKind.DWord);
            var before = RegistryService.ReadValue(target);
            key.SetValue("State", 4, RegistryValueKind.DWord);

            var call = new OpCall { Logger = NullLogger.Instance };
            var result = RegistryService.WriteIfUnchanged(call, target, before);
            Assert.False(result.Ok);
            Assert.False(call.Changes.HasConfirmedMutation);
            Assert.Equal(4, key.GetValue("State"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path);
        }
    }

    [Fact]
    public void WriteIfUnchanged_KeyRemovedAfterPreflight_DoesNotRecreateIt()
    {
        var path = $@"Software\TestOptimizerDuckStartup_{Guid.NewGuid():N}";
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(path))
                key.SetValue("State", 2, RegistryValueKind.DWord);
            var target = new RegistryItem($@"HKCU\{path}", "State", 1, RegistryValueKind.DWord);
            var before = RegistryService.ReadValue(target);
            Assert.Equal(RegistryReadState.Present, before.State);
            Registry.CurrentUser.DeleteSubKeyTree(path);

            var call = new OpCall { Logger = NullLogger.Instance };
            var result = RegistryService.WriteIfUnchanged(call, target, before);
            Assert.False(result.Ok);
            Assert.False(call.Changes.HasConfirmedMutation);
            Assert.True(RegistryService.TryKeyExists(target, out var exists));
            Assert.False(exists);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void BuildStartupTasks_EmptyScan_DistinguishesFailureFromNoTasks()
    {
        var complete = StartupManagerService.BuildStartupTasks(new ScheduledTaskScan([], true));
        Assert.True(complete.Succeeded);
        Assert.Empty(complete.Items);
        Assert.Throws<InvalidOperationException>(() =>
            StartupManagerService.BuildStartupTasks(new ScheduledTaskScan([], false))
        );
    }

    [Fact]
    public void BuildStartupTasks_PartialScan_KeepsOnlyReadableStartupTasks()
    {
        var startup = new ScheduledTaskModel
        {
            Name = "Startup",
            Path = @"\Tools\",
            FullPath = @"\Tools\Startup",
            HasBootTrigger = true,
            IsEnabled = true,
        };
        var other = new ScheduledTaskModel
        {
            Name = "Other",
            Path = @"\Tools",
            FullPath = @"\Tools\Other",
        };
        var tasks = StartupManagerService.BuildStartupTasks(
            new ScheduledTaskScan([startup, other], false)
        );
        Assert.False(tasks.Succeeded);
        var row = Assert.Single(tasks.Items);
        Assert.Equal(startup.FullPath, StartupManagerService.GetTaskPath(row));
        Assert.True(row.IsEnabled);
        Assert.Throws<InvalidOperationException>(() =>
            StartupManagerService.BuildStartupTasks(new ScheduledTaskScan([other], false))
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToggleStartupTask_PreCanceled_DoesNotEnterTheProviderAsync(bool enable)
    {
        var service = new StartupManagerService(NullLogger<StartupManagerService>.Instance);
        var call = new OpCall
        {
            Logger = NullLogger.Instance,
            CancellationToken = new CancellationToken(canceled: true),
        };
        var task = new StartupTask
        {
            TaskName = $"optimizerDuck_Test_Missing_{Guid.NewGuid():N}",
            TaskPath = "\\",
        };

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ToggleStartupTask(call, task, enable)
        );
        Assert.Equal(call.CancellationToken, error.CancellationToken);
        Assert.Empty(call.Changes.Changes);
    }

    [Fact]
    public async Task ToggleStartupTask_MissingTask_ReturnsFailure()
    {
        var service = new StartupManagerService(NullLogger<StartupManagerService>.Instance);
        var call = new OpCall { Changes = new ChangeSet(), Logger = NullLogger.Instance };
        var task = new StartupTask
        {
            TaskName = $"optimizerDuck_Test_Missing_{Guid.NewGuid():N}",
            TaskPath = "\\",
        };

        var result = await service.ToggleStartupTask(call, task, true);

        Assert.False(result.Ok);
        Assert.Equal(
            Loc.Instance[
                "ScheduledTasks.Error.TaskNotFound",
                StartupManagerService.GetTaskPath(task)
            ],
            result.Error
        );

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
