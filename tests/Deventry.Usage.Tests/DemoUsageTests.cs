using Deventry.Usage.Demo;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Usage.Tests;

/// <summary>The demo's usage history, which the README's and the guide's pictures show.</summary>
public sealed class DemoUsageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("deventry-demo-usage").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// The session's chart covers the last five hours, which start in the window before this one: that one's use would make
    /// a picture taken in the afternoon differ from one taken at night.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(18)]
    public void The_sessions_chart_is_the_same_at_any_time_of_day(int hour)
    {
        var now = new DateTimeOffset(2027, 1, 1, hour, 0, 0, TimeSpan.Zero);
        var database = Path.Combine(_folder, "usage.db");
        DemoUsage.Write(database, Path.Combine(_folder, "usage.json"), now, []);

        using var store = new UsageStore(database, new FakeTimeProvider(now));
        var samples = store.GetSamples(now - BurnRate.SessionLength, now);
        var history = BurnRate.SessionHistory(samples);

        // From nothing, and never down, as it would be at another window's end.
        Assert.Equal(0, history[0].Percent);
        Assert.Equal(history.Select(p => p.Percent).Order(), history.Select(p => p.Percent));
        Assert.True(history[^1].Percent > 30, $"{history[^1].Percent}% at the end");
    }
}
