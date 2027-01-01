using System.Globalization;
using Deventry.Agents.Antigravity;
using Deventry.Core.History;
using Deventry.Core.Settings;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>Antigravity's conversations as History lists them (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), from files as <c>agy</c> 1.6.7 keeps them.</summary>
public sealed class AntigravityHistoryTests : IDisposable
{
    private const string First = "1f6e0b93-4c27-4a5d-b8e2-d97a3c50f841", Second = "82002183-c725-4743-8ff0-861e07fa57b9";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2027-01-01T12:00:00Z", CultureInfo.InvariantCulture);
    private readonly TempFolder _temp = new("deventry-agy-history");

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Home => _temp.Combine("agy");

    private string Project => _temp.CreateFolder("star fall");

    [Fact]
    public void Each_is_listed_with_its_folder_its_title_and_what_was_said_newest_first()
    {
        AntigravityDemo.WriteSession(Home, First, Project, "Why the dash ignores slopes", Now.AddDays(-2), [("Dashing up a slope barely moves you.", "It launches level."), ("Fix it?", "Follow the floor.")]);
        AntigravityDemo.WriteSession(Home, Second, Project, "", Now, [("Add a wall jump", "Done.")]);

        var sessions = AntigravityHistory.Scan(Home, Token);

        Assert.Equal([(Second, null, "Add a wall jump", 2), (First, "Why the dash ignores slopes", "Dashing up a slope barely moves you.", 4)],
            sessions.Select(s => (s.SessionId, s.Title, s.FirstPrompt!, s.MessageCount)));
        Assert.All(sessions, s => Assert.Equal((Project, AntigravityAgent.KindName), (s.Folder, s.Agent)));
        Assert.Equal(Now, sessions[0].LastActivity);
        Assert.Equal("Follow the floor.", ReplySearch.Last(sessions[1].TranscriptPath, AntigravityHistory.Replies, Token));
    }

    [Fact]
    public void One_that_was_deleted_isnt_listed_though_its_transcript_stays()
    {
        AntigravityDemo.WriteSession(Home, First, Project, "Gone", Now, [("Hello", "Hi")]);
        File.Delete(AntigravityHistory.DatabaseOf(Home, First));

        Assert.Empty(AntigravityHistory.Scan(Home, Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a database")]
    public void Without_agys_list_they_are_found_by_their_files(string? list)
    {
        AntigravityDemo.WriteSession(Home, First, Project, "A title", Now, [("Hello", "Hi")]);
        File.Delete(_temp.Combine("agy", "conversation_summaries.db"));
        if (list is not null)
        {
            _temp.Write("agy/conversation_summaries.db", list);
        }

        var session = Assert.Single(AntigravityHistory.Scan(Home, Token));

        Assert.Equal((First, null, null, "Hello"), (session.SessionId, session.Title, session.Folder, session.FirstPrompt));
    }

    [Fact]
    public void A_copys_transcript_starts_where_it_was_made_so_the_list_says_what_its_about()
    {
        AntigravityDemo.WriteSession(Home, First, Project, "", Now, [("The first thing asked", "Yes")]);
        var transcript = AntigravityHistory.TranscriptOf(Home, First);
        File.WriteAllText(transcript, """
            {"step_index":7,"source":"USER_EXPLICIT","type":"USER_INPUT","content":"<USER_REQUEST>\nA later thing\n</USER_REQUEST>\n<ADDITIONAL_METADATA>\nnot said\n</ADDITIONAL_METADATA>"}
            {"step_index":8,"source":"SYSTEM","type":"USER_INPUT","content":"Deventry's"}
            {"step_index":9,"source":"MODEL","type":"PLANNER_RESPONSE","content":"Su
            """);

        var session = Assert.Single(AntigravityHistory.Scan(Home, Token));

        Assert.Equal(("The first thing asked", 1), (session.FirstPrompt, session.MessageCount));
        Assert.DoesNotContain("not said", session.Prompts, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_one_takes_its_database_and_its_folder_and_nothing_that_isnt_a_session()
    {
        AntigravityDemo.WriteSession(Home, First, Project, "", Now, [("Hello", "Hi")]);
        var wal = _temp.Write($"agy/conversations/{First}.db-wal", "");
        var history = new AntigravityAgentHistory(() => Home);
        var transcript = Assert.Single(await history.ScanAsync(cancellationToken: Token)).TranscriptPath;

        Assert.Equal([AntigravityHistory.DatabaseOf(Home, First), wal, _temp.Combine("agy", "brain", First)], history.SessionFiles(transcript));
        Assert.Empty(history.SessionFiles(_temp.Combine("agy", "brain", First, "plan.md")));
        Assert.Empty(history.SessionFiles(_temp.Combine("agy", "brain", "..", "brain", "not-an-id", ".system_generated", "logs", "transcript.jsonl")));
        Assert.Empty(new AntigravityAgentHistory(() => null).SessionFiles(transcript));
        Assert.Equal("Hello", (await history.SummarizeAsync([transcript], Token))[transcript]!.FirstPrompt);
    }

    [Fact]
    public void The_demos_are_read_as_its_own()
    {
        TabState Tab(string id, string folder) => new() { Id = id, Folder = _temp.CreateFolder(folder) };

        var part = AntigravityDemo.Instance.Write(Home, [Tab("tab-grapple", "starfall"), Tab("tab-inventory", "tidepool")], Now);

        // Its tab is the last of starfall's.
        var (tab, before) = Assert.Single(part.Tabs);
        Assert.Equal((DemoAntigravity.TabId, _temp.Combine("starfall"), DemoAntigravity.Session, "tab-inventory"), (tab.Id, tab.Folder, tab.SessionId, before));
        Assert.Equal(["Gemini 4 Neon", "Gemini 4 Carbon", "Gemini 3.8 Flash"], part.Offered.Select(m => m.DisplayName));
        var sessions = AntigravityHistory.Scan(Home, Token);
        Assert.Equal([DemoAntigravity.Name, "Why the dash ignores slopes"], sessions.Select(s => s.Title));
        Assert.All(sessions, s => Assert.Equal(_temp.Combine("starfall"), s.Folder));
    }
}
