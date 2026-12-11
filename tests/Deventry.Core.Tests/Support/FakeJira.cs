using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

namespace Deventry.Core.Tests.Support;

/// <summary>
/// Jira's REST API, answered here in the shapes Jira answers in (DESIGN.md §18, "Tickets", "Requests"): Jira Cloud at
/// <see cref="CloudServer"/> (version 3, Atlassian Document Format, an email with an API token) and Jira Data Center at
/// <see cref="DataCenterServer"/> (version 2, wiki markup, a personal access token, under a context path). Project SF's
/// issues, one with its comments, the account, the transitions and writing back. Without signing in, project SF can't
/// be seen. Every request is kept. Nothing reaches Jira.
/// </summary>
public sealed class FakeJira : HttpMessageHandler
{
    public const string CloudServer = "https://studio.atlassian.net";

    public const string DataCenterServer = "https://jira.studio.example/jira";

    public const string Email = "kim@studio.example";

    public const string ApiToken = "ATATT3xFfGF0FakeApiTokenForTestsOnly";

    public const string PersonalToken = "NjE2MzY4Fake.PersonalAccessTokenForTestsOnly";

    public const string AccountId = "5b10ac8d82e05b22cc7d4ef5";

    private readonly Lock _lock = new();

    public sealed class Issue
    {
        public required int Number { get; init; }

        public string Key => $"SF-{Number}";

        public required string Summary { get; set; }

        public string Status { get; set; } = "To Do";

        /// <summary>Its status's category: <c>new</c>, <c>indeterminate</c> or <c>done</c>.</summary>
        public string Category { get; set; } = "new";

        public string[] Labels { get; init; } = [];

        public string? Assignee { get; set; }

        public required DateTimeOffset Created { get; init; }

        /// <summary>Each comment's author, time and body: a document on Cloud, wiki markup on Data Center.</summary>
        public List<(string Author, DateTimeOffset Created, JsonNode Body)> Comments { get; } = [];
    }

    public List<Issue> Issues { get; } = [];

    /// <summary>Every request: its method, address, body and <c>Authorization</c>.</summary>
    public List<(HttpMethod Method, string Url, string? Body, string? Authorization)> Requests { get; } = [];

    public IReadOnlyList<(HttpMethod Method, string Url, string? Body, string? Authorization)> RequestsCopy()
    {
        lock (_lock)
        {
            return [.. Requests];
        }
    }

    /// <summary>The <c>jql</c> of the last list asked for.</summary>
    public string? LastJql { get; private set; }

    /// <summary>Jira Cloud's limit is used up: every request answers 429 with a <c>Retry-After</c>.</summary>
    public bool RateLimited { get; set; }

    /// <summary>The Done transition wants a resolution filled in, which only Jira's own screen asks for.</summary>
    public bool DoneNeedsResolution { get; set; }

    /// <summary>Adds an issue to project SF.</summary>
    public Issue Add(int number, string summary, string status = "To Do", string? assignee = null, string[]? labels = null, int daysAgo = 0)
    {
        var issue = new Issue
        {
            Number = number,
            Summary = summary,
            Status = status,
            Category = status switch { "Done" => "done", "In Progress" => "indeterminate", _ => "new" },
            Assignee = assignee,
            Labels = labels ?? [],
            Created = new DateTimeOffset(2026, 11, 13, 9, 0, 0, TimeSpan.Zero).AddDays(-daysAgo),
        };
        lock (_lock)
        {
            Issues.Add(issue);
        }
        return issue;
    }

    /// <summary>Adds a comment to <c>SF-<paramref name="number"/></c>, in each edition's text.</summary>
    public void Comment(int number, string text, bool cloud)
    {
        lock (_lock)
        {
            var issue = Issues.First(i => i.Number == number);
            issue.Comments.Add(("Sam Park", new DateTimeOffset(2026, 11, 13, 10, 0, 0, TimeSpan.Zero).AddMinutes(issue.Comments.Count),
                cloud ? Paragraph(Plain(text)) : JsonValue.Create(text)!));
        }
    }

    private static JsonObject Paragraph(params JsonNode[] content) => new()
    {
        ["type"] = "doc",
        ["version"] = 1,
        ["content"] = new JsonArray(new JsonObject { ["type"] = "paragraph", ["content"] = new JsonArray(content) }),
    };

    private static JsonObject Plain(string text) => new() { ["type"] = "text", ["text"] = text };

