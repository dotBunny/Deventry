using System.Text.Json.Nodes;
using Deventry.Core.ProjectTools;

namespace Deventry.Core.Tickets.Jira;

/// <summary>
/// Jira as a ticket provider (DESIGN.md §18, "Tickets"): a project's issues, narrowed by JQL, in Jira Cloud or on a
/// Jira Data Center server. Every server is added in Settings; a project's files name its sources.
/// <code>{ "provider": "jira", "server": "https://studio.atlassian.net", "project": "SF", "query": "component = Gameplay" }</code>
/// </summary>
public sealed class JiraTicketsType : ITicketProviderType
{
    public const string KindId = "jira";

    public string Kind => KindId;

    public string Name => "Jira";

    public string Description => "Issues from Jira projects, in Jira Cloud or on a Jira Data Center server.";

    public string TicketWord => "issue";

    public IReadOnlyList<string> Keywords { get; } = ["jira", "atlassian", "issues", "jql", "token", "email", "server", "cloud", "data center"];

    public string? DefaultServer => null;

    public bool ServerHasScheme => true;

    public string ServerWord => "Jira server";

    public string ServerPlaceholder => "https://studio.atlassian.net";

    public IReadOnlyList<TicketSignIn> SignIns { get; } = [TicketSignIn.Token];

    public string TokenSteps =>
        "Jira Cloud: make an API token at id.atlassian.com → Security → Create and manage API tokens → Create API token (not one with scopes), "
        + "and give it with your Atlassian account's email. Jira Data Center: make a personal access token in your profile → Personal Access Tokens, "
        + "with no email. Without one, Deventry reads what the server shows anyone.";

    public string TokenPlaceholder => "API token or personal access token";

    public string? AccountWord => "Email";

    public string AccountPlaceholder => "Email, for Jira Cloud (empty for Data Center)";

    public string ProjectWord => "Project";

    public string ProjectPlaceholder => "SF";

    public bool HasQuery => true;

    public string QueryPlaceholder => "for example: component = Gameplay";

    public string QueryTip => "Narrows the project's tickets, in JQL without ORDER BY; empty for all of them.";

    public string FilterTip =>
        "Filter the issues by their text, or search with JQL: status = \"In Progress\", labels = crash, priority in (High, Highest). An issue's key finds it.";

    public string? CheckProject(string project) =>
        JiraApi.IsProjectKey(project.Trim()) ? null : "A project is its key, such as SF.";

    public TicketSource? ReadSource(JsonObject entry, TicketSourceOrigin origin, int index, string where, out string? problem)
    {
        problem = null;
        if (LenientJson.String(entry, "server")?.Trim() is not { Length: > 0 } written)
        {
            problem = $"{where} has no server, such as \"https://studio.atlassian.net\", so it was skipped.";
            return null;
        }
        if (TicketServers.Normalize(written, withScheme: true) is not { } server)
        {
            problem = $"{where}: \"{written}\" isn't a server's address, such as \"https://studio.atlassian.net\", so it was skipped.";
            return null;
        }
        if (LenientJson.String(entry, "project")?.Trim() is not { Length: > 0 } project || CheckProject(project) is not null)
        {
            problem = $"{where} has no project, such as \"SF\", so it was skipped.";
            return null;
        }
        var query = LenientJson.String(entry, "query")?.Trim() is { Length: > 0 } q ? q : null;
        return new TicketSource(KindId, server, project, query, LenientJson.String(entry, "name")?.Trim() is { Length: > 0 } name ? name : null, origin, index);
    }

    public JsonObject ToJson(TicketSource source, JsonNode? raw = null)
    {
        var entry = raw?.DeepClone() as JsonObject ?? [];
        entry["provider"] = KindId;
        entry["server"] = source.Server;
        entry["project"] = source.Project;
        entry.Remove("repository");
        Set("query", source.Query);
        Set("name", source.Name);
        return entry;

        void Set(string key, string? value)
        {
            if (value is { Length: > 0 })
            {
                entry[key] = value;
            }
            else
            {
                entry.Remove(key);
            }
        }
    }

    public bool FindsFromGit => false;

    /// <summary>Jira isn't found from git: a project's files name its sources.</summary>
    public TicketSource? FromRemote(string remoteUrl, IReadOnlyCollection<string> servers) => null;

    public ITicketTracker Connect(TicketTrackerContext context) => new JiraApi(context);
}
