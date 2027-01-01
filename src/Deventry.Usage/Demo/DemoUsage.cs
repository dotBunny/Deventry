using System.Text.Json.Nodes;
using Deventry.Core.Demo;
using Deventry.Core.Settings;

namespace Deventry.Usage.Demo;

/// <summary>
/// The demo's plan usage (DESIGN.md §6): a history in the usage database that ends now, and the <c>get_usage</c>
/// answer fake-claude gives from <c>FAKE_CLAUDE_USAGE</c>, where the history ends, so the header's meters, sparkline,
/// projection and detailed charts agree.
/// </summary>
public static class DemoUsage
{
    /// <summary>Session use through the window so far, by minute: a slow start, a busy stretch, a lull, then steady work.</summary>
    private static readonly (double Minutes, double Percent)[] Curve = [(0, 0), (25, 4), (70, 29), (105, 32), (150, 47), (196, 61)];

    /// <summary>The weekly limit used when the current session window started; the week so far climbs to it.</summary>
    private const double WeeklyAtSessionStart = 34;

    /// <summary>Each tab's share of this window's tokens, for the detailed header's busiest tabs.</summary>
    private static readonly Dictionary<string, double> TabShares = new()
    {
        ["tab-input"] = 0.34,
        ["tab-grapple"] = 0.26,
        ["tab-ui"] = 0.12,
        ["tab-inventory"] = 0.1,
        ["tab-rumble"] = 0.07,
        ["tab-pool"] = 0.06,
        ["tab-stamina"] = 0.05,
    };

    public static void Write(string database, string answer, DateTimeOffset now, IReadOnlyList<TabState> tabs)
    {
        var sessionResets = Minute(now.AddMinutes(104));
        var sessionStart = sessionResets.AddHours(-5);
        var weeklyResets = Minute(now.AddDays(3).AddHours(6));
        var weekStart = weeklyResets.AddDays(-7);

        // The store stamps each sample with its clock's time, and keeps at most one a minute.
        var clock = new Clock();
        using (var store = new UsageStore(database, clock))
        {
            // The week before this window: busy in working hours, quiet at night, each 5-hour window its own session.
            // The one just before it is always quiet: the session's chart goes back five hours, into that one, and would
            // show its use or not by the time of day the demo was written.
            var quiet = sessionStart.AddHours(-5);
            var activity = Activity(weekStart, quiet);
            for (var at = weekStart.AddMinutes(15); at < sessionStart; at = at.AddMinutes(15))
            {
                clock.Now = at;
                var weekly = WeeklyAtSessionStart * Activity(weekStart, at < quiet ? at : quiet) / activity;
                var windowStart = sessionStart.AddHours(-5 * Math.Ceiling((sessionStart - at).TotalHours / 5));
                var session = Math.Min(100, 9 * (weekly - (WeeklyAtSessionStart * Activity(weekStart, windowStart) / activity)));
                store.AddSample(Snapshot(at, session, windowStart.AddHours(5), weekly, weeklyResets));
            }
            // This window.
            for (var at = sessionStart.AddMinutes(3); at < now; at = at.AddMinutes(3))
            {
                clock.Now = at;
                var session = Session((at - sessionStart).TotalMinutes);
                store.AddSample(Snapshot(at, session, sessionResets, Weekly(session), weeklyResets));
            }

            // This window's turns, a few per tab, for the busiest tabs.
            const long WindowTokens = 2_400_000;
            var turns = new List<TurnRecord>();
            foreach (var tab in tabs)
            {
                var share = TabShares.GetValueOrDefault(tab.Id, 0.05);
                if (tab.Id == DemoBreakdown.Tab)
                {
                    // Its turns with their calls, for its token breakdown (DESIGN.md §18).
                    DemoBreakdown.Write(store, tab, sessionStart, (long)(WindowTokens * share));
                    continue;
                }
                if (tab.Agent is { } agent)
                {
                    // Another agent's tab has that agent's turns (DESIGN.md §6, "Each agent's usage"): Codex's are its own.
                    if (agent == CodexKind)
                    {
                        turns.AddRange(CodexTurns(tab, sessionStart, (long)(WindowTokens * share)));
                    }
                    continue;
                }
                for (var turn = 0; turn < 4; turn++)
                {
                    var tokens = (long)(WindowTokens * share / 4);
                    var at = sessionStart.AddMinutes(20 + (turn * 45) + (turns.Count * 3));
                    turns.Add(new TurnRecord(at, tab.Id, tab.SessionId, "claude-opus-5-5",
                        tokens / 200, tokens / 25, tokens / 10, tokens - (tokens / 200) - (tokens / 25) - (tokens / 10), tokens / 400_000.0, Account: tab.AccountId));
                }
            }
            turns.AddRange(StudioSpend(now, tabs));
            store.AddTurns(turns);
            if (tabs.Any(t => t.Agent == AntigravityKind))
            {
                // Read a moment ago, so the header shows it: Antigravity says its limits only when it's asked.
                clock.Now = now.AddMinutes(-2);
                store.AddSample(Antigravity(now), AntigravityKind);
            }
            foreach (var tab in tabs)
            {
                store.SetTabName(tab.Id, tab.UserName ?? tab.Id);
            }
        }

        var last = Session((now - sessionStart).TotalMinutes);
        File.WriteAllText(answer, new JsonObject
        {
            ["subscription_type"] = "max",
            ["rate_limits_available"] = true,
            ["rate_limits"] = new JsonObject
            {
                ["limits"] = new JsonArray(
                    Limit("session", last, sessionResets),
                    Limit("weekly_all", Weekly(last), weeklyResets),
                    Limit("weekly_scoped", Fable(Weekly(last)), weeklyResets, "Fable")),
            },
        }.ToJsonString());
    }

