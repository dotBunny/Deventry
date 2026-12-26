using System.Text.Json.Serialization;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;
using Deventry.Core.Development;
using Deventry.Core.LoginItems;
using Deventry.Core.Sessions;
using Deventry.Core.Status;

namespace Deventry.Core.Settings;

/// <summary>
/// Per-machine state: saved tabs, recent and favorite folders (DESIGN.md §4, §9). Stored as <c>state.json</c> next to
/// the other local data. Unlike settings, none of it syncs between machines.
/// </summary>
public sealed class AppState : IJsonOnDeserialized
{
    public const int CurrentVersion = 1;

    /// <summary>What an older <c>state.json</c> kept for Claude Code alone, moved to its own (<c>agents.claude-code</c>), once, as it's read.</summary>
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (!UpdateClaudeOnNextLaunch && DismissedClaudeUpdate is null && NotifiedClaudeUpdate is null)
        {
            return;
        }
        var claudeCode = Agents.Get<AgentState>(AgentKinds.ClaudeCode);
        claudeCode.UpdateOnNextLaunch |= UpdateClaudeOnNextLaunch;
        claudeCode.DismissedUpdate ??= DismissedClaudeUpdate;
        claudeCode.NotifiedUpdate ??= NotifiedClaudeUpdate;
        (UpdateClaudeOnNextLaunch, DismissedClaudeUpdate, NotifiedClaudeUpdate) = (false, null, null);
    }

    public int Version { get; set; } = CurrentVersion;

    public List<TabState> Tabs { get; set; } = [];

    public string? SelectedTabId { get; set; }

    /// <summary>The tabs side by side, left to right (DESIGN.md §18, "Split panes"); null with one on screen.</summary>
    public List<string>? PaneTabIds { get; set; }

    public List<RecentFolder> RecentFolders { get; set; } = [];

    public List<string> FavoriteFolders { get; set; } = [];

    /// <summary>A folder group's color, as <c>#RRGGBB</c>, by folder path (DESIGN.md §4, "Grouped by folder").</summary>
    public Dictionary<string, string> FolderColors { get; set; } = [];

    /// <summary>
    /// Group colors saved before <see cref="FolderColors"/>, as an index into the group colors. A folder's entry moves to
    /// <see cref="FolderColors"/> when its group next opens.
    /// </summary>
    public Dictionary<string, int> GroupColors { get; set; } = [];

    /// <summary>
    /// A name the user gave a folder group, shown in place of the folder's, by folder path (DESIGN.md §4, "Grouped by
    /// folder").
    /// </summary>
    public Dictionary<string, string> FolderNames { get; set; } = [];

    /// <summary>
    /// Accounts tabs can run under besides the Default one (DESIGN.md §4, "Accounts"). Per machine: each machine sets up
    /// its own, and their keys stay in its credential store.
    /// </summary>
    public List<ClaudeAccount> Accounts { get; set; } = [];

    /// <summary>
    /// The account each folder group's new tabs use, by folder path: an account's id, or <c>default</c>. A folder without
    /// one uses <see cref="NewFolderAccount"/>.
    /// </summary>
    public Dictionary<string, string> FolderAccounts { get; set; } = [];

    /// <summary>
    /// The agent each folder's last new tab used (<see cref="Agents.AgentKinds"/>), which its next one starts with
    /// (DESIGN.md §18, "A tab's agent"). A folder that isn't here starts Claude Code.
    /// </summary>
    public Dictionary<string, string> FolderAgents { get; set; } = [];

    /// <summary>
    /// The model each folder's new tabs of an agent start with, by folder path, then by the agent's kind, as the new tab
    /// picker's <b>Start with</b> last chose it (DESIGN.md §4, "Opening a tab"). Not here: the agent's Settings page's.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> FolderModels { get; set; } = [];

    /// <summary>
    /// The time each timed message was last sent or skipped for, by its id (DESIGN.md §18, "Timed messages"), so a
    /// restart never sends one twice for the same time.
    /// </summary>
    public Dictionary<string, DateTimeOffset> TimedMessagesHandled { get; set; } = [];

    /// <summary>The time each timed message was last skipped for, by its id, until it's next sent: the cup's menu says so.</summary>
    public Dictionary<string, DateTimeOffset> TimedMessagesSkipped { get; set; } = [];

    /// <summary>The account a folder opened for the first time uses; null for the Default account.</summary>
    public string? NewFolderAccount { get; set; }

    /// <summary>Folder groups the user collapsed.</summary>
    public List<string> CollapsedGroups { get; set; } = [];

    /// <summary>Folder groups the user pinned: they sit first in the sidebar (DESIGN.md §4, "Grouped by folder").</summary>
    public List<string> PinnedGroups { get; set; } = [];

    /// <summary>Folder groups whose past sessions the user unfolded (DESIGN.md §4, "Claude Code's projects").</summary>
    public List<string> ExpandedPastSessions { get; set; } = [];

    /// <summary>
    /// Past sessions the user removed from the sidebar, by session id, with when each was last used then (DESIGN.md §4,
    /// "Claude Code's projects"). One used since comes back. History still lists them all.
    /// </summary>
    public Dictionary<string, DateTimeOffset> RemovedPastSessions { get; set; } = [];

    /// <summary>
    /// The sidebar has offered to show Claude Code's projects, or the user chose in Settings (DESIGN.md §4, "Claude
    /// Code's projects"): the offer isn't made again.
    /// </summary>
    public bool ClaudeProjectsOffered { get; set; }

    /// <summary>The user collapsed the sidebar to its rail of status icons (DESIGN.md §4, "Sidebar").</summary>
    public bool SidebarCollapsed { get; set; }

    /// <summary>The sidebar's width as the user dragged it, or null for the default.</summary>
    public double? SidebarWidth { get; set; }

    /// <summary>
    /// The tool windows' layout (DESIGN.md §3, "Tool windows"), or null until it's first saved. One for the whole window.
    /// </summary>
    public ToolWindowsState? ToolWindows { get; set; }

    /// <summary>
    /// The side panel's width as the user dragged it, saved before <see cref="ToolWindows"/>: it becomes the right edge's,
    /// and is cleared once the tool windows are saved.
    /// </summary>
    public double? SidePanelWidth { get; set; }

    /// <summary>
    /// The side panel's pages in the order the user dragged them into, by name, saved before <see cref="ToolWindows"/>: it
    /// becomes the right edge's order, and is cleared once the tool windows are saved.
    /// </summary>
    public List<string>? SidePanelPages { get; set; }

    /// <summary>
    /// The share of the width each tab side by side has, left to right, as the user dragged the lines between them
    /// (DESIGN.md §18, "Split panes"); null while they share it evenly.
    /// </summary>
    public List<double>? PaneShares { get; set; }

    /// <summary>
    /// Each folder group's Project Files tab, with the files it has open (DESIGN.md §18, "Project files"). They come back
    /// on every launch, as pinned tabs do.
    /// </summary>
    public List<ProjectFiles.ProjectFilesState> ProjectFiles { get; set; } = [];

    /// <summary>The folder groups' Tickets tabs (DESIGN.md §18, "Tickets"), brought back as Project Files tabs are.</summary>
    public List<Tickets.TicketsTabState> Tickets { get; set; } = [];

    /// <summary>
    /// The folder groups' order in the sidebar, by folder, since a group with only its Project Files tab has no tab in
    /// <see cref="Tabs"/> to place it by. Null: the order the tabs are in.
    /// </summary>
    public List<string>? GroupOrder { get; set; }

    /// <summary>The Project Files tabs' explorer's width as the user dragged it, or null for the default. One for every tab.</summary>
    public double? ExplorerWidth { get; set; }

    /// <summary>The Project Files tabs' explorer is hidden, by its button.</summary>
    public bool ExplorerHidden { get; set; }

    /// <summary>The Tickets tabs' list's width as the user dragged it, or null for the default. One for every tab.</summary>
    public double? TicketListWidth { get; set; }

    /// <summary>What Find in files had last: its query, options, mask and folder (DESIGN.md §18, "Finding in files").</summary>
    public ProjectFiles.FindInFilesState FindInFiles { get; set; } = new();

    /// <summary>
    /// The usage header is drawn taller, with charts of the session and the week (DESIGN.md §6, "Detailed header").
    /// Its chevron and Settings → Appearance both set it. Kept per machine, like the sidebar's collapsed state.
    /// </summary>
    public bool DetailedUsageHeader { get; set; }

    /// <summary>
    /// The token breakdown's charts and bars show cost rather than tokens (DESIGN.md §18, "Token breakdown"): its window's
    /// <b>Tokens | Cost</b>, and the Tokens tool window's. Kept per machine.
    /// </summary>
    public bool TokensAsCost { get; set; }

    /// <summary>
    /// The period the Usage panel's token sections cover, its <b>Tokens over</b> (DESIGN.md §18, "The Usage panel"). Kept
    /// per machine.
    /// </summary>
    public UsagePanelPeriod UsagePanelPeriod { get; set; }

    /// <summary>
    /// Logs in the main area wrap their long lines (DESIGN.md §18, "Project tools", "A run's log"): each new one starts
    /// with <b>Wrap lines</b> as the last one was left.
    /// </summary>
    public bool LogWordWrap { get; set; } = true;

    /// <summary>
    /// The diff view wraps its long lines (DESIGN.md §8): each diff, in its window or a Files tab, starts with <b>Wrap
    /// lines</b> as the last one was left.
    /// </summary>
    public bool DiffWordWrap { get; set; }

    /// <summary>
    /// Changed files lists its files one after another rather than in a tree of their folders (DESIGN.md §8, "The tree"),
    /// in every tab: its switch sets it.
    /// </summary>
    public bool ChangedFilesAsList { get; set; }

    /// <summary>
    /// This machine's id in the session library's shared usage (DESIGN.md §6, "Sharing across machines"): made up once, so
    /// its file keeps its name when the machine's is changed, and two machines with the same name don't share a file. Its
    /// leases carry it too, so a lease an earlier run here left is known for one (§9, "One machine at a time").
    /// </summary>
    public string? MachineId { get; set; }

    /// <summary>
    /// Where a project from another machine lives on this one, keyed by normalized git remote and path in the repo
    /// (DESIGN.md §9, "Restoring on another machine").
    /// </summary>
    public Dictionary<string, string> FolderMappings { get; set; } = [];

    /// <summary>
    /// The marks of sessions on this machine, by session id (DESIGN.md §4, "Marks"), so a session opened from History
    /// after its tab closed has its mark again. Only sessions whose mark was set or cleared here are kept, and a library
    /// record written since goes first (<see cref="TabMarks.ForSession"/>).
    /// </summary>
    public Dictionary<string, SessionMark> SessionMarks { get; set; } = [];

    /// <summary>
    /// Folders the user said to trust, so every agent's tabs start in them, and in what's inside them, without asking
    /// about what their own configuration runs (DESIGN.md §7, "Folder trust"). Null until the first launch that knows
    /// about trust, which trusts the folders already used here: their tabs, and the recent and favorite folders.
    /// </summary>
    public List<string>? TrustedFolders { get; set; }

    /// <summary>
    /// What the trust card listed for a folder when it was trusted there, by folder: each thing an agent would run, as
    /// <c>agent|kind|file|text</c>. Something not among them asks again (DESIGN.md §7, "Folder trust"). A trusted folder
    /// without an entry, trusted before this was kept or by a folder it's in, trusts whatever is in it.
    /// </summary>
    public Dictionary<string, List<string>>? TrustedConfiguration { get; set; }

    /// <summary>Sets <see cref="TrustedFolders"/>, the first time, to the folders already used here.</summary>
    public void TrustFoldersAlreadyUsed() =>
        TrustedFolders ??= [.. Tabs.Select(t => t.Folder).Concat(RecentFolders.Select(r => r.Path)).Concat(FavoriteFolders)
            .Where(f => f.Length > 0).Distinct(StringComparer.Ordinal)];

    /// <summary>What settings sync last saw or published, per setting path (DESIGN.md §14).</summary>
    public SettingsSyncState? SettingsSync { get; set; }

    /// <summary>
    /// Claude Code's <b>Update on next launch</b>, as an older <c>state.json</c> had it: moved to Claude Code's own
    /// (<see cref="AgentState.UpdateOnNextLaunch"/>) as the state is read, and never written again.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UpdateClaudeOnNextLaunch { get; set; }

    /// <summary>
    /// For a source build of Deventry: restart into a new build by itself once no tab is working, instead of asking
    /// (DESIGN.md §9, "Working on Deventry").
    /// </summary>
    public bool RestartOnNewBuild { get; set; }

    /// <summary>
    /// What Deventry keeps for each agent between runs, under its kind (DESIGN.md §13, "Agents as plugins"): the models it
    /// last offered, with their effort levels, so Settings lists what it has rather than a fixed list (DESIGN.md §14), and
    /// a tab that hasn't started names its model. Kept per machine, since the agents' versions differ between them.
    /// </summary>
    public AgentsState Agents { get; set; } = new();

    /// <summary>The main window's position and size when Deventry last closed on this machine (DESIGN.md §14).</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>Claude Code's dismissed update, as an older <c>state.json</c> had it: moved to <see cref="AgentState.DismissedUpdate"/> as it's read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DismissedClaudeUpdate { get; set; }

    /// <summary>Claude Code's notified update, as an older <c>state.json</c> had it: moved to <see cref="AgentState.NotifiedUpdate"/> as it's read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotifiedClaudeUpdate { get; set; }

    /// <summary>The Deventry release the user chose to skip: not offered again until a newer one (DESIGN.md §2).</summary>
    public string? SkippedAppUpdate { get; set; }

    /// <summary>
    /// For a source build: the upstream commit whose new commits the user chose to skip, not offered again until more are
    /// pushed (DESIGN.md §9, "New commits upstream").
    /// </summary>
    public string? SkippedSourceUpdate { get; set; }

    /// <summary>
    /// The project each folder uses and each project's choices (DESIGN.md §18, "Project tools"). Per machine: paths
    /// differ between machines.
    /// </summary>
    public ProjectToolState ProjectTools { get; set; } = new();

    /// <summary>
    /// The service status banner the user dismissed: hidden until a different incident arrives or things get worse
    /// (DESIGN.md §18, "Service status"). Forgotten once everything is back to operational.
    /// </summary>
    public ServiceStatusDismissal? DismissedServiceStatus { get; set; }

    /// <summary>
    /// The other agents' providers' banners the user dismissed, by the agent's kind, as <see cref="DismissedServiceStatus"/>
    /// is Claude's.
    /// </summary>
    public Dictionary<string, ServiceStatusDismissal>? DismissedServiceStatuses { get; set; }

    /// <summary>
    /// Which copy of Deventry the login entry starts, and the installed release a source build prefers to it (DESIGN.md
    /// §9, "Starting at login"). Whether the entry is on is the OS's to say.
    /// </summary>
    public LoginItemRecord LoginItem { get; set; } = new();

    /// <summary>
    /// When a tab last worked in each worktree Claude Code made, by its path, or when Deventry first saw one no tab
    /// had used; for removing inactive ones (DESIGN.md §4, "Cleaning up worktrees").
    /// </summary>
    public Dictionary<string, DateTimeOffset> WorktreesLastUsed { get; set; } = [];

    /// <summary>The worktrees the last cleanup removed, and when, for Settings → General to say.</summary>
    public WorktreeCleanupRecord? LastWorktreeCleanup { get; set; }

    /// <summary>
    /// What accounts' organizations have turned off, which Deventry stopped trying (DESIGN.md §18, "Remote Control";
    /// Settings → Claude Code → Accounts lists them with a way to remove each). Per machine: it doesn't sync.
    /// </summary>
    public List<OrganizationRule> OrganizationRules { get; set; } = [];

    /// <summary>
    /// The account each session was started under, by session id (DESIGN.md §4, "Continuing under another account"), so
    /// resuming it under another can warn. Only sessions Deventry saw begin are here: an earlier one has no entry.
    /// </summary>
    public Dictionary<string, SessionOrigin> SessionOrigins { get; set; } = [];

    /// <summary>Each game's score and level against Joulene (DESIGN.md §18, "Games with Joulene").</summary>
    public GamesState Games { get; set; } = new();

    /// <summary>The accounts paired with the remote clients, and the bot's name (DESIGN.md §18, "Remote clients"). Per machine.</summary>
    public RemoteClientsState RemoteClients { get; set; } = new();
}

