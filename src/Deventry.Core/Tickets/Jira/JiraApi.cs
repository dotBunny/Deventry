using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Deventry.Core.Tickets.Jira;

/// <summary>
/// Jira's REST API for a server's issues (DESIGN.md §18, "Tickets", "Requests"). Jira Cloud's is version 3, whose text
/// is Atlassian Document Format (<see cref="JiraDocument"/>) and whose search pages by a token; Jira Data Center's is
/// version 2, whose text is wiki markup (<see cref="JiraWiki"/>) and whose search pages by where a page starts. A
/// source's project and query, the list's state, <b>Mine</b>, the filter box's words and the order are one JQL query.
/// Cloud signs in with an email and an API token, Data Center with a personal access token; without one, Deventry
/// reads what the server shows anyone.
/// </summary>
public sealed partial class JiraApi : ITicketTracker
{
    /// <summary>How many tickets a page has.</summary>
    public const int PageSize = 50;

    private const string ListFields = "summary,status,labels,reporter,assignee,created,updated";

    private const string DetailFields = ListFields + ",description,issuetype,priority,components,fixVersions,resolution";

    private readonly TicketHttp _http;
    private readonly string _server;
    private readonly Lock _lock = new();
    private Task<bool>? _cloud;

    public JiraApi(TicketTrackerContext context)
    {
        _server = context.Server.TrimEnd('/');
        _http = new TicketHttp(context.Http, context.Time, "Jira", context.Token, context.UserAgent, context.Account);
    }

    // ---- Which Jira ------------------------------------------------------------------------------------------------

