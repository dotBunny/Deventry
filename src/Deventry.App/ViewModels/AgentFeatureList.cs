using Deventry.App.Services;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// What differs by agent, as people see it (DESIGN.md §18, "Agents side by side"): each of <see cref="AgentFeatures"/>
/// someone would notice, by name, for Settings → Agents → All agents → <b>What each agent can do</b>, and the line a tab's
/// menu ends with for what its agent can't do.
/// </summary>
public static class AgentFeatureList
{
    /// <summary>A feature's row in the table.</summary>
    /// <param name="Page">Its page in the guide, from the site's root: "conversation/rewind-and-branch".</param>
    /// <param name="Cant">How a tab's menu says its agent lacks it, after "Codex can't"; null for one that isn't in the menu.</param>
    public sealed record Entry(AgentFeatures Feature, string Page, string Name, string? Cant = null)
    {
        public string Url => $"{HelpLinks.SiteUrl}{Page}/";
    }

    /// <summary>In the table's order. Those only Deventry's own workings notice (transcripts, polled usage) aren't listed.</summary>
    public static IReadOnlyList<Entry> All { get; } =
    [
        new(AgentFeatures.Copies, "conversation/rewind-and-branch", "Go back to an earlier message, branch and open a copy", "go back to an earlier message or duplicate the tab"),
        new(AgentFeatures.SessionLibrary, "history/syncing-a-tab", "Sync its sessions to your other machines", "sync to other machines"),
        new(AgentFeatures.Threads, "threads/what-threads-are", "Be a thread (any agent's tab can be a sub-thread)", "be a thread"),
        new(AgentFeatures.Worktrees, "tabs/worktree-tabs", "Start in a worktree of its own"),
        new(AgentFeatures.ApiKeyAccounts, "accounts", "Run a folder or a tab under an API key"),
        new(AgentFeatures.Accounts, "accounts", "Run on a cloud provider or a local model"),
        new(AgentFeatures.PlanLimits, "usage/when-a-limit-stops-a-task", "Show its plan's limits, and wait for one to reset"),
        new(AgentFeatures.SessionMessaging, "threads/reaching-other-sessions", "Message other sessions on this computer with @"),
        new(AgentFeatures.GeneratedTitles, "tabs/names-marks-and-pins", "Name its tab after the first prompt"),
        new(AgentFeatures.McpServers, "tabs/mcp-servers", "Show its MCP servers, and sign in to them"),
        new(AgentFeatures.PromptSuggestions, "composer/prompt-suggestions", "Suggest your next prompt"),
        new(AgentFeatures.Ultracode, "composer/model-effort-and-output-style", "Ultracode"),
        new(AgentFeatures.OutputStyles, "composer/model-effort-and-output-style", "Output styles"),
        new(AgentFeatures.PromptCacheTimer, "usage/the-prompt-cache", "The prompt cache's countdown"),
        new(AgentFeatures.RemoteControl, "away/the-claude-app", "Connect to the Claude app", "connect to the Claude app"),
        new(AgentFeatures.UsageCredits, "usage/tabs-that-dont-use-usage-credits", "Use usage credits past a limit", "use usage credits"),
        new(AgentFeatures.ClaudeDocs, "plans/claude-docs", "Claude Docs"),
    ];

    /// <summary>
    /// The line a tab's menu ends with: "GitHub Copilot can't go back to an earlier message or duplicate the tab, sync to
    /// other machines, be a thread, connect to the Claude app or use usage credits."; null when its agent can do all the menu has.
    /// </summary>
    public static string? MissingFromMenu(IAgentType agent)
    {
        var missing = All.Where(e => e.Cant is not null && !agent.Features.HasFlag(e.Feature)).Select(e => e.Cant!).ToList();
        return missing.Count == 0 ? null : $"{agent.Name} can't {Join(missing, "or")}.";
    }

    /// <summary>"a", "a or b", "a, b or c", with <paramref name="conjunction"/> before the last.</summary>
    internal static string Join(IReadOnlyList<string> items, string conjunction) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} {conjunction} {items[^1]}",
    };
}
