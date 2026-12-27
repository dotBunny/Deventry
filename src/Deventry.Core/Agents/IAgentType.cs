namespace Deventry.Core.Agents;

/// <summary>
/// A kind of agent a tab can run, as <see cref="ProjectTools.IProjectType"/> is a kind of project (DESIGN.md §18, "Codex, a
/// second agent"): Claude Code, the one Deventry is made for, and Codex. A tab keeps its agent; a session can't move
/// between them.
/// </summary>
public interface IAgentType
{
    /// <summary>A stable id, such as <c>claude-code</c>: what a tab's state and a folder remember (<see cref="AgentKinds"/>).</summary>
    string Kind { get; }

    /// <summary>"Claude Code": its page in Settings, the <b>New tab</b> menu and the info card.</summary>
    string Name { get; }

    /// <summary>
    /// What the agent is called mid-sentence, for the model behind it: "Claude", in <i>Stopping Claude in Grappling
    /// hook</i> and <i>Claude is working</i>.
    /// </summary>
    string ShortName { get; }

    /// <summary>Who makes it: "Anthropic", under its name in the start screen's list of agents (DESIGN.md §11, "The start screen").</summary>
    string Maker { get; }

    /// <summary>What only some agents have, which a tab of this agent shows (<see cref="AgentFeatures"/>).</summary>
    AgentFeatures Features { get; }

    /// <summary>
    /// Its sessions sync to the user's other machines through the session library (DESIGN.md §9): its tabs can sync, and
    /// History lists them on every machine. One that doesn't, GitHub Copilot, keeps its sessions on this machine, and its
    /// Settings page says so.
    /// </summary>
    bool SupportsSessionSync => Features.HasFlag(AgentFeatures.SessionLibrary);

    /// <summary>
    /// What its models' tokens cost at their maker's list price (DESIGN.md §6, "Each agent's usage"), which prices its turns
    /// in dollars as every agent's are; null for one that bills its own way (GitHub Copilot's premium requests), whose turns
    /// go unpriced.
    /// </summary>
    IAgentPricing? Pricing => null;

    /// <summary>
    /// What one that bills its own way bills in, as the Tokens window says it: "premium requests". Null for one with
    /// <see cref="Pricing"/>, or that doesn't say.
    /// </summary>
    string? BillsBy => null;

    /// <summary>
    /// Its provider's public status page, for its status dot in the header and the banner (DESIGN.md §18, "Service
    /// status"); one whose <see cref="Status.StatusPage.SummaryUrl"/> is null has no feed Deventry can read, and its status is
    /// always unknown.
    /// </summary>
    Status.StatusPage StatusPage { get; }

    /// <summary>What each of its releases changed, for an update's <b>What's new</b> (DESIGN.md §12); null when there's no such page.</summary>
    string? ChangelogUrl => null;

    /// <summary>
    /// The newest version of it Deventry was tested with (DESIGN.md §16, "Tested versions"), which the update card says when
    /// the installed one is older; null when it doesn't track one.
    /// </summary>
    Version? LastTestedVersion => null;

    /// <summary>Its icon, by its key in the App's resources: the tab's row, menus and the header.</summary>
    string IconKey { get; }

    /// <summary>The icon on its replies in the conversation: its own, or Claude's card icon for Claude Code.</summary>
    string ReplyIconKey { get; }

    /// <summary>The modes its tabs work in, in its own words (DESIGN.md §7).</summary>
    AgentModes Modes { get; }

    /// <summary>The tool it starts a subagent with, as Deventry's notes to it name it: "the Agent tool", <c>spawn_agent</c>.</summary>
    string SubagentTool { get; }

    /// <summary>
    /// The tool a thread sends its sub-threads messages with (DESIGN.md §18, "Threads"): Claude Code's own
    /// <c>SendMessage</c>, or one Deventry gives it. Empty for an agent without <see cref="AgentFeatures.Threads"/>.
    /// </summary>
    string ThreadTool { get; }

    /// <summary>
    /// The variables its CLI sets for the processes it starts, which make another agent Deventry starts behave as its
    /// child: removed from every agent's environment (DESIGN.md §13, "Clean environment"). Not its user configuration.
    /// </summary>
    IReadOnlyList<string> SessionVariables { get; }

    /// <summary>Its own settings among the agents' (<c>agents.&lt;kind&gt;</c>), as its own type.</summary>
    AgentSettings SettingsIn(AgentsSettings settings);

    /// <summary>The agent on this machine: one for each running Deventry, made as it starts.</summary>
    IAgentRuntime CreateRuntime(AgentContext context);

    /// <summary>
    /// What a folder's own files would make a session of it there run or allow, which Deventry asks about before any
    /// agent's tab starts in a folder it hasn't been told to trust (DESIGN.md §7, "Folder trust"). Empty for an agent that
    /// runs none, or guards what it would itself, as Codex does a project it hasn't been told to trust. Read off the UI
    /// thread; a file it can't read is skipped.
    /// </summary>
    IReadOnlyList<Claude.ProjectSetting> FolderConfiguration(string folder) => [];

