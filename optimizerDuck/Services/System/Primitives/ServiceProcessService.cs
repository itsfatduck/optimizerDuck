using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;

namespace optimizerDuck.Services.System.Primitives;

/// <summary>
///     Windows service startup types read and written through the Service Control Manager, with no
///     child process. Stateless and static: callers pass an <see cref="OpCall" /> that receives the
///     recorded changes.
/// </summary>
public static partial class ServiceProcessService
{
    private const int ErrorServiceDoesNotExist = 1060;

    private const int ErrorAccessDenied = 5;

    /// <summary>
    ///     Retrieves the startup type of a Windows service from the Service Control Manager.
    /// </summary>
    public static (ServiceStartupType? StartupType, bool NotFound) GetStartupType(
        string serviceName,
        ILogger? logger = null
    )
    {
        var query = QueryStartupType(serviceName);

        if (query.Error != 0 && !query.NotFound)
            logger?.LogWarning(
                "[SERVICE][{Name}] reading startup type failed with Win32 error {Error}",
                serviceName,
                query.Error
            );

        return (query.StartupType, query.NotFound);
    }

    /// <summary>
    ///     Retrieves the startup type of a Windows service from the Service Control Manager.
    /// </summary>
    /// <param name="serviceName">The internal service name.</param>
    /// <param name="logger">An optional logger for query warnings.</param>
    /// <returns>
    /// A tuple. <c>StartupType</c> is the type Windows reports (null for boot and system starts,
    /// which have no <see cref="ServiceStartupType"/> value). <c>NotFound</c> is
    /// <see langword="true"/> when the service does not exist
    /// (<c>ERROR_SERVICE_DOES_NOT_EXIST</c>, 1060), <see langword="false"/> for other errors.
    /// </returns>
    public static Task<(ServiceStartupType? StartupType, bool NotFound)> GetStartupTypeAsync(
        string serviceName,
        ILogger? logger = null
    ) => Task.FromResult(GetStartupType(serviceName, logger));

    /// <summary>
    ///     Changes the startup type of one Windows service through the Service Control Manager.
    ///     Records the change into <paramref name="call"/>.
    /// </summary>
    /// <param name="call">
    ///     The explicit call context: change collector, logger and cancellation token.
    /// </param>
    /// <param name="item">The service item with the target startup type.</param>
    /// <returns>The outcome of the change request.</returns>
    public static Task<OpResult> ChangeServiceStartupTypeAsync(OpCall call, ServiceItem item) =>
        Task.FromResult(ChangeServiceStartupType(call, item, QueryStartupType, SetStartupType));