/// <summary>The games against Joulene (DESIGN.md §18, "Games with Joulene"), by game: its score and the level chosen.</summary>
public sealed class GamesState
{
    public Dictionary<string, GameScore> Scores { get; set; } = [];

    /// <summary>The level chosen for each game that has levels, by name.</summary>
    public Dictionary<string, string> Levels { get; set; } = [];

    /// <summary>
    /// A game's score and level kept under <paramref name="from"/>, a name it no longer has, move to <paramref name="to"/>;
    /// unless it has some there already, which stay.
    /// </summary>
    public void Rename(string from, string to)
    {
        if (Scores.Remove(from, out var score))
        {
            Scores.TryAdd(to, score);
        }
        if (Levels.Remove(from, out var level))
        {
            Levels.TryAdd(to, level);
        }
    }
}

/// <summary>A game's rounds so far against Joulene, from the user's side.</summary>
public sealed class GameScore
{
    public int Wins { get; set; }

    public int Losses { get; set; }

    public int Draws { get; set; }
}

/// <summary>What a worktree cleanup removed (DESIGN.md §4, "Cleaning up worktrees").</summary>
public sealed class WorktreeCleanupRecord
{
    public DateTimeOffset At { get; set; }

    /// <summary>The removed worktrees' paths.</summary>
    public List<string> Removed { get; set; } = [];
}

