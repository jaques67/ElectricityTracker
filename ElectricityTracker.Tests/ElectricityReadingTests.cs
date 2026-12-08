using System.Globalization;
using ElectricityTracker.Models;

namespace ElectricityTracker.Tests;

public sealed class ElectricityReadingTests
{
    private static readonly DateTime Date = new(2026, 10, 25);
    private static readonly TimeSpan Time = new(7, 30, 45);

    [Fact]
    public void TryCreate_ValidInput_TruncatesTimeAndNormalisesNotes()
    {
        Assert.True(ElectricityReading.TryCreate(Date, Time, 100m, " dryer ", out var reading, out var error));

        Assert.Null(error);
        Assert.Equal(new ElectricityReading(new DateOnly(2026, 10, 25), new TimeOnly(7, 30), 100, "dryer"), reading);
    }

    [Theory]
    [InlineData(null, "Please enter a reading.")]
    [InlineData("-1", "The reading cannot be negative.")]
    [InlineData("100.5", "The reading must be a whole number.")]
    [InlineData("2147483648", "The reading is too large.")]
    public void TryCreate_InvalidReading_ReturnsError(string? text, string expected)
    {
        decimal? value = text is null ? null : decimal.Parse(text, CultureInfo.InvariantCulture);

        Assert.False(ElectricityReading.TryCreate(Date, Time, value, null, out var reading, out var error));

        Assert.Null(reading);
        Assert.Equal(expected, error);
    }

    [Fact]
    public void TryCreate_MissingDateOrTime_ReturnsError()
    {
        Assert.False(ElectricityReading.TryCreate(null, Time, 100m, null, out _, out var dateError));
        Assert.False(ElectricityReading.TryCreate(Date, null, 100m, null, out _, out var timeError));

        Assert.Equal("Please choose a date.", dateError);
        Assert.Equal("Please choose a time.", timeError);
    }
}
