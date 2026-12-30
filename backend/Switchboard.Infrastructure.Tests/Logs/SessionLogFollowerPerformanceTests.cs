using System.Diagnostics;
using Switchboard.Infrastructure.Logs;
using Xunit.Abstractions;

namespace Switchboard.Infrastructure.Tests.Logs;

/// <summary>The PRD freshness and start-up targets, measured on temporary log folders.</summary>
public sealed class SessionLogFollowerPerformanceTests(ITestOutputHelper output) : IDisposable
{
    private readonly LogTree tree = new();
    private readonly RecordingSink sink = new();

    public void Dispose() => tree.Dispose();

    private SessionLogFollower Follower() => new(
        new SessionLogFollowerOptions { ClaudeProjectsRoot = tree.ClaudeRoot, CodexSessionsRoot = tree.CodexRoot },
        sink);

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task Appended_lines_reach_the_sink_within_one_second_at_the_95th_percentile()
    {
        const int Lines = 24;
        var claude = tree.ClaudeFile("69041085-fbe6-4588-a58e-b6b93c29f697");
        var codex = tree.CodexFile("01a232ef-4967-7f02-af00-ba44c25cd040");
        LogTree.Write(claude, "");
        LogTree.Write(codex, "");
        await using var follower = Follower();
        await follower.StartAsync();

        var written = new List<(string Raw, long At)>();
        for (var i = 0; i < Lines; i++)
        {
            var raw = $"{{\"type\":\"probe\",\"n\":{i}}}";
            var path = i % 2 == 0 ? claude : codex;
            written.Add((raw, Stopwatch.GetTimestamp()));
            LogTree.Append(path, raw + "\n");
            // Uneven gaps, so writes land at different points of the poll cycle.
            await Task.Delay(TimeSpan.FromMilliseconds(70 + (i * 37 % 160)));
        }

        foreach (var (raw, _) in written)
        {
            await sink.WaitForRawAsync(raw, TimeSpan.FromSeconds(10));
        }

        var delays = written
            .Select(w => Stopwatch.GetElapsedTime(w.At, sink.ArrivalOf(w.Raw)!.Value))
            .Order()
            .ToList();
        var p95 = delays[(int)Math.Ceiling(delays.Count * 0.95) - 1];
        output.WriteLine($"p95 {p95.TotalMilliseconds:F0} ms, max {delays[^1].TotalMilliseconds:F0} ms over {delays.Count} lines");
        Assert.True(p95 < TimeSpan.FromSeconds(1), $"p95 delay {p95.TotalMilliseconds:F0} ms; all: {string.Join(", ", delays.Select(d => (int)d.TotalMilliseconds))}");
    }

    [Fact]
    [Trait("Category", "Performance")] // TT1: CI only.
    public async Task Starts_in_under_three_seconds_with_a_year_of_history()
    {
        var files = WriteAYearOfHistory();

        await using var follower = Follower();
        var clock = Stopwatch.StartNew();
        await follower.StartAsync();
        clock.Stop();
        output.WriteLine($"Start-up {clock.Elapsed.TotalMilliseconds:F0} ms for {files} old files");

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Start-up took {clock.Elapsed.TotalMilliseconds:F0} ms for {files} files.");
    }

    [Fact]
    public async Task Start_up_with_a_year_of_history_reads_the_recent_session_and_none_of_the_old_ones() // TT3
    {
        WriteAYearOfHistory();

        await using var follower = Follower();
        await follower.StartAsync();

        Assert.Equal(["{\"type\":\"probe\",\"name\":\"recent\"}"], sink.Raws);
    }

    /// <summary>3,355 old session files and one recent one; returns how many old files were written.</summary>
    private int WriteAYearOfHistory()
    {
        var files = 0;
        var day = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var d = 0; d < 365; d++, day = day.AddDays(1))
        {
            for (var n = 0; n < 7; n++)
            {
                var path = tree.CodexFile(
                    Guid.NewGuid().ToString(),
                    day: day.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture),
                    time: day.AddHours(n).ToString("yyyy-MM-dd'T'HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
                WriteOld(path);
                files++;
            }
        }

        for (var project = 0; project < 40; project++)
        {
            for (var session = 0; session < 20; session++)
            {
                WriteOld(tree.ClaudeFile(Guid.NewGuid().ToString(), project: $"-Users-example-project-{project}"));
                files++;
            }
        }

        var recent = tree.ClaudeFile("69041085-fbe6-4588-a58e-b6b93c29f697");
        LogTree.Write(recent, "{\"type\":\"probe\",\"name\":\"recent\"}\n");
        Assert.True(files >= 3000, $"Only {files} files.");
        return files;
    }

    private static void WriteOld(string path)
    {
        // A few lines per file, so the old files are not empty.
        LogTree.Write(path, string.Concat(Enumerable.Repeat("{\"type\":\"probe\",\"name\":\"old\"}\n", 5)));
        LogTree.MakeOld(path);
    }
}
