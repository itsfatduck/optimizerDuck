using System.IO;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Customize.Models;

/// <summary>
///     Represents a single registry key-value pair that can be toggled on or off.
///     <see cref="OnValues" /> and <see cref="OffValues" /> support multiple values
///     (e.g. <see langword="null" /> means "key absent").
/// </summary>
public class RegistryToggle
{
    /// <summary>Gets the full registry key path (e.g., <c>HKCU\Software\MyApp</c>).</summary>
    public required string Path { get; init; }

    /// <summary>Gets the name of the registry value.</summary>
    public required string Name { get; init; }

    /// <summary>
    ///     Gets the list of values that represent the "on" state.
    ///     <see langword="null" /> in the list means "key absent = on".
    ///     Default is <c>[1]</c>.
    /// </summary>
    public IReadOnlyList<object?> OnValues { get; init; } = [1];

    /// <summary>
    ///     Gets the list of values that represent the "off" state.
    ///     <see langword="null" /> in the list means "key absent = off".
    ///     Default is <c>[0]</c>.
    /// </summary>
    public IReadOnlyList<object?> OffValues { get; init; } = [0];

    /// <summary>
    ///     Gets the value that decides the state when the value is absent from the registry.
    ///     Windows stores only what differs from its own default, so an absent value is the
    ///     default, not "off". Default is <c>0</c>.
    /// </summary>
    public object? DefaultValue { get; init; } = 0;

    /// <summary>
    ///     Gets whether this toggle is optional (not required for state detection).
    ///     Default is <see langword="false" />.
    /// </summary>
    public bool IsOptional { get; init; } = false;

    /// <summary>Gets the value kind. Default is <see cref="RegistryValueKind.DWord" />.</summary>
    public RegistryValueKind ValueKind { get; init; } = RegistryValueKind.DWord;

    /// <summary>
    ///     Reads the registry and returns whether the toggle is currently on. The result is
    ///     <see langword="true" /> when the value matches any entry in <see cref="OnValues" />.
    ///     An absent value is classified through <see cref="DefaultValue" />; a
    ///     <see langword="null" /> entry in either list states the absent case itself and wins
    ///     over that default.
    /// </summary>
    public bool GetState()
    {
        var actual = RegistryService.ReadValue(new RegistryItem(Path, Name));
        if (actual.State == RegistryReadState.Error)
            throw new IOException($"Failed to read registry value {Path}\\{Name}.");

        if (actual.State == RegistryReadState.Present)
            return OnValues.Any(target => actual.Matches(target, ValueKind));

        if (OnValues.Contains(null))
            return true;

        if (OffValues.Contains(null))
            return false;

        return OnValues.Any(target => RegistryValues.Equal(DefaultValue, target, ValueKind));
    }

    /// <summary>
    ///     Writes the on/off state to the registry, recording the change into
    ///     <paramref name="call" />. The first value in the target list is the
    ///     primary value written; a leading <see langword="null" /> deletes the value.
    /// </summary>
    /// <returns>The provider result; a failed write is returned, not thrown.</returns>
    public OpResult SetState(bool isOn, OpCall call)
    {
        var targetValues = isOn ? OnValues : OffValues;

        if (targetValues is { Count: > 0 } && targetValues[0] is { } firstValue)
            return RegistryService.Write(call, new RegistryItem(Path, Name, firstValue, ValueKind));

        return RegistryService.DeleteValue(call, new RegistryItem(Path, Name));
    }
}
