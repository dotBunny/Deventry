using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>
/// Each agent's updates (DESIGN.md §12, "Each agent's updates"): <b>Install them automatically</b>, and an agent besides
/// Claude Code with its own checks and badge.
/// </summary>
public class AgentUpdatesTests
{
    private static readonly Version Old = new(2, 1, 284);
    private static readonly Version New = new(2, 1, 290);

    [Fact]
    public async Task Installing_automatically_installs_what_a_check_finds_and_says_so_once()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.LastAutomaticInstall is { IsCompleted: true }, "the update to install itself");

        Assert.Single(updater.Updates);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
        Assert.False(updates.HasBadge);
        // Not "is ready, update it" first: only that it's installed.
        var shown = Assert.Single(h.Notifier.Shown);
        Assert.Equal("Claude Code 2.1.290 is installed", shown.Title);

        await h.Services.ClaudeUpdates.CheckNowAsync();
        Assert.Single(h.Notifier.Shown);
    }

    [Fact]
    public async Task Installing_automatically_waits_for_the_next_launch_where_WinGet_cant_replace_a_running_program()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.WinGet, Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);
        await h.OpenTabAsync();

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.IsUpdateScheduled, "the update to wait for the next launch");

        Assert.Empty(updater.Updates);
        Assert.True(h.Services.State.Agents.Get<AgentState>(AgentKinds.ClaudeCode).UpdateOnNextLaunch);
        Assert.True(updates.IsUpdateScheduled);
    }

    [Fact]
    public async Task An_update_that_failed_by_itself_isnt_tried_by_itself_again()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, UpdateFails = true };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();
        await TabTestHarness.Eventually(() => h.Services.ClaudeUpdates.LastAutomaticInstall is { IsCompleted: true }, "the update to fail");
        await h.Services.ClaudeUpdates.CheckNowAsync();

        Assert.Single(updater.Updates);
        Assert.Equal(New, h.Services.ClaudeUpdates.AutomaticFailedVersion);
        // Still offered, and announced, for the user to try.
        Assert.True(updates.HasBadge);
        Assert.True(updates.CanUpdateNow);
        Assert.Contains("Failed to install native update", updates.ResultText);
    }

    [Fact]
    public async Task Telling_only_installs_nothing_by_itself()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Null(h.Services.ClaudeUpdates.LastAutomaticInstall);
        Assert.Empty(updater.Updates);
        Assert.True(updates.HasBadge);
        Assert.Equal("Claude Code 2.1.290 is ready", Assert.Single(h.Notifier.Shown).Title);
    }

    [Fact]
    public async Task Another_agent_found_gets_update_checks_and_a_badge_of_its_own()
    {
        await using var h = new TabTestHarness();
        var codexUpdater = new FakeClaudeUpdater(new Version(0, 170, 0)) { Available = new Version(0, 179, 0) };
        h.Services.UpdaterFactory = (agent, _) => agent.Kind == CodexAgent.KindName ? codexUpdater : null;
        var added = h.Services.UpdatesFor(CodexAgent.Instance);
        Assert.False(added.IsAvailable);
        var codex = h.Services.Agents.Codex();

        codex.UseInstall(new CodexInstall("codex", new Version(0, 170, 0)));
        codex.UseSessionFactory(h.CodexFactory);

        Assert.True(added.IsAvailable);
        Assert.Same(added, h.Services.UpdatesFor(CodexAgent.Instance));
        Assert.Null(h.Services.ClaudeUpdates);
        using var updates = new AgentUpdateViewModel(h.Services, added, () => h.Shell.RunningVersions(CodexAgent.Instance));
        await added.CheckNowAsync();

        Assert.Equal("Codex 0.179.0 is ready", updates.BadgeText);
        Assert.StartsWith("Codex 0.179.0 is out. You have 0.170.0.", updates.DetailText);
        Assert.Equal("What's new in Codex", updates.ChangelogText);
        await updates.OpenChangelogCommand.ExecuteAsync(null);
        Assert.Equal(["https://github.com/openai/codex/releases"], h.Platform.OpenedUrls);
        // Codex's own, apart from Claude Code's.
        Assert.Equal("0.179.0", h.Services.State.Agents.Get<AgentState>(CodexAgent.KindName).NotifiedUpdate);
    }

    [Fact]
    public async Task A_copy_Deventry_cant_update_is_announced_with_how_to_update_it()
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.None, Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.True(updates.HasBadge);
        Assert.False(updates.CanUpdateNow);
        Assert.True(updates.HasNote);
        Assert.Equal("See how to update it in Deventry.", Assert.Single(h.Notifier.Shown).Body);
        Assert.Null(h.Services.ClaudeUpdates.LastAutomaticInstall);
    }

    [Fact]
    public async Task Dont_check_still_allows_a_manual_check_but_no_badge_notification_or_install()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Off, updater);
        using var updates = Updates(h);
        h.Services.ClaudeUpdates!.Start();

        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        Assert.Equal(1, updater.Checks);
        Assert.True(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
        Assert.Empty(h.Notifier.Shown);
        Assert.Empty(updater.Updates);
    }

    [Fact]
    public async Task A_failed_check_installs_nothing_by_itself_but_an_update_can_be_tried()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, CheckError = "Couldn't check this install." };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);

        await h.Services.ClaudeUpdates!.CheckNowAsync();

        Assert.Contains(updater.CheckError, updates.CheckStatusText);
        Assert.True(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
        Assert.Null(h.Services.ClaudeUpdates.LastAutomaticInstall);
        Assert.Empty(updater.Updates);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task An_update_scheduled_for_launch_runs_unless_its_known_to_be_up_to_date(bool known, bool newer, bool installs)
    {
        var updater = new FakeClaudeUpdater(Old) { Kind = AgentUpdateKind.WinGet, Available = New };
        await using var h = new TabTestHarness(updater: updater);
        var service = h.Services.ClaudeUpdates!;
        await service.CheckNowAsync();
        service.ScheduleUpdateOnNextLaunch();
        updater.KnowsLatest = known;
        updater.Installed = newer ? Old : New;

        await service.RunLaunchUpdateAsync();

        Assert.Equal(2, updater.Checks);
        Assert.Equal(installs ? 1 : 0, updater.Updates.Count);
        Assert.False(service.IsUpdateScheduled);
    }

    [Fact]
    public async Task An_agent_that_was_gone_after_its_update_is_found_again_by_the_next_check()
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);
        var service = h.Services.UpdatesFor(ClaudeCodeAgent.Instance);
        var isThere = false;
        h.Services.Agents.ClaudeCode().Locate = _ => Task.FromResult(isThere
            ? new ClaudeLocateResult(new ClaudeInstall("claude", New), null, null)
            : new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "'claude' doesn't exist.", "claude"));

        // It installs by itself, and the new program isn't in its place yet the first time.
        service.Start();
        await TabTestHarness.Eventually(() => service.LastAutomaticInstall is { IsCompleted: true }, "the update to install itself");
        Assert.False(h.Services.Agents.ClaudeCode().IsReady);

        isThere = true;
        h.Time.Advance(AgentUpdateService.LookAgainAfter);

        await TabTestHarness.Eventually(() => h.Services.Agents.ClaudeCode().IsReady, "Claude Code to be found again");
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
    }

    [Fact]
    public async Task An_update_that_failed_by_itself_isnt_tried_again_once_a_lost_agent_is_found()
    {
        // The update says it worked and installs nothing, and the program isn't there just after it.
        var updater = new FakeClaudeUpdater(Old) { Available = New, InstallerHas = Old };
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Install, updater);
        using var updates = Updates(h);
        var service = h.Services.UpdatesFor(ClaudeCodeAgent.Instance);
        var isThere = false;
        h.Services.Agents.ClaudeCode().Locate = _ => Task.FromResult(isThere
            ? new ClaudeLocateResult(new ClaudeInstall("claude", Old), null, null)
            : new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "'claude' doesn't exist.", "claude"));
        service.Start();
        await TabTestHarness.Eventually(() => service.LastAutomaticInstall is { IsCompleted: true }, "the update to run by itself");
        var checks = updater.Checks;

        isThere = true;
        h.Time.Advance(AgentUpdateService.LookAgainAfter);
        await TabTestHarness.Eventually(() => updater.Checks > checks && !updates.IsBusy, "the check once it's found again");

        Assert.Single(updater.Updates);
        Assert.True(updates.CanUpdateNow);
    }

    /// <summary>
    /// A program just updated can be slow to say its version, as while it's scanned for viruses. Its tabs, its sign-in and
    /// Claude Code's utility session go on with it meanwhile.
    /// </summary>
    [Theory]
    [InlineData(AgentKinds.ClaudeCode)]
    [InlineData("codex")]
    [InlineData("copilot")]
    [InlineData("antigravity")]
    public async Task An_agent_whose_program_doesnt_answer_once_can_still_start_tabs(string kind)
    {
        await using var h = new TabTestHarness();
        var found = await LocatedAsync(h, kind, "/bin/agent", Old);
        Assert.True(found.IsReady);

        await LocatedAsync(h, kind, "/bin/agent", null);

        Assert.True(found.IsReady);
        Assert.Equal(new AgentInstall("/bin/agent", Old), found.Installation.Current);
        Assert.True(found.Installation.DidNotAnswer);

        await LocatedAsync(h, kind, "/bin/agent", New);
        Assert.Equal(new AgentInstall("/bin/agent", New), found.Installation.Current);
        Assert.False(found.Installation.DidNotAnswer);

        // Another program that doesn't answer never worked: Settings names it now, so the old one isn't used in its place.
        await LocatedAsync(h, kind, "/other/agent", null);
        Assert.False(found.IsReady);
        Assert.Null(found.Installation.Current);
        Assert.False(found.Installation.DidNotAnswer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_update_whose_program_is_slow_to_answer_is_installed_all_the_same(bool saysItsVersion)
    {
        var updater = new FakeClaudeUpdater(Old) { Available = New, SaysVersionAfterUpdate = saysItsVersion };
        await using var h = new TabTestHarness(updater: updater);
        using var updates = Updates(h);
        var service = h.Services.UpdatesFor(ClaudeCodeAgent.Instance);
        var runtime = h.Services.Agents.ClaudeCode();
        var answers = false;
        runtime.Locate = _ => Task.FromResult(answers
            ? new ClaudeLocateResult(new ClaudeInstall("claude", New), null, null, "claude")
            : new ClaudeLocateResult(null, ClaudeInstallProblem.VersionUnreadable, "Running 'claude --version' failed.", "claude"));
        service.Start();
        await TabTestHarness.Eventually(() => updates.CanUpdateNow, "the update to be offered");

        await InlineDispatcher.RunAsync(() => updates.UpdateNowCommand.ExecuteAsync(null));

        Assert.True(runtime.IsReady);
        Assert.Null(service.UpToDateVersion);
        Assert.Null(service.NotInstallableVersion);
        Assert.DoesNotContain("up to date", updates.ResultText, StringComparison.Ordinal);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);

        // It's looked for again soon rather than hours later, for the version the program found has.
        answers = true;
        h.Time.Advance(AgentUpdateService.LookAgainAfter);
        await TabTestHarness.Eventually(() => runtime.Install?.Version == New, "Claude Code to say its version");
    }

    [Fact]
    public async Task A_lost_agent_is_looked_for_again_with_Dont_check_and_not_checked()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(s => s.Agents.ClaudeCode().Updates = AgentUpdateMode.Off, updater);
        using var updates = Updates(h);
        var service = h.Services.UpdatesFor(ClaudeCodeAgent.Instance);
        var isThere = false;
        h.Services.Agents.ClaudeCode().Locate = _ => Task.FromResult(isThere
            ? new ClaudeLocateResult(new ClaudeInstall("claude", Old), null, null, "claude")
            : new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "'claude' doesn't exist.", "claude"));
        service.Start();
        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));
        Assert.False(h.Services.Agents.ClaudeCode().IsReady);

        isThere = true;
        h.Time.Advance(AgentUpdateService.LookAgainAfter);

        await TabTestHarness.Eventually(() => h.Services.Agents.ClaudeCode().IsReady && !updates.IsBusy, "Claude Code to be found again");
        Assert.Equal(0, updater.Checks);
        Assert.Equal("Automatic checks are off.", updates.CheckStatusText);
    }

    [Fact]
    public async Task An_agent_that_isnt_found_has_no_version_to_compare_with_the_last_tested()
    {
        await using var h = new TabTestHarness();

        foreach (var agent in AgentsService.AllTypes)
        {
            using var updates = new AgentUpdateViewModel(h.Services, h.Services.UpdatesFor(agent), () => []);

            Assert.Equal($"{agent.Name} isn't found yet.", updates.VersionText);
        }
    }

    [Fact]
    public async Task Found_again_at_the_same_program_keeps_its_checks()
    {
        var updater = new FakeClaudeUpdater(Old);
        await using var h = new TabTestHarness(updater: updater);
        var first = h.Services.ClaudeUpdates;

        h.Services.UseInstall(new ClaudeInstall("claude", New));

        Assert.Same(first, h.Services.ClaudeUpdates);
        Assert.Equal(New, h.Services.InstalledClaudeVersion);
    }

    /// <summary>The agent's runtime once it has looked and found its program at <paramref name="path"/>, whose version is null when it doesn't say.</summary>
    private static async Task<IAgentRuntime> LocatedAsync(TabTestHarness h, string kind, string path, Version? version)
    {
        const string Silent = "It didn't say its version.";
        h.Services.Agents.ClaudeCode().Locate = _ => Task.FromResult(version is null
            ? new ClaudeLocateResult(null, ClaudeInstallProblem.VersionUnreadable, Silent, path)
            : new ClaudeLocateResult(new ClaudeInstall(path, version), null, null, path));
        h.Services.Agents.Codex().Find = _ => Task.FromResult(version is null
            ? new CodexLocateResult(null, CodexInstallProblem.VersionUnreadable, Silent, path)
            : new CodexLocateResult(new CodexInstall(path, version), null, null, path));
        h.Services.Agents.Copilot().Find = _ => Task.FromResult(version is null
            ? new CopilotLocateResult(null, CopilotInstallProblem.VersionUnreadable, Silent, path)
            : new CopilotLocateResult(new CopilotInstall(path, version), null, null, path));
        h.Services.Agents.Antigravity().Find = _ => Task.FromResult(version is null
            ? new AntigravityLocateResult(null, AntigravityInstallProblem.VersionUnreadable, Silent, path)
            : new AntigravityLocateResult(new AntigravityInstall(path, version), null, null, path));
        var runtime = h.Services.Agents.All.Single(r => r.Type.Kind == kind);
        await InlineDispatcher.RunAsync(() => AgentsService.LocateAsync(h.Services, runtime));
        return runtime;
    }

    private static AgentUpdateViewModel Updates(TabTestHarness h)
    {
        var viewModel = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => h.Shell.RunningVersions(ClaudeCodeAgent.Instance));
        h.Shell.RunningVersionsChanged += viewModel.Refresh;
        return viewModel;
    }
}
