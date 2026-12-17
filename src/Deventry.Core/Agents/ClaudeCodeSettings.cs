namespace Deventry.Core.Agents;

/// <summary>
/// Settings → Agents → Claude Code (<c>agents.claude-code</c>; DESIGN.md §13, "Agents as plugins"): where <c>claude</c> is
/// and how its new tabs start, as every agent has, then what only Claude Code has.
/// </summary>
public sealed class ClaudeCodeSettings : AgentSettings
{
    /// <summary>Check for Claude Code updates at launch and every few hours (DESIGN.md §12).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// New tabs start with <see cref="Settings.TabState.RemoteControl"/> on, connected to the Claude app (DESIGN.md §18,
    /// "Remote Control"). Off by default; it never changes open tabs.
    /// </summary>
    public bool ConnectNewTabsToClaudeApp { get; set; }

    /// <summary>Keep the computer from sleeping while a tab is connected to the Claude app (DESIGN.md §18). The display can still sleep.</summary>
    public bool KeepAwakeWhileConnected { get; set; } = true;

    /// <summary>
    /// A model alias or id Claude Code falls back to when the tab's model is overloaded (<c>--fallback-model</c>); null
    /// for none. Applies to tabs started after the change.
    /// </summary>
    public string? FallbackModel { get; set; }

    /// <summary>
    /// Claude Code keeps a copy of each file before Claude changes it, so a prompt's changes can be put back (DESIGN.md
    /// §5, "Rewind and branch"). On by default, as in Claude Code's terminal.
    /// </summary>
    public bool KeepFileCheckpoints { get; set; } = true;

    /// <summary>
    /// Claude gets Claude Code's task-tracking tools on every model, which it gives only older models by default, so the
    /// pinned list, the status line and the tab's row can follow Claude's tasks (DESIGN.md §5, "Tasks"). On by default.
    /// </summary>
    public bool GiveClaudeTaskList { get; set; } = true;

    /// <summary>A row in the conversation for every hook run, not only those that fail or print (DESIGN.md §5, "Hook runs").</summary>
    public bool ShowAllHookRuns { get; set; }

    /// <summary>
    /// Claude Code writes a one-line summary of each subagent's progress, for the agent map (DESIGN.md §18, "Agent map").
    /// Each is a model call that counts toward usage, so it's off by default.
    /// </summary>
    public bool SubagentProgressSummaries { get; set; }

    /// <summary>
    /// After each turn, Claude Code predicts the user's next prompt, which the empty composer shows (DESIGN.md §5, "Prompt
    /// suggestions"). Each is a model call that counts toward usage, so it's off by default.
    /// </summary>
    public bool PromptSuggestions { get; set; }

    /// <summary>What a new plain chat may use (<see cref="Chats.ChatTools"/>; DESIGN.md §4, "Chats"). Each chat can change it.</summary>
    public string NewChatTools { get; set; } = Chats.ChatTools.Web;
}

/// <summary>Claude Code's settings among the agents'.</summary>
public static class ClaudeCodeSettingsExtensions
{
    /// <summary>Claude Code's own settings (<c>agents.claude-code</c>).</summary>
    public static ClaudeCodeSettings ClaudeCode(this AgentsSettings settings) => settings.Get<ClaudeCodeSettings>(AgentKinds.ClaudeCode);
}