/// <summary>What's saved for one tab (DESIGN.md §9, "Restore on launch").</summary>
public sealed class TabState
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Folder { get; set; } = "";

    public string? SessionId { get; set; }

    /// <summary>The name Claude Code gave the session.</summary>
    public string? AutoName { get; set; }

    /// <summary>A name the user chose; never overwritten by Claude Code.</summary>
    public string? UserName { get; set; }

    public bool IsPinned { get; set; }

    /// <summary>
    /// The account the tab runs Claude Code under (DESIGN.md §4, "Accounts"); null for the Default account. A new tab
    /// takes its group's; <b>Account ▸</b> in the tab's menu switches it.
    /// </summary>
    public string? AccountId { get; set; }

    /// <summary>
    /// The agent the tab runs (<see cref="Agents.AgentKinds"/>; DESIGN.md §18, "Codex, a second agent"); null for Claude
    /// Code. A tab keeps its agent: a session can't move between them.
    /// </summary>
    public string? Agent { get; set; }

    /// <summary>
    /// The icon the user marked the tab with (DESIGN.md §4, "Marks"), as <see cref="TabMarks.Key"/> writes it; null for
    /// none. The tab's own state, like its name.
    /// </summary>
    public string? Mark { get; set; }

    /// <summary>The ticket the tab was started on (DESIGN.md §18, "Tickets", "Tabs remember their ticket"); null for none.</summary>
    public Tickets.TicketRef? Ticket { get; set; }

    /// <summary>
    /// Copy this tab's session to the session library after each turn, so another machine can open it from History
    /// (DESIGN.md §9, "Session library"). Off unless the tab opted in: new tabs take Settings → Sessions → Sync new
    /// tabs, and sessions opened from the library keep syncing. Not a per-tab override: it's the tab's own state.
    /// </summary>
    public bool SyncToLibrary { get; set; }

    /// <summary>
    /// What the session took in the session library after the tab's last copy there (DESIGN.md §9, "Writing"), so the
    /// info card, the row's sync icon and Tab settings have it from launch without reading the library's folder. Null
    /// until the first copy.
    /// </summary>
    public SyncedSize? SyncedSize { get; set; }

    /// <summary>
    /// Connect this tab to the Claude app with Remote Control whenever its session runs, so it reconnects by itself after
    /// a restart (DESIGN.md §18, "Remote Control"). Off unless the tab opted in: new tabs take Settings → Claude Code →
    /// Connect new tabs to the Claude app. The tab's own state, like <see cref="SyncToLibrary"/>, not an override.
    /// </summary>
    public bool RemoteControl { get; set; }

    /// <summary>
    /// <b>Keep from remote clients</b>, in the tab's menu (DESIGN.md §18, "Remote clients", "Keeping a tab from them"):
    /// the clients hear nothing of this tab and can't reach it. Off unless the user chose it; a copy of the tab keeps it.
    /// </summary>
    public bool KeepFromRemoteClients { get; set; }

    /// <summary>
    /// The composer's bell, or <c>/watch</c> from a remote client (DESIGN.md §18, "Remote clients", "Watching a tab"):
    /// while Settings → Remote clients → Notification is <b>Only tabs I choose</b>, this tab's messages go to the clients.
    /// Off for every new tab, a copy of this one included: only the user watches a tab.
    /// </summary>
    public bool WatchedByRemoteClients { get; set; }

    /// <summary>
    /// Claude finished a turn in the tab and the user hasn't opened it since (DESIGN.md §4, "Sidebar"), kept so the
    /// sidebar still says so after Deventry restarts, when the tab comes back not started.
    /// </summary>
    public bool Unseen { get; set; }

    /// <summary>
    /// The session and account the user chose <b>Continue here</b> for, as the session's id, a bar and
    /// <see cref="SessionOrigin.Key"/>, so the tab isn't asked again (DESIGN.md §4, "Continuing under another account").
    /// </summary>
    public string? ConfirmedOtherAccount { get; set; }

    public TabOverrides Overrides { get; set; } = new();

    /// <summary>Quick suffixes kept on this tab, by suffix id.</summary>
    public List<string> KeptSuffixes { get; set; } = [];

    /// <summary>
    /// Whether new thinking rows in this tab start expanded, as <b>Collapse all thinking</b> or <b>Expand all thinking</b>
    /// last left it (DESIGN.md §5), or null for Settings → Appearance. The tab's own state, not an override.
    /// </summary>
    public bool? ExpandThinking { get; set; }

    /// <summary>
    /// Whether new Tool calls cards in this tab start collapsed, as <b>Collapse all tool calls</b> or <b>Expand all tool
    /// calls</b> last left it (DESIGN.md §18, "Conversation cards"), or null for Settings → Conversation. The tab's own
    /// state, not an override.
    /// </summary>
    public bool? CollapseToolCalls { get; set; }

    /// <summary>
    /// Whether new Modified files cards in this tab start collapsed, as <b>Collapse all modified files</b> or <b>Expand all
    /// modified files</b> last left it, or null for Settings → Conversation, as <see cref="CollapseToolCalls"/>.
    /// </summary>
    public bool? CollapseModifiedFiles { get; set; }

    public TokenTotals Tokens { get; set; } = new();

    /// <summary>
    /// The local transcript to resume from, for a session opened from the library (DESIGN.md §9). Null means Claude
    /// Code's own copy, found by <see cref="SessionId"/>.
    /// </summary>
    public string? TranscriptPath { get; set; }

    /// <summary>
    /// When the session began, for the tab info card (DESIGN.md §4): its transcript's first entry for a resumed session,
    /// else when the tab first started it.
    /// </summary>
    public DateTimeOffset? SessionStartedAt { get; set; }

    /// <summary>Resume as a copy with a new session id ("Open a copy", DESIGN.md §9). Cleared once started.</summary>
    public bool ForkOnNextStart { get; set; }

    /// <summary>
    /// Resume only up to this conversation entry, leaving out what came after: a branch from a message, or a rewind
    /// (DESIGN.md §5, "Rewind and branch"). Cleared once started.
    /// </summary>
    public string? ResumeAt { get; set; }

    /// <summary>With <see cref="ResumeAt"/>: the prompt whose turn the resume drops, so Claude Code checks nothing else goes.</summary>
    public string? ResumeDropsTurn { get; set; }

    /// <summary>
    /// The tab starts Claude Code without the folder's own settings, MCP servers and CLAUDE.md (<c>--setting-sources
    /// user</c>), as chosen when asked whether to trust the folder (DESIGN.md §7, "Folder trust").
    /// </summary>
    public bool WithoutProjectSettings { get; set; }

    /// <summary>Ultracode is on in this tab, applied each time its Claude Code starts (DESIGN.md §5, "Model and effort").</summary>
    public bool Ultracode { get; set; }

    /// <summary>
    /// The main checkout whose worktree the tab works in (DESIGN.md §4, "Worktree tabs"): the group it's in. Null for a
    /// tab that isn't in a worktree.
    /// </summary>
    public string? WorktreeOf { get; set; }

    /// <summary>
    /// The worktree Claude Code creates, or opens again, with <c>--worktree</c> when it next starts in the main checkout.
    /// Cleared once <c>system/init</c> says where it is, and <see cref="Folder"/> becomes the worktree.
    /// </summary>
    public string? NewWorktree { get; set; }

    /// <summary>Folders Claude may read and edit besides <see cref="Folder"/> (<c>--add-dir</c>; DESIGN.md §4, "Extra folders").</summary>
    public List<string> ExtraFolders { get; set; } = [];

    /// <summary>The Perforce changelists Claude used in this session (DESIGN.md §18), so a restored tab shows them again.</summary>
    public List<Perforce.TrackedChangelist> Changelists { get; set; } = [];

    /// <summary>The changed files the user marked as reviewed (DESIGN.md §8, "Reviewed"), by full path.</summary>
    public List<Diffs.ReviewedFile> ReviewedFiles { get; set; } = [];

    /// <summary>
    /// Every file Claude changed in the session was ticked as reviewed, when it was last worked out: the row shows the
    /// reviewed icon from this until the tab reads its conversation back, which a restored tab in the background does
    /// once it's shown (DESIGN.md §4, "Marks").
    /// </summary>
    public bool AllFilesReviewed { get; set; }

    /// <summary>
    /// The folders collapsed in Changed files' tree (DESIGN.md §8, "The tree"), by full path, and a working tree's
    /// heading by <c>worktree:</c> and its path. A folder not in it is expanded, so one that's new to the tree is.
    /// </summary>
    public List<string> CollapsedChangedFolders { get; set; } = [];

    /// <summary>
    /// What's cleared in the Media window (DESIGN.md §18, "Media", "Clearing"): <c>user:</c> or <c>agent:</c> and the
    /// entry's key, its file or its bytes. Oldest first; a key leaves it when the entry is put back, or seen again.
    /// </summary>
    public List<string> ClearedMedia { get; set; } = [];

    /// <summary>
    /// A usage limit stopped the tab's last turn, and it waits for the limit to reset (DESIGN.md §6, "Continuing after a
    /// limit resets"), so a restart keeps waiting.
    /// </summary>
    public LimitWait? LimitWait { get; set; }

    /// <summary>
    /// A reply the user chose with <b>Show as the plan</b> (DESIGN.md §5, "Tasks"), so a restored tab shows it on the Tasks
    /// page again. Null when there's none, and after <c>/clear</c>.
    /// </summary>
    public ChosenPlan? Plan { get; set; }

    /// <summary>
    /// The user closed the to-do list pinned at the top of the conversation while it had tasks left (DESIGN.md §5,
    /// "Tasks"), so a restored tab's stays closed. Cleared when it opens again, or its tasks are done.
    /// </summary>
    public bool TodoListClosed { get; set; }

    /// <summary>The tab is a thread: other tabs in its group are its sub-threads (DESIGN.md §18, "Threads").</summary>
    public bool IsThread { get; set; }

    /// <summary>A thread asks the user before its Claude's message goes to a sub-thread. On by default.</summary>
    public bool AskBeforeSendingToSubThreads { get; set; } = true;

    /// <summary>The <see cref="Id"/> of the thread this tab is a sub-thread of; null for one that isn't.</summary>
    public string? ThreadId { get; set; }

    /// <summary>
    /// For a thread, the agent its last new sub-thread started (an agent's kind), which <b>New sub-thread</b> starts next;
    /// null for the folder's usual (DESIGN.md §18, "Agents side by side").
    /// </summary>
    public string? SubThreadAgent { get; set; }

    /// <summary>
    /// What's under the tab's row in the sidebar is folded away: its sub-threads, its subagents' rows and its project runs
    /// (DESIGN.md §4, "Sidebar"). Cleared once nothing is left under it.
    /// </summary>
    public bool RowsCollapsed { get; set; }

    /// <summary>
    /// For a thread, the sub-threads its Claude was last told about, one name per line ("" for none); null when it was
    /// never told, or was told it's no longer a thread. The next message carries a note when they differ.
    /// </summary>
    public string? ThreadNote { get; set; }

    /// <summary>
    /// What the tab's Claude was last told about subagents (DESIGN.md §5, "Subagents"), by the note Claude Code starts
    /// with or one on a message. The next message carries a note when the tab's setting no longer matches.
    /// </summary>
    public SubagentUse SubagentsTold { get; set; } = SubagentUse.ClaudeDecides;
}

