using System.Globalization;
using Microsoft.Win32;

namespace optimizerDuck.Domain.Optimizations.Models.Services;

/// <summary>
///     Compares registry values using the semantics of their <see cref="RegistryValueKind" />.
/// </summary>
public static class RegistryValues
{
    /// <summary>Compares a raw value to the data that a write of the specified kind would store.</summary>
    /// <param name="actual">The raw registry value.</param>
    /// <param name="expected">The target data.</param>
    /// <param name="kind">The registry value kind.</param>
    /// <returns><see langword="true" /> if the values match; otherwise, <see langword="false" />.</returns>
    public static bool Equal(object? actual, object? expected, RegistryValueKind kind)
    {
        if (expected is null)
            return actual is null;

        try
        {
            return kind switch
            {
                RegistryValueKind.DWord when actual is int dword => dword
                    == Convert.ToInt32(expected, CultureInfo.InvariantCulture),
                RegistryValueKind.QWord when actual is long qword => qword
                    == Convert.ToInt64(expected, CultureInfo.InvariantCulture),
                RegistryValueKind.String
                or RegistryValueKind.ExpandString when actual is string text => string.Equals(
                    text,
                    expected.ToString(),
                    StringComparison.Ordinal
                ),
                RegistryValueKind.MultiString when actual is string[] a && expected is string[] e =>
                    a.AsSpan().SequenceEqual(e),
                RegistryValueKind.Binary
                or RegistryValueKind.None when actual is byte[] a && expected is byte[] e =>
                    a.AsSpan().SequenceEqual(e),
                _ => false,
            };
        }
        catch (Exception ex)
            when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return false;
        }
    }
}
