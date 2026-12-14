// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

namespace Wpf.Ui.Extensions;

/// <summary>
/// A collection of several extensions to the <see cref="DateTime"/> class.
/// </summary>
/// <remarks>
/// Local values are converted to UTC. Values without a time zone retain their clock
/// reading as UTC. Fractional units are rounded down, including before the Unix epoch.
/// </remarks>
public static class DateTimeExtensions
{
    /// <summary>Returns the Unix timestamp in seconds.</summary>
    public static long GetTimestamp(this DateTime dateTime) => AsUtc(dateTime).ToUnixTimeSeconds();

    /// <summary>Returns the Unix timestamp in milliseconds.</summary>
    public static long GetMillisTimestamp(this DateTime dateTime) => AsUtc(dateTime).ToUnixTimeMilliseconds();

    /// <summary>Returns the Unix timestamp in microseconds.</summary>
    public static long GetMicroTimestamp(this DateTime dateTime)
    {
        // Divide the nonnegative tick counts before subtracting to round pre-epoch fractions down.
        long microseconds = AsUtc(dateTime).UtcTicks / TimeSpan.TicksPerMicrosecond;
        return microseconds - (DateTimeOffset.UnixEpoch.UtcTicks / TimeSpan.TicksPerMicrosecond);
    }

    private static DateTimeOffset AsUtc(DateTime dateTime) =>
        dateTime.Kind == DateTimeKind.Local
            ? new DateTimeOffset(dateTime.ToUniversalTime())
            : new DateTimeOffset(dateTime, TimeSpan.Zero);
}