/// <summary>What a tab's session took in the session library after its last copy there (DESIGN.md §9, "Writing").</summary>
public sealed class SyncedSize
{
    /// <summary>The session it was measured for: one the tab has left since, after <c>/clear</c> or a rewind, doesn't count.</summary>
    public string SessionId { get; set; } = "";

    /// <summary>Every file in the session's library folder, in bytes.</summary>
    public long Bytes { get; set; }
}

/// <summary>A reply the user chose as a tab's plan (DESIGN.md §5, "Tasks").</summary>
public sealed class ChosenPlan
{
    /// <summary>The reply's Markdown, as Claude wrote it.</summary>
    public string Text { get; set; } = "";

    /// <summary>When Claude wrote the reply; null when not known.</summary>
    public DateTimeOffset? WrittenAt { get; set; }

    /// <summary>When the user chose it: a plan approved after this takes its place.</summary>
    public DateTimeOffset ChosenAt { get; set; }
}

/// <summary>Per-tab settings that replace the defaults (DESIGN.md §14, "Per-tab overrides"). Null means "use the default".</summary>
public sealed class TabOverrides
{
    public string? Model { get; set; }

    public string? Effort { get; set; }

    public string? PermissionMode { get; set; }

    public CheckInSettings? CheckIns { get; set; }