    internal static OpResult ChangeServiceStartupType(
        OpCall call,
        ServiceItem item,
        Func<string, StartupQuery> queryStartupType,
        Func<string, ServiceStartupType, StartTypeWrite> setStartupType
    )
    {
        ArgumentNullException.ThrowIfNull(call);

        Task<OpResult> RetryAsync(OpCall retryCall) =>
            Task.FromResult(
                ChangeServiceStartupType(retryCall, item, queryStartupType, setStartupType)
            );

        var description = ServiceStrings.Format(
            ServiceStrings.ServiceDescriptionChange,
            item.Name,
            item.StartupType
        );
        var sw = Stopwatch.StartNew();

        try
        {
            var query = queryStartupType(item.Name);
            var originalStartupType = query.StartupType;

            if (query.NotFound)
            {
                sw.Stop();
                var skipDescription = ServiceStrings.Format(
                    ServiceStrings.ServiceInfoNotFound,
                    item.Name
                );
                call.Logger.LogInformation("[SERVICE][{Name}] not found, skipping", item.Name);
                call.Changes.AddNotApplicable(
                    ServiceStrings.ServiceName,
                    skipDescription,
                    new ServiceStartupDetail
                    {
                        ServiceName = item.Name,
                        Reason = ServiceReasonNotFound,
                    }
                );
                return MapToOpResult(ServiceChangeResult.NotFound, null, null, null);
            }

            if (originalStartupType == null)
            {
                sw.Stop();
                var queryError = $"Could not query startup type for service '{item.Name}'";
                var queryDetail = query.Error == 0 ? null : $"Win32 error {query.Error}";
                call.Logger.LogInformation(
                    "[SERVICE][{Name}][FAIL][D={Duration}] could not query startup type: {Error}",
                    item.Name,
                    sw.Elapsed.FormatTime(),
                    queryDetail
                );
                call.Changes.Add(
                    ServiceStrings.ServiceName,
                    description,
                    false,
                    null,
                    queryError,
                    queryDetail,
                    RetryAsync,
                    nativeErrorCode: query.Error == 0 ? null : query.Error
                );
                return MapToOpResult(ServiceChangeResult.Failed, null, queryError, queryDetail);
            }

            if (originalStartupType.Value == item.StartupType)
            {
                sw.Stop();
                var alreadyDescription = ServiceStrings.Format(
                    ServiceStrings.ServiceInfoAlreadyConfigured,
                    item.Name,
                    item.StartupType
                );
                call.Logger.LogInformation(
                    "[SERVICE][{Name}] already {StartupType}, skipping",
                    item.Name,
                    item.StartupType
                );
                call.Changes.AddSkip(
                    ServiceStrings.ServiceName,
                    alreadyDescription,
                    new ServiceStartupDetail
                    {
                        ServiceName = item.Name,
                        PreviousStartupType = originalStartupType,
                    }
                );
                return MapToOpResult(ServiceChangeResult.AlreadyConfigured, null, null, null);
            }

            if (
                item.Mode == ServiceChangeMode.DowngradeOnly
                && StrictnessRank(originalStartupType.Value) > StrictnessRank(item.StartupType)
            )
            {
                sw.Stop();
                var stricterDescription = ServiceStrings.Format(
                    ServiceStrings.ServiceInfoAlreadyStricter,
                    item.Name,
                    originalStartupType.Value,
                    item.StartupType
                );
                call.Logger.LogInformation(
                    "[SERVICE][{Name}] already {Current} (stricter than {Target}), skipping",
                    item.Name,
                    originalStartupType.Value,
                    item.StartupType
                );
                call.Changes.AddSkip(
                    ServiceStrings.ServiceName,
                    stricterDescription,
                    new ServiceStartupDetail
                    {
                        ServiceName = item.Name,
                        PreviousStartupType = originalStartupType,
                        Reason = ServiceReasonAlreadyStricter,
                    }
                );
                return MapToOpResult(ServiceChangeResult.AlreadyConfigured, null, null, null);
            }

            var write = setStartupType(item.Name, item.StartupType);
            var nativeError = write.Error;

            var success = nativeError == 0 && write.ExceptionText is null;
            sw.Stop();

            string? errorDetail = null;
            if (!success)
                errorDetail = BuildWriteErrorDetail(
                    write.StartTypeWritten,
                    nativeError,
                    write.ExceptionText
                );

            if (success)
            {
                ServiceRevertStep? revertStep = null;
                if (originalStartupType.Value != item.StartupType)
                    revertStep = new ServiceRevertStep
                    {
                        ServiceName = item.Name,
                        OriginalStartupType = originalStartupType.Value,
                    };

                call.Logger.LogInformation(
                    "[SERVICE][{Name}][OK][D={Duration}] startup -> {StartupType}",
                    item.Name,
                    sw.Elapsed.FormatTime(),
                    item.StartupType
                );

                call.Changes.Add(
                    ServiceStrings.ServiceName,
                    description,
                    true,
                    revertStep,
                    detail: new ServiceStartupDetail
                    {
                        ServiceName = item.Name,
                        PreviousStartupType = originalStartupType,
                        NewStartupType = item.StartupType,
                    }
                );
                return MapToOpResult(ServiceChangeResult.Success, revertStep, null, null);
            }

            if (nativeError == ErrorAccessDenied && !write.StartTypeWritten)
            {
                var accessDeniedError = ServiceStrings.Format(
                    ServiceStrings.ServiceInfoAccessDenied,
                    item.Name
                );
                call.Logger.LogInformation(
                    "[SERVICE][{Name}][SKIP][D={Duration}] access denied, Windows protects this service",
                    item.Name,
                    sw.Elapsed.FormatTime()
                );
                call.Changes.AddRefused(
                    ServiceStrings.ServiceName,
                    accessDeniedError,
                    new ServiceStartupDetail
                    {
                        ServiceName = item.Name,
                        PreviousStartupType = originalStartupType,
                    },
                    nativeError
                );
                return MapToOpResult(
                    ServiceChangeResult.AccessDenied,
                    null,
                    accessDeniedError,
                    errorDetail
                );
            }

            // Windows can refuse the delayed auto start flag after the start type is written, so
            // the recorded step carries the previous type and a revert can put it back.
            ServiceRevertStep? partialRevert = null;
            if (write.StartTypeWritten)
                partialRevert = new ServiceRevertStep
                {
                    ServiceName = item.Name,
                    OriginalStartupType = originalStartupType.Value,
                };

            var error = $"{ServiceStrings.ServiceErrorChangeStartupTypeFailed} '{item.Name}'";
            call.Logger.LogInformation(
                "[SERVICE][{Name}][FAIL][D={Duration}] startup -> {StartupType}",
                item.Name,
                sw.Elapsed.FormatTime(),
                item.StartupType
            );
            call.Changes.Add(
                ServiceStrings.ServiceName,
                description,
                false,
                partialRevert,
                error,
                errorDetail,
                RetryAsync,
                detail: new ServiceStartupDetail
                {
                    ServiceName = item.Name,
                    PreviousStartupType = originalStartupType,
                },
                nativeErrorCode: nativeError == 0 ? null : nativeError,
                mutationConfirmed: write.StartTypeWritten
                    && originalStartupType
                        is ServiceStartupType.Manual
                            or ServiceStartupType.Disabled
            );
            return MapToOpResult(ServiceChangeResult.Failed, partialRevert, error, errorDetail);
        }
        catch (Exception ex)
        {
            var exceptionError = ServiceStrings.Format(
                ServiceStrings.ServiceErrorExceptionOccurred,
                item.Name,
                ex.Message
            );
            var exceptionDetail = ex.ToString();

            call.Logger.LogError(
                ex,
                "[SERVICE][{Name}][FAIL][EXCEPTION] startup -> {StartupType}",
                item.Name,
                item.StartupType
            );
            call.Changes.Add(
                ServiceStrings.ServiceName,
                description,
                false,
                null,
                exceptionError,
                exceptionDetail,
                RetryAsync
            );
            return MapToOpResult(ServiceChangeResult.Failed, null, exceptionError, exceptionDetail);
        }
    }