    /// <summary>A Jira Cloud site's address: <c>https://studio.atlassian.net</c>, or an older <c>jira.com</c> one.</summary>
    public static bool IsCloudAddress(string server) =>
        Uri.TryCreate(server, UriKind.Absolute, out var uri)
        && (uri.Host.EndsWith(".atlassian.net", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".jira.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The server is Jira Cloud: by its address, or else as its <c>serverInfo</c> says, asked once (a Data Center
    /// server, or Cloud on a domain of its own). One that couldn't be asked is asked again next time.
    /// </summary>
    private Task<bool> IsCloudAsync(CancellationToken cancellationToken)
    {
        if (IsCloudAddress(_server))
        {
            return Task.FromResult(true);
        }
        lock (_lock)
        {
            if (_cloud is null || _cloud.IsFaulted || _cloud.IsCanceled)
            {
                _cloud = AskCloudAsync();
            }
            return _cloud.WaitAsync(cancellationToken);
        }
    }

    private async Task<bool> AskCloudAsync()
    {
        try
        {
            var info = (await SendAsync(HttpMethod.Get, $"{_server}/rest/api/2/serverInfo", null, CancellationToken.None).ConfigureAwait(false)).Json;
            return string.Equals(Str(info, "deploymentType"), "Cloud", StringComparison.OrdinalIgnoreCase);
        }
        catch (TicketException ex) when (ex.Kind == TicketErrorKind.NotFound)
        {
            throw new TicketException(TicketErrorKind.Other, $"There's no Jira at {TicketServers.Key(_server)}: check its address.", inner: ex);
        }
    }

    /// <summary>It's known to be Cloud, without asking.</summary>
    private bool KnownCloud => IsCloudAddress(_server) || _cloud is { IsCompletedSuccessfully: true, Result: true };

    private string Api(bool cloud) => $"{_server}/rest/api/{(cloud ? 3 : 2)}";

    // ---- Reading ---------------------------------------------------------------------------------------------------

    public async Task<TicketAccount?> WhoAmIAsync(CancellationToken cancellationToken = default)
    {
        if (_http.Token is not { Length: > 0 })
        {
            return null;
        }
        var me = await MyselfAsync(cancellationToken).ConfigureAwait(false);
        var name = Str(me, "displayName");
        // Data Center's username; Cloud has none, so its email, when the account shows it.
        var login = Str(me, "name") is { Length: > 0 } user ? user
            : Str(me, "emailAddress") is { Length: > 0 } email ? email
            : name is { Length: > 0 } ? name
            : throw new TicketException(TicketErrorKind.Other, "Jira's answer about the account couldn't be read.");
        return new TicketAccount(login, name is { Length: > 0 } && name != login ? name : null);
    }

    private async Task<JsonObject> MyselfAsync(CancellationToken cancellationToken)
    {
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        return (await SendAsync(HttpMethod.Get, $"{Api(cloud)}/myself", null, cancellationToken).ConfigureAwait(false)).Json as JsonObject
            ?? throw new TicketException(TicketErrorKind.Other, "Jira's answer about the account couldn't be read.");
    }

    /// <summary>The one JQL query a list asks for: the project, the source's query, the state, <b>Mine</b>, the words typed and the order.</summary>
    public static string Jql(TicketSource source, TicketQuery query)
    {
        var clauses = new List<string> { $"project = {Quoted(source.Project)}" };
        if (source.Query is { Length: > 0 } narrowed && WithoutOrder(narrowed) is { Length: > 0 } where)
        {
            clauses.Add($"({where})");
        }
        if (query.State != TicketStateFilter.All)
        {
            clauses.Add(query.State == TicketStateFilter.Closed ? "statusCategory = Done" : "statusCategory != Done");
        }
        if (query.Mine)
        {
            clauses.Add("assignee = currentUser()");
        }
        if (Filter(query.Text) is { } filter)
        {
            clauses.Add(filter);
        }
        var order = query.Sort switch
        {
            TicketSort.Updated => "updated DESC",
            TicketSort.Oldest => "created ASC",
            _ => "created DESC",
        };
        return $"{string.Join(" AND ", clauses)} ORDER BY {order}";
    }

    /// <summary>
    /// The filter box's words as JQL: an issue's key finds it, words with JQL's operators are JQL as they're typed (its
    /// <c>ORDER BY</c> left to <b>Sort</b>), and anything else searches the issues' text, without the characters Jira's
    /// text search refuses. Null for nothing typed.
    /// </summary>
    public static string? Filter(string text)
    {
        var typed = text.Trim();
        if (typed.Length == 0)
        {
            return null;
        }
        if (IssueKey().IsMatch(typed))
        {
            return $"key = {Quoted(typed.ToUpperInvariant())}";
        }
        if (LooksLikeJql().IsMatch(typed))
        {
            return WithoutOrder(typed) is { Length: > 0 } where ? $"({where})" : null;
        }
        var words = Spaces().Replace(SearchReserved().Replace(typed, " "), " ").Trim();
        return words.Length == 0 ? null : $"text ~ {Quoted(words)}";
    }

    /// <summary>A project's key: <c>SF</c>, a letter, then letters, digits and underscores.</summary>
    public static bool IsProjectKey(string text) => ProjectKey().IsMatch(text);

    /// <summary>A JQL string: <c>"In Progress"</c>, its quotes and backslashes escaped.</summary>
    public static string Quoted(string value) => $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static string WithoutOrder(string jql) => OrderBy().Replace(jql, "").Trim();

    public async Task<TicketPage> ListAsync(TicketSource source, TicketQuery query, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        var jql = Uri.EscapeDataString(Jql(source, query));
        var fields = Uri.EscapeDataString(ListFields);
        var startAt = !cloud && int.TryParse(cursor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var from) ? Math.Max(0, from) : 0;
        var url = cloud
            ? $"{Api(cloud)}/search/jql?jql={jql}&fields={fields}&maxResults={PageSize}{(cursor is { Length: > 0 } token ? $"&nextPageToken={Uri.EscapeDataString(token)}" : "")}"
            : $"{Api(cloud)}/search?jql={jql}&fields={fields}&maxResults={PageSize}&startAt={startAt}";
        JsonNode? json;
        try
        {
            json = (await SendAsync(HttpMethod.Get, url, null, cancellationToken).ConfigureAwait(false)).Json;
        }
        catch (TicketException ex) when (ex.Kind is TicketErrorKind.NotFound or TicketErrorKind.Other)
        {
            // A project the account can't see is a query Jira refuses: asked about, it isn't there.
            if (ex.Kind == TicketErrorKind.NotFound || !await ProjectIsThereAsync(cloud, source.Project, cancellationToken).ConfigureAwait(false))
            {
                throw new TicketException(TicketErrorKind.NotFound, $"Jira didn't find the project {source.Project} on {source.ServerName}.", inner: ex);
            }
            throw;
        }
        var items = (Obj(json, "issues") as JsonArray ?? []).OfType<JsonObject>().ToArray();
        var tickets = items.Select(Ticket).OfType<Ticket>().ToList();
        string? next;
        if (cloud)
        {
            next = Obj(json, "isLast") is JsonValue last && last.TryGetValue<bool>(out var isLast) && isLast ? null : Str(json, "nextPageToken");
        }
        else
        {
            var end = startAt + items.Length;
            var more = Obj(json, "total") is JsonValue total && total.TryGetValue<int>(out var count) ? end < count : items.Length >= PageSize;
            next = more && items.Length > 0 ? end.ToString(CultureInfo.InvariantCulture) : null;
        }
        return new TicketPage(tickets, next is { Length: > 0 } ? next : null);
    }

    /// <summary>The project is one the account can see; asked only once a list has failed.</summary>
    private async Task<bool> ProjectIsThereAsync(bool cloud, string project, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(HttpMethod.Get, $"{Api(cloud)}/project/{Uri.EscapeDataString(project)}", null, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TicketException ex) when (ex.Kind is TicketErrorKind.NotFound or TicketErrorKind.Forbidden)
        {
            return false;
        }
        catch (TicketException)
        {
            return true;
        }
    }

    public async Task<TicketDetail> GetAsync(TicketSource source, string id, int maxComments, CancellationToken cancellationToken = default)
    {
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        var issueUrl = $"{Api(cloud)}/issue/{Uri.EscapeDataString(id)}";
        var issue = (await SendAsync(HttpMethod.Get, $"{issueUrl}?fields={Uri.EscapeDataString(DetailFields)}", null, cancellationToken).ConfigureAwait(false)).Json as JsonObject
            ?? throw new TicketException(TicketErrorKind.Other, $"Jira's answer about {id} couldn't be read.");
        var ticket = Ticket(issue) ?? throw new TicketException(TicketErrorKind.Other, $"Jira's answer about {id} couldn't be read.");
        var fields = Obj(issue, "fields");
        var others = new List<TicketField>();
        Add("Type", Str(Obj(fields, "issuetype"), "name"));
        Add("Priority", Str(Obj(fields, "priority"), "name"));
        Add("Components", Names(Obj(fields, "components")));
        Add("Fix versions", Names(Obj(fields, "fixVersions")));
        Add("Resolution", Str(Obj(fields, "resolution"), "name"));
        // The latest first, so the ones read are the latest; shown oldest first.
        var page = (await SendAsync(HttpMethod.Get, $"{issueUrl}/comment?orderBy=-created&maxResults={Math.Max(0, maxComments)}", null, cancellationToken)
            .ConfigureAwait(false)).Json;
        var comments = (Obj(page, "comments") as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => new TicketComment(Person(Obj(c, "author")) ?? "someone", Time(Str(c, "created")), Text(Obj(c, "body"))))
            .OrderBy(c => c.Created)
            .ToList();
        var total = Obj(page, "total") is JsonValue value && value.TryGetValue<int>(out var count) ? count : comments.Count;
        return new TicketDetail(ticket with { Comments = Math.Max(total, comments.Count) }, Text(Obj(fields, "description")), others, comments);

        void Add(string name, string? text)
        {
            if (text is { Length: > 0 })
            {
                others.Add(new TicketField(name, text));
            }
        }
    }

    public string ListUrl(TicketSource source)
    {
        var where = source.Query is { Length: > 0 } narrowed && WithoutOrder(narrowed) is { Length: > 0 } query
            ? $"project = {Quoted(source.Project)} AND ({query})"
            : $"project = {Quoted(source.Project)}";
        return $"{_server}/issues/?jql={Uri.EscapeDataString(where)}";
    }

    // ---- Writing back ----------------------------------------------------------------------------------------------

    /// <summary>A comment written as Markdown: Cloud's as a document, Data Center's in wiki markup.</summary>
    public async Task CommentAsync(TicketSource source, string id, string text, CancellationToken cancellationToken = default)
    {
        RequireToken();
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        var document = JiraDocument.FromMarkdown(text);
        JsonNode body = cloud ? document : JiraWiki.FromDocument(document);
        await ChangeAsync(HttpMethod.Post, $"{Api(cloud)}/issue/{Uri.EscapeDataString(id)}/comment", new JsonObject { ["body"] = body }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The issue's transitions now, but one to the state it's in: those to an open state first, then to a done one.</summary>
    public async Task<IReadOnlyList<TicketStateChoice>> StatesAsync(TicketSource source, Ticket ticket, CancellationToken cancellationToken = default)
    {
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        var json = (await SendAsync(HttpMethod.Get, $"{Api(cloud)}/issue/{Uri.EscapeDataString(ticket.Id)}/transitions", null, cancellationToken).ConfigureAwait(false)).Json;
        return [.. (Obj(json, "transitions") as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => (Id: Str(t, "id"), Name: Str(t, "name"), To: Str(Obj(t, "to"), "name"),
                Done: string.Equals(Str(Obj(Obj(t, "to"), "statusCategory"), "key"), "done", StringComparison.OrdinalIgnoreCase)))
            .Where(t => t.Id is { Length: > 0 } && t.Name is { Length: > 0 } && !string.Equals(t.To, ticket.StateName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Done)
            .Select(t => new TicketStateChoice(t.Name!, t.Id!, t.Done))];
    }

    /// <summary>Makes the transition, by its id.</summary>
    public async Task SetStateAsync(TicketSource source, string id, TicketStateChoice state, CancellationToken cancellationToken = default)
    {
        RequireToken();
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ChangeAsync(HttpMethod.Post, $"{Api(cloud)}/issue/{Uri.EscapeDataString(id)}/transitions",
                new JsonObject { ["transition"] = new JsonObject { ["id"] = state.Value } }, cancellationToken).ConfigureAwait(false);
        }
        catch (TicketException ex) when (ex.Kind == TicketErrorKind.Other)
        {
            throw new TicketException(TicketErrorKind.Other, $"{ex.Message} {state.Label} may need fields that only Jira asks for: open {id} on Jira.", inner: ex);
        }
    }

    /// <summary>Assigns it to the account: Cloud's by its account id, Data Center's by its username.</summary>
    public async Task AssignToMeAsync(TicketSource source, string id, CancellationToken cancellationToken = default)
    {
        RequireToken();
        var cloud = await IsCloudAsync(cancellationToken).ConfigureAwait(false);
        var me = await MyselfAsync(cancellationToken).ConfigureAwait(false);
        var body = cloud ? new JsonObject { ["accountId"] = Str(me, "accountId") } : new JsonObject { ["name"] = Str(me, "name") };
        await ChangeAsync(HttpMethod.Put, $"{Api(cloud)}/issue/{Uri.EscapeDataString(id)}/assignee", body, cancellationToken).ConfigureAwait(false);
    }

    // ---- The requests ----------------------------------------------------------------------------------------------

    /// <summary>A request, its refusal worded for a Cloud API token given without its email.</summary>
    private async Task<TicketResponse> SendAsync(HttpMethod method, string url, JsonNode? body, CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(method, url, body, null, Message, cancellationToken).ConfigureAwait(false);
        }
        catch (TicketException ex) when (ex.Kind == TicketErrorKind.Refused && _http.Token is { Length: > 0 } && _http.Account is null && KnownCloud)
        {
            throw new TicketException(TicketErrorKind.Refused,
                $"{ex.Message} On Jira Cloud, an API token goes with your Atlassian account's email: set both in Settings → Tickets → Jira.", inner: ex);
        }
    }

    private void RequireToken()
    {
        if (_http.Token is not { Length: > 0 })
        {
            throw new TicketException(TicketErrorKind.Refused, $"Set a token for {TicketServers.Key(_server)} in Settings → Tickets → Jira to change tickets.");
        }
    }

    /// <summary>A change, worded for an account that may only read when Jira refuses it.</summary>
    private async Task<TicketResponse> ChangeAsync(HttpMethod method, string url, JsonNode body, CancellationToken cancellationToken)
    {
        try
        {
            return await SendAsync(method, url, body, cancellationToken).ConfigureAwait(false);
        }
        catch (TicketException ex) when (ex.Kind == TicketErrorKind.Forbidden)
        {
            throw new TicketException(TicketErrorKind.Forbidden, $"Jira didn't let this account change the ticket: {ex.Message}", inner: ex);
        }
    }

    /// <summary>Jira's reasons, from its error's <c>errorMessages</c> and <c>errors</c>, or a gateway's <c>message</c>.</summary>
    private static string? Message(JsonNode? json)
    {
        var messages = (Obj(json, "errorMessages") as JsonArray ?? []).Select(Scalar);
        var errors = (Obj(json, "errors") as JsonObject ?? []).Select(e => Scalar(e.Value));
        var all = messages.Concat(errors).OfType<string>().Where(m => m.Length > 0).ToList();
        return all.Count > 0 ? string.Join(" ", all) : Str(json, "message");
    }

    // ---- Reading its answers ---------------------------------------------------------------------------------------

    private Ticket? Ticket(JsonObject issue)
    {
        if (Str(issue, "key") is not { Length: > 0 } key)
        {
            return null;
        }
        var fields = Obj(issue, "fields");
        var status = Obj(fields, "status");
        var open = !string.Equals(Str(Obj(status, "statusCategory"), "key"), "done", StringComparison.OrdinalIgnoreCase);
        var labels = (Obj(fields, "labels") as JsonArray ?? []).Select(Scalar).OfType<string>().ToArray();
        IReadOnlyList<string> assignees = Person(Obj(fields, "assignee")) is { } assignee ? [assignee] : [];
        var created = Time(Str(fields, "created"));
        return new Ticket(
            key, key, Str(fields, "summary") ?? "", open, Str(status, "name") is { Length: > 0 } state ? state : open ? "Open" : "Done", labels,
            Person(Obj(fields, "reporter")), created, Str(fields, "updated") is { } updated ? Time(updated) : created, 0, $"{_server}/browse/{key}", assignees);
    }

    /// <summary>A description's or comment's text as Markdown: Cloud's document, or Data Center's wiki markup.</summary>
    private static string Text(JsonNode? body) => body switch
    {
        JsonObject document => JiraDocument.ToMarkdown(document),
        JsonValue value when value.TryGetValue<string>(out var wiki) => JiraWiki.ToMarkdown(wiki),
        _ => "",
    };

    /// <summary>
    /// Jira's time: <c>2026-11-11T09:12:00.000+0000</c>, its offset written without a colon. The start of 1970 when it
    /// can't be read.
    /// </summary>
    public static DateTimeOffset Time(string? text) =>
        text is { Length: > 0 } && DateTimeOffset.TryParse(OffsetWithoutColon().Replace(text, "$1:$2"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : DateTimeOffset.UnixEpoch;

    private static string? Names(JsonNode? list) =>
        list is JsonArray items && items.Select(i => Str(i, "name")).OfType<string>().ToArray() is { Length: > 0 } names ? string.Join(", ", names) : null;

    private static string? Person(JsonNode? user) => Str(user, "displayName") is { Length: > 0 } name ? name : Str(user, "name");

    private static JsonNode? Obj(JsonNode? node, string name) => node is JsonObject obj ? obj[name] : null;

    private static string? Str(JsonNode? node, string name) => Scalar(Obj(node, name));

    private static string? Scalar(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectKey();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*-[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IssueKey();

    /// <summary>JQL's operators: <c>=</c>, <c>~</c>, <c>&lt;</c>, <c>&gt;</c>, <c>in (</c>, <c>is empty</c>.</summary>
    [GeneratedRegex(@"[=~<>]|\b(?:not\s+)?in\s*\(|\bis\s+(?:not\s+)?(?:empty|null)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LooksLikeJql();

    [GeneratedRegex(@"\border\s+by\b.*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex OrderBy();

    /// <summary>What Jira's text search refuses or reads as its own: Lucene's reserved characters.</summary>
    [GeneratedRegex(@"[+\-&|!(){}\[\]^~*?\\:""/]", RegexOptions.CultureInvariant)]
    private static partial Regex SearchReserved();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"([+-]\d{2})(\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetWithoutColon();
}