    /// <summary>
    /// A tab of it can start without the folder's own configuration (Claude Code's <c>--setting-sources user</c>), so the
    /// trust card offers <b>Start without it</b>. False for one that has no way, for which the card says so.
    /// </summary>
    bool StartsWithoutFolderConfiguration => false;
}

/// <summary>The agents' <see cref="IAgentType.Kind"/>s, as words, so a kind a later Deventry adds reads as unknown rather than failing.</summary>
public static class AgentKinds
{
    /// <summary>Claude Code's: the agent a tab runs when its state names none, as every tab saved before agents does.</summary>
    public const string ClaudeCode = "claude-code";
}

/// <summary>
/// What a tab shows only when its agent has it (DESIGN.md §18, "Codex, a second agent", "Hidden on a Codex tab"). The
/// session's own interfaces (<see cref="IRewindsFiles"/> and the rest) say what it can do; these say what the
/// tab offers before a session has started.
/// </summary>
[Flags]
public enum AgentFeatures
{
    None = 0,

    /// <summary>Remote Control, the Claude app's link to a session (DESIGN.md §18).</summary>
    RemoteControl = 1 << 0,

    /// <summary>Usage credits paying past a plan limit (DESIGN.md §6).</summary>
    UsageCredits = 1 << 1,

    /// <summary>Ultracode, Claude's own workflows of subagents (DESIGN.md §5, "Model and effort").</summary>
    Ultracode = 1 << 2,

    /// <summary>Claude Code's output styles (DESIGN.md §5).</summary>
    OutputStyles = 1 << 3,

    /// <summary>The next prompt the agent predicts (DESIGN.md §5, "Prompt suggestions").</summary>
    PromptSuggestions = 1 << 4,

    /// <summary>The prompt cache's countdown, which follows Anthropic's cache lifetimes (DESIGN.md §6, "Prompt cache").</summary>
    PromptCacheTimer = 1 << 5,

    /// <summary>Docs Claude writes with claude.ai's Docs connector (DESIGN.md §5, "Claude Docs").</summary>
    ClaudeDocs = 1 << 6,

    /// <summary>Other sessions on this machine, which the composer's <c>@</c> names (DESIGN.md §5, "Autocomplete").</summary>
    SessionMessaging = 1 << 7,

    /// <summary>A session title the agent writes after the first prompt (DESIGN.md §13, "Session naming").</summary>
    GeneratedTitles = 1 << 8,

    /// <summary>
    /// Claude Code's accounts besides Default, which a tab runs under: API keys, cloud providers, local models (DESIGN.md
    /// §4, "Accounts"). An agent with accounts of its own kind has <see cref="ApiKeyAccounts"/> alone.
    /// </summary>
    Accounts = 1 << 9,

    /// <summary>
    /// Deventry reads the session's transcript: for its earlier conversation, and for the point a rewind resumes at (DESIGN.md
    /// §9). Without it, the agent hands its conversation back itself.
    /// </summary>
    Transcripts = 1 << 10,

    /// <summary>
    /// Deventry asks for its plan's usage (Claude Code's <c>get_usage</c>, polled; DESIGN.md §6). Without it, the agent says
    /// its limits itself as its sessions run (<see cref="Sessions.AgentLimitsReported"/>), or has none to say.
    /// </summary>
    PolledUsage = 1 << 11,

    /// <summary>
    /// A tab of it can be a thread (DESIGN.md §18, "Threads"): it has a tool to send its sub-threads messages with
    /// (<see cref="IAgentType.ThreadTool"/>). Any agent's tab can be a sub-thread.
    /// </summary>
    Threads = 1 << 12,

    /// <summary>
    /// It carries a session on as a copy, from its end or an earlier point in it: <b>Open a copy</b>, rewind and branch
    /// (DESIGN.md §5, "Rewind and branch").
    /// </summary>
    Copies = 1 << 13,

    /// <summary>
    /// Its sessions sync to other machines through the session library (DESIGN.md §9): Deventry copies its session's file
    /// there, and brings another machine's later turns back into it.
    /// </summary>
    SessionLibrary = 1 << 14,

    /// <summary>
    /// A tab of it can start in a new git worktree of its own, which its agent makes (Claude Code's <c>--worktree</c>):
    /// <b>New tab in a worktree</b>, and a ticket's, a timed message's or a sub-thread's in one (DESIGN.md §4, "Worktree
    /// tabs").
    /// </summary>
    Worktrees = 1 << 15,

    /// <summary>
    /// Its plan has limits Deventry knows of, read or reported (<see cref="PolledUsage"/>, <see cref="Sessions.AgentLimitsReported"/>):
    /// a tab of it waits at one and can carry on when it resets (DESIGN.md §6, "When a limit stops a task"). Without it,
    /// Tab settings has no <b>Continue when a limit resets</b> (DESIGN.md §18, "Agents side by side").
    /// </summary>
    PlanLimits = 1 << 16,

    /// <summary>A folder's tabs, or one tab, can run under an API key of the user's, apart from the agent's own sign-in.</summary>
    ApiKeyAccounts = 1 << 17,

    /// <summary>Its sessions say which MCP servers they have (<see cref="IHasMcpServers"/>), for the MCP tool window (DESIGN.md §4, "MCP servers").</summary>
    McpServers = 1 << 18,
}
