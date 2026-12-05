using System.Globalization;
using ElectricityTracker.Models;
using ElectricityTracker.Services;

namespace ElectricityTracker.Tests;

public sealed class UsageChartServiceTests
{
    private static readonly EnergyTariff HalfDollarRate = new(0.5m, 10);
    private static readonly DateOnly Today = D("2026-12-05"); // a Saturday

    private static DateOnly D(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static ElectricityReading R(string date, string time, int reading) =>
        new(D(date), TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture), reading);

    /// <summary>One reading at midnight on every day from first to last, using perDay kWh each day.</summary>
    private static List<ElectricityReading> MidnightReadings(string first, string last, int perDay = 10)
    {
        var readings = new List<ElectricityReading>();
        var value = 1000;
        for (var day = D(first); day <= D(last); day = day.AddDays(1))
        {
            readings.Add(new ElectricityReading(day, TimeOnly.MinValue, value));
            value += perDay;
        }

        return readings;
    }

    // ---- UsageOn: interpolating a day's usage ----

    [Fact]
    public void UsageOn_ReadingsAtBothMidnights_IsTheDifference()
    {
        var readings = new[] { R("2026-12-01", "00:00", 100), R("2026-12-02", "00:00", 112) };

        Assert.Equal(12, UsageChartService.UsageOn(readings, D("2026-12-01")));
    }

    [Fact]
    public void UsageOn_SpreadsUsageEvenlyBetweenReadings()
    {
        // 48 kWh over 48 hours, so the whole day in between used 24 kWh.
        var readings = new[] { R("2026-12-01", "12:00", 100), R("2026-12-03", "12:00", 148) };

        Assert.Equal(24, UsageChartService.UsageOn(readings, D("2026-12-02"))!.Value, 6);
    }

    [Fact]
    public void UsageOn_UsesTheRateOfEachIntervalSeparately()
    {
        // 60 kWh in the first 6 hours, then 42 kWh over the next 42 hours (1 kWh/hour).
        var readings = new[]
        {
            R("2026-12-01", "00:00", 0), R("2026-12-01", "06:00", 60), R("2026-12-03", "00:00", 102),
        };

        Assert.Equal(78, UsageChartService.UsageOn(readings, D("2026-12-01"))!.Value, 6);
        Assert.Equal(24, UsageChartService.UsageOn(readings, D("2026-12-02"))!.Value, 6);
    }

    [Fact]
    public void UsageOn_InputOrderDoesNotMatter()
    {
        var readings = new[] { R("2026-12-03", "12:00", 148), R("2026-12-01", "12:00", 100) };

        Assert.Equal(24, UsageChartService.UsageOn(readings, D("2026-12-02"))!.Value, 6);
    }

    [Theory]
    [InlineData("2026-12-01")] // starts before the first reading
    [InlineData("2026-12-03")] // ends after the last reading
    [InlineData("2026-11-20")] // well before
    [InlineData("2026-12-20")] // well after
    public void UsageOn_DayNotFullyCovered_IsNull(string day)
    {
        var readings = new[] { R("2026-12-01", "12:00", 100), R("2026-12-03", "12:00", 148) };

        Assert.Null(UsageChartService.UsageOn(readings, D(day)));
    }

    [Fact]
    public void UsageOn_NoOrOneReading_IsNull()
    {
        Assert.Null(UsageChartService.UsageOn([], D("2026-12-01")));
        Assert.Null(UsageChartService.UsageOn([R("2026-12-01", "00:00", 100)], D("2026-12-01")));
    }

    [Fact]
    public void UsageOn_NegativeUsage_IsKept()
    {
        var readings = new[] { R("2026-12-01", "00:00", 500), R("2026-12-02", "00:00", 480) };

        Assert.Equal(-20, UsageChartService.UsageOn(readings, D("2026-12-01")));
    }

    // ---- Build: ranges and buckets ----

