using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Revert.Steps;

/// <summary>
///     Restores USB <c>MSPower_DeviceEnable</c> states captured before disable.
/// </summary>
public class UsbPowerRevertStep : IRevertStep
{
    /// <summary>
    ///     Represents a single USB device instance and its original
    ///     <c>MSPower_DeviceEnable</c> state.
    /// </summary>
    public sealed class DeviceState
    {
        /// <summary>
        ///     Gets or sets the WMI <c>InstanceName</c> of the USB device.
        /// </summary>
        [JsonRequired]
        public string InstanceName { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets a value that indicates whether the device was originally enabled.
        /// </summary>
        [JsonRequired]
        public bool Enable { get; set; }
    }

    /// <summary>
    ///     Gets or sets the list of USB device states to restore.
    /// </summary>
    public IList<DeviceState> States { get; set; } = [];

    /// <inheritdoc />
    public string Type => "UsbPower";

    /// <inheritdoc />
    public string Description => Loc.Instance["Revert.UsbPower.Description"];

    /// <inheritdoc />
    public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
        Task.FromResult(Execute(logger, UsbPowerService.Restore, context));

    internal bool Execute(
        ILogger logger,
        Func<
            IReadOnlyList<UsbPowerService.UsbPowerState>,
            IReadOnlyList<UsbPowerService.HubWrite>?
        > restore,
        RevertContext? context = null
    )
    {
        if (States.Count == 0)
            return true;

        ValidateStates(States);
        var captured = States
            .Select(static state => new UsbPowerService.UsbPowerState(
                state.InstanceName,
                state.Enable
            ))
            .ToList();

        var result = restore(captured);
        var changed = result?.Count(device => !device.Failed && device.Previous.HasValue) ?? 0;
        if (changed > 0)
            context?.RecordRestore(
                ServiceStrings.UsbPowerName,
                $"Restore USB power saving for {changed} device(s)",
                new UsbPowerDetail { DeviceCount = changed }
            );
        if (result is null || result.Any(device => device.Failed))
        {
            var detail = result is null
                ? string.Empty
                : string.Join(
                    ", ",
                    result.Where(device => device.Failed).Select(device => device.InstanceName)
                );
            logger.LogWarning(
                "[USB][REVERT][FAIL] WMI restore refused or unavailable for {Detail}",
                detail
            );
            throw new StepExecutionException(
                Loc.Instance["Revert.UsbPower.Error.RestoreFailed"],
                detail
            );
        }

        return true;
    }

    /// <inheritdoc />
    public JsonObject ToData()
    {
        var arr = new JsonArray();
        foreach (var state in States)
        {
            arr.Add(
                new JsonObject
                {
                    [nameof(DeviceState.InstanceName)] = state.InstanceName,
                    [nameof(DeviceState.Enable)] = state.Enable,
                }
            );
        }

        return new JsonObject { [nameof(States)] = arr };
    }

    /// <summary>
    ///     Deserializes a <see cref="UsbPowerRevertStep" /> from JSON data.
    /// </summary>
    public static UsbPowerRevertStep FromData(JsonObject data)
    {
        if (data[nameof(States)] is not JsonArray arr)
            throw new JsonException("USB power backup requires a States array.");
        var states = arr.Deserialize(AppJsonContext.Default.ListDeviceState) ?? [];
        ValidateStates(states);
        return new UsbPowerRevertStep { States = states };
    }

    private static void ValidateStates(IList<DeviceState> states)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var state in states)
            if (
                state is null
                || string.IsNullOrWhiteSpace(state.InstanceName)
                || !ids.Add(state.InstanceName)
            )
                throw new JsonException(
                    "USB power backup requires a distinct instance name for every device."
                );
    }
}
