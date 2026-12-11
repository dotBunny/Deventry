using System.Text;
using System.Text.Json.Nodes;
using System.Web;
using Deventry.Core.Tests.Support;
using Deventry.Core.Tickets;
using Deventry.Core.Tickets.Jira;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Tickets;

/// <summary>
/// Jira's issues (DESIGN.md §18, "Tickets", "Requests"), from Jira Cloud and Jira Data Center, answered by a fake:
/// nothing reaches Jira.
/// </summary>
public sealed class JiraApiTests : IDisposable
{
    private static readonly TicketSource Cloud = new(JiraTicketsType.KindId, FakeJira.CloudServer, "SF", null, null, TicketSourceOrigin.Shared, 0);

    private static readonly TicketSource DataCenter = Cloud with { Server = FakeJira.DataCenterServer };

    private readonly FakeJira _jira = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly HttpClient _http;

    public JiraApiTests() => _http = new HttpClient(_jira);

    public void Dispose() => _http.Dispose();

    private JiraApi CloudApi(string? token = FakeJira.ApiToken, string? email = FakeJira.Email) =>
        new(new TicketTrackerContext(_http, _time, FakeJira.CloudServer, token, "Deventry/test", email));

    private JiraApi DataCenterApi(string? token = FakeJira.PersonalToken) =>
        new(new TicketTrackerContext(_http, _time, FakeJira.DataCenterServer, token, "Deventry/test"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Basic => $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{FakeJira.Email}:{FakeJira.ApiToken}"))}";

    // ---- The query -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_lists_query_is_the_project_the_sources_query_the_state_Mine_the_words_and_the_order()
    {
        Assert.Equal("project = \"SF\" AND statusCategory != Done ORDER BY created DESC", JiraApi.Jql(Cloud, TicketQuery.Default));
        Assert.Equal("project = \"SF\" AND (component = Gameplay) AND statusCategory = Done AND assignee = currentUser() AND text ~ \"rope crash\" ORDER BY updated DESC",
            JiraApi.Jql(Cloud with { Query = "component = Gameplay ORDER BY rank" }, new TicketQuery(TicketStateFilter.Closed, true, " rope crash ", TicketSort.Updated)));
        Assert.Equal("project = \"SF\" ORDER BY created ASC", JiraApi.Jql(Cloud, new TicketQuery(TicketStateFilter.All, Sort: TicketSort.Oldest)));
    }

    [Theory]
    [InlineData("sf-42", "key = \"SF-42\"")]
    [InlineData("status = \"In Progress\" order by priority", "(status = \"In Progress\")")]
    [InlineData("priority in (High, Highest)", "(priority in (High, Highest))")]
    [InlineData("assignee is EMPTY", "(assignee is EMPTY)")]
    [InlineData("crash on exit (PIE)!", "text ~ \"crash on exit PIE\"")]
    [InlineData("save-slot \"overwrite\"", "text ~ \"save slot overwrite\"")]
    [InlineData("   ", null)]
    public void The_filter_box_is_a_key_JQL_or_a_search_of_the_text(string typed, string? jql) => Assert.Equal(jql, JiraApi.Filter(typed));

    [Fact]
    public void A_project_and_its_words_are_quoted_with_their_quotes_escaped() => Assert.Equal("\"a \\\"b\\\" c\\\\d\"", JiraApi.Quoted("a \"b\" c\\d"));

    [Fact]
    public void Jiras_times_are_read_with_their_offset_without_a_colon()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 11, 9, 12, 0, TimeSpan.FromHours(2)), JiraApi.Time("2026-11-11T09:12:00.000+0200"));
        Assert.Equal(DateTimeOffset.UnixEpoch, JiraApi.Time("yesterday"));
    }

    // ---- Jira Cloud ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Clouds_list_is_the_projects_open_issues_with_their_fields_signed_in_with_the_email_and_token()
    {
        _jira.Add(41, "Old one", daysAgo: 3);
        _jira.Add(42, "Rope drops the player", status: "In Progress", assignee: "Kim Lee", labels: ["regression"], daysAgo: 1);
        _jira.Add(40, "Done", status: "Done");

        var page = await CloudApi().ListAsync(Cloud, TicketQuery.Default, cancellationToken: Token);

        Assert.Equal(["SF-42", "SF-41"], page.Tickets.Select(t => t.Key));
        var ticket = page.Tickets[0];
        Assert.Equal(("SF-42", "Rope drops the player", true, "In Progress"), (ticket.Id, ticket.Title, ticket.IsOpen, ticket.StateName));
        Assert.Equal(["regression"], ticket.Labels);
        Assert.Equal(["Kim Lee"], ticket.Assignees);
        Assert.Equal("Sam Park", ticket.Author);
        Assert.Equal("https://studio.atlassian.net/browse/SF-42", ticket.Url);
        Assert.Equal(new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero), ticket.Created);
        Assert.Null(page.Next);
        var (_, url, _, auth) = Assert.Single(_jira.RequestsCopy());
        Assert.StartsWith("https://studio.atlassian.net/rest/api/3/search/jql?", url);
        var query = HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.Equal("50", query["maxResults"]);
        Assert.Null(query["startAt"]);
        Assert.Equal(Basic, auth);
        Assert.DoesNotContain(FakeJira.ApiToken, url);
    }

    [Fact]
    public async Task Clouds_next_page_is_its_token()
    {
        for (var i = 1; i <= 60; i++)
        {
            _jira.Add(i, $"Issue {i}", daysAgo: i);
        }
        var api = CloudApi();

        var first = await api.ListAsync(Cloud, TicketQuery.Default, cancellationToken: Token);
        var second = await api.ListAsync(Cloud, TicketQuery.Default, first.Next, Token);

        Assert.Equal(50, first.Tickets.Count);
        Assert.Equal("page-50", first.Next);
        Assert.Equal(10, second.Tickets.Count);
        Assert.Null(second.Next);
        Assert.Equal("page-50", HttpUtility.ParseQueryString(new Uri(_jira.RequestsCopy()[^1].Url).Query)["nextPageToken"]);
    }

    [Fact]
    public async Task A_closed_issue_is_one_in_the_done_category()
    {
        _jira.Add(40, "Done", status: "Done");

        var ticket = Assert.Single((await CloudApi().ListAsync(Cloud, new TicketQuery(TicketStateFilter.Closed), cancellationToken: Token)).Tickets);

        Assert.False(ticket.IsOpen);
        Assert.Equal("Done", ticket.StateName);
    }

    [Fact]
    public async Task A_project_the_account_cant_see_says_which_and_JQL_Jira_refuses_keeps_its_words()
    {
        var anonymous = await Assert.ThrowsAsync<TicketException>(() => CloudApi(token: null).ListAsync(Cloud, TicketQuery.Default, cancellationToken: Token));
        var other = await Assert.ThrowsAsync<TicketException>(() => CloudApi().ListAsync(Cloud with { Project = "XX" }, TicketQuery.Default, cancellationToken: Token));
        var badJql = await Assert.ThrowsAsync<TicketException>(() => CloudApi().ListAsync(Cloud, new TicketQuery(Text: "badfield = 1"), cancellationToken: Token));

        Assert.Equal(TicketErrorKind.NotFound, anonymous.Kind);
        Assert.Equal("Jira didn't find the project SF on studio.atlassian.net.", anonymous.Message);
        Assert.Equal("Jira didn't find the project XX on studio.atlassian.net.", other.Message);
        Assert.Equal(TicketErrorKind.Other, badJql.Kind);
        Assert.Equal("Jira answered Field 'badfield' does not exist or you do not have permission to view it.", badJql.Message);
    }

    [Fact]
    public async Task A_ticket_has_its_document_as_Markdown_its_fields_and_its_latest_comments_oldest_first()
    {
        _jira.Add(42, "Rope drops the player", assignee: "Kim Lee");
        _jira.Comment(42, "Repro'd on 5.4.2.", cloud: true);
        _jira.Comment(42, "Not on 5.3.", cloud: true);
        _jira.Comment(42, "Fixed on main?", cloud: true);

        var detail = await CloudApi().GetAsync(Cloud, "SF-42", 2, Token);

        Assert.Equal("The rope **drops** the player.", detail.Body);
        Assert.Equal([new TicketField("Type", "Bug"), new TicketField("Priority", "High"), new TicketField("Components", "Gameplay, Physics")], detail.Fields);
        Assert.Equal(["Not on 5.3.", "Fixed on main?"], detail.Comments.Select(c => c.Body));
        Assert.Equal("Sam Park", detail.Comments[0].Author);
        Assert.Equal(3, detail.Ticket.Comments);
        Assert.Equal(1, detail.CommentsLeftOut);
        Assert.Contains("orderBy=-created&maxResults=2", _jira.RequestsCopy()[^1].Url);
    }

    [Fact]
    public async Task Without_a_token_its_anyone_without_asking_and_with_one_its_the_email()
    {
        Assert.Null(await CloudApi(token: null).WhoAmIAsync(Token));
        Assert.Empty(_jira.RequestsCopy());
        Assert.Equal(new TicketAccount(FakeJira.Email, "Kim Lee"), await CloudApi().WhoAmIAsync(Token));
    }

    [Fact]
    public async Task A_Cloud_token_without_its_email_is_refused_with_why_and_never_quoted()
    {
        var error = await Assert.ThrowsAsync<TicketException>(() => CloudApi(email: null).WhoAmIAsync(Token));
        var wrong = await Assert.ThrowsAsync<TicketException>(() => CloudApi(token: "ATATT3xWrong").WhoAmIAsync(Token));

        Assert.Equal(TicketErrorKind.Refused, error.Kind);
        Assert.EndsWith("On Jira Cloud, an API token goes with your Atlassian account's email: set both in Settings → Tickets → Jira.", error.Message);
        Assert.Equal($"Bearer {FakeJira.ApiToken}", _jira.RequestsCopy()[0].Authorization);
        Assert.Equal(TicketErrorKind.Refused, wrong.Kind);
        Assert.DoesNotContain("ATATT3xWrong", wrong.ToString());
        Assert.DoesNotContain(FakeJira.ApiToken, error.ToString());
    }

    [Fact]
    public async Task Clouds_limit_says_until_when()
    {
        _jira.RateLimited = true;

        var error = await Assert.ThrowsAsync<TicketException>(() => CloudApi().ListAsync(Cloud, TicketQuery.Default, cancellationToken: Token));

        Assert.Equal(TicketErrorKind.RateLimited, error.Kind);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(30), error.Until);
    }

    [Fact]
    public async Task The_states_are_the_transitions_now_but_the_current_one_with_done_last()
    {
        _jira.Add(42, "Rope drops the player");
        var ticket = (await CloudApi().GetAsync(Cloud, "SF-42", 100, Token)).Ticket;

        var states = await CloudApi().StatesAsync(Cloud, ticket, Token);
        await CloudApi().SetStateAsync(Cloud, "SF-42", states[0], Token);

        Assert.Equal(["Start progress", "Done"], states.Select(s => s.Label));
        Assert.Equal([false, true], states.Select(s => s.IsResolved));
        var (method, url, body, _) = _jira.RequestsCopy()[^1];
        Assert.Equal(HttpMethod.Post, method);
        Assert.EndsWith("/rest/api/3/issue/SF-42/transitions", url);
        Assert.Equal("21", (string)JsonNode.Parse(body!)!["transition"]!["id"]!);
        Assert.Equal("In Progress", _jira.Issues.Single().Status);
    }

    [Fact]
    public async Task A_transition_that_needs_more_says_to_open_it_on_Jira()
    {
        _jira.Add(42, "Rope drops the player");
        _jira.DoneNeedsResolution = true;

        var error = await Assert.ThrowsAsync<TicketException>(() => CloudApi().SetStateAsync(Cloud, "SF-42", new TicketStateChoice("Done", "31", true), Token));

        Assert.Equal("Jira answered Resolution is required. Done may need fields that only Jira asks for: open SF-42 on Jira.", error.Message);
    }

    [Fact]
    public async Task Writing_back_on_Cloud_comments_with_a_document_and_assigns_by_account_id_with_a_token_only()
    {
        _jira.Add(42, "Rope drops the player");

        await CloudApi().CommentAsync(Cloud, "SF-42", "**On it.**", Token);
        await CloudApi().AssignToMeAsync(Cloud, "SF-42", Token);
        var count = _jira.RequestsCopy().Count;
        var error = await Assert.ThrowsAsync<TicketException>(() => CloudApi(token: null).CommentAsync(Cloud, "SF-42", "On it.", Token));

        var requests = _jira.RequestsCopy();
        var comment = JsonNode.Parse(requests[0].Body!)!["body"]!;
        Assert.Equal("doc", (string)comment["type"]!);
        Assert.Equal("strong", (string)comment["content"]![0]!["content"]![0]!["marks"]![0]!["type"]!);
        Assert.Equal(FakeJira.AccountId, (string)JsonNode.Parse(requests[^1].Body!)!["accountId"]!);
        Assert.Equal("Kim Lee", _jira.Issues.Single().Assignee);
        Assert.Equal(TicketErrorKind.Refused, error.Kind);
        Assert.Equal("Set a token for studio.atlassian.net in Settings → Tickets → Jira to change tickets.", error.Message);
        Assert.Equal(count, requests.Count);
    }

    // ---- Jira Data Center ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Data_Centers_list_is_version_2s_search_by_where_a_page_starts_with_its_token_and_asks_which_Jira_once()
    {
        for (var i = 1; i <= 60; i++)
        {
            _jira.Add(i, $"Issue {i}", daysAgo: i);
        }
        var api = DataCenterApi();

        var first = await api.ListAsync(DataCenter, TicketQuery.Default, cancellationToken: Token);
        var second = await api.ListAsync(DataCenter, TicketQuery.Default, first.Next, Token);

        Assert.Equal(50, first.Tickets.Count);
        Assert.Equal("50", first.Next);
        Assert.Equal(10, second.Tickets.Count);
        Assert.Null(second.Next);
        Assert.Equal("https://jira.studio.example/jira/browse/SF-60", second.Tickets[^1].Url);
        var requests = _jira.RequestsCopy();
        Assert.Equal(["/jira/rest/api/2/serverInfo", "/jira/rest/api/2/search", "/jira/rest/api/2/search"], requests.Select(r => new Uri(r.Url).AbsolutePath));
        Assert.Equal("50", HttpUtility.ParseQueryString(new Uri(requests[^1].Url).Query)["startAt"]);
        Assert.Equal($"Bearer {FakeJira.PersonalToken}", requests[^1].Authorization);
    }

    [Fact]
    public async Task A_Data_Center_ticket_has_its_wiki_markup_as_Markdown_and_its_account_is_its_username()
    {
        _jira.Add(42, "Rope drops the player");
        _jira.Comment(42, "Repro'd on *5.4.2*.", cloud: false);

        var detail = await DataCenterApi().GetAsync(DataCenter, "SF-42", 100, Token);

        Assert.Equal("The rope **drops** the player.", detail.Body);
        Assert.Equal("Repro'd on **5.4.2**.", Assert.Single(detail.Comments).Body);
        Assert.Equal(new TicketAccount("kim", "Kim Lee"), await DataCenterApi().WhoAmIAsync(Token));
    }

    [Fact]
    public async Task Writing_back_on_Data_Center_comments_in_wiki_markup_and_assigns_by_username()
    {
        _jira.Add(42, "Rope drops the player");

        await DataCenterApi().CommentAsync(DataCenter, "SF-42", "**On it**, see `main`.", Token);
        await DataCenterApi().AssignToMeAsync(DataCenter, "SF-42", Token);

        var requests = _jira.RequestsCopy();
        var comment = requests.Single(r => r.Method == HttpMethod.Post);
        Assert.Equal("*On it*, see {{main}}.", (string)JsonNode.Parse(comment.Body!)!["body"]!);
        Assert.Equal("kim", (string)JsonNode.Parse(requests[^1].Body!)!["name"]!);
    }

    [Fact]
    public async Task An_address_with_no_Jira_says_so()
    {
        var api = new JiraApi(new TicketTrackerContext(_http, _time, "https://jira.studio.example/wrong", FakeJira.PersonalToken, "Deventry/test"));

        var error = await Assert.ThrowsAsync<TicketException>(() => api.ListAsync(DataCenter, TicketQuery.Default, cancellationToken: Token));

        Assert.Equal(TicketErrorKind.Other, error.Kind);
        Assert.Equal("There's no Jira at jira.studio.example/wrong: check its address.", error.Message);
    }

    [Fact]
    public void The_browsers_list_is_the_projects_query()
    {
        Assert.Equal("https://studio.atlassian.net/issues/?jql=project%20%3D%20%22SF%22%20AND%20%28component%20%3D%20Gameplay%29",
            CloudApi().ListUrl(Cloud with { Query = "component = Gameplay" }));
    }
}
