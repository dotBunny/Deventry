using Deventry.Agents.Antigravity;
using Deventry.Core.Processes;
using Deventry.Core.Settings;
using Deventry.Core.Tests.Support;
using Deventry.Usage;
using Deventry.Usage.Demo;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>
/// Antigravity's plan limits, as <c>agy usage --json</c> says them (DESIGN.md §18, "Google Antigravity CLI, a fourth
/// agent", step 6): what's used of each, and why there are none when there aren't.
/// </summary>
public sealed class AntigravityUsageTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    private readonly TempFolder _temp = new("deventry-agy-usage");
    private readonly FakeProcessLauncher _launcher = new();

    public void Dispose() => _temp.Dispose();

    private async Task<AntigravityLimits> ReadAsync(int exitCode, string output, string error = "")
    {
        _launcher.Respond = _ => new ProcessResult(exitCode, output, error);
        return await new AntigravityUsage("agy", _temp.Combine("utility"), _launcher, new FakeTimeProvider(Now)).ReadAsync(TestContext.Current.CancellationToken);
    }

    private static string Success(string groups) => """{"status":"SUCCESS","command":{"name":"usage","data":{"groups":GROUPS}}}""".Replace("GROUPS", groups, StringComparison.Ordinal);

    private const string Gemini = """{"name":"Gemini Models","buckets":[{"id":"gemini-weekly","window":"weekly","remaining_fraction":0.92,"reset_time":"2026-12-05T11:36:33.512Z"},{"id":"gemini-5h","window":"5h","remaining_fraction":0.4,"reset_time":"2026-12-04T11:00:00Z"}]}""";

    private const string Others = """{"name":"Claude and GPT models","buckets":[{"id":"3p-weekly","window":"weekly","remaining_fraction":0.25,"reset_time":"2026-12-09T00:00:00Z"},{"id":"3p-5h","window":"5h","remaining_fraction":1}]}""";

    /// <summary>The demo's header shows the limits its Antigravity says when its details ask, so opening them changes nothing.</summary>
    [Fact]
    public void The_demos_last_reading_is_what_its_Antigravity_says()
    {
        var database = _temp.Combine("usage.db");
        DemoUsage.Write(database, _temp.Combine("usage.json"), Now, [new TabState { Id = "tab-shake", Folder = "starfall", Agent = AntigravityAgent.KindName }]);

        using var store = new UsageStore(database, new FakeTimeProvider(Now));
        var kept = store.GetLatestSample(AntigravityAgent.KindName)!.ToSnapshot();

        var said = AntigravityUsage.From(DemoAntigravity.Usage(Now), Now)!;
        Assert.Equal(said.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)), kept.Limits.Select(l => (l.Kind, l.Label, l.Percent, l.ResetsAt)));
        Assert.InRange(Now - kept.AsOf, TimeSpan.Zero, TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Each_limit_is_how_much_of_it_is_used_Geminis_as_the_session_and_week_and_the_others_as_their_own()
    {
        var limits = await ReadAsync(0, Success($"[{Others},{Gemini}]"));

        Assert.Null(limits.Problem);
        Assert.Equal(Now, limits.Reading!.AsOf);
        Assert.Equal(
        [
            new LimitReading(LimitKind.Session, "Session", 60, new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero), null, true),
            new LimitReading(LimitKind.WeeklyAll, "Weekly", 8, new DateTimeOffset(2026, 12, 5, 11, 36, 33, TimeSpan.Zero), null, true),
            new LimitReading(LimitKind.SessionModel, "Claude/GPT", 0, null, null, true),
            new LimitReading(LimitKind.WeeklyModel, "Claude/GPT", 75, new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), null, true),
        ], limits.Reading.Limits);

        // Asked in a folder of Deventry's own, so no project's hooks or MCP servers start, and without updating itself.
        var started = Assert.Single(_launcher.Started);
        Assert.Equal(["usage", "--json"], started.Arguments);
        Assert.Equal(_temp.Combine("utility"), started.WorkingDirectory);
        Assert.True(Directory.Exists(started.WorkingDirectory));
        Assert.Equal("true", started.Environment![AntigravityArguments.NoAutoUpdate]);
    }

    [Fact]
    public async Task An_older_answer_with_its_groups_at_the_top_reads_too_and_what_isnt_known_is_left_out()
    {
        var limits = await ReadAsync(0, """
            Checking your account…
            {"groups":[{"name":"Gemini Models","buckets":[{"id":"gemini-weekly","remaining_fraction":0.5},{"id":"gemini-5h","window":"5h","remaining_amount":12},
              {"id":"gemini-daily","window":"daily","remaining_fraction":0.1},{"id":"gemini-5h","window":"5h","remaining_fraction":0.2,"disabled":true}]},"?"]}
            """);

        Assert.Equal([new LimitReading(LimitKind.WeeklyAll, "Weekly", 50, null, null, true)], limits.Reading!.Limits);
    }

    [Theory]
    [InlineData(0, """{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Gemini Models","buckets":[]}]}}}""", "",
        "Antigravity gives no session or weekly limits for this account. /usage in agy shows what it says.")]
    [InlineData(2, "", "error: usage is not available with a Gemini API key; see https://aistudio.google.com/usage for the key's usage\n",
        "Antigravity says: usage is not available with a Gemini API key; see https://aistudio.google.com/usage for the key's usage")]
    [InlineData(1, """{"status":"ERROR","error":"Error: Your account needs a check.\nGo to https://accounts.example.com/check"}""", "",
        "Antigravity says: Your account needs a check. Go to https://accounts.example.com/check")]
    [InlineData(0, "Gemini Models: 92% left", "", "Antigravity didn't say its limits (exit 0). /usage in agy shows what it says.")]
    [InlineData(3, "", "", "Antigravity didn't say its limits (exit 3). /usage in agy shows what it says.")]
    public async Task Without_limits_it_says_why_in_Antigravitys_own_words(int exitCode, string output, string error, string expected)
    {
        var limits = await ReadAsync(exitCode, output, error);

        Assert.Null(limits.Reading);
        Assert.Equal(expected, limits.Problem);
    }

    [Fact]
    public async Task One_that_cant_run_says_so()
    {
        _launcher.StartFailure = new System.ComponentModel.Win32Exception("no such file");

        var limits = await new AntigravityUsage("agy", _temp.Path, _launcher, new FakeTimeProvider(Now)).ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new AntigravityLimits(null, "Couldn't ask Antigravity for its limits: no such file"), limits);
    }
}
