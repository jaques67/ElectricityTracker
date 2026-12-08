using System.Globalization;
using System.Text;
using ElectricityTracker.Models;
using ElectricityTracker.Services;

namespace ElectricityTracker.Tests;

public sealed class ReadingRepositoryTests : IDisposable
{
    private static readonly EnergyTariff HalfDollarRate = new(0.5m, 10);

    private readonly string _tempDirectory;
    private readonly string _csvPath;

    public ReadingRepositoryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "ElectricityTrackerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _csvPath = Path.Combine(_tempDirectory, "readings.csv");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private static DateOnly D(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static TimeOnly T(string value) => TimeOnly.ParseExact(value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture);

    private static ElectricityReading R(string date, string time, int reading, string? notes = null) =>
        new(D(date), T(time), reading, notes);

    private static ReadingRepository RepositoryWith(params ElectricityReading[] readings)
    {
        var repository = new ReadingRepository();
        foreach (var reading in readings)
        {
            Assert.True(repository.TryAdd(reading));
        }

        return repository;
    }

    private async Task<(ReadingRepository Repository, IReadOnlyList<string> Errors)> LoadFrom(string csv)
    {
        await File.WriteAllTextAsync(_csvPath, csv, new UTF8Encoding(false));
        var repository = new ReadingRepository();
        var errors = await repository.LoadAsync(_csvPath);
        return (repository, errors);
    }

    // ---- Adding readings ----

    [Fact]
    public void NewRepository_IsEmpty()
    {
        var repository = new ReadingRepository();

        Assert.Equal(0, repository.Count);
        Assert.Empty(repository.Readings);
        Assert.Empty(repository.GetRowsWithUsage(HalfDollarRate));
    }

    [Fact]
    public void Readings_AreOrderedByDateThenTime_RegardlessOfInsertOrder()
    {
        var repository = RepositoryWith(
            R("2026-10-26", "08:00", 300),
            R("2026-10-25", "19:05", 200),
            R("2026-10-25", "07:30", 100),
            R("2026-10-24", "23:59", 50));

        Assert.Equal([50, 100, 200, 300], repository.Readings.Select(r => r.Reading));
        Assert.Equal(4, repository.Count);
    }

