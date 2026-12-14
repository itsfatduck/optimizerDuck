using Wpf.Ui.Extensions;

namespace optimizerDuck.Test.UI;

public sealed class DateTimeExtensionsTests
{
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 0, 0, 0)]
    [InlineData(12345678, 1, 1234, 1234567)]
    [InlineData(-1, -1, -1, -1)]
    [InlineData(-11, -1, -1, -2)]
    [InlineData(-10001, -1, -2, -1001)]
    [InlineData(-10000001, -2, -1001, -1000001)]
    public void Timestamps_RoundDownForUtcLocalAndUnspecified(
        long ticks,
        long seconds,
        long milliseconds,
        long microseconds
    )
    {
        var utc = DateTime.UnixEpoch.AddTicks(ticks);
        Check(utc);
        Check(utc.ToLocalTime());
        Check(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified));

        void Check(DateTime timestamp)
        {
            Assert.Equal(seconds, timestamp.GetTimestamp());
            Assert.Equal(milliseconds, timestamp.GetMillisTimestamp());
            Assert.Equal(microseconds, timestamp.GetMicroTimestamp());
        }
    }

    [Fact]
    public void Timestamps_KeepPrecisionAtBothUtcBoundaries()
    {
        var min = DateTimeOffset.MinValue.UtcDateTime;
        var max = DateTimeOffset.MaxValue.UtcDateTime;
        Assert.Equal(-62135596800L, min.GetTimestamp());
        Assert.Equal(-62135596800000L, min.GetMillisTimestamp());
        Assert.Equal(-62135596800000000L, min.GetMicroTimestamp());
        Assert.Equal(253402300799L, max.GetTimestamp());
        Assert.Equal(253402300799999L, max.GetMillisTimestamp());
        Assert.Equal(253402300799999999L, max.GetMicroTimestamp());
    }
}
