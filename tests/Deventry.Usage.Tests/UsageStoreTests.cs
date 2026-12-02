using System.Text.Json.Nodes;
using Deventry.Core.Sessions;
using Deventry.Usage.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Usage.Tests;

public sealed class UsageStoreTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 9, 28, 18, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"deventry-usage-{Guid.NewGuid():N}");
    private readonly FakeTimeProvider _time = new(Start);
    private readonly List<UsageStore> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
        {
            store.Dispose();
        }
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string DatabasePath => Path.Combine(_root, "nested", "usage.db");

    [Fact]
    public void A_new_store_creates_its_folder_and_is_empty()
    {
        var store = Open();

        Assert.True(File.Exists(DatabasePath));
        Assert.Null(store.GetLatestSample());
        Assert.Empty(store.GetSamples(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
        Assert.Empty(store.GetTurns(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
    }

    [Fact]
    public void A_sample_holds_the_session_weekly_and_model_readings()
    {
        var store = Open();
        var snapshot = UsageParser.FromGetUsage(UsageFixtures.GetUsage(), Start)!;

        Assert.True(store.AddSample(snapshot));

        var sample = store.GetLatestSample();
        Assert.NotNull(sample);
        Assert.Equal(Start, sample.Timestamp);
        Assert.Equal((13.0, UsageFixtures.SessionResetsAt), (sample.SessionPercent!.Value, sample.SessionResetsAt!.Value));
        Assert.Equal((57.0, UsageFixtures.WeekResetsAt), (sample.WeeklyPercent!.Value, sample.WeeklyResetsAt!.Value));
        Assert.Equal([new ModelSample("Fable", 100, UsageFixtures.WeekResetsAt)], sample.Models);

        var restored = sample.ToSnapshot();
        Assert.Equal(UsageSource.Stored, restored.Source);
        Assert.Equal(Start, restored.AsOf);
        Assert.Equal(
            snapshot.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)),
            restored.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)));
    }

    [Fact]
    public void A_sample_is_saved_only_when_a_value_changes()
    {
        var store = Open();

        Assert.True(store.AddSample(Snapshot(10)));
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.False(store.AddSample(Snapshot(10)));
        Assert.True(store.AddSample(Snapshot(11)));
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(store.AddSample(Snapshot(11, weekly: 58)));
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(store.AddSample(Snapshot(11, weekly: 58, fable: 99)));
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(store.AddSample(Snapshot(11, resetsAt: Start.AddHours(9), weekly: 58, fable: 99)));

        Assert.Equal(5, store.GetSamples(Start, _time.GetUtcNow()).Count);
    }

    [Fact]
    public void A_change_inside_the_minute_is_held_until_the_minute_has_passed()
    {
        var store = Open();
        store.AddSample(Snapshot(10));

        _time.Advance(TimeSpan.FromSeconds(20));
        Assert.False(store.AddSample(Snapshot(12)));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(store.AddSample(Snapshot(12)));
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.True(store.AddSample(Snapshot(12)));

        var samples = store.GetSamples(Start, _time.GetUtcNow());
        Assert.Equal([10.0, 12.0], samples.Select(s => s.SessionPercent!.Value));
        Assert.Equal(Start.AddMinutes(1), samples[1].Timestamp);
    }

    [Fact]
    public void A_held_change_that_reverts_is_not_saved()
    {
        var store = Open();
        store.AddSample(Snapshot(10));

        _time.Advance(TimeSpan.FromSeconds(20));
        Assert.False(store.AddSample(Snapshot(12)));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.False(store.AddSample(Snapshot(10)));

        Assert.Single(store.GetSamples(Start, _time.GetUtcNow()));
    }

    [Fact]
    public void An_empty_snapshot_is_not_saved()
    {
        var store = Open();

        Assert.False(store.AddSample(new UsageSnapshot([], Start, UsageSource.GetUsage)));
        Assert.Null(store.GetLatestSample());
    }

    [Fact]
    public void Samples_are_returned_by_range_oldest_first()
    {
        var store = Open();
        for (var i = 0; i < 5; i++)
        {
            store.AddSample(Snapshot(10 + i));
            _time.Advance(TimeSpan.FromMinutes(10));
        }

        var middle = store.GetSamples(Start.AddMinutes(10), Start.AddMinutes(30));

        Assert.Equal([11.0, 12.0, 13.0], middle.Select(s => s.SessionPercent!.Value));
        Assert.Empty(store.GetSamples(Start.AddMinutes(41), Start.AddHours(1)));
        Assert.Equal(14, store.GetLatestSample()!.SessionPercent);
    }

    [Fact]
    public void Past_windows_give_each_window_its_peak_newest_first_and_leave_out_the_current_one()
    {
        var store = Open();
        var first = Start.AddHours(1);
        var second = Start.AddHours(6);
        store.AddSample(Snapshot(20, first));
        _time.Advance(TimeSpan.FromMinutes(30));
        store.AddSample(Snapshot(64, first));
        _time.Advance(TimeSpan.FromMinutes(40));
        // The same window from the other source, a fraction of a second off.
        store.AddSample(Snapshot(71, first.AddMilliseconds(-50)));
        _time.Advance(TimeSpan.FromHours(1));
        store.AddSample(Snapshot(5, second));
        _time.Advance(TimeSpan.FromHours(1));
        store.AddSample(Snapshot(9, Start.AddHours(11)));

        var past = store.GetPastWindows(UsageWindow.Session, second);

        Assert.Equal([(second, 5.0), (first, 71.0)], past.Select(p => (p.ResetsAt, p.PeakPercent)));
        Assert.Empty(store.GetPastWindows(UsageWindow.Weekly, second));
    }

    [Fact]
    public void Reopening_the_file_keeps_the_history_and_the_sampling_rule()
    {
        var store = Open();
        store.AddSample(UsageParser.FromGetUsage(UsageFixtures.GetUsage(), Start)!);
        store.AddTurns([new TurnRecord(Start, "tab-1", "s1", "claude-fable", 1, 2, 3, 4, 0.5)]);
        store.Dispose();

        var reopened = Open();

        Assert.Equal(13, reopened.GetLatestSample()!.SessionPercent);
        Assert.Single(reopened.GetTurns(Start, Start));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(reopened.AddSample(Snapshot(20)));
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.False(reopened.AddSample(UsageParser.FromGetUsage(UsageFixtures.GetUsage(), _time.GetUtcNow())!));
        Assert.True(reopened.AddSample(Snapshot(20)));
    }

    [Fact]
    public void Turn_records_come_one_per_model_the_turn_used()
    {
        var modelUsage = JsonNode.Parse("""
            {
              "claude-fable-5": {"inputTokens": 10, "outputTokens": 200, "cacheCreationInputTokens": 3000, "cacheReadInputTokens": 40000, "costUSD": 0.25, "contextWindow": 200000},
              "claude-haiku-4-5": {"inputTokens": 5, "outputTokens": 6, "costUSD": 0.001},
              "claude-unused": {"inputTokens": 0, "outputTokens": 0, "costUSD": 0},
              "broken": 12
            }
            """)!.AsObject();

        var turns = TurnRecord.From(ModelUsageTotals.From(modelUsage), "session-1", "tab-1", Start);

        Assert.Equal(
            [
                new TurnRecord(Start, "tab-1", "session-1", "claude-fable-5", 10, 200, 3000, 40000, 0.25),
                new TurnRecord(Start, "tab-1", "session-1", "claude-haiku-4-5", 5, 6, 0, 0, 0.001),
            ],
            turns);
        Assert.Empty(TurnRecord.From(ModelUsageTotals.Empty, "session-1", "tab-1", Start));
    }

    [Fact]
    public void Turns_are_returned_by_range_and_tab()
    {
        var store = Open();
        store.AddTurns(
        [
            new TurnRecord(Start, "tab-1", "s1", "fable", 1, 1, 1, 1, 0.1),
            new TurnRecord(Start.AddMinutes(5), "tab-2", null, "fable", 2, 2, 2, 2, 0.2),
            new TurnRecord(Start.AddMinutes(10), "tab-1", "s1", "fable", 3, 3, 3, 3, 0.3),
        ]);

        Assert.Equal(3, store.GetTurns(Start, Start.AddMinutes(10)).Count);
        Assert.Equal([1L, 3L], store.GetTurns(Start, Start.AddHours(1), "tab-1").Select(t => t.Input));
        var second = Assert.Single(store.GetTurns(Start.AddMinutes(1), Start.AddMinutes(9)));
        Assert.Equal(new TurnRecord(Start.AddMinutes(5), "tab-2", null, "fable", 2, 2, 2, 2, 0.2), second);
    }

    [Fact]
    public void Tokens_by_tab_puts_the_heaviest_tab_first_and_counts_turns()
    {
        var store = Open();
        store.AddTurns(
        [
            new TurnRecord(Start.AddHours(-6), "tab-old", null, "fable", 1_000_000, 0, 0, 0, 9),
            new TurnRecord(Start, "tab-1", "s1", "fable", 100, 10, 0, 1000, 0.1),
            new TurnRecord(Start, "tab-1", "s1", "haiku", 50, 5, 0, 0, 0.01),
            new TurnRecord(Start.AddMinutes(1), "tab-1", "s1", "fable", 100, 10, 0, 1000, 0.1),
            new TurnRecord(Start.AddMinutes(2), "tab-2", "s2", "fable", 10_000, 500, 200, 90_000, 1.5),
        ]);

        var sums = store.GetTokensByTab(Start.AddHours(-5));

        Assert.Equal(["tab-2", "tab-1"], sums.Select(s => s.TabId));
        var tab1 = sums[1];
        Assert.Equal(new TabTokenSum("tab-1", 250, 25, 0, 2000, 0.21, 2), tab1 with { CostUsd = Math.Round(tab1.CostUsd, 6) });
        Assert.Equal(2275, tab1.Total);
        Assert.Equal(1, sums[0].Turns);
    }

    [Fact]
    public void Tokens_by_project_add_up_every_tab_in_the_folder()
    {
        var store = Open();
        store.AddTurns(
        [
            new TurnRecord(Start.AddDays(-8), "tab-old", null, "fable", 1_000_000, 0, 0, 0, 9, "/work/api"),
            new TurnRecord(Start, "tab-1", "s1", "fable", 100, 10, 0, 1000, 0.1, "/work/api"),
            new TurnRecord(Start, "tab-1", "s1", "haiku", 50, 5, 0, 0, 0.01, "/work/api"),
            new TurnRecord(Start, "tab-2", "s2", "fable", 100, 0, 0, 0, 0.05, "/work/api"),
            new TurnRecord(Start.AddMinutes(1), "tab-3", "s3", "fable", 10_000, 500, 200, 90_000, 1.5, "/work/web"),
            new TurnRecord(Start.AddMinutes(2), "tab-4", "s4", "fable", 7, 0, 0, 0, 0),
        ]);
        store.Dispose();
        // Read back after reopening: the project is stored, not only kept in memory.
        store = Open();

        var sums = store.GetTokensByProject(Start.AddDays(-7));

        Assert.Equal(["/work/web", "/work/api", null], sums.Select(s => s.Project));
        var api = sums[1];
        // tab-1's two records are one turn, and tab-2's turn at the same moment is another.
        Assert.Equal(new ProjectTokenSum("/work/api", 250, 15, 0, 1000, 0.16, 2), api with { CostUsd = Math.Round(api.CostUsd, 6) });
        Assert.Equal("/work/api", store.GetTurns(Start, Start, "tab-1")[0].Project);
    }

    [Fact]
    public void A_history_from_before_projects_is_upgraded_and_its_turns_have_none()
    {
        var store = Open();
        store.AddTurns([new TurnRecord(Start, "tab-1", null, "fable", 1, 1, 1, 1, 0)]);
        store.Dispose();
        // Version 3 had no project column.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE old_turns AS SELECT id, timestamp, tab_id, session_id, model, input, output, cache_write, cache_read, cost_usd FROM turns;
                DROP TABLE turns; ALTER TABLE old_turns RENAME TO turns; PRAGMA user_version = 3;
                """;
            command.ExecuteNonQuery();
        }

        var upgraded = Open();
        upgraded.AddTurns([new TurnRecord(Start.AddMinutes(1), "tab-2", null, "fable", 1, 0, 0, 0, 0, "/work/api")]);

        Assert.Equal([null, "/work/api"], upgraded.GetTokensByProject(DateTimeOffset.MinValue).Select(s => s.Project).Order());
    }

    [Fact]
    public void An_accounts_spend_and_tokens_are_its_own_turns_and_Defaults_are_the_rest()
    {
        var store = Open();
        store.AddTurns(
        [
            // One turn of Work's on two models, one of Default's, and Work's from yesterday.
            new TurnRecord(Start, "tab-1", "s1", "opus", 100, 10, 0, 0, 0.25, Account: "work"),
            new TurnRecord(Start, "tab-1", "s1", "haiku", 20, 2, 0, 0, 0.01, Account: "work"),
            new TurnRecord(Start, "tab-2", "s2", "opus", 300, 30, 0, 0, 0.5),
            new TurnRecord(Start.AddDays(-1), "tab-1", "s1", "opus", 100, 10, 0, 0, 2.0, Account: "work"),
        ]);
        // Read back after reopening: the account is stored, not only kept in memory.
        store.Dispose();
        store = Open();

        Assert.Equal(0.26, store.GetSpend("work", Start), precision: 6);
        Assert.Equal(2.26, store.GetSpend("work", Start.AddDays(-2)), precision: 6);
        Assert.Equal(0.5, store.GetSpend(null, Start), precision: 6);
        Assert.Equal(0, store.GetSpend("someone-else", Start));
        Assert.Equal("work", store.GetTurns(Start, Start, "tab-1")[0].Account);

        var sums = store.GetTokensByAccount(Start);
        Assert.Equal([(null, 330L, 1), ("work", 132L, 1)], sums.Select(s => (s.Account, s.Total, s.Turns)));
        // The plan's busiest tabs leave the API key's out.
        Assert.Equal(["tab-2", "tab-1"], store.GetTokensByTab(Start).Select(s => s.TabId));
        Assert.Equal(["tab-2"], store.GetTokensByTab(Start, planOnly: true).Select(s => s.TabId));
    }

    [Fact]
    public void Each_agents_turns_are_its_own_and_only_claude_codes_use_the_plan_or_an_account()
    {
        var store = Open();
        store.AddTurns(
        [
            // One turn of Claude Code's on two models, one of Codex's and two of Copilot's.
            new TurnRecord(Start, "tab-1", "s1", "opus", 100, 10, 0, 0, 0.25),
            new TurnRecord(Start, "tab-1", "s1", "haiku", 20, 2, 0, 0, 0.01),
            new TurnRecord(Start, "tab-2", "s2", "gpt-5.5", 300, 30, 0, 50, 0) { Agent = "codex" },
            new TurnRecord(Start, "tab-3", "s3", "gpt-5.5", 10, 1, 0, 0, 0) { Agent = "github-copilot" },
            new TurnRecord(Start.AddMinutes(1), "tab-3", "s3", "gpt-5.5", 10, 1, 0, 0, 0) { Agent = "github-copilot" },
        ]);
        // Read back after reopening: the agent is stored, not only kept in memory.
        store.Dispose();
        store = Open();

        Assert.Equal([null, null], store.GetTurns(Start, Start, "tab-1").Select(t => t.Agent));
        Assert.Equal("codex", Assert.Single(store.GetTurns(Start, Start, "tab-2")).Agent);
        Assert.Equal(
            [("codex", 380L, 0.0, 1), ("claude-code", 132L, 0.26, 1), ("github-copilot", 22L, 0.0, 2)],
            store.GetTokensByAgent(Start).Select(a => (a.Agent, a.Total, Math.Round(a.CostUsd, 6), a.Turns)));
        Assert.Equal(["tab-2", "tab-1", "tab-3"], store.GetTokensByTab(Start).Select(s => s.TabId));
        Assert.Equal(["tab-1"], store.GetTokensByTab(Start, planOnly: true).Select(s => s.TabId));
        // Accounts are Claude Code's.
        Assert.Equal([(null, 132L, 1)], store.GetTokensByAccount(Start).Select(s => (s.Account, s.Total, s.Turns)));
        Assert.Equal([null, null], store.GetSessionUsage("s1", "desk", "Desktop").Turns.Select(t => t.Agent));
        Assert.Equal(["github-copilot", "github-copilot"], store.GetSessionUsage("s3", "desk", "Desktop").Turns.Select(t => t.Agent));
    }

    [Fact]
    public void A_history_from_before_agents_is_upgraded_and_its_turns_are_claude_codes()
    {
        var store = Open();
        store.AddTurns([new TurnRecord(Start, "tab-1", "s1", "opus", 1, 1, 1, 1, 0.5)]);
        store.Dispose();
        // Version 8 had no agent column.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE turns DROP COLUMN agent; PRAGMA user_version = 8;";
            command.ExecuteNonQuery();
        }

        var upgraded = Open();
        upgraded.AddTurns([new TurnRecord(Start.AddMinutes(1), "tab-2", "s2", "gpt-5.5", 1, 0, 0, 0, 0) { Agent = "codex" }]);

        Assert.Null(Assert.Single(upgraded.GetTurns(Start, Start, "tab-1")).Agent);
        Assert.Equal(["claude-code", "codex"], upgraded.GetTokensByAgent(DateTimeOffset.MinValue).Select(a => a.Agent).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_history_from_before_other_agents_readings_is_upgraded()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        store.Dispose();
        // Version 9 kept Claude Code's readings alone.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE agent_samples; PRAGMA user_version = 9;";
            command.ExecuteNonQuery();
        }

        var upgraded = Open();

        Assert.Equal(10, upgraded.GetLatestSample()!.SessionPercent);
        Assert.True(upgraded.AddAgentSample("codex", AgentReading(20)));
        Assert.Equal(20, upgraded.GetLatestAgentSample("codex")!.Session!.Percent);
    }

    [Fact]
    public void An_agents_reading_is_kept_with_its_limits_apart_from_the_other_agents()
    {
        var store = Open();
        var codex = AgentReading(20, weekly: 30);

        Assert.True(store.AddAgentSample("codex", codex));
        Assert.True(store.AddAgentSample("github-copilot", Quota(12)));

        var saved = Assert.Single(store.GetAgentSamples("codex", Start, Start));
        Assert.Equal((Start, UsageSource.Stored), (saved.AsOf, saved.Source));
        Assert.Equal(
            codex.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)),
            saved.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)));
        var quota = Assert.Single(Assert.Single(store.GetAgentSamples("github-copilot", Start, Start)).Quotas);
        Assert.Equal(("Premium requests", 12.0), (quota.Label, quota.Percent));
        // Claude Code's plan isn't theirs.
        Assert.Null(store.GetLatestSample());
    }

    [Fact]
    public void An_agents_reading_is_saved_only_when_it_changed_and_a_minute_has_passed()
    {
        var store = Open();

        Assert.True(store.AddAgentSample("codex", AgentReading(20)));
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.False(store.AddAgentSample("codex", AgentReading(20)));
        Assert.True(store.AddAgentSample("codex", AgentReading(21)));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(store.AddAgentSample("codex", AgentReading(22)));
        // Each agent's minute is its own.
        Assert.True(store.AddAgentSample("github-copilot", Quota(5)));

        Assert.Equal([20.0, 21.0], store.GetAgentSamples("codex", DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Select(s => s.Session!.Percent));
    }

    [Fact]
    public void An_agents_latest_reading_is_read_back_after_a_restart()
    {
        var store = Open();
        store.AddAgentSample("codex", AgentReading(20));
        _time.Advance(TimeSpan.FromMinutes(5));
        store.AddAgentSample("codex", AgentReading(25, weekly: 40));
        store.Dispose();
        _stores.Remove(store);

        var reopened = Open();

        var latest = reopened.GetLatestAgentSample("codex");
        Assert.NotNull(latest);
        Assert.Equal((Start.AddMinutes(5), 25.0, 40.0), (latest.AsOf, latest.Session!.Percent, latest.WeeklyAll!.Percent));
        Assert.Null(reopened.GetLatestAgentSample("github-copilot"));
        // The same reading again isn't saved twice.
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.False(reopened.AddAgentSample("codex", AgentReading(25, weekly: 40)));
    }

    [Fact]
    public void An_agents_past_windows_are_the_peaks_of_those_that_reset()
    {
        var store = Open();
        var first = Start.AddHours(1);
        var second = Start.AddHours(6);
        store.AddAgentSample("codex", AgentReading(30, first, weekly: 10));
        _time.Advance(TimeSpan.FromMinutes(30));
        store.AddAgentSample("codex", AgentReading(70, first, weekly: 12));
        _time.Advance(TimeSpan.FromMinutes(40));
        store.AddAgentSample("codex", AgentReading(5, second, weekly: 13));

        Assert.Equal([new WindowPeak(first, 70)], store.GetAgentPastWindows("codex", LimitKind.Session, _time.GetUtcNow()));
        Assert.Empty(store.GetAgentPastWindows("codex", LimitKind.WeeklyAll, _time.GetUtcNow()));
        Assert.Empty(store.GetAgentPastWindows("github-copilot", LimitKind.Session, _time.GetUtcNow()));
        _time.Advance(TimeSpan.FromHours(6));
        Assert.Equal(
            [new WindowPeak(second, 5), new WindowPeak(first, 70)],
            store.GetAgentPastWindows("codex", LimitKind.Session, _time.GetUtcNow()));
    }

    [Fact]
    public void Pruning_and_clearing_take_the_agents_readings_too()
    {
        var store = Open();
        store.AddAgentSample("codex", AgentReading(10));
        _time.Advance(TimeSpan.FromDays(2));
        store.AddAgentSample("codex", AgentReading(11));

        store.Prune(TimeSpan.FromDays(1));
        Assert.Equal(11, Assert.Single(store.GetAgentSamples("codex", DateTimeOffset.MinValue, DateTimeOffset.MaxValue)).Session!.Percent);

        _time.Advance(TimeSpan.FromMinutes(5));
        store.AddAgentSample("codex", AgentReading(12));
        store.ClearThrough(Start.AddDays(2));
        Assert.Equal(12, Assert.Single(store.GetAgentSamples("codex", DateTimeOffset.MinValue, DateTimeOffset.MaxValue)).Session!.Percent);

        store.Clear();
        Assert.Null(store.GetLatestAgentSample("codex"));
        Assert.True(store.AddAgentSample("codex", AgentReading(12)));
    }

    [Fact]
    public void A_history_from_before_accounts_is_upgraded_and_its_turns_are_the_Default_accounts()
    {
        var store = Open();
        store.AddTurns([new TurnRecord(Start, "tab-1", null, "fable", 1, 1, 1, 1, 0.5, "/work/api")]);
        store.Dispose();
        // Version 4 had no account column.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE old_turns AS SELECT id, timestamp, tab_id, session_id, model, input, output, cache_write, cache_read, cost_usd, project FROM turns;
                DROP TABLE turns; ALTER TABLE old_turns RENAME TO turns; PRAGMA user_version = 4;
                """;
            command.ExecuteNonQuery();
        }

        var upgraded = Open();
        upgraded.AddTurns([new TurnRecord(Start.AddMinutes(1), "tab-2", null, "fable", 1, 0, 0, 0, 0.25, "/work/api", "work")]);

        Assert.Equal(0.5, upgraded.GetSpend(null, DateTimeOffset.MinValue), precision: 6);
        Assert.Equal(0.25, upgraded.GetSpend("work", DateTimeOffset.MinValue), precision: 6);
    }

    [Fact]
    public void Tokens_by_tab_carry_each_tabs_last_known_name()
    {
        var store = Open();
        // A tab without turns gets no name stored.
        store.SetTabName("tab-2", "not used yet");
        store.AddTurns(
        [
            new TurnRecord(Start, "tab-1", "s1", "fable", 100, 0, 0, 0, 0.1),
            new TurnRecord(Start, "tab-2", "s2", "fable", 50, 0, 0, 0, 0.1),
        ]);

        store.SetTabName("tab-1", "api");
        store.SetTabName("tab-1", "refactor auth");

        Assert.Equal(
            [("tab-1", "refactor auth"), ("tab-2", null)],
            store.GetTokensByTab(Start.AddHours(-5)).Select(s => (s.TabId, s.Name)));
    }

    [Fact]
    public void Prune_and_clear_drop_the_names_of_tabs_with_no_turns_left()
    {
        var store = Open();
        store.AddTurns([new TurnRecord(Start, "old", null, "fable", 1, 1, 1, 1, 0)]);
        store.SetTabName("old", "an old tab");
        _time.Advance(TimeSpan.FromDays(2));
        store.AddTurns([new TurnRecord(_time.GetUtcNow(), "new", null, "fable", 1, 1, 1, 1, 0)]);
        store.SetTabName("new", "a new tab");

        Assert.Equal(1, store.Prune(TimeSpan.FromDays(1)));

        // The old tab's name went with its turns, so a turn under its id again starts unnamed.
        store.AddTurns([new TurnRecord(_time.GetUtcNow(), "old", null, "fable", 1, 1, 1, 1, 0)]);
        Assert.Equal(
            [("new", "a new tab"), ("old", null)],
            store.GetTokensByTab(DateTimeOffset.MinValue).Select(s => (s.TabId, s.Name)));

        store.Clear();
        store.AddTurns([new TurnRecord(_time.GetUtcNow(), "new", null, "fable", 1, 1, 1, 1, 0)]);
        Assert.Null(Assert.Single(store.GetTokensByTab(DateTimeOffset.MinValue)).Name);
    }

    [Fact]
    public void A_history_from_before_tab_names_is_upgraded_and_keeps_its_turns()
    {
        var store = Open();
        store.AddTurns([new TurnRecord(Start, "tab-1", "s1", "fable", 1, 2, 3, 4, 0.5)]);
        store.Dispose();
        // The first version of the file had no names.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE tabs; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        var upgraded = Open();

        var sum = Assert.Single(upgraded.GetTokensByTab(DateTimeOffset.MinValue));
        Assert.Equal(("tab-1", 10L, (string?)null), (sum.TabId, sum.Total, sum.Name));
        upgraded.SetTabName("tab-1", "refactor auth");
        Assert.Equal("refactor auth", Assert.Single(upgraded.GetTokensByTab(DateTimeOffset.MinValue)).Name);
    }

    // ---- Sharing across machines (DESIGN.md §6) --------------------------------------------------------------------

    [Fact]
    public void Samples_another_machine_shared_are_imported_once_and_never_shared_again()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        var theirs = new[] { Shared(Start.AddMinutes(-2), 8), Shared(Start.AddMinutes(1), 12) };

        Assert.Equal(2, store.ImportSamples("machine-2", theirs));
        Assert.Equal(0, store.ImportSamples("machine-2", theirs));

        // The charts see every machine's readings, in time order; only this machine's own are shared.
        Assert.Equal([8, 10, 12], store.GetSamples(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Select(s => s.SessionPercent));
        Assert.Equal([10], store.GetOwnSamples(DateTimeOffset.MinValue).Select(s => s.SessionPercent));
        Assert.Equal(12, store.GetLatestSample()?.SessionPercent);

        // Newer readings come in; older ones it already had don't.
        Assert.Equal(1, store.ImportSamples("machine-2", [.. theirs, Shared(Start.AddMinutes(5), 15)]));
    }

    [Fact]
    public void Samples_from_the_future_wait_until_their_time_has_come()
    {
        // A machine whose clock runs ahead: imported now, its sample would move the mark past everything it sends once
        // its clock is put right, and stand as the newest reading.
        var store = Open();
        var ahead = Shared(Start.AddHours(1), 50);

        Assert.Equal(0, store.ImportSamples("machine-2", [ahead]));
        Assert.Equal(1, store.ImportSamples("machine-2", [Shared(Start.AddMinutes(-1), 20), ahead]));
        Assert.Equal(20, store.GetLatestSample()?.SessionPercent);

        _time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, store.ImportSamples("machine-2", [ahead]));
    }

    [Fact]
    public void A_clock_set_back_doesnt_stop_samples_being_written()
    {
        var store = Open();
        Assert.True(store.AddSample(Snapshot(10)));

        _time.AdjustTime(Start.AddHours(-3));
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.True(store.AddSample(Snapshot(12)));
    }

    [Fact]
    public void Another_machines_readings_dont_count_as_this_machines_last_one()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        store.ImportSamples("machine-2", [Shared(Start.AddMinutes(1), 12)]);
        store.Dispose();
        _time.Advance(TimeSpan.FromMinutes(2));

        // Reopened, a reading of 12 here is still a change from this machine's 10.
        Assert.True(Open().AddSample(Snapshot(12)));
    }

    [Fact]
    public void Cleared_history_isnt_imported_again()
    {
        var store = Open();
        var theirs = new[] { Shared(Start.AddMinutes(-2), 8) };
        store.ImportSamples("machine-2", theirs);

        store.Clear();

        Assert.Equal(0, store.ImportSamples("machine-2", theirs));
        Assert.Equal(0, store.ImportSamples("machine-3", [Shared(Start.AddMinutes(-1), 9)]));
        Assert.Equal(1, store.ImportSamples("machine-3", [Shared(Start.AddMinutes(1), 9)]));
    }

    [Fact]
    public void A_history_from_before_sharing_is_upgraded_and_its_samples_are_this_machines()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        store.Dispose();
        // Version 2 had no machine column and no imports.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE old_samples AS SELECT id, timestamp, session_percent, session_resets_at, weekly_percent, weekly_resets_at, models FROM samples;
                DROP TABLE samples; ALTER TABLE old_samples RENAME TO samples; DROP TABLE imports; PRAGMA user_version = 2;
                """;
            command.ExecuteNonQuery();
        }

        var upgraded = Open();

        Assert.Equal([10], upgraded.GetOwnSamples(DateTimeOffset.MinValue).Select(s => s.SessionPercent));
        Assert.Equal(1, upgraded.ImportSamples("machine-2", [Shared(Start.AddMinutes(1), 12)]));
    }

    [Fact]
    public void Prune_deletes_records_older_than_the_retention()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        store.AddTurns([new TurnRecord(Start, "tab-1", null, "fable", 1, 1, 1, 1, 0)]);
        _time.Advance(TimeSpan.FromDays(2));
        store.AddSample(Snapshot(11));
        store.AddTurns([new TurnRecord(_time.GetUtcNow(), "tab-1", null, "fable", 1, 1, 1, 1, 0)]);

        Assert.Equal(0, store.Prune(null));
        Assert.Equal(0, store.Prune(TimeSpan.FromDays(30)));
        Assert.Equal(2, store.Prune(TimeSpan.FromDays(1)));

        Assert.Equal(11, Assert.Single(store.GetSamples(DateTimeOffset.MinValue, DateTimeOffset.MaxValue)).SessionPercent);
        Assert.Single(store.GetTurns(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
    }

    [Fact]
    public void Clear_deletes_everything_and_the_next_sample_is_saved_at_once()
    {
        var store = Open();
        store.AddSample(Snapshot(10));
        store.AddTurns([new TurnRecord(Start, "tab-1", null, "fable", 1, 1, 1, 1, 0)]);

        store.Clear();

        Assert.Null(store.GetLatestSample());
        Assert.Empty(store.GetTurns(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
        Assert.Empty(store.GetTokensByTab(DateTimeOffset.MinValue));
        Assert.True(store.AddSample(Snapshot(10)));
    }

    [Fact]
    public void A_file_that_is_not_a_database_is_kept_aside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        File.WriteAllText(DatabasePath, string.Concat(Enumerable.Repeat("This is not a database. ", 200)));

        var store = Open();

        Assert.True(store.AddSample(Snapshot(10)));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(DatabasePath)!, "usage.db.*.bad"));
    }

    [Fact]
    public void A_database_damaged_past_its_header_is_found_when_opened_and_kept_aside()
    {
        // Opening reads only the header; without a check, every later write would fail and the history quietly stop.
        var store = Open();
        store.AddTurns(Enumerable.Range(0, 400).Select(i => new TurnRecord(Start.AddSeconds(i), $"tab-{i}", "s1", "claude-fable-5", 1, 2, 3, 4, 0.5)));
        store.Dispose();
        _stores.Remove(store);
        using (var file = new FileStream(DatabasePath, FileMode.Open, FileAccess.Write))
        {
            Assert.True(file.Length > 4096 * 3);
            // The page headers of the tables' pages: their structure, not just their contents.
            for (var page = 1; page * 4096 < file.Length; page++)
            {
                file.Position = page * 4096;
                file.Write(Enumerable.Repeat((byte)0xA5, 16).ToArray());
            }
        }

        var reopened = Open();

        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(DatabasePath)!, "usage.db.*.bad"));
        Assert.Empty(reopened.GetTurns(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
        Assert.True(reopened.AddSample(Snapshot(10)));
    }

    [Fact]
    public void A_disposed_store_refuses_calls()
    {
        var store = Open();
        store.Dispose();

        Assert.Throws<ObjectDisposedException>(() => store.GetLatestSample());
    }

    private UsageStore Open()
    {
        var store = new UsageStore(DatabasePath, _time);
        _stores.Add(store);
        return store;
    }

    private UsageSnapshot Snapshot(double session, DateTimeOffset? resetsAt = null, double? weekly = null, double? fable = null) =>
        UsageFixtures.Snapshot(_time.GetUtcNow(), session, resetsAt, weekly, fable);

    /// <summary>A reading as Codex reports it: its session and, if given, its week.</summary>
    private UsageSnapshot AgentReading(double session, DateTimeOffset? resetsAt = null, double? weekly = null)
    {
        List<LimitReading> limits = [new(LimitKind.Session, "Session", session, resetsAt ?? Start.AddHours(5), null, true)];
        if (weekly is { } week)
        {
            limits.Add(new(LimitKind.WeeklyAll, "Weekly", week, Start.AddDays(5), null, true));
        }
        return new UsageSnapshot(limits, _time.GetUtcNow(), UsageSource.RateLimitEvent);
    }

    /// <summary>A reading as Copilot reports it: its premium requests for the month.</summary>
    private UsageSnapshot Quota(double percent) =>
        new([new LimitReading(LimitKind.Quota, "Premium requests", percent, Start.AddDays(3), null, true)], _time.GetUtcNow(), UsageSource.GetUsage);

    private static UsageSample Shared(DateTimeOffset at, double session) => new(at, session, UsageFixtures.SessionResetsAt, 40, UsageFixtures.WeekResetsAt, []);
}
