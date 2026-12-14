using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Services.System;

namespace optimizerDuck.Test.TestDoubles;

internal static class TestSystemInfo
{
    internal static SystemInfoService Create(
        Func<Task<CpuInfo>>? cpu = null,
        Func<PowerInfo>? power = null,
        Func<Task<MemoryInfo>>? memory = null
    ) =>
        new(
            NullLogger<SystemInfoService>.Instance,
            new SystemInfoService.ScanSources
            {
                Cpu = cpu ?? (() => Task.FromResult(CpuInfo.Unknown)),
                Windows = () => Task.FromResult(WindowsInfo.Unknown),
                Firmware = () => Task.FromResult(FirmwareInfo.Unknown),
                Gpus = () => Task.FromResult<IReadOnlyList<GpuInfo>>([]),
                Memory = memory ?? (() => Task.FromResult(MemoryInfo.Unknown)),
                Storage = () => Task.FromResult(StorageInfo.Unknown),
                Security = () => Task.FromResult(SecurityInfo.Unknown),
                Power = power ?? (() => PowerInfo.Unknown),
            },
            TimeProvider.System
        );
}
