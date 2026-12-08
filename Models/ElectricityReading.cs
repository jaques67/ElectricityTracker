using System;
using System.Diagnostics.CodeAnalysis;

namespace ElectricityTracker.Models;

public record ElectricityReading(DateOnly Date, TimeOnly Time, int Reading, string? Notes = null)
{
    public static TimeOnly TruncateToMinutes(TimeOnly time) => new(time.Hour, time.Minute);

    /// <summary>Builds a reading from user input. Returns false with a message for the user if it isn't valid.</summary>
    public static bool TryCreate(DateTime? date, TimeSpan? time, decimal? value, string? notes,
        [NotNullWhen(true)] out ElectricityReading? reading, [NotNullWhen(false)] out string? error)
    {
        reading = null;
        error = (date, time, value) switch
        {
            (null, _, _) => "Please choose a date.",
            (_, null, _) => "Please choose a time.",
            (_, _, null) => "Please enter a reading.",
            (_, _, < 0) => "The reading cannot be negative.",
            (_, _, { } v) when v != decimal.Truncate(v) => "The reading must be a whole number.",
            (_, _, > int.MaxValue) => "The reading is too large.",
            _ => null,
        };

        if (error is not null || date is not { } d || time is not { } t || value is not { } r)
        {
            error ??= "The reading is not valid.";
            return false;
        }

        reading = new ElectricityReading(DateOnly.FromDateTime(d), TruncateToMinutes(TimeOnly.FromTimeSpan(t)),
            (int)r, NormaliseNotes(notes));
        return true;
    }

    /// <summary>Makes notes a single trimmed line, or null when there is nothing to keep.</summary>
    public static string? NormaliseNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        return notes.ReplaceLineEndings(" ").Trim();
    }
}
