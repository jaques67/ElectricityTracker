using System;
using System.Collections.Generic;
using System.Globalization;

namespace ElectricityTracker.Models;

/// <summary>The time spans the usage charts can show. Each ends with yesterday, the last complete day.</summary>
public enum UsageRange
{
    Week,
    Month,
    SixMonths,
    Year,
}

/// <summary>
/// One bar on a usage chart, covering the days from Start up to (not including) End.
/// UsagePerDay is the kWh used on that day for daily bars, and the average kWh per day over the covered days
/// for weekly and monthly bars. It is null when no day in the bar is fully covered by readings.
/// </summary>
public record UsageBucket(
    DateOnly Start, DateOnly End, string Label, double? UsagePerDay, int CoveredDays, string Description);

/// <summary>
/// A usage chart for one range, from Start up to (not including) End. TotalUsage and Cost cover only the days
/// that readings fully span (CoveredDays). Like the usage column, these are derived and never stored.
/// </summary>
public record UsageChart(
    UsageRange Range, string Title, DateOnly Start, DateOnly End, IReadOnlyList<UsageBucket> Buckets,
    double TotalUsage, int CoveredDays, decimal Cost)
{
    public double? AveragePerDay => CoveredDays == 0 ? null : TotalUsage / CoveredDays;

    public string SummaryText
    {
        get
        {
            var span = $"{Start.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} to " +
                       $"{End.AddDays(-1).ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
            if (AveragePerDay is not { } average)
            {
                return $"{span}: no complete days of readings yet.";
            }

            var days = CoveredDays == 1 ? "1 complete day" : $"{CoveredDays} complete days";
            return $"{span}: {TotalUsage.ToString("0.0", CultureInfo.InvariantCulture)} kWh over {days}, " +
                   $"average {average.ToString("0.0", CultureInfo.InvariantCulture)} kWh/day, " +
                   $"{ReadingRow.FormatMoney(Cost)}";
        }
    }
}