    /// <summary>Changes the startup type for multiple services, serially.</summary>
    /// <param name="call">The explicit call context; cancellation is honored between items.</param>
    /// <param name="items">The service items to update.</param>
    /// <param name="progress">Optional progress reporter updated per service.</param>
    public static async Task ChangeServiceStartupTypeAsync(
        OpCall call,
        IEnumerable<ServiceItem> items,
        IProgress<ProcessingProgress>? progress = null
    )
    {
        ArgumentNullException.ThrowIfNull(call);

        if (progress is null)
        {
            foreach (var item in items)
            {
                call.CancellationToken.ThrowIfCancellationRequested();
                await ChangeServiceStartupTypeAsync(call, item);
            }
            return;
        }

        var list = items as IReadOnlyList<ServiceItem> ?? [.. items];
        for (var i = 0; i < list.Count; i++)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            var item = list[i];
            progress.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance[
                        "Optimizer.Progress.ChangeServiceStartupType",
                        item.Name,
                        item.StartupType
                    ],
                    Value = i + 1,
                    Total = list.Count,
                }
            );
            await ChangeServiceStartupTypeAsync(call, item);
        }
    }

    internal static int StrictnessRank(ServiceStartupType startupType) =>
        startupType switch
        {
            ServiceStartupType.Automatic => 0,
            ServiceStartupType.AutomaticDelayedStart => 1,
            ServiceStartupType.Manual => 2,
            ServiceStartupType.Disabled => 3,
            _ => 0,
        };

    /// <summary>
    ///     Maps a <see cref="ServiceChangeResult"/> outcome to an <see cref="OpResult"/>.
    ///     Success, NotFound, AlreadyConfigured and AccessDenied are informational outcomes,
    ///     because a refusal by Windows is not a failure; only Failed carries an error naming
    ///     the service.
    /// </summary>
    private static OpResult MapToOpResult(
        ServiceChangeResult outcome,
        IRevertStep? revert,
        string? error,
        string? errorDetail
    )
    {
        return outcome switch
        {
            ServiceChangeResult.Success
            or ServiceChangeResult.NotFound
            or ServiceChangeResult.AlreadyConfigured
            or ServiceChangeResult.AccessDenied => OpResult.Success(revert),
            _ => OpResult.Fail(
                error ?? ServiceStrings.ServiceErrorChangeStartupTypeFailed,
                errorDetail
            ),
        };
    }

    private const int ScManagerConnect = 0x0001;
    private const int ServiceQueryConfig = 0x0001;
    private const int ServiceChangeConfig = 0x0002;

    private const uint ScServiceNoChange = 0xFFFFFFFF;
    private const uint ScServiceAutoStart = 0x00000002;
    private const uint ScServiceDemandStart = 0x00000003;
    private const uint ScServiceDisabled = 0x00000004;

    private const uint ServiceConfigDelayedAutoStartInfo = 3;

    /// <summary>
    ///     Offset of <c>dwStartType</c> in the native <c>QUERY_SERVICE_CONFIG</c> structure.
    /// </summary>
    private const int QueryServiceConfigStartTypeOffset = 4;

    /// <summary>
    ///     Comfortably larger than <c>QUERY_SERVICE_CONFIG</c> plus the variable-length strings
    ///     Windows appends to the same buffer; only the fixed prefix is read.
    /// </summary>
    private const int QueryServiceConfigBufferSize = 8 * 1024;

    internal readonly record struct StartupQuery(
        ServiceStartupType? StartupType,
        int Error = 0,
        bool NotFound = false
    );

    private static StartupQuery QueryStartupType(string serviceName)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
            return new(null, Marshal.GetLastWin32Error());

        try
        {
            var service = OpenService(manager, serviceName, ServiceQueryConfig);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                return new(null, error, NotFound: error == ErrorServiceDoesNotExist);
            }

            try
            {
                var buffer = Marshal.AllocHGlobal(QueryServiceConfigBufferSize);
                try
                {
                    if (!QueryServiceConfig(service, buffer, QueryServiceConfigBufferSize, out _))
                        return new(null, Marshal.GetLastWin32Error());

                    var startType = (uint)
                        Marshal.ReadInt32(buffer, QueryServiceConfigStartTypeOffset);

                    return ResolveStartupType(startType, () => QueryDelayedAutoStart(service));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    internal static StartupQuery ResolveStartupType(
        uint startType,
        Func<(bool? Delayed, int Error)> readDelayed
    )
    {
        if (startType != ScServiceAutoStart)
            return new(
                startType switch
                {
                    ScServiceDemandStart => ServiceStartupType.Manual,
                    ScServiceDisabled => ServiceStartupType.Disabled,
                    _ => null,
                }
            );

        var (delayed, error) = readDelayed();
        if (delayed is null)
            return new(null, error);
        return new(
            delayed.Value ? ServiceStartupType.AutomaticDelayedStart : ServiceStartupType.Automatic
        );
    }

    private static (bool? Delayed, int Error) QueryDelayedAutoStart(IntPtr service)
    {
        if (
            !QueryServiceConfig2(
                service,
                ServiceConfigDelayedAutoStartInfo,
                out var info,
                sizeof(int),
                out _
            )
        )
        {
            return (null, Marshal.GetLastWin32Error());
        }
        return (info.fDelayedAutostart != 0, 0);
    }

    /// <summary>
    ///     Outcome of a start type write: the Win32 error, and whether the start type itself was
    ///     written before a later call was refused.
    /// </summary>
    internal readonly record struct StartTypeWrite(
        int Error,
        bool StartTypeWritten,
        string? ExceptionText = null
    );

    /// <summary>
    ///     Describes which call failed, so a partial write is never mistaken for "nothing ran".
    /// </summary>
    internal static string BuildWriteErrorDetail(
        bool startTypeWritten,
        int nativeError,
        string? exceptionText = null
    ) =>
        exceptionText is not null
            ? $"ChangeServiceConfig2 (delayed auto start) threw after the start type was written: {exceptionText}"
        : startTypeWritten
            ? $"ChangeServiceConfig2 (delayed auto start) failed with Win32 error {nativeError}, after the start type was written"
        : $"ChangeServiceConfig failed with Win32 error {nativeError}";

    /// <summary>
    ///     Writes the start type, then the delayed flag for auto-start targets. Returns the Win32
    ///     error and whether the start type was written before the refusal.
    /// </summary>
    private static StartTypeWrite SetStartupType(string serviceName, ServiceStartupType startupType)
    {
        var desiredStart = startupType switch
        {
            ServiceStartupType.Automatic or ServiceStartupType.AutomaticDelayedStart =>
                ScServiceAutoStart,
            ServiceStartupType.Manual => ScServiceDemandStart,
            ServiceStartupType.Disabled => ScServiceDisabled,
            _ => ScServiceDemandStart,
        };

        var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
            return new StartTypeWrite(Marshal.GetLastWin32Error(), false);

        try
        {
            var service = OpenService(
                manager,
                serviceName,
                ServiceQueryConfig | ServiceChangeConfig
            );
            if (service == IntPtr.Zero)
                return new StartTypeWrite(Marshal.GetLastWin32Error(), false);

            try
            {
                if (
                    !ChangeServiceConfig(
                        service,
                        ScServiceNoChange,
                        desiredStart,
                        ScServiceNoChange,
                        null,
                        null,
                        IntPtr.Zero,
                        null,
                        null,
                        null,
                        null
                    )
                )
                    return new StartTypeWrite(Marshal.GetLastWin32Error(), false);

                // The flag is ignored for non-auto-start services, and leaving a previous "delayed"
                // flag behind would keep reporting the old state, so it is always written for
                // auto-start targets.
                if (desiredStart == ScServiceAutoStart)
                {
                    var info = new SERVICE_DELAYED_AUTO_START_INFO
                    {
                        fDelayedAutostart =
                            startupType == ServiceStartupType.AutomaticDelayedStart ? 1 : 0,
                    };

                    try
                    {
                        if (
                            !ChangeServiceConfig2(
                                service,
                                ServiceConfigDelayedAutoStartInfo,
                                ref info
                            )
                        )
                            // The start type is already written at this point.
                            return new StartTypeWrite(Marshal.GetLastWin32Error(), true);
                    }
                    catch (Exception ex)
                    {
                        // The interop itself threw after the start type was written, which is the
                        // same partial write a refused flag is. The throw text is the only honest
                        // reason, so the caller reports it instead of the error code.
                        return new StartTypeWrite(0, true, ex.Message);
                    }
                }

                return new StartTypeWrite(0, true);
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_DELAYED_AUTO_START_INFO
    {
        public int fDelayedAutostart;
    }

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "OpenSCManagerW",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static partial IntPtr OpenSCManager(
        string? machineName,
        string? databaseName,
        int desiredAccess
    );

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "OpenServiceW",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static partial IntPtr OpenService(
        IntPtr scManager,
        string serviceName,
        int desiredAccess
    );

    [LibraryImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceConfig(
        IntPtr service,
        IntPtr queryServiceConfig,
        int bufferSize,
        out int bytesNeeded
    );

    [LibraryImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceConfig2(
        IntPtr service,
        uint infoLevel,
        out SERVICE_DELAYED_AUTO_START_INFO buffer,
        int bufferSize,
        out int bytesNeeded
    );

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "ChangeServiceConfigW",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16
    )]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName
    );

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2(
        IntPtr service,
        uint infoLevel,
        ref SERVICE_DELAYED_AUTO_START_INFO info
    );

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr serviceHandle);

    internal const string ServiceReasonNotFound = "service.notFound";
    internal const string ServiceReasonAlreadyStricter = "service.alreadyStricter";
}
