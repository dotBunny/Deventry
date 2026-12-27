using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.History;
using Deventry.Core.Settings;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Agents;

/// <summary>
/// What each agent says a session is, for <b>Delete…</b> in History (DESIGN.md §9, "History"): its files inside its own
/// folder, and nothing outside it.
/// </summary>
public class AgentSessionFilesTests
{
    [Fact]
    public void A_path_is_inside_an_agents_folder_only_at_the_depth_its_sessions_are()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("projects");

        Assert.True(AgentFolders.IsDirectlyIn(Path.Combine(root, "work", "s1.jsonl"), root, depth: 2));
        Assert.False(AgentFolders.IsDirectlyIn(Path.Combine(root, "s1.jsonl"), root, depth: 2));
        Assert.False(AgentFolders.IsDirectlyIn(Path.Combine(root, "work", "deeper", "s1.jsonl"), root, depth: 2));
        Assert.False(AgentFolders.IsDirectlyIn(Path.Combine(root, "work", "..", "..", "elsewhere", "s1.jsonl"), root, depth: 2));
        Assert.False(AgentFolders.IsDirectlyIn(temp.Combine("elsewhere", "work", "s1.jsonl"), root, depth: 2));
        Assert.False(AgentFolders.IsDirectlyIn("work/s1.jsonl", root, depth: 2));
    }

    [Fact]
    public void Claude_Codes_session_is_its_transcript_and_the_folder_beside_it()
    {
        using var temp = new TempFolder();
        var projects = temp.Combine("projects");
        var transcript = Path.Combine(projects, "work", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(transcript)!);
        File.WriteAllText(transcript, "{}");
        var history = new ClaudeCodeHistory(() => new HistoryIndex(projects));

        Assert.Equal([transcript], history.SessionFiles(transcript));

        Directory.CreateDirectory(Path.Combine(projects, "work", "s1", "subagents"));
        Assert.Equal([transcript, Path.Combine(projects, "work", "s1")], history.SessionFiles(transcript));
        // A file somewhere else is never its to delete.
        Assert.Empty(history.SessionFiles(temp.Combine("s1.jsonl")));
    }

    [Fact]
    public void Codexs_session_is_its_session_file_in_its_days_folder()
    {
        using var temp = new TempFolder();
        var home = temp.Combine("codex-home");
        var file = Path.Combine(home, "sessions", "2026", "09", "28", "rollout-2026-09-28T10-00-00-abc.jsonl");
        var history = new CodexAgentHistory(() => [home]);

        Assert.Equal([file], history.SessionFiles(file));
        Assert.Empty(history.SessionFiles(Path.Combine(home, "session_index.jsonl")));
        Assert.Empty(new CodexAgentHistory(() => []).SessionFiles(file));
        // An account's own Codex home is one of them too (DESIGN.md §18, "Agents side by side", step 8)
        Assert.Equal([file], new CodexAgentHistory(() => [temp.Combine("other-home"), home]).SessionFiles(file));
    }

    [Fact]
    public void Copilots_demo_sessions_are_read_as_its_own_and_each_is_its_folder()
    {
        using var temp = new TempFolder();
        var home = temp.Combine("copilot-home");
        var now = DateTimeOffset.Parse("2026-09-28T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        TabState Tab(string id, string folder) => new() { Id = id, Folder = temp.Combine(folder) };
        var part = CopilotDemo.Instance.Write(home, [Tab("tab-inventory", "tidepool"), Tab("tab-pool", "orbit-game")], now);
        var history = new CopilotAgentHistory(() => home);

        // Its tab, in orbit-game after the others, and its session among them; then its two past ones, newest first, in
        // their projects.
        var (tab, before) = Assert.Single(part.Tabs);
        Assert.Equal((DemoCopilot.TabId, temp.Combine("orbit-game"), DemoCopilot.Session, (string?)null), (tab.Id, tab.Folder, tab.SessionId, before));
        Assert.Equal(["Auto (Fusion)", "GPT-5.5", "Claude Opus 5.5", "Claude Sonnet 5.5"], part.Offered.Select(m => m.DisplayName));
        var all = CopilotHistory.Scan(home, TestContext.Current.CancellationToken);
        Assert.Equal((DemoCopilot.Session, DemoCopilot.Name), (all[0].SessionId, all[0].Title));
        var sessions = all.Skip(1).ToList();
        Assert.Equal(["Why saves drop the last pickup", "Orbit camera jitters at high speed"], sessions.Select(s => s.Title));
        Assert.Equal([temp.Combine("tidepool"), temp.Combine("orbit-game")], sessions.Select(s => s.Folder));
        Assert.Equal(["main", "main"], sessions.Select(s => s.GitBranch));
        Assert.Equal(6, sessions[0].MessageCount);
        Assert.Equal(now.AddHours(-9), sessions[0].LastActivity);
        Assert.All(sessions, s => Assert.Equal(CopilotAgent.KindName, s.Agent));
        Assert.Equal("Saving now waits for a pickup in flight to finish, so the last item is in the file. `InventorySaveTests.SavesAfterPickup` covers it and passes.",
            ReplySearch.Last(sessions[0].TranscriptPath, CopilotHistory.Replies, TestContext.Current.CancellationToken));

        Assert.Equal([Path.GetDirectoryName(sessions[0].TranscriptPath)!], history.SessionFiles(sessions[0].TranscriptPath));
        Assert.Empty(history.SessionFiles(Path.Combine(home, "events.jsonl")));
    }
}
