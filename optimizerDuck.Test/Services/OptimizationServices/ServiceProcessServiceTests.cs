using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Infrastructure;

namespace optimizerDuck.Test.Services.OptimizationServices;

public class ServiceProcessServiceTests
{
    private static OpCall NewCall() =>
        new() { Changes = new ChangeSet(), Logger = NullLogger.Instance };

    [Theory]
    [InlineData(true, 5, "ChangeServiceConfig2")]
    [InlineData(false, 5, "ChangeServiceConfig")]
    public void BuildWriteErrorDetail_NamesTheCallThatFailed(
        bool startTypeWritten,
        int nativeError,
        string expectedCall
    )
    {
        // A refusal after the start type was written must not read like "nothing ran".
        var detail = ServiceProcessService.BuildWriteErrorDetail(startTypeWritten, nativeError);

        Assert.Contains(expectedCall, detail);
        Assert.Contains(nativeError.ToString(), detail);
    }

    [Fact]
    public void BuildWriteErrorDetail_WithAThrowAfterTheWrite_NamesTheThrow()
    {
        // The interop threw after the start type was written, so the throw text is the
        // only honest reason to report.
        var detail = ServiceProcessService.BuildWriteErrorDetail(true, 5, "LoadLibrary failed");

        Assert.Contains("LoadLibrary failed", detail);
        Assert.Contains("after the start type was written", detail);
    }

    [Fact]
    public async Task GetStartupTypeAsync_ExistingAutoService_ReturnsAutomatic()
    {
        var (result, notFound) = await ServiceProcessService.GetStartupTypeAsync("Audiosrv");

        Assert.False(notFound);
        Assert.NotNull(result);
        Assert.Equal(ServiceStartupType.Automatic, result);
    }

    [Fact]
    public async Task GetStartupTypeAsync_ExistingDemandService_ReturnsManual()
    {
        var (result, notFound) = await ServiceProcessService.GetStartupTypeAsync("msiserver");

        Assert.False(notFound);
        Assert.NotNull(result);
        Assert.Equal(ServiceStartupType.Manual, result);
    }

    [Fact]
    public async Task GetStartupTypeAsync_NonexistentService_ReturnsNotFound()
    {
        var (_, notFound) = await ServiceProcessService.GetStartupTypeAsync(NewServiceName());

        Assert.True(notFound);
    }

    // Contract fixture: the expected value comes from
    // HKLM\SYSTEM\CurrentControlSet\Services, where Windows stores Start (2 auto, 3 manual,
    // 4 disabled) and the DelayedAutoStart flag. Driver entries are included: the Service
    // Control Manager reports their start type without the TYPE/START_TYPE ambiguity of
    // sc.exe output. Boot (0) and system (1) starts fall outside the app's
    // ServiceStartupType domain, and the registry is not authoritative for them.

    private const int PerTypeSampleLimit = 8;

    /// <summary>
    ///     Registry truth for one services entry: the startup type implied by Start plus the
    ///     DelayedAutoStart flag, and whether this is a Win32 service (Type 0x10 | 0x20 | 0x30)
    ///     rather than a driver (Type 1 kernel, 2 file system, 4 recognizer, 8 adapter).
    /// </summary>
    private static (
        bool Found,
        ServiceStartupType? Expected,
        bool IsWin32Service
    ) ReadRegistryTruth(RegistryKey services, string name)
    {
        using var key = services.OpenSubKey(name);
        if (
            key?.GetValue("ImagePath") is null
            || key.GetValue("Start") is not int start
            || key.GetValue("Type") is not int type
        )
            return (false, null, false);

        var delayed = key.GetValue("DelayedAutoStart") is int flag && flag == 1;
        ServiceStartupType? expected = start switch
        {
            2 => delayed ? ServiceStartupType.AutomaticDelayedStart : ServiceStartupType.Automatic,
            3 => ServiceStartupType.Manual,
            4 => ServiceStartupType.Disabled,
            _ => null,
        };

        return (true, expected, (type & 0x10) != 0);
    }

    [Fact]
    public async Task GetStartupTypeAsync_MatchesRegistryGroundTruth_SampledAcrossTypes()
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        Assert.NotNull(services);

        // Nullable value types cannot be Dictionary keys, so buckets are a list of pairs.
        var buckets = new List<(ServiceStartupType? Expected, List<string> Names)>
        {
            (ServiceStartupType.Automatic, []),
            (ServiceStartupType.AutomaticDelayedStart, []),
            (ServiceStartupType.Manual, []),
            (ServiceStartupType.Disabled, []),
        };

        foreach (var name in services!.GetSubKeyNames())
        {
            var (found, expected, _) = ReadRegistryTruth(services, name);
            if (!found || expected is null)
                continue;

            var bucket = buckets.First(b => b.Expected == expected).Names;
            if (bucket.Count < PerTypeSampleLimit)
                bucket.Add(name);
        }

