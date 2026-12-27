using System.Text.Json.Nodes;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Auth;
using Deventry.Usage;

namespace Deventry.App.Tests;

/// <summary>
/// The Usage window by agent (DESIGN.md §6, "Each agent's usage"): it opens on the selected tab's agent, lists every agent
/// in use, shows one agent's own window and week or a card for each, and adds every agent's turns up by agent at each
/// one's own prices.
/// </summary>
public class UsageWindowAgentsTests
{
    private static AuthStatus SignedIn => new(true, "claude.ai", null, "me@example.com", null, "max", null, null);

    private sealed class Setup(TabTestHarness h, UsageTracker tracker, MainWindowViewModel main) : IAsyncDisposable
    {
        public TabTestHarness H => h;

        public UsageTracker Tracker => tracker;

        public MainWindowViewModel Main => main;

        public UsagePanelViewModel Panel() => new(h.Services, tracker, main.Usage!, id => h.Shell.AllTabs.FirstOrDefault(t => t.Id == id)?.DisplayName,
            headerOf: a => main.HeaderAgents?.For(a));

        public async ValueTask DisposeAsync()
        {
            await tracker.DisposeAsync();
            await h.DisposeAsync();
        }
    }

    /// <summary>The window over the harness's tabs, Claude Code signed in to a Max plan, with the header's usage and agents.</summary>
    private static Setup Start()
    {
        var h = new TabTestHarness();
        var tracker = new UsageTracker(h.Services, new UsageStore(Path.Combine(h.Root, "usage.db"), h.Time));
        h.Services.UseUsageTracker(tracker);
        var main = new MainWindowViewModel(h.Services);
        main.Account.Status = SignedIn;
        main.UseShell(h.Shell);
        main.Usage = new UsageViewModel(h.Services, tracker);
        return new Setup(h, tracker, main);
    }

