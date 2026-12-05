using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ElectricityTracker.Models;

namespace ElectricityTracker.Services;

/// <summary>
/// Works out usage per day for the charts. Readings are taken at irregular times, so the meter is assumed to
/// rise at a steady rate between two readings, and a day's usage is the interpolated meter value at the next
/// midnight minus the value at its own midnight. Only days that readings fully span (a reading at or before
/// the day's start and one at or after its end) get a value; other days have no data rather than a guess.
/// </summary>
public static class UsageChartService
{
    /// <summary>Builds the chart for a range ending with yesterday (today is never complete).</summary>
    public static UsageChart Build(
        IEnumerable<ElectricityReading> readings, UsageRange range, DateOnly today, EnergyTariff tariff)
    {
        var end = today;
        var (start, title) = range switch
        {
            UsageRange.Week => (today.AddDays(-7), "1 week"),
            UsageRange.Month => (today.AddMonths(-1), "1 month"),
            UsageRange.SixMonths => (today.AddMonths(-6), "6 months"),
            UsageRange.Year => (new DateOnly(today.Year, today.Month, 1).AddMonths(-11), "1 year"),
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, null),
        };

        var timeline = new MeterTimeline(readings);
        var daily = new Dictionary<DateOnly, double>();
        for (var day = start; day < end; day = day.AddDays(1))
        {
            if (timeline.UsageOn(day) is { } usage)
            {
                daily[day] = usage;
            }
        }

        var buckets = new List<UsageBucket>();
        foreach (var (bucketStart, bucketEnd) in BucketRanges(range, start, end))
        {
            buckets.Add(MakeBucket(range, bucketStart, bucketEnd, bucketStart == start, daily, tariff));
        }

        var total = daily.Values.Sum();
        return new UsageChart(range, title, start, end, buckets, total, daily.Count,
            (decimal)total * tariff.RatePerKWh);
    }

    /// <summary>
    /// The kWh used on the given day, interpolating between readings, or null when the readings don't span the
    /// whole day.
    /// </summary>
    public static double? UsageOn(IEnumerable<ElectricityReading> readings, DateOnly day) =>
        new MeterTimeline(readings).UsageOn(day);

    private static IEnumerable<(DateOnly Start, DateOnly End)> BucketRanges(
        UsageRange range, DateOnly start, DateOnly end)
    {
        switch (range)
        {
            case UsageRange.Week:
            case UsageRange.Month:
                for (var day = start; day < end; day = day.AddDays(1))
                {
                    yield return (day, day.AddDays(1));
                }

                break;

            case UsageRange.SixMonths:
                // Weeks run Monday to Sunday; the first and last weeks are clipped to the range.
                var monday = start.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                for (var week = monday; week < end; week = week.AddDays(7))
                {
                    yield return (Max(week, start), Min(week.AddDays(7), end));
                }

                break;

            case UsageRange.Year:
                for (var month = start; month < end; month = month.AddMonths(1))
                {
                    yield return (month, Min(month.AddMonths(1), end));
                }

                break;
        }
    }

    private static UsageBucket MakeBucket(
        UsageRange range, DateOnly start, DateOnly end, bool isFirst, Dictionary<DateOnly, double> daily,
        EnergyTariff tariff)
    {
        var covered = 0;
        var total = 0.0;
        for (var day = start; day < end; day = day.AddDays(1))
        {
            if (daily.TryGetValue(day, out var usage))
            {
                covered++;
                total += usage;
            }
        }

        double? perDay = covered == 0 ? null : total / covered;
        var label = range switch
        {
            UsageRange.Week => Format(start, "ddd d"),
            UsageRange.Month => Format(start, isFirst || start.Day == 1 ? "d MMM" : "%d"), // "%d" is the day; a bare "d" is the short date
            UsageRange.SixMonths => Format(start, "d MMM"),
            _ => Format(start, isFirst || start.Month == 1 ? "MMM yy" : "MMM"),
        };

        var name = range switch
        {
            UsageRange.Week or UsageRange.Month => Format(start, "ddd d MMM yyyy"),
            UsageRange.SixMonths => $"Week from {Format(start, "d MMM yyyy")}",
            _ => Format(start, "MMMM yyyy"),
        };

        string detail;
        if (perDay is null)
        {
            detail = "no complete days of readings";
        }
        else if (range is UsageRange.Week or UsageRange.Month)
        {
            detail = $"{FormatKWh(total)} kWh ({ReadingRow.FormatMoney((decimal)total * tariff.RatePerKWh)})";
        }
        else
        {
            var days = covered == 1 ? "1 day" : $"{covered} days";
            detail = $"average {FormatKWh(perDay.Value)} kWh/day over {days}, {FormatKWh(total)} kWh " +
                     $"({ReadingRow.FormatMoney((decimal)total * tariff.RatePerKWh)})";
        }

        return new UsageBucket(start, end, label, perDay, covered, $"{name}: {detail}");
    }

    private static string Format(DateOnly date, string format) => date.ToString(format, CultureInfo.InvariantCulture);

    private static string FormatKWh(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    /// <summary>The meter value at any moment between the first and last readings, by linear interpolation.</summary>
    private sealed class MeterTimeline
    {
        private readonly long[] _ticks;
        private readonly int[] _values;

        public MeterTimeline(IEnumerable<ElectricityReading> readings)
        {
            var sorted = readings
                .Select(r => (Ticks: r.Date.ToDateTime(ElectricityReading.TruncateToMinutes(r.Time)).Ticks, r.Reading))
                .OrderBy(r => r.Ticks)
                .ToArray();
            _ticks = sorted.Select(r => r.Ticks).ToArray();
            _values = sorted.Select(r => r.Reading).ToArray();
        }

        public double? UsageOn(DateOnly day) =>
            ValueAt(day.ToDateTime(TimeOnly.MinValue)) is { } dayStart &&
            ValueAt(day.AddDays(1).ToDateTime(TimeOnly.MinValue)) is { } dayEnd
                ? dayEnd - dayStart
                : null;

        private double? ValueAt(DateTime moment)
        {
            var ticks = moment.Ticks;
            if (_ticks.Length == 0 || ticks < _ticks[0] || ticks > _ticks[^1])
            {
                return null;
            }

            var index = Array.BinarySearch(_ticks, ticks);
            if (index >= 0)
            {
                return _values[index];
            }

            // ~index is the first reading after the moment; the one before it is earlier, so both exist.
            var after = ~index;
            var before = after - 1;
            var fraction = (double)(ticks - _ticks[before]) / (_ticks[after] - _ticks[before]);
            return _values[before] + (_values[after] - _values[before]) * fraction;
        }
    }
}
