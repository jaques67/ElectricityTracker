using System.Globalization;
using System.Text;
using ElectricityTracker.Models;
using ElectricityTracker.Services;

namespace ElectricityTracker.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly string _settingsPath;

    public SettingsServiceTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "ElectricityTrackerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _settingsPath = Path.Combine(_tempDirectory, "settings.ini");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private SettingsService LoadFrom(string iniContents)
    {
        File.WriteAllText(_settingsPath, iniContents);
        var settings = new SettingsService(_settingsPath);
        settings.Load();
        return settings;
    }

    // ---- Load: missing / empty files ----

    [Fact]
    public void Load_MissingFile_LeavesNoCsvAndDefaultTariff()
    {
        var settings = new SettingsService(_settingsPath);

        settings.Load();

        Assert.Null(settings.CsvDirectory);
        Assert.Null(settings.CsvFileName);
        Assert.Null(settings.CsvPath);
        Assert.Equal(EnergyTariff.Default, settings.Tariff);
        Assert.False(settings.HasEnergySettings);
    }

    [Fact]
    public void Load_EmptyFile_LeavesNoCsvAndDefaultTariff()
    {
        var settings = LoadFrom("");

        Assert.Null(settings.CsvPath);
        Assert.Equal(EnergyTariff.Default, settings.Tariff);
        Assert.False(settings.HasEnergySettings);
    }

    // ---- Load: [Data] section ----

    [Fact]
    public void Load_FullFile_ReadsAllValues()
    {
        var settings = LoadFrom("""
            [Data]
            CsvDirectory=/Users/someone/Documents
            CsvFileName=readings.csv

            [Energy]
            RatePerKWh=0.2
            ResetDay=15
            """);

        Assert.Equal("/Users/someone/Documents", settings.CsvDirectory);
        Assert.Equal("readings.csv", settings.CsvFileName);
        Assert.Equal(Path.Combine("/Users/someone/Documents", "readings.csv"), settings.CsvPath);
        Assert.Equal(new EnergyTariff(0.2m, 15), settings.Tariff);
        Assert.True(settings.HasEnergySettings);
    }

    [Fact]
    public void Load_IgnoresCommentsBlankLinesAndWhitespace()
    {
        var settings = LoadFrom("""
            ; a comment
            # another comment

              [ Data ]
                CsvDirectory  =  /data
            ; CsvFileName=commented-out.csv
            CsvFileName = readings.csv
            """);

        Assert.Equal("/data", settings.CsvDirectory);
        Assert.Equal("readings.csv", settings.CsvFileName);
    }

    [Fact]
    public void Load_SectionAndKeyNamesAreCaseInsensitive()
    {
        var settings = LoadFrom("""
            [data]
            csvdirectory=/data
            CSVFILENAME=readings.csv
            """);

        Assert.Equal("/data", settings.CsvDirectory);
        Assert.Equal("readings.csv", settings.CsvFileName);
    }

    [Fact]
    public void Load_EmptyValues_AreTreatedAsNotConfigured()
    {
        var settings = LoadFrom("""
            [Data]
            CsvDirectory=
            CsvFileName=
            """);

        Assert.Null(settings.CsvDirectory);
        Assert.Null(settings.CsvFileName);
        Assert.Null(settings.CsvPath);
    }

    [Fact]
    public void Load_IgnoresKeysOutsideSectionsAndLinesWithoutEquals()
    {
        var settings = LoadFrom("""
            CsvDirectory=/outside-any-section
            [Data]
            this line has no separator
            =no-key
            CsvFileName=readings.csv
            """);

        Assert.Null(settings.CsvDirectory);
        Assert.Equal("readings.csv", settings.CsvFileName);
    }

    [Fact]
    public void Load_ValueContainingEquals_KeepsEverythingAfterFirstEquals()
    {
        var settings = LoadFrom("""
            [Data]
            CsvDirectory=/odd=folder
            CsvFileName=a=b.csv
            """);

        Assert.Equal("/odd=folder", settings.CsvDirectory);
        Assert.Equal("a=b.csv", settings.CsvFileName);
    }

    [Fact]
    public void Load_RepeatedSection_MergesKeysAndLastValueWins()
    {
        var settings = LoadFrom("""
            [Data]
            CsvDirectory=/first
            [Energy]
            RatePerKWh=0.3
            [Data]
            CsvDirectory=/second
            CsvFileName=readings.csv
            """);

        Assert.Equal("/second", settings.CsvDirectory);
        Assert.Equal("readings.csv", settings.CsvFileName);
    }

    // ---- Load: [Energy] section ----

    [Fact]
    public void Load_NoEnergySection_UsesDefaultsAndReportsMissing()
    {
        var settings = LoadFrom("""
            [Data]
            CsvDirectory=/data
            CsvFileName=readings.csv
            """);

        Assert.Equal(EnergyTariff.Default, settings.Tariff);
        Assert.False(settings.HasEnergySettings);
    }

    [Theory]
    [InlineData("RatePerKWh=0.2", "0.2", EnergyTariff.DefaultResetDay)]
    [InlineData("ResetDay=20", "0.1535", 20)]
    public void Load_OneEnergyKeyMissing_UsesDefaultForItAndReportsMissing(
        string line, string expectedRate, int expectedResetDay)
    {
        var settings = LoadFrom($"[Energy]\n{line}\n");

        var rate = decimal.Parse(expectedRate, CultureInfo.InvariantCulture);
        Assert.Equal(new EnergyTariff(rate, expectedResetDay), settings.Tariff);
        Assert.False(settings.HasEnergySettings);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("0,15")]     // comma decimal separator is not invariant culture
    [InlineData("1,000.5")]  // no thousands separators
    [InlineData("-0.1")]     // negative prices are rejected
    public void Load_InvalidRate_FallsBackToDefaultRate(string rate)
    {
        var settings = LoadFrom($"""
            [Energy]
            RatePerKWh={rate}
            ResetDay=5
            """);

        Assert.Equal(new EnergyTariff(EnergyTariff.DefaultRatePerKWh, 5), settings.Tariff);
        // The keys are present, so the invalid value is left for the user to fix rather than overwritten.
        Assert.True(settings.HasEnergySettings);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("32")]
    [InlineData("-1")]
    [InlineData("10.5")]
    [InlineData("ten")]
    [InlineData("")]
    public void Load_InvalidResetDay_FallsBackToDefaultResetDay(string resetDay)
    {
        var settings = LoadFrom($"""
            [Energy]
            RatePerKWh=0.25
            ResetDay={resetDay}
            """);

        Assert.Equal(new EnergyTariff(0.25m, EnergyTariff.DefaultResetDay), settings.Tariff);
        Assert.True(settings.HasEnergySettings);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(31)]
    public void Load_ResetDayAtBounds_IsAccepted(int resetDay)
    {
        var settings = LoadFrom($"""
            [Energy]
            RatePerKWh=0.1
            ResetDay={resetDay}
            """);

        Assert.Equal(resetDay, settings.Tariff.ResetDay);
    }

    [Fact]
    public void Load_ParsesRateWithInvariantCulture_RegardlessOfCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            var settings = LoadFrom("""
                [Energy]
                RatePerKWh=0.1535
                ResetDay=10
                """);

            Assert.Equal(0.1535m, settings.Tariff.RatePerKWh);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // ---- CsvPath / SetCsvPath ----

    [Theory]
    [InlineData(null, "readings.csv")]
    [InlineData("/data", null)]
    [InlineData("  ", "readings.csv")]
    [InlineData("/data", "")]
    public void CsvPath_IsNull_WhenDirectoryOrFileNameMissing(string? directory, string? fileName)
    {
        var settings = new SettingsService(_settingsPath)
        {
            CsvDirectory = directory,
            CsvFileName = fileName,
        };

        Assert.Null(settings.CsvPath);
    }

    [Fact]
    public void SetCsvPath_SplitsIntoDirectoryAndFileName()
    {
        var settings = new SettingsService(_settingsPath);
        var path = Path.Combine(_tempDirectory, "sub", "my readings.csv");

        settings.SetCsvPath(path);

        Assert.Equal(Path.Combine(_tempDirectory, "sub"), settings.CsvDirectory);
        Assert.Equal("my readings.csv", settings.CsvFileName);
        Assert.Equal(path, settings.CsvPath);
    }

    // ---- Save ----

    [Fact]
    public void Save_ThenLoad_RoundTripsAllSettings()
    {
        var csvPath = Path.Combine(_tempDirectory, "readings.csv");
        var original = new SettingsService(_settingsPath)
        {
            Tariff = new EnergyTariff(0.2875m, 28),
        };
        original.SetCsvPath(csvPath);

        original.Save();
        var reloaded = new SettingsService(_settingsPath);
        reloaded.Load();

        Assert.Equal(csvPath, reloaded.CsvPath);
        Assert.Equal(new EnergyTariff(0.2875m, 28), reloaded.Tariff);
        Assert.True(reloaded.HasEnergySettings);
    }

    [Fact]
    public void Save_WritesExpectedIniFormat()
    {
        var settings = new SettingsService(_settingsPath)
        {
            CsvDirectory = "/Users/someone/Documents",
            CsvFileName = "readings.csv",
        };

        settings.Save();

        var lines = File.ReadAllLines(_settingsPath);
        Assert.Equal(
            [
                "[Data]",
                "CsvDirectory=/Users/someone/Documents",
                "CsvFileName=readings.csv",
                "",
                "[Energy]",
                "; Price per kWh, and the day of the month the running cost total resets (1-31)",
                "RatePerKWh=0.1535",
                "ResetDay=10",
            ],
            lines);
    }

    [Fact]
    public void Save_WithNoCsvConfigured_WritesEmptyValuesThatLoadAsNull()
    {
        new SettingsService(_settingsPath).Save();

        var reloaded = new SettingsService(_settingsPath);
        reloaded.Load();

        Assert.Contains("CsvDirectory=", File.ReadAllLines(_settingsPath));
        Assert.Null(reloaded.CsvPath);
        Assert.Equal(EnergyTariff.Default, reloaded.Tariff);
    }

    [Fact]
    public void Save_CreatesMissingSettingsDirectory()
    {
        var nestedPath = Path.Combine(_tempDirectory, "nested", "ElectricityTracker", "settings.ini");
        var settings = new SettingsService(nestedPath);

        settings.Save();

        Assert.True(File.Exists(nestedPath));
    }

    [Fact]
    public void Save_WritesUtf8WithoutBom()
    {
        var settings = new SettingsService(_settingsPath) { CsvDirectory = "/Users/zoë", CsvFileName = "r.csv" };

        settings.Save();

        var bytes = File.ReadAllBytes(_settingsPath);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "settings.ini should not start with a UTF-8 BOM");
        Assert.Contains("CsvDirectory=/Users/zoë", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Save_FormatsRateWithInvariantCulture_RegardlessOfCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var settings = new SettingsService(_settingsPath) { Tariff = new EnergyTariff(1234.5m, 3) };

            settings.Save();

            Assert.Contains("RatePerKWh=1234.5", File.ReadAllLines(_settingsPath));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Save_SetsHasEnergySettings()
    {
        var settings = new SettingsService(_settingsPath);
        settings.Load();
        Assert.False(settings.HasEnergySettings);

        settings.Save();

        Assert.True(settings.HasEnergySettings);
    }

    [Fact]
    public void Save_ReplacesExistingFileContents()
    {
        File.WriteAllText(_settingsPath, "[Old]\nStale=value\n[Data]\nCsvDirectory=/old\n");
        var settings = new SettingsService(_settingsPath)
        {
            CsvDirectory = "/new",
            CsvFileName = "readings.csv",
        };

        settings.Save();

        var contents = File.ReadAllText(_settingsPath);
        Assert.DoesNotContain("Stale", contents);
        Assert.DoesNotContain("/old", contents);
        Assert.Contains("CsvDirectory=/new", contents);
    }
}