    private const string CodexKind = "codex";

    private const string AntigravityKind = "antigravity";

    /// <summary>
    /// Antigravity's limits as <c>fake-agy</c> says them when its details ask for them (<c>DemoAntigravity.Usage</c>), in the
    /// same windows, which are counted from a fixed time.
    /// </summary>
    private static UsageSnapshot Antigravity(DateTimeOffset now)
    {
        LimitReading Limit(LimitKind kind, string label, double percent, TimeSpan window) =>
            new(kind, label, percent, new DateTimeOffset(((now.UtcTicks / window.Ticks) + 1) * window.Ticks, TimeSpan.Zero), null, true);

        var (session, week) = (TimeSpan.FromHours(5), TimeSpan.FromDays(7));
        return new UsageSnapshot(
        [
            Limit(LimitKind.Session, UsageParser.SessionLabel, 22, session),
            Limit(LimitKind.WeeklyAll, UsageParser.WeeklyLabel, 31, week),
            Limit(LimitKind.SessionModel, "Claude/GPT", 5, session),
            Limit(LimitKind.WeeklyModel, "Claude/GPT", 14, week),
        ], now, UsageSource.GetUsage);
    }

    /// <summary>
    /// A Codex tab's three turns on <c>gpt-5.5-codex</c>, mostly cached input, at OpenAI's API price for <c>gpt-5.5</c>,
    /// as Codex's <c>CodexPrices</c> has it: $5 a million fresh, $1 cached and $30 out, with nothing to write the cache.
    /// </summary>
    private static IEnumerable<TurnRecord> CodexTurns(TabState tab, DateTimeOffset sessionStart, long total)
    {
        for (var turn = 0; turn < 3; turn++)
        {
            var tokens = total / 3;
            var (fresh, output) = (tokens / 20, tokens / 30);
            var cached = tokens - fresh - output;
            var cost = ((fresh * 5.0) + cached + (output * 30.0)) / 1_000_000;
            yield return new TurnRecord(sessionStart.AddMinutes(130 + (turn * 20)), tab.Id, tab.SessionId, "gpt-5.5-codex", fresh, output, 0, cached, cost, tab.Folder)
            {
                Agent = CodexKind,
            };
        }
    }

