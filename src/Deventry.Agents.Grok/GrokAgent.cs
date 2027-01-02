using Deventry.Core.Agents;
using Deventry.Core.Status;

namespace Deventry.Agents.Grok;

/// <summary>
/// Grok Build, SpaceXSI's coding agent and Deventry's fifth (DESIGN.md §18, "xAI Grok Build, a fifth agent"), driven through
/// its Agent Client Protocol endpoint (<c>grok agent stdio</c>). It has none of what only Claude Code has, and can't be a
/// thread or carry a session on as a copy: ACP has no client tools here and Grok offers no fork.
/// </summary>
public sealed class GrokAgent : IAgentType
{
    public static GrokAgent Instance { get; } = new();

    private GrokAgent()
    {
    }

    /// <summary>Grok's kind: what a tab's state, a folder and the usage history keep for it.</summary>
    public const string KindName = "grok";

    public string Kind => KindName;

    public string Name => "Grok Build";

    public string ShortName => "Grok";

    /// <summary>SpaceX Super Intelligence LLC, which its legal pages and documentation name (DESIGN.md §18).</summary>
    public string Maker => "SpaceXSI";

    /// <summary>No status page of its maker's that Deventry can read, so its status is always unknown.</summary>
    public StatusPage StatusPage { get; } = new("Grok Build", "https://x.ai", null, []);

    public AgentFeatures Features => AgentFeatures.None;

    public string IconKey => "IconAgentGrok";

    public string ReplyIconKey => IconKey;

    /// <summary>A Grok tab's modes, ACP's session modes in Grok's words. None of them does everything without asking.</summary>
    public AgentModes Modes { get; } = new(
        [
            new(GrokModes.Agent, "Agent", "Ask before changing files or running commands"),
            new(GrokModes.Plan, "Plan", "Plan, and ask its questions, before changing anything"),
        ],
        Normalize: GrokModes.Normalize);

    /// <summary>Grok's tool that starts a subagent (DESIGN.md §18, "Subagents").</summary>
    public string SubagentTool => GrokToolCalls.SubagentTool;

    /// <summary>None: Deventry gives Grok no tools of its own, so its tabs can't be threads.</summary>
    public string ThreadTool => "";

    /// <summary>Grok's, which it sets for the hooks and commands it runs. Tracked in compat/grok-surface.yaml.</summary>
    public IReadOnlyList<string> SessionVariables { get; } =
    [
        "GROK_HOOK_EVENT",
        "GROK_HOOK_NAME",
        "GROK_SESSION_ID",
        "GROK_WORKSPACE_ROOT",
    ];

    public AgentSettings SettingsIn(AgentsSettings settings) => settings.Grok();

    public IAgentRuntime CreateRuntime(AgentContext context) => new GrokRuntime(context);
}