    [Fact]
    public void Build_Week_HasSevenDailyBucketsEndingYesterday()
    {
        var chart = UsageChartService.Build(MidnightReadings("2026-11-20", "2026-12-05"), UsageRange.Week, Today,
            HalfDollarRate);

        Assert.Equal(D("2026-11-28"), chart.Start);
        Assert.Equal(Today, chart.End);
        Assert.Equal(7, chart.Buckets.Count);
        Assert.Equal(D("2026-11-28"), chart.Buckets[0].Start);
        Assert.Equal(D("2026-12-04"), chart.Buckets[^1].Start);
        Assert.All(chart.Buckets, b => Assert.Equal(b.Start.AddDays(1), b.End));
        Assert.Equal(["Sat 28", "Sun 29", "Mon 30", "Tue 1", "Wed 2", "Thu 3", "Fri 4"],
            chart.Buckets.Select(b => b.Label));
        Assert.All(chart.Buckets, b => Assert.Equal(10, b.UsagePerDay));
    }

    [Fact]
    public void Build_Week_TotalsAndCostCoverOnlyCompleteDays()
    {
        // Readings stop at midnight on Dec 2, so only Nov 28 to Dec 1 are complete.
        var chart = UsageChartService.Build(MidnightReadings("2026-11-20", "2026-12-02"), UsageRange.Week, Today,
            HalfDollarRate);

        Assert.Equal(4, chart.CoveredDays);
        Assert.Equal(40, chart.TotalUsage, 6);
        Assert.Equal(20m, chart.Cost);
        Assert.Equal(10, chart.AveragePerDay!.Value, 6);
        Assert.Equal([10, 10, 10, 10, null, null, null], chart.Buckets.Select(b => b.UsagePerDay));
    }

    [Fact]
    public void Build_Month_HasDailyBucketsForTheLastMonth()
    {
        var chart = UsageChartService.Build([], UsageRange.Month, Today, HalfDollarRate);

        Assert.Equal(D("2026-11-05"), chart.Start);
        Assert.Equal(30, chart.Buckets.Count);
        Assert.Equal("5 Nov", chart.Buckets[0].Label);
        Assert.Equal("6", chart.Buckets[1].Label);
        Assert.Equal("1 Dec", chart.Buckets.Single(b => b.Start == D("2026-12-01")).Label);
    }

    [Fact]
    public void Build_SixMonths_HasMondayToSundayWeeksClippedToTheRange()
    {
        var chart = UsageChartService.Build([], UsageRange.SixMonths, Today, HalfDollarRate);

        Assert.Equal(D("2026-06-05"), chart.Start);
        Assert.Equal(27, chart.Buckets.Count);
        // The first week is clipped to start on Friday Jun 5; the rest start on Mondays.
        Assert.Equal((D("2026-06-05"), D("2026-06-08")), (chart.Buckets[0].Start, chart.Buckets[0].End));
        Assert.All(chart.Buckets.Skip(1), b => Assert.Equal(DayOfWeek.Monday, b.Start.DayOfWeek));
        // The last week is clipped to end today (Saturday), so it covers Monday to Friday.
        Assert.Equal((D("2026-11-30"), Today), (chart.Buckets[^1].Start, chart.Buckets[^1].End));
        Assert.Equal("8 Jun", chart.Buckets[1].Label);
    }

