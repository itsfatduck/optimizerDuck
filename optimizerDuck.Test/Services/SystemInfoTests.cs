using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Common.Converters;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.UI.ViewModels.Pages;

namespace optimizerDuck.Test.Services;

public class SystemInfoTests
{
    [Theory]
    [InlineData(22000, true)]
    [InlineData(22631, true)]
    [InlineData(26100, true)]
    [InlineData(19045, false)]
    public void WindowsInfo_IsWindows11_MatchesBuild(int build, bool expected)
    {
        Assert.Equal(expected, new WindowsInfo { BuildNumber = build }.IsWindows11);
    }

    [Theory]
    [InlineData(10240, true)]
    [InlineData(19045, true)]
    [InlineData(22000, false)]
    public void WindowsInfo_IsWindows10_MatchesBuild(int build, bool expected)
    {
        Assert.Equal(expected, new WindowsInfo { BuildNumber = build }.IsWindows10);
    }

    [Fact]
    public void WindowsInfo_NullBuild_IsNeither11Nor10()
    {
        var info = new WindowsInfo();
        Assert.False(info.IsWindows11);
        Assert.False(info.IsWindows10);
    }

    [Fact]
    public void LiveEditionId_MatchesRegistryUnchanged()
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"
        );
        var raw = key?.GetValue("EditionID")?.ToString();
        var expected = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

        // The SKU must survive to the UI verbatim: no family mapping, no guessing.
        Assert.Equal(expected, WindowsProvider.Get().EditionId);
    }

    [Theory]
    [InlineData("Professional", WindowsEdition.Pro)]
    [InlineData("Core", WindowsEdition.Home)]
    [InlineData("CoreSingleLanguage", WindowsEdition.Home)]
    [InlineData("Education", WindowsEdition.Education)]
    [InlineData("Enterprise", WindowsEdition.Enterprise)]
    [InlineData("ServerDatacenter", WindowsEdition.Server)]
    [InlineData(null, WindowsEdition.Unknown)]
    [InlineData("", WindowsEdition.Unknown)]
    [InlineData("Quantum", WindowsEdition.Unknown)]
    public void MapEdition_MapsRegistryId_ToFriendlyEdition(
        string? editionId,
        WindowsEdition expected
    )
    {
        Assert.Equal(expected, WindowsProvider.MapEdition(editionId));
    }

    [Theory]
    [InlineData("CoreCountrySpecific", WindowsEdition.Home, "CoreCountrySpecific (Home)")]
    [InlineData("Quantum", WindowsEdition.Unknown, "Quantum")]
    [InlineData("Education", WindowsEdition.Education, "Education")]
    public void FormatEditionDisplay_FormatsRawAndFriendly(
        string? raw,
        WindowsEdition edition,
        string expected
    )
    {
        Assert.Equal(expected, DashboardViewModel.FormatEditionDisplay(raw, edition));
    }

    [Fact]
    public void FormatEditionDisplay_MissingRawAndEdition_FallsBackToLocUnknown()
    {
        Assert.Equal(
            Loc.Instance["Common.Unknown"],
            DashboardViewModel.FormatEditionDisplay(null, WindowsEdition.Unknown)
        );
    }

    [Fact]
    public void PowerPlanService_UnknownScheme_ReadsNullName()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        // Random GUID: no friendly name exists, must be null (never guessed).
        Assert.Null(service.GetSchemeName(Guid.NewGuid()));
        Assert.False(service.SchemeExists(Guid.NewGuid()));
        Assert.Null(service.GetScheme(Guid.NewGuid()));
    }

    [Fact]
    public void PowerPlanService_BadDelete_FailsClosed()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        // Deleting a nonexistent scheme must report failure, never throw.
        var result = service.DeleteScheme(Guid.NewGuid(), NullLogger.Instance);
        Assert.False(result.Ok);
    }

    [Theory]
    [InlineData(0x12, MemoryType.Ddr)]
    [InlineData(0x13, MemoryType.Ddr2)]
    [InlineData(0x14, MemoryType.Ddr2)]
    [InlineData(0x18, MemoryType.Ddr3)]
    [InlineData(0x1A, MemoryType.Ddr4)]
    [InlineData(0x22, MemoryType.Ddr5)]
    [InlineData(0x1B, MemoryType.Lpddr)]
    [InlineData(0x1C, MemoryType.Lpddr)]
    [InlineData(0x1D, MemoryType.Lpddr)]
    [InlineData(0x1E, MemoryType.Lpddr)]
    [InlineData(0x23, MemoryType.Lpddr)]
    [InlineData(0x20, MemoryType.Hbm)]
    [InlineData(0x21, MemoryType.Hbm)]
    [InlineData(0x0F, MemoryType.Sdram)]
    [InlineData(0x10, MemoryType.Sdram)]
    [InlineData(0x11, MemoryType.Sdram)]
    [InlineData(0, MemoryType.Unknown)]
    [InlineData(0x02, MemoryType.Unknown)]
    [InlineData(null, MemoryType.Unknown)]
    [InlineData(0x1F, MemoryType.Other)]
    [InlineData(0x99, MemoryType.Other)]
    public void MapMemoryType_MapsSmbiosCodes(int? code, MemoryType expected)
    {
        Assert.Equal(expected, MemoryProvider.MapMemoryType(code));
    }

    [Theory]
    [InlineData(0L, "0.0")]
    [InlineData(1073741824L, "1.0")]
    [InlineData(17179869184L, "16.0")]
    public void BytesToGB_FormatsGigabytes(long bytes, string expected)
    {
        var converter = new BytesToGBConverter();
        Assert.Equal(
            expected,
            converter.Convert(bytes, typeof(string), null, CultureInfo.InvariantCulture)
        );
    }

    [Fact]
    public void BytesToGB_Null_MapsUnknown()
    {
        var converter = new BytesToGBConverter();
        Assert.Equal(
            Loc.Instance["Common.Unknown"],
            converter.Convert(null, typeof(string), null, CultureInfo.InvariantCulture)
        );
    }

    [Fact]
    public void Memory_MissingSampleRetainsInstalledCapacityWithoutClaimingFullUsage()
    {
        const long capacity = 16L << 30;
        MemoryModuleInfo[] modules = [new() { CapacityBytes = capacity, SpeedMTps = 3200 }];

        var missing = MemoryProvider.FromSample(null, modules);
        Assert.Equal(capacity, missing.TotalBytes);
        Assert.Equal(3200, missing.SpeedMTps);
        Assert.False(missing.HasUsage);
        Assert.Equal(0L, missing.AvailableBytes);
        Assert.Equal(0L, missing.UsedBytes);
        Assert.Equal(0d, missing.UsedPercent);

        var full = MemoryProvider.FromSample(
            new NativeMemory.MEMORYSTATUSEX { ullTotalPhys = capacity },
            modules
        );
        Assert.True(full.HasUsage);
        Assert.Equal(0L, full.AvailableBytes);
        Assert.Equal(capacity, full.UsedBytes);
        Assert.Equal(100d, full.UsedPercent);

        var invalid = MemoryProvider.FromSample(
            new NativeMemory.MEMORYSTATUSEX
            {
                ullTotalPhys = capacity,
                ullAvailPhys = capacity + 1,
            },
            modules
        );
        Assert.False(invalid.HasUsage);
        Assert.Equal(0d, invalid.UsedPercent);
    }

    [Fact]
    public void LiveMemory_TotalsPositive()
    {
        var mem = MemoryProvider.Get();
        Assert.True(mem.TotalBytes > 0);
    }

    [Fact]
    public void LiveStorage_VolumesHaveSizes()
    {
        var storage = DiskProvider.GetFull();
        Assert.NotEmpty(storage.Volumes);
        Assert.All(storage.Volumes, v => Assert.True(v.TotalBytes > 0));
    }

    [Fact]
    public void ProcessorCounts_RequireEverySocketForEachHardwareTotal()
    {
        Assert.Equal(8, CpuProvider.SumProcessorCounts([8]));
        Assert.Equal(16, CpuProvider.SumProcessorCounts([8, 8]));
        Assert.Equal(32, CpuProvider.SumProcessorCounts([16, 16]));
        Assert.Equal(0, CpuProvider.SumProcessorCounts([8, null]));
        Assert.Equal(0, CpuProvider.SumProcessorCounts([0, 8]));
        Assert.Equal(0, CpuProvider.SumProcessorCounts([]));

        Assert.Equal(
            Loc.Instance["Common.Unknown"],
            DashboardViewModel.FormatCpuCounts(CpuInfo.Unknown)
        );
        Assert.Equal(
            Loc.Instance["Dashboard.SystemInfo.Cpu.Threads", 32],
            DashboardViewModel.FormatCpuCounts(new CpuInfo { ThreadCount = 32 })
        );
    }

    [Theory]
    [InlineData("GenuineIntel", CpuVendor.Intel)]
    [InlineData("AuthenticAMD", CpuVendor.Amd)]
    [InlineData(null, CpuVendor.Unknown)]
    [InlineData("", CpuVendor.Unknown)]
    [InlineData("QuantumCorp", CpuVendor.Unknown)]
    public void DetectCpuVendor_MatchesManufacturer(string? manufacturer, CpuVendor expected)
    {
        Assert.Equal(expected, CpuProvider.DetectVendor(manufacturer));
    }

    [Theory]
    [InlineData(0x10DE, GpuVendor.Nvidia)]
    [InlineData(0x1002, GpuVendor.Amd)]
    [InlineData(0x8086, GpuVendor.Intel)]
    [InlineData(0x1234, GpuVendor.Unknown)]
    public void DetectGpuVendorById_MatchesPciIds(uint vendorId, GpuVendor expected)
    {
        Assert.Equal(expected, GpuProvider.DetectVendorById(vendorId));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4090", GpuVendor.Nvidia)]
    [InlineData("AMD Radeon RX 7900", GpuVendor.Amd)]
    [InlineData("Intel UHD Graphics 770", GpuVendor.Intel)]
    [InlineData("Quantum Render Device", GpuVendor.Unknown)]
    public void DetectGpuVendor_MatchesNames(string name, GpuVendor expected)
    {
        Assert.Equal(expected, GpuProvider.DetectVendor(name, null));
    }

    [Theory]
    [InlineData("32.0.15.8195", "581.95")]
    [InlineData("32.0.15.7270", "572.70")]
    [InlineData("27.21.14.5671", "456.71")]
    [InlineData("23.21.13.8813", "388.13")]
    [InlineData("9.18.13.5362", "353.62")]
    [InlineData("32.0.15", null)]
    [InlineData("1.2.3.4", null)]
    [InlineData("32.0.15.819x", null)]
    [InlineData("not a version", null)]
    public void MapNvidiaDriverVersion_UsesLastFiveDigits(string raw, string? expected)
    {
        Assert.Equal(expected, GpuProvider.MapNvidiaDriverVersion(raw));
    }

    [Theory]
    [InlineData(GpuVendor.Nvidia, "32.0.15.8195", "581.95")]
    // Intel's Windows version is already its public driver name.
    [InlineData(GpuVendor.Intel, "31.0.101.5333", null)]
    [InlineData(GpuVendor.Unknown, "1.0", null)]
    [InlineData(GpuVendor.Nvidia, null, null)]
    public void BrandDriverVersion_OnlyRewritesKnownBrands(
        GpuVendor vendor,
        string? raw,
        string? expected
    )
    {
        Assert.Equal(expected, GpuProvider.BrandDriverVersion(vendor, raw));
    }

    [Theory]
    [InlineData("NVIDIA GeForce GTX 1650", "NVIDIA GeForce GTX 1650 with Max-Q Design", true)]
    [InlineData("NVIDIA GeForce GTX 1650 with Max-Q Design", "NVIDIA GeForce GTX 1650", true)]
    [InlineData("Intel(R) UHD Graphics", "Intel(R) UHD Graphics 620", true)]
    [InlineData("AMD Radeon RX 6600M", "Intel(R) UHD Graphics", false)]
    [InlineData("AMD Radeon RX 6600M", null, false)]
    [InlineData("AMD Radeon RX 6600M", "", false)]
    public void NamesMatch_HandlesVendorSuffixes(string dxgiName, string? wmiName, bool expected)
    {
        Assert.Equal(expected, GpuProvider.NamesMatch(dxgiName, wmiName));
    }

    [Fact]
    public void DriverDisplay_FallsBackToWindowsVersion()
    {
        Assert.Equal("32.0.15.8195", new GpuInfo { DriverVersion = "32.0.15.8195" }.DriverDisplay);
        Assert.Equal(
            "581.95",
            new GpuInfo
            {
                DriverVersion = "32.0.15.8195",
                DriverDisplayVersion = "581.95",
            }.DriverDisplay
        );
    }

    [Fact]
    public void GetPrimary_Empty_ReturnsNull()
    {
        Assert.Null(GpuProvider.GetPrimary([]));
    }

    [Fact]
    public void GetPrimary_PrefersMostVramThenVendor()
    {
        var intel = new GpuInfo
        {
            Name = "Intel UHD",
            Vendor = GpuVendor.Intel,
            VramMB = 128,
        };
        var amd = new GpuInfo
        {
            Name = "AMD Radeon",
            Vendor = GpuVendor.Amd,
            VramMB = 8192,
        };
        var nvidia = new GpuInfo
        {
            Name = "NVIDIA RTX",
            Vendor = GpuVendor.Nvidia,
            VramMB = 8192,
        };

        // Most VRAM wins regardless of order.
        Assert.Same(amd, GpuProvider.GetPrimary([intel, amd]));
        // VRAM tie breaks toward Nvidia.
        Assert.Same(nvidia, GpuProvider.GetPrimary([amd, nvidia]));
    }

    [Fact]
    public void PrimaryGpu_RanksDedicatedVideoMemoryAndLabelsSharedCapacitySeparately()
    {
        static GpuInfo Adapter(GpuVendor vendor, nuint dedicated, nuint shared)
        {
            var memory = GpuProvider.AdapterMemory(dedicated << 30, shared << 30);
            return new GpuInfo
            {
                Vendor = vendor,
                VramMB = memory.Dedicated,
                SharedMemoryMB = memory.Shared,
            };
        }

        var integrated = Adapter(GpuVendor.Intel, 0, 16);
        var discrete = Adapter(GpuVendor.Amd, 8, 16);
        Assert.Null(integrated.VramMB);
        Assert.Equal(16384, integrated.SharedMemoryMB);
        Assert.Equal(8192, discrete.VramMB);
        Assert.Same(discrete, GpuProvider.GetPrimary([integrated, discrete]));
        Assert.Same(integrated, GpuProvider.GetPrimary([integrated]));
        Assert.Equal(
            Loc.Instance[
                "Dashboard.SystemInfo.Gpu.SharedMemory",
                16d.ToString("F1", Loc.CurrentCulture)
            ],
            DashboardViewModel.FormatGpuMemory(integrated)
        );
        Assert.Equal(
            Loc.Instance["Dashboard.SystemInfo.Gpu.Memory", 8d.ToString("F1", Loc.CurrentCulture)],
            DashboardViewModel.FormatGpuMemory(discrete)
        );

        var unknown = Adapter(GpuVendor.Nvidia, 0, 0);
        Assert.Same(unknown, GpuProvider.GetPrimary([GpuInfo.Unknown, unknown]));
        Assert.Equal(Loc.Instance["Common.Unknown"], DashboardViewModel.FormatGpuMemory(unknown));
    }

    [Fact]
    public void Storage_OnlyReusesResolvedDisksForTheSameVolume()
    {
        var disk = new DiskProvider.Disk("Fixture SSD", StorageMediaType.Ssd);
        var disks = new Dictionary<int, DiskProvider.Disk> { [5] = disk };
        var partitions = new Dictionary<string, int?> { ["C:"] = 5, ["X:"] = null };
        Assert.Same(
            disk,
            DiskProvider.ResolveDisk("C:", disks, partitions, _ =>
                throw new InvalidOperationException()
            )
        );
        Assert.Null(DiskProvider.ResolveDisk("Q:", disks, partitions, _ => null));
        Assert.Null(DiskProvider.ResolveDisk("X:", disks, partitions, _ => 5));
        var resolved = Assert.IsType<DiskProvider.Disk>(
            DiskProvider.ResolveDisk("R:", disks, partitions, _ => 5)
        );

        var removable = new StorageVolume
        {
            DriveLetter = "R:",
            VolumeId = "one",
            IsRemovable = true,
        };
        var first = new StorageInfo
        {
            Volumes = [removable with { Model = resolved.Model, MediaType = resolved.MediaType }],
        };
        var tick = Assert.Single(
            DiskProvider.ReuseTopology([removable with { FreeBytes = 123 }], first).Volumes
        );
        Assert.Equal(disk.Model, tick.Model);
        Assert.Equal(disk.MediaType, tick.MediaType);
        Assert.Equal(123L, tick.FreeBytes);
        Assert.True(tick.IsRemovable);

        var swapped = removable with { VolumeId = "two" };
        Assert.Equal(swapped, Assert.Single(DiskProvider.ReuseTopology([swapped], first).Volumes));
        var unreadable = removable with { VolumeId = null };
        Assert.Equal(
            unreadable,
            Assert.Single(DiskProvider.ReuseTopology([unreadable], first).Volumes)
        );
        var refreshed = new StorageInfo { Volumes = [swapped with { Model = "Replacement" }] };
        Assert.Equal(
            "Replacement",
            Assert.Single(DiskProvider.ReuseTopology([swapped], refreshed).Volumes).Model
        );
    }

    [Theory]
    [InlineData("Samsung SSD 980 PRO NVMe", StorageMediaType.Nvme)]
    [InlineData("WD Blue 3D NAND SSD", StorageMediaType.Ssd)]
    [InlineData("Crucial MX500 solid state disk", StorageMediaType.Ssd)]
    [InlineData("WD Red Plus HDD", StorageMediaType.Hdd)]
    [InlineData("Seagate BarraCuda", StorageMediaType.Unknown)]
    [InlineData("SATA SSD", StorageMediaType.Ssd)]
    public void InferFromModel_DoesNotGuess(string model, StorageMediaType expected)
    {
        Assert.Equal(expected, DiskProvider.InferFromModel(model));
    }

    [Theory]
    [InlineData("Fixed hard disk media", "NVMe", StorageMediaType.Nvme)]
    [InlineData("Fixed hard disk media", "IDE", StorageMediaType.Unknown)]
    [InlineData(null, null, StorageMediaType.Unknown)]
    public void MapDriveMedia_TrustsNvmeSsdKeywordsOnly(
        string? mediaType,
        string? interfaceType,
        StorageMediaType expected
    )
    {
        Assert.Equal(expected, DiskProvider.MapDriveMedia(mediaType, interfaceType));
    }

    [Fact]
    public void MaxSpeed_PicksHighestReported()
    {
        var modules = new List<MemoryModuleInfo>
        {
            new() { CapacityGB = 8, SpeedMTps = 3200 },
            new() { CapacityGB = 8 },
            new() { CapacityGB = 8, SpeedMTps = 3600 },
        };
        Assert.Equal(3600, MemoryProvider.MaxSpeed(modules));
        Assert.Null(MemoryProvider.MaxSpeed(new List<MemoryModuleInfo>()));
    }

    [Fact]
    public void DominantType_PicksMajorityIgnoresUnknown()
    {
        var modules = new List<MemoryModuleInfo>
        {
            new() { CapacityGB = 8, Type = MemoryType.Ddr4 },
            new() { CapacityGB = 8 },
            new() { CapacityGB = 8, Type = MemoryType.Ddr4 },
            new() { CapacityGB = 8, Type = MemoryType.Ddr5 },
        };
        Assert.Equal(MemoryType.Ddr4, MemoryProvider.DominantType(modules));
        Assert.Equal(MemoryType.Unknown, MemoryProvider.DominantType(new List<MemoryModuleInfo>()));
    }

    [Theory]
    [InlineData(new ushort[] { 9 }, DeviceKind.Laptop)]
    [InlineData(new ushort[] { 3 }, DeviceKind.Desktop)]
    [InlineData(new ushort[] { 99 }, DeviceKind.Unknown)]
    public void MapChassisType_MapsKnownTypes(ushort[] types, DeviceKind expected)
    {
        Assert.Equal(expected, WindowsProvider.MapChassisType(types));
    }

    [Theory]
    [InlineData(0, FirmwareMode.Uefi, VbsState.Disabled)]
    [InlineData(1, FirmwareMode.Uefi, VbsState.Enabled)]
    [InlineData(2, FirmwareMode.Uefi, VbsState.Enabled)]
    [InlineData(9, FirmwareMode.Uefi, VbsState.Unknown)]
    [InlineData(0, FirmwareMode.Legacy, VbsState.Unavailable)]
    [InlineData(2, FirmwareMode.Legacy, VbsState.Unavailable)]
    [InlineData(0, FirmwareMode.Unknown, VbsState.Disabled)]
    public void MapVbsStatus_MapsDeviceGuardStatus(int status, FirmwareMode mode, VbsState expected)
    {
        Assert.Equal(expected, SecurityProvider.MapVbsStatus(status, mode));
    }

    [Fact]
    public void MapMemoryIntegrity_RunningContainsHvciId()
    {
        Assert.Equal(VbsState.Enabled, SecurityProvider.MapMemoryIntegrity(new List<int> { 0, 2 }));
        Assert.Equal(VbsState.Disabled, SecurityProvider.MapMemoryIntegrity(new List<int> { 0 }));
        Assert.Equal(VbsState.Disabled, SecurityProvider.MapMemoryIntegrity(new List<int>()));
        Assert.Equal(
            VbsState.Disabled,
            SecurityProvider.MapMemoryIntegrity(new List<int> { 1, 3 })
        );
    }

    [Fact]
    public void ToServiceIds_HandlesWmiArrayShapes()
    {
        Assert.Equal(new List<int> { 0 }, SecurityProvider.ToServiceIds(new ushort[] { 0 }));
        Assert.Equal(new List<int> { 1, 2 }, SecurityProvider.ToServiceIds(new uint[] { 1, 2 }));
        Assert.Null(SecurityProvider.ToServiceIds(null));
        Assert.Equal(new List<int> { 2 }, SecurityProvider.ToServiceIds(2));
    }

    [Fact]
    public void MemoryIntegrity_MissingOrMalformedRuntimeDataLeavesConditionUnknown()
    {
        object?[] unreadable =
        [
            null,
            "2",
            true,
            new object?[] { 1, null },
            new object[] { 1, "bad" },
            new[] { -1 },
            new[] { uint.MaxValue },
        ];
        foreach (var value in unreadable)
        {
            var state = SecurityProvider.MapMemoryIntegrity(SecurityProvider.ToServiceIds(value));
            Assert.Equal(VbsState.Unknown, state);
            var snapshot = SystemInfo.Unknown with
            {
                IsUnknown = false,
                Security = new SecurityInfo
                {
                    MemoryIntegrity = state,
                    VirtualizationBasedSecurity = VbsState.Enabled,
                },
            };
            Assert.Equal(
                ConditionState.Error,
                new MemoryIntegritySupportedCondition().Evaluate(snapshot).State
            );
        }

        Assert.Equal(
            VbsState.Disabled,
            SecurityProvider.MapMemoryIntegrity(
                SecurityProvider.ToServiceIds(Array.Empty<ushort>())
            )
        );
        Assert.Equal(
            VbsState.Enabled,
            SecurityProvider.MapMemoryIntegrity(SecurityProvider.ToServiceIds(new uint[] { 1, 2 }))
        );
    }

    [Fact]
    public void SystemInfo_Unknown_IsMarked()
    {
        Assert.True(SystemInfo.Unknown.IsUnknown);
        var customized = SystemInfo.Unknown with { IsUnknown = false };
        Assert.False(customized.IsUnknown);
    }

    [Fact]
    public async Task RefreshAsync_CancelledToken_Throws()
    {
        var service = new SystemInfoService(NullLogger<SystemInfoService>.Instance);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RefreshAsync(cts.Token)
        );
    }

    [Fact]
    public async Task RefreshAsync_NotifiesAllHandlers_DespiteThrowingOne()
    {
        var service = new SystemInfoService(NullLogger<SystemInfoService>.Instance);
        var calls = 0;
        service.SnapshotRefreshed += (_, _) => calls++;
        service.SnapshotRefreshed += (_, _) => throw new InvalidOperationException("boom");
        service.SnapshotRefreshed += (_, _) => calls++;

        await service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
    }
}
