using Deventry.Core.Agents;
using Deventry.Core.Status;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex, OpenAI's coding agent, Deventry's second (DESIGN.md §18, "Codex, a second agent"), driven through
/// <c>codex app-server</c>. It has none of what only Claude Code has.
/// </summary>
public sealed class CodexAgent : IAgentType
{
    public static CodexAgent Instance { get; } = new();

    private CodexAgent()
    {
    }

    /// <summary>Codex's kind: what a tab's state, a folder and the usage history keep for it.</summary>
    public const string KindName = "codex";

    public string Kind => KindName;

    public string Name => "Codex";

    public string ShortName => "Codex";

    public string Maker => "OpenAI";

    /// <summary>
    /// OpenAI's status page, which runs on incident.io (DESIGN.md §18, "Service status"). Its Statuspage-style summary
    /// lists no Codex component and lags weeks behind, and its component list has Codex's parts but no incidents, so
    /// Deventry has no feed of it to rely on: Codex's status stays unknown, and the page is a link.
    /// </summary>
    public StatusPage StatusPage { get; } = new("Codex", "https://status.openai.com", null, []);

    /// <summary>Codex's releases on GitHub, each with what it changed (DESIGN.md §12).</summary>
    public string? ChangelogUrl => "https://github.com/openai/codex/releases";

    public Version? LastTestedVersion => CodexLocator.LastTestedVersion;

    public AgentFeatures Features => AgentFeatures.Threads | AgentFeatures.Copies | AgentFeatures.SessionLibrary | AgentFeatures.PlanLimits
        | AgentFeatures.ApiKeyAccounts;

    // No FolderConfiguration of its own: Codex loads a project's .codex layer (its config.toml's MCP servers, hooks.json,
    // rules) only for a project trusted in its own config.toml, and runs a hook only once it's been reviewed in Codex, by
    // its hash (DESIGN.md §7, "Folder trust"). What it would run from a folder, the user has trusted in Codex itself.

    public string IconKey => "IconAgentCodex";

    /// <summary>OpenAI's API list prices, which price each Codex turn's tokens (DESIGN.md §6, "Each agent's usage").</summary>
    public IAgentPricing? Pricing => CodexPrices.Instance;

    public string ReplyIconKey => IconKey;

    /// <summary>A Codex tab's modes, in Codex's words (DESIGN.md §18, "Codex, a second agent", "Modes").</summary>
    public AgentModes Modes { get; } = new(
        [
            new(CodexModes.ReadOnly, "Read only", "Read anything; ask before changing a file or running a command that would"),
            new(CodexModes.Auto, "Auto", "Change files and run commands in the project; ask for anything outside it or the network"),
            new(CodexModes.Plan, "Plan", "Plan, and ask its questions, before changing anything"),
            new(CodexModes.FullAccess, "Full access", "Do anything without asking, outside the sandbox")
            {
                IsBypass = true,
                BypassDetail = "Codex will work outside the sandbox.",
            },
        ],
        Normalize: CodexModes.Normalize);

    /// <summary>Codex's tool that starts a subagent (DESIGN.md §18, "Subagents").</summary>
    public string SubagentTool => "spawn_agent";

    public string ThreadTool => CodexTools.SendMessage;

    /// <summary>Codex's, from the 2026-11-17 spike against Codex 0.169.0. Tracked in compat/codex-surface.yaml.</summary>
    public IReadOnlyList<string> SessionVariables { get; } =
    [
        "CODEX_THREAD_ID",
        "CODEX_SESSION_ID",
        "CODEX_TOOL_CALL_ID",
        "CODEX_CI",
        "CODEX_SANDBOX",
        "CODEX_SANDBOX_NETWORK_DISABLED",
        "CODEX_VERSION",
        "CODEX_APPLY_PATCH_PRESERVE_LINE_ENDINGS",
    ];

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.Codex();

    public IAgentRuntime CreateRuntime(AgentContext context) => new CodexRuntime(context);
}
