using System.Management;
using System.Runtime.Versioning;

namespace optimizerDuck.Services.System.Primitives;

/// <summary>Reads and writes USB root-hub power management through the in-process WMI client.</summary>
[SupportedOSPlatform("windows")]
public static class UsbPowerService
{
    private const string NamespacePath = @"root\wmi";
    private const string RootHubMarker = @"USB\ROOT";

    // A partial select omits __PATH. Get() and Put() require locatable instances.
    internal const string DeviceQuery = "SELECT * FROM MSPower_DeviceEnable";

    /// <summary>A device's WMI instance name and observed power-management setting.</summary>
    public sealed record UsbPowerState(string InstanceName, bool Enable);

    /// <summary>The original setting accompanies a device only when its write needs compensation.</summary>
    public sealed record HubWrite(string InstanceName, bool? Previous, bool Failed);

    internal interface IHub
    {
        string InstanceName { get; }
        bool? ReadEnabled();
        void WriteEnabled(bool enabled);
    }

    private sealed class WmiHub(ManagementObject device) : IHub
    {
        public string InstanceName { get; } =
            device["InstanceName"] is string name && !string.IsNullOrWhiteSpace(name)
                ? name
                : throw new ManagementException("Missing MSPower_DeviceEnable instance name");

        public bool? ReadEnabled()
        {
            device.Get();
            return device["Enable"] as bool?;
        }

        public void WriteEnabled(bool enabled)
        {
            device["Enable"] = enabled;
            device.Put();
        }
    }

    /// <summary>Returns null when WMI cannot establish the state of every enumerated root hub.</summary>
    public static IReadOnlyList<UsbPowerState>? Capture() => Query(Capture);

    internal static IReadOnlyList<UsbPowerState>? Capture(IReadOnlyList<IHub> hubs)
    {
        var states = new List<UsbPowerState>(hubs.Count);
        foreach (var hub in hubs)
        {
            if (ReadEnabled(hub) is not bool enabled)
                return null;

            states.Add(new UsbPowerState(hub.InstanceName, enabled));
        }
        return states;
    }

    /// <summary>Disables power saving, optionally retrying a single device from an earlier pass.</summary>
    public static IReadOnlyList<HubWrite>? Disable(string? instanceName = null) =>
        Query(hubs => Disable(hubs, instanceName));

    internal static IReadOnlyList<HubWrite> Disable(IReadOnlyList<IHub> hubs, string? instanceName)
    {
        if (instanceName is null)
            return hubs.Select(hub => Write(hub, false)).ToList();

        var hub = hubs.FirstOrDefault(h =>
            StringComparer.OrdinalIgnoreCase.Equals(h.InstanceName, instanceName)
        );
        return [hub is null ? new HubWrite(instanceName, null, true) : Write(hub, false)];
    }

    /// <summary>Restores every recorded device. A missing device remains failed until it reconnects.</summary>
    public static IReadOnlyList<HubWrite>? Restore(IReadOnlyList<UsbPowerState> captured) =>
        Query(hubs => Restore(hubs, captured));

    internal static IReadOnlyList<HubWrite> Restore(
        IReadOnlyList<IHub> hubs,
        IReadOnlyList<UsbPowerState> captured
    )
    {
        var byName = hubs.ToDictionary(h => h.InstanceName, StringComparer.OrdinalIgnoreCase);
        return captured
            .Select(state =>
                byName.TryGetValue(state.InstanceName, out var hub)
                    ? Write(hub, state.Enable)
                    : new HubWrite(state.InstanceName, null, true)
            )
            .ToList();
    }

    private static T? Query<T>(Func<IReadOnlyList<IHub>, T> operation) =>
        WmiHelper.Query(
            DeviceQuery,
            devices =>
            {
                var hubs = devices
                    .Select(device => new WmiHub(device))
                    .Where(hub =>
                        hub.InstanceName.StartsWith(
                            RootHubMarker,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .ToList();
                return operation(hubs);
            },
            NamespacePath
        );

    private static bool? ReadEnabled(IHub hub)
    {
        try
        {
            return hub.ReadEnabled();
        }
        catch
        {
            return null;
        }
    }

    private static HubWrite Write(IHub hub, bool target)
    {
        var original = ReadEnabled(hub);
        if (original is null || original == target)
            return new HubWrite(hub.InstanceName, null, original is null);

        try
        {
            hub.WriteEnabled(target);
        }
        catch
        {
            // The provider can throw after committing. Read the device back in either case.
        }

        var observed = ReadEnabled(hub);
        // A disconnect can hide the result of Put. Retain the known original for reconnect
        // unless readback proves the device is still in its original state.
        return new HubWrite(
            hub.InstanceName,
            observed == original ? null : original,
            observed != target
        );
    }
}