    [Fact]
    public void TryAdd_DuplicateDateAndTime_ReturnsFalseAndKeepsOriginal()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100, "original"));

        var added = repository.TryAdd(R("2026-10-25", "07:30", 999, "replacement"));

        Assert.False(added);
        var reading = Assert.Single(repository.Readings);
        Assert.Equal(100, reading.Reading);
        Assert.Equal("original", reading.Notes);
    }

    [Fact]
    public void TryAdd_SameTimeOnDifferentDates_IsAllowed()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100), R("2026-10-26", "07:30", 110));

        Assert.Equal(2, repository.Count);
    }

    [Fact]
    public void TryAdd_TruncatesTimeToMinutes()
    {
        var repository = RepositoryWith(new ElectricityReading(D("2026-10-25"), new TimeOnly(7, 30, 45, 123), 100));

        Assert.Equal(new TimeOnly(7, 30), Assert.Single(repository.Readings).Time);
        // A different number of seconds within the same minute is the same key.
        Assert.False(repository.TryAdd(new ElectricityReading(D("2026-10-25"), new TimeOnly(7, 30, 10), 101)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  used tumble dryer  ", "used tumble dryer")]
    [InlineData("line one\nline two", "line one line two")]
    [InlineData("line one\r\nline two", "line one line two")]
    public void TryAdd_NormalisesNotes(string? notes, string? expected)
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100, notes));

        Assert.Equal(expected, Assert.Single(repository.Readings).Notes);
    }

    [Fact]
    public void AddOrReplace_ReplacesExistingReading()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100, "original"));

        repository.AddOrReplace(new ElectricityReading(D("2026-10-25"), new TimeOnly(7, 30, 59), 105, " fixed \n typo "));

        var reading = Assert.Single(repository.Readings);
        Assert.Equal(R("2026-10-25", "07:30", 105, "fixed   typo"), reading);
    }

    [Fact]
    public void AddOrReplace_NewKey_Adds()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        repository.AddOrReplace(R("2026-10-25", "08:00", 110));

        Assert.Equal(2, repository.Count);
    }

    [Fact]
    public void Contains_MatchesOnDateAndTimeTruncatedToMinutes()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        Assert.True(repository.Contains(D("2026-10-25"), new TimeOnly(7, 30)));
        Assert.True(repository.Contains(D("2026-10-25"), new TimeOnly(7, 30, 59)));
        Assert.False(repository.Contains(D("2026-10-25"), new TimeOnly(7, 31)));
        Assert.False(repository.Contains(D("2026-10-26"), new TimeOnly(7, 30)));
    }

    // ---- TryUpdate ----

    [Fact]
    public void TryUpdate_SameKey_ChangesReadingAndNotes_AndRecalculatesUsage()
    {
        var repository = RepositoryWith(
            R("2026-10-25", "07:30", 100), R("2026-10-25", "12:00", 999, "old"), R("2026-10-25", "20:00", 130));

        Assert.True(repository.TryUpdate(D("2026-10-25"), T("12:00"), R("2026-10-25", "12:00", 110, "  new\nnotes ")));

        Assert.Equal(R("2026-10-25", "12:00", 110, "new notes"), repository.Readings.ElementAt(1));
        Assert.Equal([null, 10, 20], repository.GetRowsWithUsage(HalfDollarRate).Select(r => r.Usage));
    }

    [Fact]
    public void TryUpdate_NewDateAndTime_MovesReadingAndKeepsOrder()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 120), R("2026-10-26", "08:00", 110));

        Assert.True(repository.TryUpdate(D("2026-10-25"), T("07:30"), R("2026-10-27", "09:00", 120)));

        Assert.Equal([R("2026-10-26", "08:00", 110), R("2026-10-27", "09:00", 120)], repository.Readings);
    }

    [Fact]
    public void TryUpdate_KeyOfAnotherReading_ReturnsFalseAndChangesNothing()
    {
        ElectricityReading[] readings = [R("2026-10-25", "07:30", 100), R("2026-10-25", "08:00", 110)];
        var repository = RepositoryWith(readings);

        Assert.False(repository.TryUpdate(D("2026-10-25"), T("07:30"), R("2026-10-25", "08:00", 105)));

        Assert.Equal(readings, repository.Readings);
    }

    [Fact]
    public void TryUpdate_MissingReading_ReturnsFalseAndAddsNothing()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        Assert.False(repository.TryUpdate(D("2026-10-25"), T("08:00"), R("2026-10-25", "09:00", 110)));

        Assert.Equal(R("2026-10-25", "07:30", 100), Assert.Single(repository.Readings));
    }

    [Fact]
    public void TryUpdate_TruncatesTimesToMinutes()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        Assert.True(repository.TryUpdate(D("2026-10-25"), T("07:30:30"), R("2026-10-25", "07:30:59", 105)));

        Assert.Equal(R("2026-10-25", "07:30", 105), Assert.Single(repository.Readings));
    }

    // ---- GetRowsWithUsage ----

    [Fact]
    public void GetRowsWithUsage_FirstRowHasNoUsageOrCost()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        var row = Assert.Single(repository.GetRowsWithUsage(HalfDollarRate));

        Assert.Null(row.Usage);
        Assert.Null(row.Days);
        Assert.Null(row.Cost);
        Assert.Null(row.PeriodTotal);
    }

    [Fact]
    public void GetRowsWithUsage_UsageIsDifferenceFromPreviousReading_AcrossDates()
    {
        var repository = RepositoryWith(
            R("2026-10-25", "07:30", 12345),
            R("2026-10-25", "19:05", 12352),
            R("2026-10-26", "08:00", 12360),
            R("2026-10-29", "08:00", 12390));

        var rows = repository.GetRowsWithUsage(HalfDollarRate);

        Assert.Equal([null, 7, 8, 30], rows.Select(r => r.Usage));
        Assert.Equal([null, 0, 1, 3], rows.Select(r => r.Days));
        Assert.Equal([null, 3.5m, 4m, 15m], rows.Select(r => r.Cost));
        Assert.Equal(["—", "7", "8", "30 / 10.0"], rows.Select(r => r.UsageText));
    }

    [Fact]
    public void GetRowsWithUsage_DaysIgnoreTimeOfDay()
    {
        // 23:59 to 00:01 the next day is one calendar day, even though it is only two minutes.
        var repository = RepositoryWith(R("2026-10-25", "23:59", 100), R("2026-10-26", "00:01", 101));

        Assert.Equal(1, repository.GetRowsWithUsage(HalfDollarRate)[1].Days);
    }

    [Fact]
    public void GetRowsWithUsage_RowsMatchReadingsInAscendingOrder()
    {
        var repository = RepositoryWith(R("2026-10-26", "08:00", 120), R("2026-10-25", "07:30", 100));

        var rows = repository.GetRowsWithUsage(HalfDollarRate);

        Assert.Equal(repository.Readings, rows.Select(r => r.Reading));
    }

    [Fact]
    public void GetRowsWithUsage_NegativeUsage_IsKept()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 500), R("2026-10-25", "08:00", 480));

        var row = repository.GetRowsWithUsage(HalfDollarRate)[1];

        Assert.Equal(-20, row.Usage);
        Assert.Equal(-10m, row.Cost);
        Assert.Equal(-10m, row.PeriodTotal);
    }

    [Fact]
    public void GetRowsWithUsage_IsRecalculatedWhenReadingInsertedBetweenOthers()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100), R("2026-10-25", "20:00", 130));
        Assert.Equal(30, repository.GetRowsWithUsage(HalfDollarRate)[1].Usage);

        Assert.True(repository.TryAdd(R("2026-10-25", "12:00", 110)));

        Assert.Equal([null, 10, 20], repository.GetRowsWithUsage(HalfDollarRate).Select(r => r.Usage));
    }

    [Fact]
    public void GetRowsWithUsage_IsRecalculatedWhenReadingReplaced()
    {
        var repository = RepositoryWith(
            R("2026-10-25", "07:30", 100), R("2026-10-25", "12:00", 999), R("2026-10-25", "20:00", 130));

        repository.AddOrReplace(R("2026-10-25", "12:00", 110));

        Assert.Equal([null, 10, 20], repository.GetRowsWithUsage(HalfDollarRate).Select(r => r.Usage));
    }

    [Fact]
    public void GetRowsWithUsage_PeriodTotalResetsAtFirstReadingOnOrAfterResetDay()
    {
        // Reset day is the 10th; billing periods are Sep 10 - Oct 9, Oct 10 - Nov 9, Nov 10 onwards.
        var repository = RepositoryWith(
            R("2026-10-05", "08:00", 100),
            R("2026-10-09", "08:00", 110),
            R("2026-10-10", "08:00", 130),
            R("2026-10-12", "08:00", 135),
            R("2026-11-09", "08:00", 150),
            R("2026-11-10", "08:00", 160));

        var rows = repository.GetRowsWithUsage(HalfDollarRate);

        Assert.Equal([null, 5m, 10m, 2.5m, 7.5m, 5m], rows.Select(r => r.Cost));
        Assert.Equal([null, 5m, 10m, 12.5m, 20m, 5m], rows.Select(r => r.PeriodTotal));
        Assert.Equal([false, false, true, false, false, true], rows.Select(r => r.IsPeriodStart));
    }

    [Fact]
    public void GetRowsWithUsage_PeriodResetsAtFirstReadingAfterResetDay_WhenNoReadingOnResetDay()
    {
        var repository = RepositoryWith(
            R("2026-10-08", "08:00", 100),
            R("2026-10-13", "08:00", 120),
            R("2026-10-14", "08:00", 124));

        var rows = repository.GetRowsWithUsage(HalfDollarRate);

        // The Oct 13 reading starts the new period; its whole usage since Oct 8 counts towards it.
        Assert.Equal([false, true, false], rows.Select(r => r.IsPeriodStart));
        Assert.Equal([null, 10m, 12m], rows.Select(r => r.PeriodTotal));
    }

    [Fact]
    public void GetRowsWithUsage_ResetDayPastEndOfShortMonth_ResetsOnLastDay()
    {
        var tariff = new EnergyTariff(1m, 31);
        var repository = RepositoryWith(
            R("2026-02-20", "08:00", 100),
            R("2026-02-27", "08:00", 110),
            R("2026-02-28", "08:00", 115),
            R("2026-03-01", "08:00", 117));

        var rows = repository.GetRowsWithUsage(tariff);

        Assert.Equal([false, false, true, false], rows.Select(r => r.IsPeriodStart));
        Assert.Equal([null, 10m, 5m, 7m], rows.Select(r => r.PeriodTotal));
    }

    [Fact]
    public void GetRowsWithUsage_UsesTariffRate()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100), R("2026-10-25", "08:00", 110));

        var row = repository.GetRowsWithUsage(EnergyTariff.Default)[1];

        Assert.Equal(1.535m, row.Cost);
    }

    // ---- GetPeriodSummary ----

    [Fact]
    public void GetPeriodSummary_TotalsUsageAndCostWithinPeriod()
    {
        var repository = RepositoryWith(
            R("2026-10-05", "08:00", 100),
            R("2026-10-09", "08:00", 110),
            R("2026-10-10", "08:00", 130),
            R("2026-10-12", "08:00", 135),
            R("2026-11-09", "08:00", 150),
            R("2026-11-10", "08:00", 160));

        var summary = repository.GetPeriodSummary(HalfDollarRate, D("2026-10-20"));

        Assert.Equal(new PeriodSummary(D("2026-10-10"), D("2026-11-10"), 40, 20m), summary);
    }

    [Fact]
    public void GetPeriodSummary_NoReadingsInPeriod_IsZero()
    {
        var repository = RepositoryWith(R("2026-10-05", "08:00", 100), R("2026-10-06", "08:00", 110));

        var summary = repository.GetPeriodSummary(HalfDollarRate, D("2026-12-05"));

        Assert.Equal(new PeriodSummary(D("2026-11-10"), D("2026-12-10"), 0, 0m), summary);
    }

    [Fact]
    public void GetPeriodSummary_EmptyRepository_IsZero()
    {
        var summary = new ReadingRepository().GetPeriodSummary(HalfDollarRate, D("2026-10-09"));

        Assert.Equal(new PeriodSummary(D("2026-09-10"), D("2026-10-10"), 0, 0m), summary);
    }

    [Fact]
    public void GetPeriodSummary_IgnoresFirstReadingWithNoUsage()
    {
        var repository = RepositoryWith(R("2026-10-12", "08:00", 1000), R("2026-10-13", "08:00", 1004));

        var summary = repository.GetPeriodSummary(HalfDollarRate, D("2026-10-13"));

        Assert.Equal(4, summary.Usage);
        Assert.Equal(2m, summary.Cost);
    }

    // ---- LoadAsync ----

    [Fact]
    public async Task LoadAsync_ReadsExampleFileFromSpec()
    {
        var (repository, errors) = await LoadFrom("""
            Date,Time,Reading,Notes
            2026-10-25,07:30,12345,
            2026-10-25,19:05,12352,used tumble dryer
            2026-10-26,08:00,12360,"washing machine, then dryer"
            """);

        Assert.Empty(errors);
        Assert.Equal(
            [
                R("2026-10-25", "07:30", 12345),
                R("2026-10-25", "19:05", 12352, "used tumble dryer"),
                R("2026-10-26", "08:00", 12360, "washing machine, then dryer"),
            ],
            repository.Readings);
    }

    [Fact]
    public async Task LoadAsync_HandlesEscapedQuotesInNotes()
    {
        var (repository, errors) = await LoadFrom("2026-10-25,07:30,100,\"said \"\"hi\"\", then left\"\n");

        Assert.Empty(errors);
        Assert.Equal("said \"hi\", then left", Assert.Single(repository.Readings).Notes);
    }

    [Theory]
    [InlineData("Date,Time,Reading\n2026-10-25,07:30,100\n")]
    [InlineData("2026-10-25,07:30,100\n")]
    [InlineData("date,time,reading,notes\n2026-10-25,07:30,100\n")]
    public async Task LoadAsync_AcceptsLegacyThreeColumnRowsAndHeaders(string csv)
    {
        var (repository, errors) = await LoadFrom(csv);

        Assert.Empty(errors);
        Assert.Equal(R("2026-10-25", "07:30", 100), Assert.Single(repository.Readings));
    }

    [Fact]
    public async Task LoadAsync_TruncatesLegacyTimesWithSeconds()
    {
        var (repository, errors) = await LoadFrom("2026-10-25,07:30:45,100,\n");

        Assert.Empty(errors);
        Assert.Equal(new TimeOnly(7, 30), Assert.Single(repository.Readings).Time);
    }

    [Fact]
    public async Task LoadAsync_SkipsBlankLinesAndWhitespaceOnlyNotes()
    {
        var (repository, errors) = await LoadFrom("""
            Date,Time,Reading,Notes

            2026-10-25,07:30,100,

            2026-10-25,08:00,110,
            """);

        Assert.Empty(errors);
        Assert.Equal([R("2026-10-25", "07:30", 100), R("2026-10-25", "08:00", 110)], repository.Readings);
    }

    [Fact]
    public async Task LoadAsync_DuplicateDateAndTime_KeepsLastRow()
    {
        var (repository, errors) = await LoadFrom("""
            Date,Time,Reading,Notes
            2026-10-25,07:30,100,first
            2026-10-25,07:30:59,105,second
            """);

        Assert.Empty(errors);
        Assert.Equal(R("2026-10-25", "07:30", 105, "second"), Assert.Single(repository.Readings));
    }

    [Theory]
    [InlineData("not,a,valid,row")]
    [InlineData("2026-10-25,07:30")]                    // too few columns
    [InlineData("2026-10-25,07:30,100,notes,extra")]    // too many columns
    [InlineData("25/10/2026,07:30,100,")]               // wrong date format
    [InlineData("2026-13-01,07:30,100,")]               // impossible date
    [InlineData("2026-10-25,7:30pm,100,")]              // wrong time format
    [InlineData("2026-10-25,25:00,100,")]               // impossible time
    [InlineData("2026-10-25,07:30,100.5,")]             // decimal reading
    [InlineData("2026-10-25,07:30,-100,")]              // negative reading
    [InlineData("2026-10-25,07:30,abc,")]               // non-numeric reading
    [InlineData("2026-10-25,07:30,,")]                  // empty reading
    [InlineData("2026-10-25,07:30,100,\"unterminated")] // unterminated quote
    public async Task LoadAsync_MalformedRow_IsReportedAndSkipped(string badLine)
    {
        var (repository, errors) = await LoadFrom($"""
            Date,Time,Reading,Notes
            2026-10-25,06:00,90,
            {badLine}
            2026-10-25,09:00,110,
            """);

        var error = Assert.Single(errors);
        Assert.StartsWith("Line 3:", error);
        Assert.Contains(badLine, error);
        Assert.Equal([90, 110], repository.Readings.Select(r => r.Reading));
    }

    [Fact]
    public async Task LoadAsync_ReportsEveryMalformedRowWithItsLineNumber()
    {
        var (_, errors) = await LoadFrom("Date,Time,Reading,Notes\nbad one\n2026-10-25,07:30,100,\nbad two\n");

        Assert.Equal(["Line 2: 'bad one'", "Line 4: 'bad two'"], errors);
    }

    [Fact]
    public async Task LoadAsync_HeaderAfterFirstLine_IsReportedAsMalformed()
    {
        var (repository, errors) = await LoadFrom("2026-10-25,07:30,100,\nDate,Time,Reading,Notes\n");

        Assert.Single(errors);
        Assert.Equal(1, repository.Count);
    }

    [Fact]
    public async Task LoadAsync_ReadsUtf8WithBom()
    {
        await File.WriteAllTextAsync(_csvPath, "Date,Time,Reading,Notes\n2026-10-25,07:30,100,café\n",
            new UTF8Encoding(true));
        var repository = new ReadingRepository();

        var errors = await repository.LoadAsync(_csvPath);

        Assert.Empty(errors);
        Assert.Equal("café", Assert.Single(repository.Readings).Notes);
    }

    [Fact]
    public async Task LoadAsync_ParsesWithInvariantCulture_RegardlessOfCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            var (repository, errors) = await LoadFrom("2026-10-25,07:30,12345,\n");

            Assert.Empty(errors);
            Assert.Equal(12345, Assert.Single(repository.Readings).Reading);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public async Task LoadAsync_MissingFile_Throws()
    {
        var repository = new ReadingRepository();

        await Assert.ThrowsAsync<FileNotFoundException>(() => repository.LoadAsync(_csvPath));
    }

    // ---- SaveAsync ----

    [Fact]
    public async Task SaveAsync_WritesSpecFormatInAscendingOrder()
    {
        var repository = RepositoryWith(
            R("2026-10-26", "08:00", 12360, "washing machine, then dryer"),
            R("2026-10-25", "19:05", 12352, "used tumble dryer"),
            R("2026-10-25", "07:30", 12345));

        await repository.SaveAsync(_csvPath);

        Assert.Equal(
            [
                "Date,Time,Reading,Notes",
                "2026-10-25,07:30,12345,",
                "2026-10-25,19:05,12352,used tumble dryer",
                "2026-10-26,08:00,12360,\"washing machine, then dryer\"",
            ],
            await File.ReadAllLinesAsync(_csvPath));
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a, b", "\"a, b\"")]
    [InlineData("said \"hi\"", "\"said \"\"hi\"\"\"")]
    public async Task SaveAsync_QuotesNotesTheRfc4180Way(string notes, string expectedField)
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100, notes));

        await repository.SaveAsync(_csvPath);

        Assert.Equal($"2026-10-25,07:30,100,{expectedField}", (await File.ReadAllLinesAsync(_csvPath))[1]);
    }

    [Fact]
    public async Task SaveAsync_EmptyRepository_WritesHeaderOnly()
    {
        await new ReadingRepository().SaveAsync(_csvPath);

        Assert.Equal(["Date,Time,Reading,Notes"], await File.ReadAllLinesAsync(_csvPath));
    }

    [Fact]
    public async Task SaveAsync_WritesUtf8WithoutBom()
    {
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100, "café"));

        await repository.SaveAsync(_csvPath);

        var bytes = await File.ReadAllBytesAsync(_csvPath);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "CSV should not start with a UTF-8 BOM");
        Assert.Contains("café", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public async Task SaveAsync_FormatsWithInvariantCulture_RegardlessOfCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var repository = RepositoryWith(R("2026-10-25", "07:30", 1234567));

            await repository.SaveAsync(_csvPath);

            Assert.Equal("2026-10-25,07:30,1234567,", (await File.ReadAllLinesAsync(_csvPath))[1]);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public async Task SaveAsync_ReplacesExistingFileAndLeavesNoTempFiles()
    {
        await File.WriteAllTextAsync(_csvPath, "old contents that should disappear\n");
        var repository = RepositoryWith(R("2026-10-25", "07:30", 100));

        await repository.SaveAsync(_csvPath);

        Assert.Equal(["Date,Time,Reading,Notes", "2026-10-25,07:30,100,"], await File.ReadAllLinesAsync(_csvPath));
        Assert.Equal([_csvPath], Directory.GetFiles(_tempDirectory));
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsReadings()
    {
        ElectricityReading[] readings =
        [
            R("2026-10-25", "07:30", 12345),
            R("2026-10-25", "19:05", 12352, "used tumble dryer"),
            R("2026-10-26", "00:00", 12360, "washing machine, then dryer"),
            R("2026-10-27", "23:59", 0, "said \"hi\""),
        ];
        await RepositoryWith(readings).SaveAsync(_csvPath);

        var reloaded = new ReadingRepository();
        var errors = await reloaded.LoadAsync(_csvPath);

        Assert.Empty(errors);
        Assert.Equal(readings, reloaded.Readings);
    }
}