    public static HttpResponseMessage Json(HttpStatusCode status, JsonNode json) =>
        new(status) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Errors(HttpStatusCode status, string message) =>
        Json(status, new JsonObject { ["errorMessages"] = new JsonArray(message), ["errors"] = new JsonObject() });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_lock)
        {
            Requests.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString()));
            return Respond(request, body);
        }
    }

    private HttpResponseMessage Respond(HttpRequestMessage request, string? body)
    {
        var uri = request.RequestUri!;
        var cloud = uri.Host == "studio.atlassian.net";
        var path = cloud ? uri.AbsolutePath : uri.AbsolutePath.StartsWith("/jira/", StringComparison.Ordinal) ? uri.AbsolutePath[5..] : "";
        var query = HttpUtility.ParseQueryString(uri.Query);
        var version = cloud ? "3" : "2";
        if (RateLimited)
        {
            var limited = Errors(HttpStatusCode.TooManyRequests, "Rate limit exceeded.");
            limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return limited;
        }
        if (path == "/rest/api/2/serverInfo")
        {
            return Json(HttpStatusCode.OK, new JsonObject { ["deploymentType"] = cloud ? "Cloud" : "Server", ["version"] = cloud ? "1001.0.0" : "9.12.15" });
        }
        var auth = request.Headers.Authorization;
        var expected = cloud ? $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Email}:{ApiToken}"))}" : $"Bearer {PersonalToken}";
        if (auth is not null && auth.ToString() != expected)
        {
            return Errors(HttpStatusCode.Unauthorized, "You are not authenticated. Authentication required to perform this operation.");
        }
        var signedIn = auth is not null;
        var api = $"/rest/api/{version}/";
        if (!path.StartsWith(api, StringComparison.Ordinal))
        {
            return Errors(HttpStatusCode.NotFound, "Not found.");
        }
        var parts = path[api.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["myself"])
        {
            return signedIn
                ? Json(HttpStatusCode.OK, cloud
                    ? new JsonObject { ["accountId"] = AccountId, ["emailAddress"] = Email, ["displayName"] = "Kim Lee" }
                    : new JsonObject { ["name"] = "kim", ["key"] = "JIRAUSER10100", ["emailAddress"] = Email, ["displayName"] = "Kim Lee" })
                : Errors(HttpStatusCode.Unauthorized, "You are not authenticated. Authentication required to perform this operation.");
        }
        if (parts is ["project", var project])
        {
            return signedIn && project == "SF"
                ? Json(HttpStatusCode.OK, new JsonObject { ["key"] = "SF", ["name"] = "Starfall" })
                : Errors(HttpStatusCode.NotFound, $"No project could be found with key '{project}'.");
        }
        if ((cloud && parts is ["search", "jql"]) || (!cloud && parts is ["search"]))
        {
            LastJql = query["jql"] ?? "";
            if (!signedIn || !LastJql.StartsWith("project = \"SF\"", StringComparison.Ordinal))
            {
                var named = LastJql.Split('"') is [_, var key, ..] ? key : "";
                return Json(HttpStatusCode.BadRequest, new JsonObject
                {
                    ["errorMessages"] = new JsonArray($"The value '{named}' does not exist for the field 'project'."),
                    ["warningMessages"] = new JsonArray(),
                });
            }
            if (LastJql.Contains("badfield", StringComparison.Ordinal))
            {
                return Errors(HttpStatusCode.BadRequest, "Field 'badfield' does not exist or you do not have permission to view it.");
            }
            var listed = Issues
                .Where(i => !LastJql.Contains("statusCategory != Done", StringComparison.Ordinal) || i.Category != "done")
                .Where(i => !LastJql.Contains("statusCategory = Done", StringComparison.Ordinal) || i.Category == "done")
                .OrderByDescending(i => i.Created).ToList();
            var max = int.Parse(query["maxResults"] ?? "50");
            if (cloud)
            {
                var skip = query["nextPageToken"] is { } token ? int.Parse(token["page-".Length..]) : 0;
                var page = listed.Skip(skip).Take(max).ToList();
                var last = skip + page.Count >= listed.Count;
                var answer = new JsonObject { ["issues"] = new JsonArray([.. page.Select(i => (JsonNode)IssueJson(i, cloud, detail: false))]), ["isLast"] = last };
                if (!last)
                {
                    answer["nextPageToken"] = $"page-{skip + page.Count}";
                }
                return Json(HttpStatusCode.OK, answer);
            }
            var startAt = int.Parse(query["startAt"] ?? "0");
            return Json(HttpStatusCode.OK, new JsonObject
            {
                ["startAt"] = startAt,
                ["maxResults"] = max,
                ["total"] = listed.Count,
                ["issues"] = new JsonArray([.. listed.Skip(startAt).Take(max).Select(i => (JsonNode)IssueJson(i, cloud, detail: false))]),
            });
        }
        if (parts is ["issue", var id, ..] && Issues.FirstOrDefault(i => i.Key == id) is { } issue)
        {
            if (!signedIn)
            {
                return Errors(HttpStatusCode.NotFound, "Issue does not exist or you do not have permission to see it.");
            }
            switch (parts.Length > 2 ? parts[2] : null, request.Method.Method)
            {
                case (null, "GET"):
                    return Json(HttpStatusCode.OK, IssueJson(issue, cloud, detail: true));
                case ("comment", "GET"):
                    var max = int.Parse(query["maxResults"] ?? "5000");
                    var latest = query["orderBy"] == "-created" ? issue.Comments.OrderByDescending(c => c.Created) : issue.Comments.OrderBy(c => c.Created);
                    return Json(HttpStatusCode.OK, new JsonObject
                    {
                        ["startAt"] = 0,
                        ["maxResults"] = max,
                        ["total"] = issue.Comments.Count,
                        ["comments"] = new JsonArray([.. latest.Take(max).Select(c => (JsonNode)new JsonObject
                        {
                            ["author"] = Person(c.Author),
                            ["body"] = c.Body.DeepClone(),
                            ["created"] = Time(c.Created),
                        })]),
                    });
                case ("comment", "POST"):
                    var written = JsonNode.Parse(body!)!["body"]!;
                    if (cloud != written is JsonObject)
                    {
                        return Errors(HttpStatusCode.BadRequest, "Comment body is not valid!");
                    }
                    issue.Comments.Add(("Kim Lee", new DateTimeOffset(2026, 11, 13, 11, 0, 0, TimeSpan.Zero), written.DeepClone()));
                    return Json(HttpStatusCode.Created, new JsonObject { ["id"] = "10010" });
                case ("transitions", "GET"):
                    return Json(HttpStatusCode.OK, new JsonObject
                    {
                        ["transitions"] = new JsonArray(
                            Transition("31", "Done", "Done", "done"),
                            Transition("11", "To Do", "To Do", "new"),
                            Transition("21", "Start progress", "In Progress", "indeterminate")),
                    });
                case ("transitions", "POST"):
                    var transition = (string)JsonNode.Parse(body!)!["transition"]!["id"]!;
                    if (transition == "31" && DoneNeedsResolution)
                    {
                        return Json(HttpStatusCode.BadRequest, new JsonObject
                        {
                            ["errorMessages"] = new JsonArray(),
                            ["errors"] = new JsonObject { ["resolution"] = "Resolution is required." },
                        });
                    }
                    (issue.Status, issue.Category) = transition switch { "31" => ("Done", "done"), "21" => ("In Progress", "indeterminate"), _ => ("To Do", "new") };
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case ("assignee", "PUT"):
                    var assignee = JsonNode.Parse(body!)!;
                    if ((cloud ? (string?)assignee["accountId"] != AccountId : (string?)assignee["name"] != "kim"))
                    {
                        return Errors(HttpStatusCode.BadRequest, "User does not exist.");
                    }
                    issue.Assignee = "Kim Lee";
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        }
        return Errors(HttpStatusCode.NotFound, "Issue does not exist or you do not have permission to see it.");
    }

    private JsonObject IssueJson(Issue issue, bool cloud, bool detail)
    {
        var fields = new JsonObject
        {
            ["summary"] = issue.Summary,
            ["status"] = new JsonObject { ["name"] = issue.Status, ["statusCategory"] = new JsonObject { ["key"] = issue.Category } },
            ["labels"] = new JsonArray([.. issue.Labels.Select(l => (JsonNode)l)]),
            ["reporter"] = Person("Sam Park"),
            ["assignee"] = issue.Assignee is { } assignee ? Person(assignee) : null,
            ["created"] = Time(issue.Created),
            ["updated"] = Time(issue.Created.AddHours(1)),
        };
        if (detail)
        {
            fields["description"] = cloud
                ? Paragraph(Plain("The rope "), new JsonObject { ["type"] = "text", ["text"] = "drops", ["marks"] = new JsonArray(new JsonObject { ["type"] = "strong" }) }, Plain(" the player."))
                : "The rope *drops* the player.";
            fields["issuetype"] = new JsonObject { ["name"] = "Bug" };
            fields["priority"] = new JsonObject { ["name"] = "High" };
            fields["components"] = new JsonArray(new JsonObject { ["name"] = "Gameplay" }, new JsonObject { ["name"] = "Physics" });
            fields["fixVersions"] = new JsonArray();
            fields["resolution"] = issue.Category == "done" ? new JsonObject { ["name"] = "Fixed" } : null;
        }
        return new JsonObject { ["id"] = $"100{issue.Number}", ["key"] = issue.Key, ["fields"] = fields };
    }

    private static JsonObject Transition(string id, string name, string to, string category) =>
        new() { ["id"] = id, ["name"] = name, ["to"] = new JsonObject { ["name"] = to, ["statusCategory"] = new JsonObject { ["key"] = category } } };

    private static JsonObject Person(string name) => new() { ["displayName"] = name, ["active"] = true };

    /// <summary>Jira's time: its offset without a colon.</summary>
    private static string Time(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + "+0000";
}