    [Fact]
    public void Build_Year_HasTwelveCalendarMonths()
    {
        var chart = UsageChartService.Build([], UsageRange.Year, Today, HalfDollarRate);

        Assert.Equal(D("2026-01-01"), chart.Start);
        Assert.Equal(12, chart.Buckets.Count);
        Assert.Equal(["Jan 26", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"],
            chart.Buckets.Select(b => b.Label));
        Assert.Equal((D("2026-12-01"), Today), (chart.Buckets[^1].Start, chart.Buckets[^1].End));
    }

    [Fact]
    public void Build_Year_ShowsYearOnFirstMonthAndOnJanuary()
    {
        var chart = UsageChartService.Build([], UsageRange.Year, D("2026-06-15"), HalfDollarRate);

        Assert.Equal("Jul 25", chart.Buckets[0].Label);
        Assert.Equal("Jan 26", chart.Buckets[6].Label);
        Assert.Equal("Jun", chart.Buckets[^1].Label);
    }

    [Theory]
    [InlineData(UsageRange.Week)]
    [InlineData(UsageRange.Month)]
    [InlineData(UsageRange.SixMonths)]
    [InlineData(UsageRange.Year)]
    public void Build_BucketsAreContiguousAndCoverTheWholeRange(UsageRange range)
    {
        var chart = UsageChartService.Build([], range, Today, HalfDollarRate);

        Assert.Equal(chart.Start, chart.Buckets[0].Start);
        Assert.Equal(chart.End, chart.Buckets[^1].End);
        for (var i = 1; i < chart.Buckets.Count; i++)
        {
            Assert.Equal(chart.Buckets[i - 1].End, chart.Buckets[i].Start);
        }
    }

    [Fact]
    public void Build_WeeklyAndMonthlyBuckets_ShowAverageKWhPerCoveredDay()
    {
        // 10 kWh/day, but readings only start at midnight on Nov 3, so November is partly covered.
        var chart = UsageChartService.Build(MidnightReadings("2026-11-03", "2026-12-05"), UsageRange.Year, Today,
            HalfDollarRate);

        var november = chart.Buckets.Single(b => b.Start == D("2026-11-01"));
        Assert.Equal(28, november.CoveredDays);
        Assert.Equal(10, november.UsagePerDay!.Value, 6);
        Assert.Equal("November 2026: average 10.0 kWh/day over 28 days, 280.0 kWh ($140.00)", november.Description);

        var october = chart.Buckets.Single(b => b.Start == D("2026-10-01"));
        Assert.Null(october.UsagePerDay);
        Assert.Equal(0, october.CoveredDays);
        Assert.Equal("October 2026: no complete days of readings", october.Description);
    }

    [Fact]
    public void Build_DailyBucketDescription_ShowsUsageAndCost()
    {
        var chart = UsageChartService.Build(MidnightReadings("2026-11-20", "2026-12-05", perDay: 7), UsageRange.Week,
            Today, HalfDollarRate);

        Assert.Equal("Fri 4 Dec 2026: 7.0 kWh ($3.50)", chart.Buckets[^1].Description);
    }

    [Fact]
    public void Build_WeeklyBucketDescription_NamesTheWeek()
    {
        var chart = UsageChartService.Build(MidnightReadings("2026-11-20", "2026-12-05"), UsageRange.SixMonths, Today,
            HalfDollarRate);

        Assert.Equal("Week from 30 Nov 2026: average 10.0 kWh/day over 5 days, 50.0 kWh ($25.00)",
            chart.Buckets[^1].Description);
    }

    [Fact]
    public void Build_NoReadings_HasNoDataAndSaysSo()
    {
        var chart = UsageChartService.Build([], UsageRange.Week, Today, HalfDollarRate);

        Assert.All(chart.Buckets, b => Assert.Null(b.UsagePerDay));
        Assert.Equal(0, chart.CoveredDays);
        Assert.Equal(0, chart.TotalUsage);
        Assert.Null(chart.AveragePerDay);
        Assert.Equal("28 Nov 2026 to 4 Dec 2026: no complete days of readings yet.", chart.SummaryText);
    }

    [Fact]
    public void Build_SummaryText_ShowsTotalAverageAndCost()
    {
        var chart = UsageChartService.Build(MidnightReadings("2026-11-20", "2026-12-05"), UsageRange.Week, Today,
            HalfDollarRate);

        Assert.Equal("28 Nov 2026 to 4 Dec 2026: 70.0 kWh over 7 complete days, average 10.0 kWh/day, $35.00",
            chart.SummaryText);
    }

    [Fact]
    public void Build_NegativeUsage_IsKeptInBucketsAndTotals()
    {
        var readings = new[] { R("2026-12-03", "00:00", 500), R("2026-12-04", "00:00", 480), R("2026-12-05", "00:00", 490) };

        var chart = UsageChartService.Build(readings, UsageRange.Week, Today, HalfDollarRate);

        Assert.Equal([null, null, null, null, null, -20, 10], chart.Buckets.Select(b => b.UsagePerDay));
        Assert.Equal(-10, chart.TotalUsage, 6);
        Assert.Equal(-5m, chart.Cost);
    }
}