    /// <summary>The process monitor for this tab (DESIGN.md §4), or null for Settings → Tabs.</summary>
    public bool? ShowProcessMonitor { get; set; }

    /// <summary>
    /// Continue a task a usage limit stopped once the limit resets (DESIGN.md §6, "Continuing after a limit resets"), or
    /// null for Settings → Usage.
    /// </summary>
    public bool? ContinueAfterLimitReset { get; set; }

    /// <summary>
    /// Carry on with usage credits once a limit is used up (DESIGN.md §6, "Tabs that don't use usage credits"), or null
    /// for Settings → Usage. The tab's menu sets it too.
    /// </summary>
    public bool? UseUsageCredits { get; set; }

    /// <summary>Whether Claude may use subagents in this tab (DESIGN.md §5, "Subagents"), or null for Settings → Claude Code.</summary>
    public SubagentUse? Subagents { get; set; }

    /// <summary>
    /// Fold each chain of steps in this tab (DESIGN.md §18, "Conversation cards"), or null for Settings → Conversation.
    /// The tab's menu and the message box's <b>Steps</b> set it too.
    /// </summary>
    public bool? FoldChains { get; set; }

    public bool HasAny => Model is not null || Effort is not null || PermissionMode is not null || CheckIns is not null || ShowProcessMonitor is not null
        || ContinueAfterLimitReset is not null || UseUsageCredits is not null || Subagents is not null || FoldChains is not null;
}

/// <summary>The periods the Usage panel's token sections can cover (DESIGN.md §18, "The Usage panel").</summary>
public enum UsagePanelPeriod
{
    /// <summary>From the current 5-hour window's start.</summary>
    SessionWindow,

    /// <summary>The weekly limit's own week when it's known, otherwise the last 7 days.</summary>
    Week,

    /// <summary>The last 30 days.</summary>
    Month,
}

public sealed class RecentFolder
{
    public string Path { get; set; } = "";

    public DateTimeOffset LastUsed { get; set; }
}