    /// <summary>
    /// The studio's API key over the last month, for its spend in the header (DESIGN.md §4, "Accounts"): a few dollars
    /// each working day, and a busy morning today.
    /// </summary>
    private static IEnumerable<TurnRecord> StudioSpend(DateTimeOffset now, IReadOnlyList<TabState> tabs)
    {
        var studio = tabs.Where(t => t.AccountId == DemoContent.StudioAccount).ToArray();
        if (studio.Length == 0)
        {
            yield break;
        }
        for (var day = 29; day >= 1; day--)
        {
            var at = now.AddDays(-day);
            if (TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }
            yield return Turn(at, studio[day % studio.Length], 1.6 + (day % 5 * 0.55));
        }
        double[] today = [0.85, 1.3, 0.65, 1.55, 1.05];
        for (var i = 0; i < today.Length; i++)
        {
            yield return Turn(now.AddMinutes(-25 - (i * 35)), studio[i % studio.Length], today[i]);
        }

        static TurnRecord Turn(DateTimeOffset at, TabState tab, double cost)
        {
            // Sonnet 5.5's list prices, mostly cache reads as in a long session.
            var tokens = (long)(cost / 0.6 * 1_000_000);
            return new TurnRecord(at, tab.Id, tab.SessionId, "claude-sonnet-5-5", tokens / 50, tokens / 40, tokens / 12,
                tokens - (tokens / 50) - (tokens / 40) - (tokens / 12), cost, tab.Folder, tab.AccountId);
        }
    }

    private static UsageSnapshot Snapshot(DateTimeOffset at, double session, DateTimeOffset sessionResets, double weekly, DateTimeOffset weeklyResets) => new(
    [
        new LimitReading(LimitKind.Session, "Session", Math.Round(session), sessionResets, null, false),
        new LimitReading(LimitKind.WeeklyAll, "Weekly", Math.Round(weekly), weeklyResets, null, false),
        new LimitReading(LimitKind.WeeklyModel, "Fable", Math.Round(Fable(weekly)), weeklyResets, null, false),
    ], at, UsageSource.GetUsage);

    private static double Session(double minutes)
    {
        for (var i = 1; i < Curve.Length; i++)
        {
            if (minutes <= Curve[i].Minutes)
            {
                var (from, to) = (Curve[i - 1], Curve[i]);
                return from.Percent + ((to.Percent - from.Percent) * (minutes - from.Minutes) / (to.Minutes - from.Minutes));
            }
        }
        return Curve[^1].Percent;
    }

    private static double Weekly(double session) => WeeklyAtSessionStart + (session / 9);

    /// <summary>Fable is about a third of the week's use.</summary>
    private static double Fable(double weekly) => weekly / 3.1;

    /// <summary>How much work happened from <paramref name="from"/> to <paramref name="to"/>, in busy quarter hours.</summary>
    private static double Activity(DateTimeOffset from, DateTimeOffset to)
    {
        var total = 0.0;
        for (var at = from; at < to; at = at.AddMinutes(15))
        {
            var hour = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).Hour;
            total += hour is >= 9 and < 18 ? 1 : hour is >= 19 and < 23 ? 0.3 : 0;
        }
        return total;
    }

    /// <summary>A limit as <c>get_usage</c> reports it, as fake-claude's own demo plan does.</summary>
    private static JsonObject Limit(string kind, double percent, DateTimeOffset resets, string? model = null) => new()
    {
        ["kind"] = kind,
        ["group"] = kind == "session" ? "session" : "weekly",
        ["percent"] = Math.Round(percent),
        ["severity"] = percent >= 90 ? "critical" : percent >= 75 ? "warning" : "normal",
        ["resets_at"] = resets.ToString("o"),
        ["scope"] = model is null ? null : new JsonObject { ["model"] = new JsonObject { ["id"] = null, ["display_name"] = model }, ["surface"] = null },
        ["is_active"] = false,
    };

    private static DateTimeOffset Minute(DateTimeOffset at) => new(at.Ticks - (at.Ticks % TimeSpan.TicksPerMinute), at.Offset);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
