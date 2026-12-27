using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Status;
using Deventry.Core.Subagents;
using Deventry.Core.Threads;

namespace Deventry.Agents.ClaudeCode;

/// <summary>Claude Code, Deventry's first agent and the one it's made for: the default for a new tab.</summary>
public sealed class ClaudeCodeAgent : IAgentType
{
    public static ClaudeCodeAgent Instance { get; } = new();

    private ClaudeCodeAgent()
    {
    }

    public string Kind => AgentKinds.ClaudeCode;

    public string Name => "Claude Code";

    public string ShortName => "Claude";

    public string Maker => "Anthropic";

    public AgentFeatures Features =>
        AgentFeatures.RemoteControl | AgentFeatures.UsageCredits | AgentFeatures.Ultracode | AgentFeatures.OutputStyles
        | AgentFeatures.PromptSuggestions | AgentFeatures.PromptCacheTimer | AgentFeatures.ClaudeDocs | AgentFeatures.SessionMessaging
        | AgentFeatures.GeneratedTitles | AgentFeatures.Accounts | AgentFeatures.ApiKeyAccounts | AgentFeatures.McpServers | AgentFeatures.Transcripts | AgentFeatures.PolledUsage
        | AgentFeatures.Threads | AgentFeatures.Copies | AgentFeatures.SessionLibrary | AgentFeatures.Worktrees
        | AgentFeatures.PlanLimits;

    /// <summary>Its settings' hooks, helpers and environment, its skills' hooks and the servers in any <c>.mcp.json</c> (<see cref="FolderTrust"/>).</summary>
    public IReadOnlyList<ProjectSetting> FolderConfiguration(string folder) => FolderTrust.WhatRuns(folder);

    /// <summary>With <c>--setting-sources user</c>: without the folder's settings, MCP servers and CLAUDE.md.</summary>
    public bool StartsWithoutFolderConfiguration => true;

    /// <summary>
    /// Claude's status page (DESIGN.md §18, "Service status"): Claude Code itself; the Claude API it calls, a name containing
    /// "Claude API" or "api.anthropic.com" (today "Claude API (api.anthropic.com)"); and claude.ai, for sign-in and Remote
    /// Control. Others, such as the Console, don't count. status.claude.ai redirects to this host.
    /// </summary>
    public StatusPage StatusPage { get; } = new("Claude", "https://status.claude.com", "https://status.claude.com/api/v2/summary.json",
    [
        WatchedComponent.Named("Claude Code"),
        new("Claude API", name => name.Contains("Claude API", StringComparison.OrdinalIgnoreCase) || name.Contains("api.anthropic.com", StringComparison.OrdinalIgnoreCase)),
        WatchedComponent.Named("claude.ai"),
    ]);

    /// <summary>Claude Code's changelog (DESIGN.md §16, "What's watched").</summary>
    public string? ChangelogUrl => "https://github.com/anthropics/claude-code/blob/main/CHANGELOG.md";

    public Version? LastTestedVersion => ClaudeLocator.LastTestedVersion;

    public string IconKey => "IconAgentClaudeCode";

    /// <summary>Anthropic's list prices; Claude Code also prices its own turns, which its records keep.</summary>
    public IAgentPricing? Pricing => Core.Accounts.ListPrices.Pricing;

    public string ReplyIconKey => "IconCardClaude";

    /// <summary>Claude Code's permission modes, with the names Deventry shows for them (DESIGN.md §7).</summary>
    public AgentModes Modes { get; } = new(
        [
            new(StartingPermissionMode.Manual, "Manual", "Ask before edits and commands"),
            new(AcceptEditsMode, "Accept edits", "Edit files without asking; still ask before commands"),
            new("plan", "Plan", "Look around and plan; don't change anything"),
            new(StartingPermissionMode.Auto, "Auto", "Don't ask; a safety check reviews actions and blocks risky ones") { IsAuto = true },
            new(BypassMode, "Bypass permissions", "Skip permission prompts; Claude Code's own deny and ask rules still apply")
            {
                IsBypass = true,
                ConfirmationAction = "Bypass permissions",
                BypassDetail = "Claude Code's own deny and ask rules still apply.",
                RefusalHint = "Claude Code only allows this in a session that started in Bypass permissions mode; set that in Tab settings, then restart the tab.",
            },
        ],
        AcceptEdits: AcceptEditsMode,
        // Modes it can be in that the picker doesn't offer keep their name; no mode yet is Manual, its default.
        OtherLabels: new Dictionary<string, string> { [""] = "Manual", ["manual"] = "Manual", ["dontAsk"] = "Don't ask" });

    public string SubagentTool => SubagentMessages.ClaudeTool;

    public string ThreadTool => SendMessageCall.ToolName;

    public IReadOnlyList<string> SessionVariables => ClaudeEnvironment.ClaudeCodeVariables;

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.ClaudeCode();

    public IAgentRuntime CreateRuntime(AgentContext context) => new ClaudeCodeRuntime(context);

    /// <summary>Edits files without asking.</summary>
    public const string AcceptEditsMode = "acceptEdits";

    /// <summary>Skips permission prompts.</summary>
    public const string BypassMode = "bypassPermissions";
}