    private static async Task OpenTabAsync(Setup s, IAgentType agent)
    {
        await InlineDispatcher.RunAsync(() => s.H.Shell.OpenFolderAsync(s.H.WorkFolder, agent: agent));
        var tab = s.H.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, $"the {agent.Name} tab to start");
        // The header's meters are the selected tab's agent's, as the window's shell tells them.
        InlineDispatcher.Run(() => s.Main.Usage!.ShowAgent(s.H.Shell.SelectedAgent));
    }

    private static void CodexLimits(Setup s, int session, int week) => InlineDispatcher.Run(() => s.Tracker.OnAgentLimits(CodexAgent.Instance, CodexUsage.From(new JsonObject
    {
        ["primary"] = new JsonObject { ["usedPercent"] = session, ["windowDurationMins"] = 300, ["resetsAt"] = s.H.Time.GetUtcNow().AddHours(2).ToUnixTimeSeconds() },
        ["secondary"] = new JsonObject { ["usedPercent"] = week, ["windowDurationMins"] = 10080 },
    }, s.H.Time.GetUtcNow())!));

    [Fact]
    public async Task It_opens_on_the_selected_tabs_agent_and_all_agents_is_a_card_for_each()
    {
        await using var s = Start();
        await OpenTabAsync(s, CodexAgent.Instance);
        CodexLimits(s, 42, 12);

        using var panel = s.Panel();

        Assert.Equal(["All agents", "Claude Code", "Codex"], panel.AgentChoices.Select(c => c.Name));
        Assert.True(panel.ShowsAgentChoice);
        Assert.Same(CodexAgent.Instance, panel.SelectedAgent.Agent);
        Assert.Equal("Codex: this session (5-hour window)", panel.SessionTitle);
        Assert.Equal((true, "42%", "resets in 2h 00m"), (panel.HasSession, panel.SessionPercentText, panel.SessionResetText));
        Assert.Equal([("Weekly", "12%")], panel.WeekLimits.Select(l => (l.Label, l.PercentText)));
        Assert.True(panel.HasWeek);

        panel.SelectedAgent = panel.AgentChoices[0];

        Assert.True(panel.IsAllAgents);
        Assert.False(panel.HasSession || panel.HasWeek);
        Assert.Equal(["Claude Code", "Codex"], panel.Cards.Select(c => c.Name));
        // Claude Code hasn't been asked for its limits yet: its card says what its details in the header say.
        var claude = panel.Cards[0];
        Assert.Equal(("Max plan", false, "Claude Code hasn't said the plan's limits yet."), (claude.Plan, claude.HasLimits, claude.NoLimitsText));
        var codex = panel.Cards[1];
        Assert.Equal([("Session", "42%"), ("Week", "12%")], codex.Limits.Select(l => (l.Label, l.PercentText)));
        Assert.True(codex.HasChart);

        // A card shows that agent's window, as its own Usage window in the header does.
        codex.Pick.Execute(codex);
        Assert.Same(CodexAgent.Instance, panel.SelectedAgent.Agent);
        panel.Show(ClaudeCodeAgent.Instance);
        Assert.Equal(("Claude Code: this session (5-hour window)", false), (panel.SessionTitle, panel.HasSession));
        Assert.Equal("Claude Code hasn't said the plan's limits yet.", panel.NoLimitsText);
    }

    [Fact]
    public async Task An_agent_with_a_month_alone_has_it_on_its_card()
    {
        await using var s = Start();
        await OpenTabAsync(s, CopilotAgent.Instance);
        InlineDispatcher.Run(() => s.Tracker.OnAgentLimits(CopilotAgent.Instance, new UsageSnapshot(
            [new LimitReading(LimitKind.Monthly, "Premium requests", 29, s.H.Time.GetUtcNow().AddDays(4), null, true)], s.H.Time.GetUtcNow(), UsageSource.GetUsage)));

        using var panel = s.Panel();
        panel.SelectedAgent = panel.AgentChoices[0];

        var copilot = panel.Cards.Single(c => c.Agent == CopilotAgent.Instance);
        var month = Assert.Single(copilot.Limits);
        Assert.Equal(("Month", "29%"), (month.Label, month.PercentText));
        Assert.StartsWith("Premium requests, resets ", month.ResetText);
        Assert.Null(copilot.NoLimitsText);
        Assert.False(copilot.HasChart);
    }

    [Fact]
    public async Task With_one_agent_in_use_the_window_is_its_with_no_list()
    {
        await using var s = Start();

        using var panel = s.Panel();
        panel.Show(CodexAgent.Instance);

        Assert.Equal(["All agents", "Claude Code"], panel.AgentChoices.Select(c => c.Name));
        Assert.False(panel.ShowsAgentChoice);
        Assert.Same(ClaudeCodeAgent.Instance, panel.SelectedAgent.Agent);
        Assert.Equal("This session (5-hour window)", panel.SessionTitle);
    }

    [Fact]
    public async Task Every_agents_turns_add_up_by_agent_each_at_its_own_prices()
    {
        await using var s = Start();
        var now = s.H.Time.GetUtcNow();
        s.Tracker.Store.AddTurns(
        [
            new TurnRecord(now.AddHours(-1), "tab-claude", "s1", "claude-opus-5-5", 3_000, 500, 0, 40_000, 0.27, "/work/api"),
            new TurnRecord(now.AddMinutes(-50), "tab-codex", "s2", "gpt-5.5", 9_000, 1_000, 0, 0, 0.08, "/work/api") { Agent = CodexAgent.KindName, Turn = "t2" },
            new TurnRecord(now.AddMinutes(-40), "tab-copilot", "s3", "gpt-5.4", 6_000, 400, 0, 0, 0, "/work/api") { Agent = CopilotAgent.KindName, Turn = "t3" },
        ]);
        using var panel = s.Panel();
        await panel.RefreshAsync();

        // Their turns put Codex and Copilot in the list, though no tab of theirs is open.
        await TabTestHarness.Eventually(() => panel.AgentChoices.Count == 4, "every agent with turns in the list");
        Assert.Same(ClaudeCodeAgent.Instance, panel.SelectedAgent.Agent);
        // Claude Code's own turns, at Anthropic's prices.
        Assert.EndsWith("about $0.27 · 1 turn in 1 tab", panel.TotalsText, StringComparison.Ordinal);
        Assert.StartsWith("Costs are Claude Code's tokens at Anthropic's list prices", panel.CostNote, StringComparison.Ordinal);
        Assert.False(panel.HasAgentRows);

        panel.SelectedAgent = panel.AgentChoices[0];
        await panel.RefreshAsync();

        Assert.EndsWith(", of 3 agents", panel.TotalsText, StringComparison.Ordinal);
        Assert.True(panel.HasAgentRows);
        Assert.Equal(
            [
                ("Claude Code", "1 turn", "in your Max plan · about $0.27 at list price"),
                ("Codex", "1 turn", "about $0.08"),
                ("GitHub Copilot", "1 turn", "not reported"),
            ],
            panel.AgentRows.Select(r => (r.Name, r.Turns, r.Cost)));
        Assert.All(panel.AgentRows, r => Assert.StartsWith("since ", r.Since, StringComparison.Ordinal));
        // Each tab's row says its agent, and Copilot's has no cost to say.
        Assert.Equal(["IconAgentClaudeCode", "IconAgentCodex", "IconAgentCopilot"], panel.Tabs.Select(t => t.IconKey));
        Assert.Equal("–", panel.Tabs.Single(t => t.IconKey == "IconAgentCopilot").Cost);
        // Their turns say no calls, so the findings are Claude Code's alone.
        Assert.Equal("Codex and GitHub Copilot say each turn's total, not each call's, so the findings, such as an expired cache, are Claude Code's alone.", panel.FindingsNote);

        panel.Show(CopilotAgent.Instance);
        await panel.RefreshAsync();

        Assert.EndsWith("1 turn in 1 tab", panel.TotalsText, StringComparison.Ordinal);
        Assert.DoesNotContain("$", panel.TotalsText, StringComparison.Ordinal);
        Assert.Equal("GitHub Copilot doesn't price its usage by the token, so it has no costs here.", panel.CostNote);
        Assert.Equal("Copilot hasn't said its premium requests this month.", panel.NoLimitsText);
    }

    [Fact]
    public async Task An_agents_limits_are_kept_so_the_next_launch_shows_them()
    {
        await using var s = Start();
        CodexLimits(s, 42, 12);
        await TabTestHarness.Eventually(() => s.Tracker.Store.GetLatestSample(CodexAgent.KindName) is not null, "Codex's reading in the history");

        // The next launch's tracker, on the same history.
        await using var next = new UsageTracker(s.H.Services, new UsageStore(Path.Combine(s.H.Root, "usage.db"), s.H.Time));

        Assert.Equal(42, next.ReadingOf(CodexAgent.Instance)?.Session?.Percent);
        Assert.Equal(12, next.ReadingOf(CodexAgent.Instance)?.WeeklyAll?.Percent);
    }
}
