using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Files;
using Deventry.Core.Library;
using Deventry.Core.Sessions;

namespace Deventry.App.Tests;

/// <summary>
/// History with several agents (DESIGN.md §9, "History"): the <b>Agent</b> list, a session selected with its details beside
/// the list, opening it, and <b>Delete…</b>.
/// </summary>
public class HistorySelectionTests
{
    private static string UserLine(string sessionId, string text, string cwd, string time) => new JsonObject
    {
        ["type"] = "user",
        ["message"] = new JsonObject { ["role"] = "user", ["content"] = text },
        ["cwd"] = cwd,
        ["sessionId"] = sessionId,
        ["timestamp"] = time,
    }.ToJsonString();

    private static string ReplyLine(string sessionId, string text, string time) => new JsonObject
    {
        ["type"] = "assistant",
        ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) },
        ["sessionId"] = sessionId,
        ["timestamp"] = time,
    }.ToJsonString();

    /// <summary>A Claude Code session in the work folder, with a prompt and a reply for each of <paramref name="turns"/>.</summary>
    private static string Claude(TabTestHarness h, string id, string time, params (string Prompt, string Reply)[] turns) =>
        h.WriteTranscript(id, [.. turns.SelectMany(t => new[] { UserLine(id, t.Prompt, h.WorkFolder, time), ReplyLine(id, t.Reply, time) })]);

    /// <summary>A GitHub Copilot session in the work folder, as Copilot keeps one in its folder.</summary>
    private static string Copilot(TabTestHarness h, string id, DateTimeOffset at, string prompt, string reply)
    {
        var home = Path.Combine(h.Root, "copilot-home");
        h.Services.Agents.Copilot().Home = home;
        var folder = Path.Combine(home, "session-state", id);
        Directory.CreateDirectory(folder);
        var events = Path.Combine(folder, "events.jsonl");
        File.WriteAllLines(events,
        [
            new JsonObject { ["type"] = "session.start", ["data"] = new JsonObject { ["sessionId"] = id, ["context"] = new JsonObject { ["cwd"] = h.WorkFolder } } }.ToJsonString(),
            new JsonObject { ["type"] = "user.message", ["data"] = new JsonObject { ["content"] = prompt } }.ToJsonString(),
            new JsonObject { ["type"] = "assistant.message", ["data"] = new JsonObject { ["content"] = reply } }.ToJsonString(),
        ]);
        File.SetLastWriteTimeUtc(events, at.UtcDateTime);
        return events;
    }

    private static async Task<HistoryViewModel> OpenAsync(TabTestHarness h)
    {
        h.OpenHistory();
        var history = h.Shell.History!;
        await TabTestHarness.Eventually(() => !history.IsLoading && !history.IsFilterPending, "History to load");
        return history;
    }

    private static IEnumerable<string> Listed(HistoryViewModel history) => history.Rows.OfType<HistoryEntry>().Select(e => e.SessionId);

    [Fact]
    public async Task The_agent_list_shows_with_two_agents_sessions_and_each_filter_counts_within_the_other()
    {
        await using var h = new TabTestHarness();
        Claude(h, "s1", "2026-09-28T10:00:00Z", ("Fix the build", "Done."));
        Copilot(h, "c1", h.Time.GetUtcNow().AddHours(-1), "Why do saves drop the last pickup?", "The pickup fires after the save.");
        var history = await OpenAsync(h);

        Assert.True(history.ShowsAgentChoice);
        Assert.Equal(["All agents", "Claude Code", "Codex", "GitHub Copilot", "Google Antigravity"], history.AgentChoices.Select(a => a.Name));
        Assert.Equal([2, 1, 0, 1, 0], history.AgentChoices.Select(a => a.Count));
        var copilot = history.Rows.OfType<HistoryEntry>().Single(e => e.SessionId == "c1");
        Assert.Equal(("IconAgentCopilot", "Copilot: "), (copilot.IconKey, copilot.ReplyLabel));
        // Its agent is its icon now, not the first word of its details.
        Assert.DoesNotContain("Copilot", copilot.Details, StringComparison.Ordinal);

        history.SelectedAgent = history.AgentChoices.Single(a => a.Name == "GitHub Copilot");
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "the agent's sessions");
        Assert.Equal(["c1"], Listed(history));
        Assert.Equal(1, history.AllCount);
        // The agents still count every agent's sessions, so the list says what the others have.
        Assert.Equal([2, 1, 0, 1, 0], history.AgentChoices.Select(a => a.Count));

        history.SelectedAgent = history.AgentChoices.Single(a => a.Name == "Codex");
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "no sessions");
        Assert.Empty(Listed(history));
        Assert.Equal("No Codex sessions yet.", history.EmptyText);
    }

    [Fact]
    public async Task One_agents_sessions_need_no_agent_list()
    {
        await using var h = new TabTestHarness();
        Claude(h, "s1", "2026-09-28T10:00:00Z", ("Fix the build", "Done."));
        var history = await OpenAsync(h);

        Assert.False(history.ShowsAgentChoice);
        Assert.Same(history.AgentChoices[0], history.SelectedAgent);
    }

    [Fact]
    public async Task The_newest_session_is_selected_with_its_prompts_last_reply_and_where_it_is_kept()
    {
        await using var h = new TabTestHarness();
        Claude(h, "s1", "2026-09-28T09:00:00Z", ("Older", "Older reply."));
        Claude(h, "s2", "2026-09-28T10:00:00Z", ("Why does the build fail?", "The SDK is missing."), ("Set it, then?", "Yes: set VULKAN_SDK and rebuild."),
            ("And the tests?", "They pass."), ("One more thing", "Done."));
        var history = await OpenAsync(h);

        Assert.Equal("s2", history.SelectedEntry?.SessionId);
        Assert.True(history.SelectedEntry!.IsSelected);
        var details = history.Details!;
        Assert.Equal(["Why does the build fail?", "Set it, then?", "And the tests?"], details.Prompts);
        Assert.Equal("and 1 more", details.MorePrompts);
        Assert.StartsWith("This machine, 2 h ago", details.LastUsedText, StringComparison.Ordinal);
        await TabTestHarness.Eventually(() => !details.IsReadingReply, "the last reply");
        Assert.Equal("Done.", details.LastReply);
        // The library is in its default folder, which no other machine sees: where it's kept goes without saying.
        Assert.Null(details.KeptNote);

        // ↓ selects the next; it stays as the list changes.
        history.MoveSelection(1);
        Assert.Equal("s1", history.SelectedEntry?.SessionId);
        Assert.False(history.Rows.OfType<HistoryEntry>().Single(e => e.SessionId == "s2").IsSelected);
        await history.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("s1", history.SelectedEntry?.SessionId);

        await history.OpenSelectedCommand.ExecuteAsync(null);
        Assert.False(h.Shell.IsHistoryOpen);
        h.Start();
        await TabTestHarness.Eventually(() => h.Factory.Launches.Count == 1, "the resume");
        Assert.Equal("s1", h.Factory.Launches[0].Resume);
    }

    [Fact]
    public void The_last_reply_shows_as_plain_text()
    {
        const string reply = "## What changed\n\n**The grappling hook** is in.\n- `UGrappleComponent` traces the aim.\n```cpp\nint x;\n```\nDone.";

        Assert.Equal("What changed\n\nThe grappling hook is in.\n• UGrappleComponent traces the aim.\nint x;\nDone.", HistorySessionDetails.PlainText(reply));
        Assert.Null(HistorySessionDetails.PlainText(null));
    }

    [Fact]
    public async Task With_a_shared_library_a_copilot_session_says_it_stays_on_this_machine()
    {
        await using var h = new TabTestHarness();
        h.Services.Settings.Sessions.LibraryFolder = Path.Combine(h.Root, "synced");
        Copilot(h, "c1", h.Time.GetUtcNow().AddHours(-1), "Why do saves drop the last pickup?", "The pickup fires after the save.");
        Claude(h, "s1", "2026-09-28T09:00:00Z", ("Fix the build", "Done."));
        var history = await OpenAsync(h);

        Assert.Equal("c1", history.SelectedEntry?.SessionId);
        Assert.Equal("On this machine only. GitHub Copilot's sessions aren't kept in the session library, so your other machines don't list it.",
            history.Details!.KeptNote);
        await TabTestHarness.Eventually(() => history.Details is { IsReadingReply: false }, "the last reply");
        Assert.Equal("The pickup fires after the save.", history.Details!.LastReply);

        history.MoveSelection(1);
        Assert.Equal("On this machine only: it wasn't synced to the session library.", history.Details!.KeptNote);
    }

    [Fact]
    public async Task Delete_moves_the_session_and_its_folder_to_the_trash_and_selects_the_next()
    {
        await using var h = new TabTestHarness();
        var older = Claude(h, "s1", "2026-09-28T09:00:00Z", ("Older", "Older reply."));
        var newer = Claude(h, "s2", "2026-09-28T10:00:00Z", ("Newer", "Newer reply."));
        var beside = Path.Combine(Path.GetDirectoryName(newer)!, "s2");
        Directory.CreateDirectory(Path.Combine(beside, "subagents"));
        var history = await OpenAsync(h);
        Assert.Equal("s2", history.SelectedEntry?.SessionId);

        history.DeleteCommand.Execute(null);
        Assert.Equal("Delete “Newer”? Its Claude Code session goes to the Recycle Bin, and it can't be resumed.", history.DeleteQuestion);
        history.CancelDeleteCommand.Execute(null);
        Assert.False(history.IsAskingToDelete);
        Assert.True(File.Exists(newer));

        history.DeleteCommand.Execute(null);
        await history.ConfirmDeleteCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "the list without it");

        Assert.Equal([newer, beside], h.Trash.Taken);
        Assert.Equal(["s1"], Listed(history));
        Assert.Equal("s1", history.SelectedEntry?.SessionId);
        Assert.True(File.Exists(older));
        Assert.Null(history.DeleteProblem);
    }

    [Fact]
    public async Task A_copilot_session_goes_to_the_trash_as_its_folder()
    {
        await using var h = new TabTestHarness();
        var events = Copilot(h, "c1", h.Time.GetUtcNow().AddHours(-1), "Why do saves drop the last pickup?", "The pickup fires after the save.");
        var history = await OpenAsync(h);

        history.DeleteCommand.Execute(null);
        Assert.Equal("Delete “Why do saves drop the last pickup?”? Its GitHub Copilot session goes to the Recycle Bin, and it can't be resumed.", history.DeleteQuestion);
        await history.ConfirmDeleteCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "the list without it");

        Assert.Equal([Path.GetDirectoryName(events)!], h.Trash.Taken);
        Assert.Empty(Listed(history));
        Assert.Null(history.SelectedEntry);
    }

    [Fact]
    public async Task A_copilot_session_another_copilot_has_open_stays()
    {
        await using var h = new TabTestHarness();
        var events = Copilot(h, "c1", h.Time.GetUtcNow().AddHours(-1), "Why do saves drop the last pickup?", "The pickup fires after the save.");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(events)!, "inuse.4242.lock"), "");
        var history = await OpenAsync(h);

        history.DeleteCommand.Execute(null);

        Assert.False(history.IsAskingToDelete);
        Assert.Equal("GitHub Copilot has it open, in a terminal or another app. Close it there first, then delete it.", history.DeleteProblem);
        Assert.Empty(h.Trash.Taken);
    }

    [Fact]
    public async Task Without_a_trash_it_asks_again_before_deleting_for_good()
    {
        await using var h = new TabTestHarness();
        var transcript = Claude(h, "s1", "2026-09-28T10:00:00Z", ("Fix the build", "Done."));
        var history = await OpenAsync(h);
        h.Trash.Next = new TrashResult(TrashOutcome.NoTrash, "The drive has none.");

        history.DeleteCommand.Execute(null);
        await history.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.True(history.IsDeletePermanent);
        Assert.Equal("Delete permanently", history.ConfirmDeleteText);
        Assert.Equal("It can't go to the Recycle Bin. Delete it permanently? It can't be put back.", history.DeleteQuestion);
        Assert.True(File.Exists(transcript));

        await history.ConfirmDeleteCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "the list without it");
        Assert.False(File.Exists(transcript));
        Assert.Empty(Listed(history));
    }

    [Fact]
    public async Task A_library_session_goes_from_the_library_too_but_not_while_another_machine_has_it_open()
    {
        await using var h = new TabTestHarness();
        var transcript = Claude(h, "s1", "2026-09-28T10:00:00Z", ("Add the export button", "Done."));
        var record = new SessionRecord
        {
            SessionId = "s1",
            Name = "Export button",
            Machine = h.Services.Library.MachineName,
            LastUsed = h.Time.GetUtcNow().AddHours(-1),
            Folder = h.WorkFolder,
            Tokens = new TokenTotals(),
        };
        await h.Services.Library.Library.SaveAsync(record, transcript, subagentsDirectory: null, TestContext.Current.CancellationToken);
        var folder = h.Services.Library.Library.GetSessionFolder("s1");
        await File.WriteAllTextAsync(Path.Combine(folder, LeaseManager.FileName),
            new JsonObject { ["machine"] = "LAPTOP-02", ["owner"] = "other", ["updatedAt"] = h.Time.GetUtcNow().ToString("O") }.ToJsonString(),
            TestContext.Current.CancellationToken);
        var history = await OpenAsync(h);

        history.DeleteCommand.Execute(null);
        Assert.False(history.IsAskingToDelete);
        Assert.Equal("LAPTOP-02 has it open. Close its tab there first, then delete it.", history.DeleteProblem);

        File.Delete(Path.Combine(folder, LeaseManager.FileName));
        history.DeleteCommand.Execute(null);
        Assert.Equal("Delete “Export button”? This machine's copy and the session library's go to the Recycle Bin, so your other machines don't list it either.",
            history.DeleteQuestion);
        await history.ConfirmDeleteCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => !history.IsFilterPending, "the list without it");

        Assert.Equal([transcript, folder], h.Trash.Taken);
        Assert.Empty(Listed(history));
    }

    [Fact]
    public async Task A_session_open_in_a_tab_cant_be_deleted()
    {
        await using var h = new TabTestHarness();
        Claude(h, "s1", "2026-09-28T10:00:00Z", ("Fix the build", "Done."));
        var history = await OpenAsync(h);
        await history.OpenSelectedCommand.ExecuteAsync(null);

        history = await OpenAsync(h);

        Assert.True(history.SelectedEntry!.GoesToItsTab);
        Assert.Equal("Go to its tab", history.SelectedEntry.OpenText);
        Assert.False(history.DeleteCommand.CanExecute(null));
        Assert.Equal("It's open in a tab. Close its tab to delete it.", history.DeleteTip);
    }
}
