using Deventry.Core.Agents;

namespace Deventry.Core.Status;

/// <summary>
/// An agent's public status page (DESIGN.md §18, "Service status"): an Atlassian Statuspage v2, or a page that answers
/// as one, and the services on it that the agent relies on. Claude Code's is Anthropic's, Codex's OpenAI's and GitHub
/// Copilot's GitHub's.
/// </summary>
public sealed class StatusPage
{
    private readonly Func<string, WatchedService?> _match;

    private StatusPage(
        string agentKind, string subject, string host, string pageUrl, string summaryUrl, string? componentsUrl,
        IReadOnlyList<WatchedService> watched, IReadOnlyList<string> keywords, Func<string, WatchedService?> match)
    {
        AgentKind = agentKind;
        Subject = subject;
        Host = host;
        PageUrl = pageUrl;
        SummaryUrl = summaryUrl;
        ComponentsUrl = componentsUrl;
        Watched = watched;
        Keywords = keywords;
        _match = match;
    }

    /// <summary>Anthropic's, for Claude Code. status.claude.ai redirects to this host.</summary>
    public static readonly StatusPage Claude = new(
        AgentKinds.ClaudeCode, "Claude", "status.claude.com", "https://status.claude.com", "https://status.claude.com/api/v2/summary.json", null,
        [WatchedService.ClaudeCode, WatchedService.ClaudeApi, WatchedService.ClaudeAi], [], MatchClaude);

    /// <summary>
    /// OpenAI's, for Codex. Its summary lists only its first 25 components, without Codex's; the full list is
    /// <c>components.json</c>, in the same shape. Its incidents name no components.
    /// </summary>
    public static readonly StatusPage OpenAi = new(
        AgentKinds.Codex, "Codex", "status.openai.com", "https://status.openai.com", "https://status.openai.com/api/v2/summary.json",
        "https://status.openai.com/api/v2/components.json", [WatchedService.CodexCli, WatchedService.CodexApi], ["Codex"], MatchOpenAi);

    /// <summary>GitHub's, for GitHub Copilot.</summary>
    public static readonly StatusPage GitHub = new(
        AgentKinds.Copilot, "Copilot", "githubstatus.com", "https://www.githubstatus.com", "https://www.githubstatus.com/api/v2/summary.json", null,
        [WatchedService.Copilot, WatchedService.CopilotModels], ["Copilot"], MatchGitHub);

    /// <summary>Every agent's, in the order the agents are listed.</summary>
    public static IReadOnlyList<StatusPage> All { get; } = [Claude, OpenAi, GitHub];

    /// <summary>The agent whose page this is (<see cref="AgentKinds"/>).</summary>
    public string AgentKind { get; }

    /// <summary>What the dot and banner call it: "Claude is operational", "Codex is having problems".</summary>
    public string Subject { get; }

    /// <summary>The page's host, for messages: "Couldn't reach status.openai.com".</summary>
    public string Host { get; }

    /// <summary>The page itself, for people.</summary>
    public string PageUrl { get; }

    public string SummaryUrl { get; }

    /// <summary>The full list of components, when the summary's isn't; null when it is.</summary>
    public string? ComponentsUrl { get; }

    /// <summary>The services on the page the agent relies on.</summary>
    public IReadOnlyList<WatchedService> Watched { get; }

    /// <summary>
    /// What an incident or maintenance that names no components has in its name to concern the watched services. Empty
    /// on Claude's page, where any such incident is Claude's; OpenAI's and GitHub's carry far more than the agent, and
    /// OpenAI's incidents never name components.
    /// </summary>
    public IReadOnlyList<string> Keywords { get; }

    /// <summary>The page of an agent (<see cref="AgentKinds"/>); Claude's for one Deventry doesn't know.</summary>
    public static StatusPage For(string? agentKind) => All.FirstOrDefault(p => p.AgentKind == agentKind) ?? Claude;

    /// <summary>Which watched service a component is, by name, ignoring case and surrounding spaces; null for any other.</summary>
    public WatchedService? Match(string componentName) => _match(componentName.Trim());

    /// <summary>An incident or maintenance naming no components concerns the watched services.</summary>
    public bool Concerns(string unnamedIncident) =>
        Keywords.Count == 0 || Keywords.Any(k => unnamedIncident.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// "Claude Code"; a name containing "Claude API" or "api.anthropic.com" (today "Claude API (api.anthropic.com)");
    /// and "claude.ai". Not "Claude Console (platform.claude.com)", say.
    /// </summary>
    private static WatchedService? MatchClaude(string name)
    {
        if (name.Equals("Claude Code", StringComparison.OrdinalIgnoreCase))
        {
            return WatchedService.ClaudeCode;
        }
        if (name.Contains("Claude API", StringComparison.OrdinalIgnoreCase) || name.Contains("api.anthropic.com", StringComparison.OrdinalIgnoreCase))
        {
            return WatchedService.ClaudeApi;
        }
        return name.Equals("claude.ai", StringComparison.OrdinalIgnoreCase) ? WatchedService.ClaudeAi : null;
    }

    /// <summary>Codex's "CLI", which Deventry runs, and the "Codex API" it calls; not "Codex Web" or the IDE extensions.</summary>
    private static WatchedService? MatchOpenAi(string name)
    {
        if (name.Equals("CLI", StringComparison.OrdinalIgnoreCase) || name.Equals("Codex CLI", StringComparison.OrdinalIgnoreCase))
        {
            return WatchedService.CodexCli;
        }
        return name.Equals("Codex API", StringComparison.OrdinalIgnoreCase) ? WatchedService.CodexApi : null;
    }

    /// <summary>"Copilot", and "Copilot AI Model Providers", the models it calls.</summary>
    private static WatchedService? MatchGitHub(string name)
    {
        if (name.Equals("Copilot", StringComparison.OrdinalIgnoreCase))
        {
            return WatchedService.Copilot;
        }
        return name.Equals("Copilot AI Model Providers", StringComparison.OrdinalIgnoreCase) ? WatchedService.CopilotModels : null;
    }
}