        var checkedNames = 0;
        foreach (var (expected, names) in buckets)
        {
            foreach (var name in names)
            {
                var (actual, notFound) = await ServiceProcessService.GetStartupTypeAsync(name);

                Assert.False(
                    notFound,
                    $"'{name}' has an ImagePath in the registry but was reported as not found"
                );
                Assert.Equal(expected, actual);
                checkedNames++;
            }
        }

        Assert.True(checkedNames > 0, "no service could be sampled from the registry");
        Assert.True(
            buckets.Count(b => b.Expected is not null && b.Names.Count > 0) >= 2,
            $"expected at least two startup types on this machine, sampled {checkedNames} services"
        );
    }

    private static string NewServiceName() => $"odTestSvc-{Guid.NewGuid():N}";

    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
            System.Security.Principal.WindowsBuiltInRole.Administrator
        );
    }

    private static async Task<string> CreateTestServiceAsync()
    {
        DisposableWindows.Require();
        if (!IsElevated())
            Assert.Skip("Service creation requires an elevated test host.");

        var name = NewServiceName();
        var (exitCode, _) = await RunScAsync(
            $"create {name} binPath= \"{Environment.SystemDirectory}\\svchost.exe -k test\" start= demand"
        );
        Assert.Equal(0, exitCode);
        return name;
    }

    private static async Task<(int ExitCode, string Stdout)> RunScAsync(string arguments)
    {
        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }
        );
        Assert.NotNull(process);

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill();
            }
            catch { }
            Assert.Fail($"sc.exe timed out after 30s: {arguments}");
        }

        var stdout = await stdoutTask;
        await stderrTask;
        return (process.ExitCode, stdout);
    }

    private static async Task DeleteTestServiceAsync(string name)
    {
        var (exitCode, _) = await RunScAsync($"delete {name}");
        Assert.Equal(0, exitCode);

        // SCM can keep a service marked for deletion until other handles close.
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (!ServiceProcessService.GetStartupType(name).NotFound)
        {
            Assert.True(wait.Elapsed < TimeSpan.FromSeconds(5), $"SCM did not remove {name}.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private static async Task StripChangeConfigFromAdminsAsync(string serviceName)
    {
        var (readCode, output) = await RunScAsync($"sdshow {serviceName}");
        Assert.Equal(0, readCode);
        var sddl = System
            .Text.RegularExpressions.Regex.Match(
                output,
                @"D:\(.+\)",
                System.Text.RegularExpressions.RegexOptions.Compiled
            )
            .Value;
        Assert.StartsWith("D:", sddl);

        // Remove DC (SERVICE_CHANGE_CONFIG) from the BA (BUILTIN\Administrators) ACE.
        var patched = System.Text.RegularExpressions.Regex.Replace(
            sddl,
            @"\(A;;[A-Z]*DC[A-Z]*;;;BA\)",
            m => m.Value.Replace("DC", string.Empty),
            System.Text.RegularExpressions.RegexOptions.Compiled
        );
        Assert.NotEqual(sddl, patched);

        var (writeCode, _) = await RunScAsync($"sdset {serviceName} {patched}");
        Assert.Equal(0, writeCode);

        var (verifyCode, current) = await RunScAsync($"sdshow {serviceName}");
        Assert.Equal(0, verifyCode);
        Assert.Contains(patched, current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_AlreadyConfigured_SkipsChange_ReturnsAlreadyConfigured()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            var (startType, _) = await ServiceProcessService.GetStartupTypeAsync(serviceName);
            Assert.NotNull(startType);

            var call = NewCall();
            var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                call,
                new ServiceItem(serviceName, startType.Value)
            );

            Assert.True(result.Ok, result.Error);
            var change = Assert.Single(call.Changes.Changes);
            Assert.Equal(ChangeKind.Skip, change.Kind);
            Assert.Null(change.Revert);
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_Success_ChangesType_ReturnsSuccess()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                NewCall(),
                new ServiceItem(serviceName, ServiceStartupType.Disabled)
            );

            Assert.True(result.Ok, result.Error);
            var (startType, _) = await ServiceProcessService.GetStartupTypeAsync(serviceName);
            Assert.Equal(ServiceStartupType.Disabled, startType);
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_NonexistentService_ReturnsNotFound()
    {
        var serviceName = NewServiceName();
        Assert.True(ServiceProcessService.GetStartupType(serviceName).NotFound);
        var call = NewCall();
        var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
            call,
            new ServiceItem(serviceName, ServiceStartupType.Manual)
        );

        Assert.True(result.Ok, result.Error);
        var change = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.NotApplicable, change.Kind);
        Assert.Null(change.Revert);
        var detail = Assert.IsType<ServiceStartupDetail>(change.Detail);
        Assert.Equal(serviceName, detail.ServiceName);
        Assert.Equal(ServiceProcessService.ServiceReasonNotFound, detail.Reason);
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_AllFourTypes_RoundTripThroughRead()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            // Automatic runs first because the scratch service is created without the
            // delayed flag, so the order does not depend on how a later write treats it.
            var previousType = ServiceStartupType.Manual;

            foreach (
                var target in new[]
                {
                    ServiceStartupType.Automatic,
                    ServiceStartupType.Manual,
                    ServiceStartupType.Disabled,
                    ServiceStartupType.AutomaticDelayedStart,
                }
            )
            {
                var call = NewCall();
                var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                    call,
                    new ServiceItem(serviceName, target)
                );
                Assert.True(result.Ok, $"{target}: {result.Error}");

                // The recorded step must carry the type Windows reported before the write, or a
                // revert cannot restore it. The scratch service starts as demand (Manual).
                var revert = Assert.IsType<ServiceRevertStep>(
                    Assert.Single(call.Changes.Changes).Revert
                );
                Assert.Equal(serviceName, revert.ServiceName);
                Assert.Equal(previousType, revert.OriginalStartupType);
                previousType = target;

                var (readBack, notFound) = await ServiceProcessService.GetStartupTypeAsync(
                    serviceName
                );
                Assert.False(notFound, $"{target}: service reported as not found after the write");
                Assert.Equal(target, readBack);
            }
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_ProtectedServiceDacl_ReturnsAccessDenied()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            await StripChangeConfigFromAdminsAsync(serviceName);

            var call = NewCall();
            var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                call,
                new ServiceItem(serviceName, ServiceStartupType.Disabled)
            );

            // Windows protects this service, so the call is refused, not failed: it reports
            // success for the batch and records no revert step.
            Assert.True(result.Ok, result.Error);
            var change = Assert.Single(call.Changes.Changes);
            Assert.Equal(ChangeKind.Refused, change.Kind);
            Assert.Null(change.Revert);
            Assert.Equal(
                ServiceStartupType.Manual,
                ServiceProcessService.GetStartupType(serviceName).StartupType
            );
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }

    [Fact]
    public void StrictnessRank_OrdersFromLeastToMostRestrictive()
    {
        var auto = ServiceProcessService.StrictnessRank(ServiceStartupType.Automatic);
        var delayed = ServiceProcessService.StrictnessRank(
            ServiceStartupType.AutomaticDelayedStart
        );
        var manual = ServiceProcessService.StrictnessRank(ServiceStartupType.Manual);
        var disabled = ServiceProcessService.StrictnessRank(ServiceStartupType.Disabled);

        Assert.True(auto < delayed);
        Assert.True(delayed < manual);
        Assert.True(manual < disabled);
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_DowngradeOnly_AlreadyStricter_SkipsWithoutChanging()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            var setup = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                NewCall(),
                new ServiceItem(serviceName, ServiceStartupType.Disabled)
            );
            Assert.True(setup.Ok, setup.Error);

            var call = NewCall();
            var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                call,
                new ServiceItem(
                    serviceName,
                    ServiceStartupType.Manual,
                    ServiceChangeMode.DowngradeOnly
                )
            );

            Assert.True(result.Ok, result.Error);
            var change = Assert.Single(call.Changes.Changes);
            Assert.Equal(ChangeKind.Skip, change.Kind);
            Assert.Null(change.Revert);
            var detail = Assert.IsType<ServiceStartupDetail>(change.Detail);
            Assert.Equal(ServiceProcessService.ServiceReasonAlreadyStricter, detail.Reason);

            var (currentType, _) = await ServiceProcessService.GetStartupTypeAsync(serviceName);
            Assert.Equal(ServiceStartupType.Disabled, currentType);
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }

    [Fact]
    public async Task ChangeServiceStartupTypeAsync_DowngradeOnly_LessStrict_DowngradesAndRecordsRevert()
    {
        var serviceName = await CreateTestServiceAsync();
        try
        {
            var setup = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                NewCall(),
                new ServiceItem(serviceName, ServiceStartupType.Automatic)
            );
            Assert.True(setup.Ok, setup.Error);

            var call = NewCall();
            var result = await ServiceProcessService.ChangeServiceStartupTypeAsync(
                call,
                new ServiceItem(
                    serviceName,
                    ServiceStartupType.Manual,
                    ServiceChangeMode.DowngradeOnly
                )
            );

            Assert.True(result.Ok, result.Error);
            var change = Assert.Single(call.Changes.Changes);
            Assert.Equal(ChangeKind.Change, change.Kind);
            var revert = Assert.IsType<ServiceRevertStep>(change.Revert);
            Assert.Equal(ServiceStartupType.Automatic, revert.OriginalStartupType);

            var (currentType, _) = await ServiceProcessService.GetStartupTypeAsync(serviceName);
            Assert.Equal(ServiceStartupType.Manual, currentType);
        }
        finally
        {
            await DeleteTestServiceAsync(serviceName);
        }
    }
}
