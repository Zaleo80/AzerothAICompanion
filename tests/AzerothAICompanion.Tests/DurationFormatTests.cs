using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class DurationFormatTests
{
    [Theory]
    [InlineData(5, "5m")]
    [InlineData(59, "59m")]
    [InlineData(60, "1h")]
    [InlineData(89, "1h 29m")]
    [InlineData(1174, "19h 34m")]
    [InlineData(1440, "1d")]
    [InlineData(1441, "1d 1m")]
    [InlineData(1500, "1d 1h")]
    [InlineData(3212, "2d 5h 32m")]
    [InlineData(10080, "7d")]
    public void DurationsUseDaysHoursAndMinutesWithoutEmptyUnits(long minutes, string expected)
    {
        Assert.Equal(expected, DurationFormat.FromMinutes(minutes));
        Assert.Equal(expected, DurationFormat.FromSeconds(minutes * 60 + 59));
    }

    [Theory]
    [InlineData(-5, "0s")]
    [InlineData(0, "0s")]
    [InlineData(5, "5s")]
    [InlineData(59, "59s")]
    [InlineData(60, "1m")]
    [InlineData(119, "1m")]
    public void AgesKeepSecondsBelowAMinuteAndNeverRoundIntoTheFuture(long seconds, string expected)
        => Assert.Equal(expected, DurationFormat.FromSeconds(seconds));
}
