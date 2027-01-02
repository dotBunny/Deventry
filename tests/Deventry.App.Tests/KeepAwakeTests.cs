using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary>
/// Keeping the computer awake (DESIGN.md §9, "Keeping the computer awake"): Settings → General's switch, which the
/// header's cup turns on and off, only while Claude has work to finish or whenever Deventry runs.
/// </summary>
public class KeepAwakeTests
{
    private static TabTestHarness While(KeepAwakeWhen when, bool on = true) => new(s =>
    {
        s.General.KeepAwake = on;
        s.General.KeepAwakeWhen = when;
    });

    [Fact]
    public async Task Off_by_default_nothing_keeps_the_computer_awake()
    {
        Assert.False(new AppSettings().General.KeepAwake);
        Assert.Equal(KeepAwakeWhen.ClaudeHasWork, new AppSettings().General.KeepAwakeWhen);
        await using var h = new TabTestHarness();
        var tab = await h.OpenTabAsync();
        tab.ComposerText = "go";
        await tab.SendCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Working, "the turn");

        var keepAwake = h.Services.KeepAwake;
        Assert.False(h.SleepBlocker.IsBlocking);
        Assert.False(keepAwake.IsKeepingAwake);
        Assert.True(keepAwake.IsOff);
        Assert.Null(keepAwake.MenuNote);
        Assert.StartsWith("Keep this computer awake is off.", keepAwake.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whenever_Deventry_runs_it_holds_from_the_start_until_its_turned_off()
    {
        await using var h = While(KeepAwakeWhen.DeventryRuns);
        // Deventry starting with it on holds sleep off from the start, and lets go as it closes.
        var atStart = new FakeSleepBlocker();
        using (new KeepAwakeService(h.Services, atStart))
        {
            Assert.True(atStart.IsBlocking);
        }
        Assert.False(atStart.IsBlocking);
        Assert.True(atStart.IsDisposed);

        // The harness's own was made before the test's settings: saving them applies them, as a change in Settings does.
        h.Services.SaveSettings();
        var keepAwake = h.Services.KeepAwake;
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Equal(
            "Keeping this computer awake. The screen can still turn off.\nWhile Deventry runs, as Settings → General says.\nClick to let it sleep.",
            keepAwake.Tooltip);
        Assert.Null(keepAwake.MenuNote);

        keepAwake.IsOn = false;

        Assert.False(h.SleepBlocker.IsBlocking);
        Assert.False(h.Services.Settings.General.KeepAwake);

        keepAwake.IsOn = true;
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Equal([true, false, true], h.SleepBlocker.Changes);
    }

    [Fact]
    public async Task Its_words_name_the_tabs_agents()
    {
        await using var h = While(KeepAwakeWhen.ClaudeHasWork);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: Deventry.Agents.Codex.CodexAgent.Instance));
        var codex = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => codex.Status == TabStatus.Idle && codex.IsSettled, "the Codex tab to start");

        Assert.Equal("This computer can sleep: Codex has no work to finish.", h.Services.KeepAwake.MenuNote);
        Assert.Equal("Codex is done", h.Services.WhenDone.Who.IsDone);

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: Deventry.Agents.ClaudeCode.ClaudeCodeAgent.Instance));
        await TabTestHarness.Eventually(() => h.Shell.SelectedTab is { Status: TabStatus.Idle, IsSettled: true } claude && claude != codex, "the Claude Code tab to start");

        Assert.Equal("This computer can sleep: the agents have no work to finish.", h.Services.KeepAwake.MenuNote);
        Assert.Equal("The agents are done", WorkingAgents.Capitalize(h.Services.WhenDone.Who.IsDone));
        // The header's menu says it too.
        Assert.Equal(("Only while the agents have work to finish", "When the agents are done"), (h.Services.KeepAwake.WhileWorkText, h.Services.KeepAwake.WhenDoneText));
    }

    /// <summary>Restored tabs count before any of them works: who has the work follows the tabs as they come and go.</summary>
    [Fact]
    public async Task Its_words_follow_restored_tabs_before_they_work()
    {
        await using var h = While(KeepAwakeWhen.ClaudeHasWork);
        h.Services.State.Tabs =
        [
            new TabState { Id = "claude", Folder = h.WorkFolder },
            new TabState { Id = "codex", Folder = h.WorkFolder, SessionId = "codex-thread-1", Agent = Deventry.Agents.Codex.CodexAgent.KindName },
        ];
        h.Services.State.SelectedTabId = "claude";

        InlineDispatcher.Run(() => h.Shell.Restore(null));

        Assert.Equal("When the agents are done", h.Services.KeepAwake.WhenDoneText);
    }

    [Fact]
    public void With_no_tab_or_only_claude_codes_the_words_say_claude()
    {
        Assert.Equal("Claude is done", WorkingAgents.Of([]).IsDone);
        Assert.Equal("Claude has", WorkingAgents.Of([AgentsService.Default, AgentsService.Default]).Has);
        Assert.Equal("the agents need", WorkingAgents.Of(AgentsService.AllTypes).Needs);
    }

    [Fact]
    public async Task Only_while_Claude_has_work_it_holds_through_a_turn_and_lets_go_a_little_after()
    {
        await using var h = While(KeepAwakeWhen.ClaudeHasWork);
        var tab = await h.OpenTabAsync();
        var keepAwake = h.Services.KeepAwake;
        Assert.False(h.SleepBlocker.IsBlocking);
        Assert.Equal("This computer can sleep: Claude has no work to finish.", keepAwake.MenuNote);

        tab.ComposerText = "go";
        await tab.SendCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => h.SleepBlocker.IsBlocking, "the turn to keep it awake");
        Assert.Null(keepAwake.MenuNote);
        Assert.Contains("While Claude has work to finish: 1 tab working.", keepAwake.Tooltip, StringComparison.Ordinal);

        h.Transport.EmitTurn();
        await TabTestHarness.Eventually(() => !tab.IsWorking, "the turn to end");
        // The next turn often starts straight after: it holds on a little longer.
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Contains("Claude just finished", keepAwake.Tooltip, StringComparison.Ordinal);

        h.Time.Advance(KeepAwakeService.Grace - TimeSpan.FromSeconds(1));
        Assert.True(h.SleepBlocker.IsBlocking);
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await TabTestHarness.Eventually(() => !h.SleepBlocker.IsBlocking, "it to let go");
        Assert.Equal([true, false], h.SleepBlocker.Changes);
    }

    [Fact]
    public async Task A_task_waiting_for_a_limit_to_reset_keeps_it_awake_until_it_wont_carry_on()
    {
        await using var h = While(KeepAwakeWhen.ClaudeHasWork);
        var tab = await h.OpenTabAsync();

        await AutoContinueTests.HitLimitAsync(h, tab, h.Time.GetUtcNow().AddHours(3));
        h.Time.Advance(TimeSpan.FromHours(1));

        Assert.True(tab.WillContinueAfterLimit);
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Contains("1 tab waiting for a usage limit to reset", h.Services.KeepAwake.Tooltip, StringComparison.Ordinal);

        // Don't continue: nothing will start, so it can sleep once the grace is over.
        tab.DontContinueCommand.Execute(null);
        h.Time.Advance(KeepAwakeService.Grace);
        await TabTestHarness.Eventually(() => !h.SleepBlocker.IsBlocking, "it to let go");
    }

    [Fact]
    public async Task Work_running_in_the_background_after_the_turn_keeps_it_awake()
    {
        await using var h = While(KeepAwakeWhen.ClaudeHasWork);
        var tab = await h.OpenTabAsync();
        h.Transport.Emit(Wire.Init());
        h.Transport.Emit(Wire.Tool(null, "b1", "Bash", new JsonObject { ["command"] = "npm run dev", ["description"] = "Start the dev server", ["run_in_background"] = true }));
        h.Transport.Emit(new JsonObject
        {
            ["type"] = "system", ["subtype"] = "task_started", ["task_id"] = "task-1", ["tool_use_id"] = "b1", ["task_type"] = "local_bash",
            ["description"] = "Start the dev server", ["is_backgrounded"] = true, ["session_id"] = "s1",
        }.ToJsonString());
        h.Transport.Emit(new JsonObject { ["type"] = "result", ["subtype"] = "success", ["is_error"] = false, ["result"] = "ok", ["session_id"] = "s1" });
        await TabTestHarness.Eventually(() => tab.HasRunningTasks && !tab.IsWorking, "the task to outlive the turn");

        h.Time.Advance(KeepAwakeService.Grace * 2);

        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Contains("1 task running in the background", h.Services.KeepAwake.Tooltip, StringComparison.Ordinal);

        h.Transport.Emit(Wire.Notification("task-1", "b1", "completed", "done"));
        await TabTestHarness.Eventually(() => !tab.HasRunningTasks, "the task to end");
        h.Time.Advance(KeepAwakeService.Grace);
        await TabTestHarness.Eventually(() => !h.SleepBlocker.IsBlocking, "it to let go");
    }

    [Fact]
    public async Task The_headers_menu_chooses_when_and_turns_it_on()
    {
        await using var h = new TabTestHarness();
        var keepAwake = h.Services.KeepAwake;

        keepAwake.ChooseCommand.Execute(KeepAwakeWhen.DeventryRuns);

        Assert.True(keepAwake.IsOn);
        Assert.True(keepAwake.WhileDeventryRuns);
        Assert.False(keepAwake.WhileClaudeHasWork);
        Assert.True(h.SleepBlocker.IsBlocking);

        keepAwake.ChooseCommand.Execute(KeepAwakeWhen.ClaudeHasWork);
        Assert.True(keepAwake.WhileClaudeHasWork);
        Assert.False(h.SleepBlocker.IsBlocking);
        Assert.False(keepAwake.IsOff);
        Assert.Equal("This computer can sleep: Claude has no work to finish.", keepAwake.MenuNote);
    }

    /// <summary>The header's cup, clicked: the computer may sleep, whatever held it off, until something new asks.</summary>
    [Fact]
    public async Task Letting_it_sleep_lets_go_for_every_reason_until_something_new_asks()
    {
        await using var h = While(KeepAwakeWhen.DeventryRuns);
        h.Services.SaveSettings();
        var keepAwake = h.Services.KeepAwake;
        keepAwake.SetRemoteClientOn(true);
        keepAwake.SetConnectedTabs(2);
        Assert.Contains("A remote client is on", keepAwake.Tooltip, StringComparison.Ordinal);

        keepAwake.Release();

        Assert.False(h.Services.Settings.General.KeepAwake);
        Assert.False(h.SleepBlocker.IsBlocking);
        // What held it still going on, or ending, doesn't bring it back, and nor does another setting being saved.
        keepAwake.SetConnectedTabs(1);
        h.Services.Settings.Appearance.Zoom = 110;
        h.Services.SaveSettings();
        Assert.False(h.SleepBlocker.IsBlocking);

        // Another tab connecting does.
        keepAwake.SetConnectedTabs(2);
        Assert.True(h.SleepBlocker.IsBlocking);
        keepAwake.Release();
        Assert.False(h.SleepBlocker.IsBlocking);

        // And a timed message coming due, which ends after the tab's turn and a little longer.
        keepAwake.SetTimedMessages(due: true, working: 0);
        Assert.True(h.SleepBlocker.IsBlocking);
        keepAwake.Release();
        keepAwake.SetTimedMessages(due: false, working: 1);
        Assert.True(h.SleepBlocker.IsBlocking);
        keepAwake.Release();
        keepAwake.SetTimedMessages(due: false, working: 0);
        Assert.False(h.SleepBlocker.IsBlocking);

        // And turning it on, here or in Settings.
        h.Services.Settings.General.KeepAwake = true;
        h.Services.SaveSettings();
        Assert.True(h.SleepBlocker.IsBlocking);
        keepAwake.Release();
        keepAwake.ChooseCommand.Execute(KeepAwakeWhen.DeventryRuns);
        Assert.True(h.SleepBlocker.IsBlocking);
    }

    [Fact]
    public async Task The_cup_cancels_shutting_down_too()
    {
        await using var h = new TabTestHarness();
        var tab = await h.OpenTabAsync();
        tab.ComposerText = "go";
        await tab.SendCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Working, "the turn");
        await using var main = new MainWindowViewModel(h.Services);
        h.OnUiThread(() => h.Services.WhenDone.ToggleShutDownCommand.Execute(null));
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.EndsWith("\nClick to cancel that and let it sleep.", h.Services.KeepAwake.Tooltip, StringComparison.Ordinal);

        h.OnUiThread(() => main.LetSleepCommand.Execute(null));

        Assert.False(h.Services.WhenDone.ShutsDown);
        Assert.False(h.SleepBlocker.IsBlocking);
    }

    [Fact]
    public async Task Settings_General_has_the_same_switch_follows_the_header_and_resets_to_off()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);
        var general = settings.General;
        var changed = new ConcurrentQueue<string?>();
        general.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName);

        general.KeepAwake = true;
        general.KeepAwakeWhileDeventryRuns = true;
        Assert.True(h.SleepBlocker.IsBlocking);
        Assert.Null(general.KeepAwakeUnavailableText);

        // The header turns it off while the window is open: the page follows.
        changed.Clear();
        h.Services.KeepAwake.IsOn = false;
        Assert.False(general.KeepAwake);
        Assert.Contains(nameof(general.KeepAwake), changed);

        general.KeepAwake = true;
        general.ResetAllSections();
        Assert.False(h.Services.Settings.General.KeepAwake);
        Assert.Equal(KeepAwakeWhen.ClaudeHasWork, h.Services.Settings.General.KeepAwakeWhen);
        Assert.False(h.SleepBlocker.IsBlocking);
        Assert.Contains(settings.SearchResultsFor("keep awake"), r => r is { Category: "General", Label: "Keep this computer awake" });
        Assert.Contains("Keep this computer awake is off.", settings.Advanced.KeepAwakeText, StringComparison.Ordinal);
    }
}
