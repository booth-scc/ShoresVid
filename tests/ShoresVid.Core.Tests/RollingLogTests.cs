using System.Text.RegularExpressions;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests;

public class RollingLogTests
{
    [Fact]
    public void Writes_a_structured_line_to_a_file_under_the_log_directory()
    {
        using var logDirectory = new TempDirectory();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Information, timeProvider: clock))
        {
            log.Warning("actuation.guard", "move refused", ("camera", "cam-1"), ("decision", "cancelled"));
        }

        var file = Assert.Single(Directory.GetFiles(logDirectory.Path, "*.log"));
        var line = Assert.Single(File.ReadAllLines(file));
        Assert.Contains("2026-12-09T20:30:00.000Z", line);
        Assert.Contains("[Warning]", line);
        Assert.Contains("actuation.guard", line);
        Assert.Contains("move refused", line);
        Assert.Contains("camera=\"cam-1\"", line);
        Assert.Contains("decision=\"cancelled\"", line);
    }

    [Fact]
    public void The_startup_lines_record_version_config_path_os_and_dotnet()
    {
        using var logDirectory = new TempDirectory();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));
        var facts = StartupFacts.FromCurrentProcess(
            appVersion: "0.1.0",
            configPath: @"C:\ProgramData\ShoresVid\config.json");
        Assert.Contains("Windows", facts.OperatingSystem, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(".NET", facts.DotNetVersion, StringComparison.Ordinal);

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Information, timeProvider: clock))
        {
            facts.Write(log);
        }

        var file = Assert.Single(Directory.GetFiles(logDirectory.Path, "*.log"));
        var firstLine = File.ReadAllLines(file)[0];
        Assert.Contains("startup", firstLine);
        Assert.Contains("app-version=\"0.1.0\"", firstLine);
        Assert.Contains("config-path=\"C:\\\\ProgramData\\\\ShoresVid\\\\config.json\"", firstLine);
        Assert.Contains(facts.OperatingSystem, firstLine);
        Assert.Contains(facts.DotNetVersion, firstLine);
    }

    [Fact]
    public void Levels_below_the_configured_minimum_are_not_written()
    {
        using var logDirectory = new TempDirectory();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Warning, timeProvider: clock))
        {
            Assert.False(log.IsEnabled(LogLevel.Debug));
            Assert.False(log.IsEnabled(LogLevel.Information));
            Assert.True(log.IsEnabled(LogLevel.Warning));
            log.Information("config.loaded", "hidden");
            log.Error("fail", "visible");
        }

        var file = Assert.Single(Directory.GetFiles(logDirectory.Path, "*.log"));
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("hidden", text);
        Assert.Contains("visible", text);
    }

    [Fact]
    public void A_file_that_reaches_the_size_cap_rolls_to_the_next_file()
    {
        using var logDirectory = new TempDirectory();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));
        var options = new FileLogOptions
        {
            MaxFileBytes = 200,
            MaxTotalBytes = 10 * 1024 * 1024,
        };

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Information, options, clock))
        {
            for (var i = 0; i < 6; i++)
            {
                log.Information("actuation.guard", new string('x', 60));
            }
        }

        var files = Directory.GetFiles(logDirectory.Path, "*.log");
        Assert.True(files.Length > 1, "expected the log to roll across more than one file");
        Assert.All(files, file => Assert.True(new FileInfo(file).Length <= 400));
        Assert.Contains(files, file => file.EndsWith("shoresvid-2026-12-09.1.log", StringComparison.Ordinal));
    }

    [Fact]
    public void Files_older_than_the_retention_window_are_deleted()
    {
        using var logDirectory = new TempDirectory();
        var stale = Path.Combine(logDirectory.Path, "shoresvid-2026-11-30.log");
        var recent = Path.Combine(logDirectory.Path, "shoresvid-2026-12-08.log");
        File.WriteAllText(stale, "old");
        File.WriteAllText(recent, "recent");
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Information, timeProvider: clock))
        {
            log.Information("startup", "hello");
        }

        Assert.False(File.Exists(stale), "a file older than 7 days should be deleted");
        Assert.True(File.Exists(recent));
    }

    [Fact]
    public void The_total_log_folder_is_capped_by_deleting_the_oldest_files()
    {
        using var logDirectory = new TempDirectory();
        var oldest = Path.Combine(logDirectory.Path, "shoresvid-2026-12-06.log");
        var newer = Path.Combine(logDirectory.Path, "shoresvid-2026-12-08.log");
        File.WriteAllText(oldest, new string('o', 300));
        File.WriteAllText(newer, new string('n', 300));
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 20, 30, 0, TimeSpan.Zero));
        var options = new FileLogOptions { MaxTotalBytes = 400 };

        using (var log = new RollingFileLog(logDirectory.Path, LogLevel.Information, options, clock))
        {
            log.Information("startup", "hello");
        }

        Assert.False(File.Exists(oldest), "the oldest file should make room for newer logs");
        Assert.True(File.Exists(newer));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "ShoresVid.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }
}
