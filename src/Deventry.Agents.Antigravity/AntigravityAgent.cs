using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Status;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Google's Antigravity CLI, Deventry's fourth agent (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), driven
/// through its Agent Client Protocol endpoint (<c>agy acp</c>). It carries a session on as a copy, and has none of what only
/// Claude Code has.
/// </summary>
public sealed class AntigravityAgent : IAgentType
{
    public static AntigravityAgent Instance { get; } = new();

    private AntigravityAgent()
    {
    }

    /// <summary>Antigravity's kind: what a tab's state, a folder and the usage history keep for it.</summary>
    public const string KindName = "antigravity";

    public string Kind => KindName;

    public string Name => "Google Antigravity";

    public string ShortName => "Antigravity";

    public string Maker => "Google";

    /// <summary>Google has no status page for it that Deventry can read, so its status is always unknown.</summary>
    public StatusPage StatusPage { get; } = new("Google Antigravity", "https://antigravity.google", null, []);

    /// <summary>Its releases, each with what it changed (DESIGN.md §12).</summary>
    public string? ChangelogUrl => "https://antigravity.google/docs/changelog/?tab=cli";

    /// <summary>A session goes on as a copy from any of its turns (<c>session/fork</c>), and a thread has Deventry's tool (<see cref="AntigravityTools"/>).</summary>
    public AgentFeatures Features => AgentFeatures.Copies | AgentFeatures.Threads;

    /// <summary>Its hooks and MCP servers in the folder (<see cref="AntigravityFolderConfiguration"/>), which it runs without asking.</summary>
    public IReadOnlyList<ProjectSetting> FolderConfiguration(string folder) => AntigravityFolderConfiguration.WhatRuns(folder);

    public string IconKey => "IconAgentAntigravity";

    public string ReplyIconKey => IconKey;

    /// <summary>An Antigravity tab's modes, ACP's session modes in its own words. None of them does everything without asking.</summary>
    public AgentModes Modes { get; } = new(
        [
            new(AntigravityModes.Ask, "Ask", "Ask before changing files or running commands"),
            new(AntigravityModes.AcceptEdits, "Accept edits", "Change files in the folder without asking, and ask before running commands"),
            new(AntigravityModes.Plan, "Plan", "Plan, and ask its questions, before changing anything"),
        ],
        AcceptEdits: AntigravityModes.AcceptEdits,
        Normalize: AntigravityModes.Normalize);

    /// <summary>Antigravity's tool that starts a subagent (DESIGN.md §18, "Subagents").</summary>
    public string SubagentTool => AntigravityToolCalls.SubagentTool;

    /// <summary>Deventry's own, which a tab that's a thread has (DESIGN.md §18, "Threads").</summary>
    public string ThreadTool => AntigravityTools.SendMessage;

    /// <summary>Antigravity's, which it sets for the commands it runs. Tracked in compat/antigravity-surface.yaml.</summary>
    public IReadOnlyList<string> SessionVariables { get; } =
    [
        "ANTIGRAVITY_AGENT",
        "ANTIGRAVITY_CONVERSATION_ID",
        "ANTIGRAVITY_TRAJECTORY_ID",
        "ANTIGRAVITY_LS_ADDRESS",
    ];

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.Antigravity();

    public IAgentRuntime CreateRuntime(AgentContext context) => new AntigravityRuntime(context);
}
