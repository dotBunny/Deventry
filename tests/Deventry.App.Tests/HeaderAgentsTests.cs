using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Auth;
using Deventry.Core.Tests.Support;
using Deventry.Usage;

namespace Deventry.App.Tests;

/// <summary>
/// The header's agents (DESIGN.md §6, "The header's agents"): those in use at its right, a card for one and a stack of
/// lines for more, capped at four with the rest under +N more; each one's status, usage and details; and each one's part
/// of the header's left side.
/// </summary>
public class HeaderAgentsTests
{
    private const string GitHubSummary = "https://www.githubstatus.com/api/v2/summary.json";

    private static AuthStatus SignedIn => new(true, "claude.ai", null, "me@example.com", null, "max", null, null);

    /// <summary>The window over the harness's tabs, Claude Code signed in, with the header's agents.</summary>
    private static MainWindowViewModel Window(TabTestHarness h)
    {
        var main = new MainWindowViewModel(h.Services);
        main.Account.Status = SignedIn;
        main.UseShell(h.Shell);
        return main;
    }

    private static async Task<TabViewModel> OpenTabAsync(TabTestHarness h, IAgentType agent)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: agent));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, $"the {agent.Name} tab to start");
        return tab;
    }

    [Fact]
    public async Task One_agent_in_use_is_a_card_and_a_second_makes_a_stack_with_the_selected_tabs_marked()
    {
        await using var h = new TabTestHarness();
        var main = Window(h);
        var agents = main.HeaderAgents!;

        Assert.True(agents.IsSolo);
        var claude = Assert.IsType<ClaudeCodeHeaderViewModel>(agents.Solo);
        Assert.Equal(("Max plan", "me@example.com"), (claude.PlanText, claude.AccountName));

        await OpenTabAsync(h, CodexAgent.Instance);

        await TabTestHarness.Eventually(() => agents.IsStack, "the stack");
        Assert.Equal(["Claude Code", "Codex"], agents.Lines.OfType<AgentHeaderViewModel>().Select(a => a.Name));
        Assert.Null(agents.More);
        // The Codex tab is selected: its line is marked, and the header's left side is Codex's.
        Assert.Equal([false, true], agents.Lines.OfType<AgentHeaderViewModel>().Select(a => a.IsSelected));
        Assert.Same(main.Usage, main.HeaderUsage);
    }

    [Fact]
    public async Task Past_four_the_stack_keeps_the_selected_then_those_that_need_you_then_those_with_tabs()
    {
        await using var h = new TabTestHarness();
        var main = Window(h);
        // Six agents, the three there are, twice over: in use, one signed out with a tab, and the fifth selected.
        var six = Enumerable.Range(0, 6).Select(i => new TestAgent(main, AgentsService.AllTypes[i % 3], $"Agent {i}")).ToList();
        six[2].SignedInAs = false;
        six[2].Tabs = true;
        six[4].IsSelected = true;
        using var agents = new HeaderAgentsViewModel(h.Services, six);

        // Which keep a line goes by priority; the lines stay in the App's order, so they don't jump about.
        Assert.Equal(["Agent 0", "Agent 2", "Agent 4"], agents.Lines.OfType<TestAgent>().Select(a => a.Label));
        var more = Assert.IsType<MoreAgentsViewModel>(agents.Lines[^1]);
        Assert.Same(more, agents.More);
        Assert.Equal(["Agent 1", "Agent 3", "Agent 5"], more.Folded.OfType<TestAgent>().Select(a => a.Label));
        Assert.Equal(("+3 more", "+3"), (more.Text, more.ShortText));

        // An agent that isn't in use isn't there at all.
        six[5].SignedInAs = null;
        six[5].Refresh();
        Assert.Equal(["Agent 1", "Agent 3"], agents.More!.Folded.OfType<TestAgent>().Select(a => a.Label));
    }

    [Fact]
    public async Task An_agents_limits_show_its_session_and_week_and_dim_after_an_hour()
    {
        await using var h = new TabTestHarness();
        await using var tracker = new UsageTracker(h.Services, new UsageStore(Path.Combine(h.Root, "usage.db"), h.Time));
        h.Services.UseUsageTracker(tracker);
        var main = Window(h);
        await OpenTabAsync(h, CodexAgent.Instance);
        var codex = main.HeaderAgents!.For(CodexAgent.Instance);
        var now = h.Time.GetUtcNow();

        InlineDispatcher.Run(() => tracker.OnAgentLimits(CodexAgent.Instance, new UsageSnapshot(
            [new LimitReading(LimitKind.Session, "5-hour", 22, now.AddHours(3), null, true), new LimitReading(LimitKind.WeeklyAll, "Weekly", 8, now.AddDays(4), null, true)],
            now, UsageSource.RateLimitEvent)));

        Assert.Equal(("22%", "W 8%", "22%"), (codex.BarText, codex.WeekText, codex.TighterText));
        Assert.Equal(["5-hour", "Weekly"], codex.Limits.Select(l => l.Label));
        Assert.Equal("resets in 3h 00m", codex.Limits[0].ResetText);
        Assert.Equal("92% of the week left.", codex.LimitsNote);
        Assert.False(codex.IsStale);

        h.Time.Advance(TimeSpan.FromMinutes(61));
        InlineDispatcher.Run(main.HeaderAgents.RefreshAll);

        Assert.True(codex.IsStale);
        Assert.StartsWith("as Codex said at ", codex.AsOfText);
    }

    [Fact]
    public async Task An_agent_signed_out_with_a_tab_open_says_so_and_its_details_sign_it_in_with_its_panel()
    {
        await using var h = new TabTestHarness();
        var main = Window(h);
        await OpenTabAsync(h, CodexAgent.Instance);
        // Found now, after its tab started on the harness's session.
        h.Services.Agents.Codex().Find = _ => Task.FromResult(new CodexLocateResult(new CodexInstall(Path.Combine(h.Root, "bin", "codex"), new Version(0, 169, 0)), null, null));
        await h.Services.Agents.Codex().LocateCodexAsync();
        InlineDispatcher.Run(() => h.Services.Agents.Codex().ReportSignedIn(false));
        var codex = main.HeaderAgents!.For(CodexAgent.Instance);

        Assert.True(codex.IsInUse);
        Assert.Equal(("Sign in", true, true), (codex.LineText, codex.ShowsLineText, codex.NeedsUser));

        InlineDispatcher.Run(codex.OnDetailsOpened);
        Assert.IsType<CodexSetupViewModel>(codex.SignInPanel);
        InlineDispatcher.Run(codex.OnDetailsClosed);
        Assert.Null(codex.SignInPanel);
    }

    [Fact]
    public async Task Claude_Code_signs_in_from_its_details_with_its_own_dialog()
    {
        await using var h = new TabTestHarness();
        var main = Window(h);
        var claude = main.HeaderAgents!.For(ClaudeCodeAgent.Instance);

        InlineDispatcher.Run(() => main.Account.RequireSignIn(notify: false));

        Assert.Equal((true, true), (claude.NeedsSignIn, claude.HasSignInCommand));
        InlineDispatcher.Run(claude.OnDetailsOpened);
        Assert.Null(claude.SignInPanel);
        Assert.Contains(claude.Actions, a => a.Text == "Settings");
    }

    [Fact]
    public async Task Copilots_status_is_read_once_it_is_in_use_and_its_incident_takes_the_banner()
    {
        var page = new FakeHttpHandler()
            .OnJson("https://status.claude.com/api/v2/summary.json", """{ "status": { "indicator": "none" }, "components": [ { "id": "c", "name": "Claude Code", "status": "operational" } ] }""")
            .OnJson(GitHubSummary, """
                {
                  "status": { "indicator": "major" },
                  "components": [ { "id": "cp", "name": "Copilot", "status": "major_outage" } ],
                  "incidents": [ { "id": "i1", "name": "Copilot is unavailable", "status": "investigating", "shortlink": "https://stspg.io/i1",
                                   "updated_at": "2026-12-03T10:00:00Z", "components": [ { "id": "cp", "name": "Copilot" } ] } ]
                }
                """);
        await using var h = new TabTestHarness(http: page);
        var main = Window(h);
        var copilot = h.Services.StatusOf(CopilotAgent.Instance);
        await TabTestHarness.Eventually(() => h.Services.ServiceStatus.Report is not null, "Claude's status");
        lock (page.Requests)
        {
            Assert.DoesNotContain(page.Requests, r => r.RequestUri!.ToString() == GitHubSummary);
        }
        Assert.False(copilot.IsStarted);

        await OpenTabAsync(h, CopilotAgent.Instance);

        await TabTestHarness.Eventually(() => copilot.Report is not null, "Copilot's status");
        await TabTestHarness.Eventually(() => main.ServiceStatus.ShowBanner, "the banner");
        Assert.Equal(("GitHub Copilot is having problems:", "Copilot is unavailable (investigating)"), (main.ServiceStatus.BannerTitle, main.ServiceStatus.BannerText));
        var line = main.HeaderAgents!.For(CopilotAgent.Instance);
        Assert.True(line.Status.IsOutage);
        Assert.Equal("Outage", line.Status.ShortText);

        main.ServiceStatus.DismissBannerCommand.Execute(null);
        Assert.False(main.ServiceStatus.ShowBanner);
        Assert.Equal(["i1"], h.Services.State.DismissedServiceStatuses?[CopilotAgent.KindName].IncidentIds);
        // Claude's own dismissal is untouched.
        Assert.Null(h.Services.State.DismissedServiceStatus);
    }

    [Fact]
    public async Task Codexs_status_page_has_no_feed_so_its_dot_is_unknown_and_nothing_is_asked()
    {
        var page = new FakeHttpHandler();
        await using var h = new TabTestHarness(http: page);
        var main = Window(h);

        await OpenTabAsync(h, CodexAgent.Instance);
        var codex = main.HeaderAgents!.For(CodexAgent.Instance);

        await TabTestHarness.Eventually(() => codex.Status.IsVisible, "Codex's status");
        Assert.Equal("Status unknown: no feed Deventry can read", codex.Status.ShortText);
        Assert.Equal("status.openai.com", codex.Status.PageHost);
        lock (page.Requests)
        {
            Assert.DoesNotContain(page.Requests, r => r.RequestUri!.Host.Contains("openai", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Each_agent_says_what_the_headers_left_side_shows_for_its_tabs()
    {
        await using var h = new TabTestHarness();
        await using var tracker = new UsageTracker(h.Services, new UsageStore(Path.Combine(h.Root, "usage.db"), h.Time));
        h.Services.UseUsageTracker(tracker);
        var main = Window(h);
        main.Usage = new UsageViewModel(h.Services, tracker);

        await OpenTabAsync(h, CopilotAgent.Instance);

        // Copilot has no limits to meter: its line, who it's signed in as and where its usage is.
        var line = Assert.IsType<CopilotHeaderViewModel>(main.HeaderLine);
        Assert.Same(line, main.HeaderUsage);
        Assert.True(main.ShowsHeaderLine);
        Assert.False(main.ShowsTitle || main.HasUsage);
        Assert.Equal("Copilot hasn't said its premium requests this month.", line.NoLimitsText);
        line.LimitsLink!.Command.Execute(null);
        Assert.Equal([CopilotHeaderViewModel.UsageUrl], h.Platform.OpenedUrls);
        Assert.Null(line.MainLimit);
        Assert.Same(line.LimitsLink.Command, line.LineCommand);

        // Once it has said its premium requests, they're the line's meter.
        InlineDispatcher.Run(() => tracker.OnAgentLimits(CopilotAgent.Instance, new UsageSnapshot(
            [new LimitReading(LimitKind.Monthly, "Premium requests", 29, h.Time.GetUtcNow().AddHours(5), null, true)], h.Time.GetUtcNow(), UsageSource.GetUsage)));
        Assert.True(line.HasLimits);
        Assert.Equal(("Premium requests", "29%", "resets in 5h 00m"), (line.MainLimit!.Label, line.MainLimit.PercentText, line.MainLimit.ResetText));

        await OpenTabAsync(h, AntigravityAgent.Instance);

        // Antigravity has nowhere of its own to send a click: the Usage window, on it.
        var antigravity = Assert.IsType<AntigravityHeaderViewModel>(main.HeaderLine);
        Assert.Null(antigravity.LimitsLink);
        Assert.Equal((main.Usage.OpenPanelCommand, AntigravityAgent.Instance), (antigravity.LineCommand, antigravity.LineParameter));

        await OpenTabAsync(h, ClaudeCodeAgent.Instance);

        // Claude Code's tab on the Default account: the shared meters.
        Assert.Same(main.Usage, main.HeaderUsage);
        Assert.False(main.ShowsHeaderLine);
    }

    /// <summary>An agent whose sign-in and tabs a test says, over one of the real agents' runtimes.</summary>
    private sealed class TestAgent(MainWindowViewModel window, IAgentType agent, string label) : AgentHeaderViewModel(window, agent)
    {
        public string Label => label;

        public bool? SignedInAs { get; set; } = true;

        public bool Tabs { get; set; }

        public override bool? SignedIn => SignedInAs;

        public override string? AccountName => label;

        public override string? PlanText => null;

        public override bool HasTabs => Tabs || base.HasTabs;
    }
}
