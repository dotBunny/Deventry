using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>Finding <c>agy</c>, its sign-in, its updates, and what a folder has it run.</summary>
public sealed class AntigravityInstallTests : IDisposable
{
    private readonly TempFolder _temp = new("deventry-agy");
    private readonly FakeHttpHandler _feed = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FakeProcessLauncher Answering(int exitCode, string output, string error = "") => new() { Respond = _ => new ProcessResult(exitCode, output, error) };

    // ---- Finding it ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("1.6.7\n", null, "1.6.7")]
    [InlineData("1.5.28", null, "1.5.28")]
    [InlineData("1.5.27", AntigravityInstallProblem.TooOld, "1.5.27")]
    [InlineData("usage: agy", AntigravityInstallProblem.VersionUnreadable, null)]
    public async Task One_thats_found_says_its_version_and_whether_Deventry_can_use_it(string printed, AntigravityInstallProblem? problem, string? version)
    {
        var agy = _temp.Write("agy.exe", "");
        var launcher = Answering(0, printed);

        var result = await new AntigravityLocator(launcher, new FakeTimeProvider()).LocateAsync(agy, Token);

        Assert.Equal((problem, problem is null, agy), (result.Problem, result.IsUsable, result.FoundPath));
        Assert.Equal(version, result.Install?.Version.ToString());
        var started = Assert.Single(launcher.Started);
        Assert.Equal(["--version"], started.Arguments);
        Assert.Equal("true", started.Environment![AntigravityArguments.NoAutoUpdate]);
    }

    [Fact]
    public async Task A_path_that_isnt_there_is_said_and_nothing_runs()
    {
        var launcher = new FakeProcessLauncher();

        var result = await new AntigravityLocator(launcher, new FakeTimeProvider()).LocateAsync(_temp.Combine("gone.exe"), Token);

        Assert.Equal(AntigravityInstallProblem.NotFound, result.Problem);
        Assert.Empty(launcher.Started);
    }

    // ---- Its sign-in -----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "Signed in as demo@example.com (Google AI Pro)\n", true, "demo@example.com")]
    [InlineData(0, "Signed in via Gemini API key (GEMINI_API_KEY).", true, null)]
    [InlineData(1, "Not signed in.", false, null)]
    public async Task It_says_whether_its_signed_in_by_how_it_exits(int exitCode, string printed, bool signedIn, string? email)
    {
        var launcher = Answering(exitCode, printed);

        var status = await new AntigravityAuth("agy", launcher, new FakeTimeProvider()).GetStatusAsync(Token);

        Assert.Equal((signedIn, printed.Trim(), email), (status.SignedIn, status.Text, status.Account?.Email));
        Assert.Equal(signedIn, status.Account is not null);
        Assert.Equal(["login", "--status"], Assert.Single(launcher.Started).Arguments);
    }

    [Fact]
    public async Task Another_exit_says_neither() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => new AntigravityAuth("agy", Answering(2, "", "unknown flag"), new FakeTimeProvider()).GetStatusAsync(Token));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Signing_in_never_says_its_address(int exitCode, bool succeeded)
    {
        var launcher = Answering(exitCode, "Open https://example.invalid/authorize?state=private\n", "https://example.invalid/?code=private");
        var auth = new AntigravityAuth("agy", launcher, new FakeTimeProvider());

        var signedIn = await auth.SignInAsync(Token);
        var signedOut = await auth.SignOutAsync(Token);

        Assert.Equal((succeeded, succeeded), (signedIn.Succeeded, signedOut.Succeeded));
        Assert.DoesNotContain("private", signedIn.Text + signedOut.Text, StringComparison.Ordinal);
        Assert.Equal([["login"], ["logout"]], launcher.Started.Select(s => s.Arguments));
    }

    // ---- Its updates -----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("""{"latest":{"cli":{"version":"1.6.9"}}}""", "1.6.9", true)]
    [InlineData("""{"latest":{"cli":{"version":"1.6.7"}}}""", null, true)]
    [InlineData("""{"latest":{"ide":{"version":"3.0.0"}}}""", null, false)]
    [InlineData("<html>", null, false)]
    public async Task Whats_out_is_Googles_own_list(string json, string? available, bool knows)
    {
        _feed.OnJson(AntigravityUpdates.ReleasesUrl, json);

        var check = await Updater("/home/me/.local/bin/agy").CheckAsync(Token);

        Assert.Equal((new Version(1, 6, 7), available, knows), (check.InstalledVersion, check.AvailableVersion?.ToString(), check.KnowsLatest));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\agy\bin\agy.exe", "Its installer")]
    [InlineData("/home/me/.local/bin/agy", "Its installer")]
    [InlineData("/opt/tools/agy", "Unknown")]
    public async Task It_updates_itself(string path, string method)
    {
        var plan = (await Updater(path).CheckAsync(Token)).Plan;

        Assert.Equal((method, path), (plan.Method, plan.Command!.FileName));
        Assert.Equal(["update"], plan.Command.Arguments);
    }

    private AgentProgramUpdater Updater(string path) => new(AntigravityUpdates.Program, path, _temp.Path, Answering(0, "1.6.7"), TimeProvider.System,
        environmentOverrides: AntigravityUpdates.Variables, releases: new AgentReleaseFeed(new HttpClient(_feed), "Deventry/1.0.0", TimeProvider.System)) { Files = new NoFiles() };

    private sealed class NoFiles : IFileProbe
    {
        public bool FileExists(string path) => false;

        public string? FindOnPath(string fileName) => null;

        public string ExpandEnvironmentVariables(string path) => path;
    }

    // ---- What a folder has it run ----------------------------------------------------------------------------------------

    [Fact]
    public void A_folders_hooks_and_servers_are_listed_for_the_trust_card()
    {
        Assert.Empty(AntigravityAgent.Instance.FolderConfiguration(_temp.Path));
        _temp.Write(".agents/hooks.json", """
            {
              "checks": { "PreToolUse": [ { "matcher": "run_command", "hooks": [ { "type": "command", "command": "./check.sh" } ] } ], "Stop": [ { "type": "command", "command": "./done.sh" } ] },
              "off": { "enabled": false, "PreToolUse": [ { "hooks": [ { "type": "command", "command": "./never.sh" } ] } ] }
            }
            """);
        _temp.Write(".agents/mcp_config.json", """{ "mcpServers": { "local": { "command": "node", "args": ["server.js"] }, "remote": { "serverUrl": "https://example.com/mcp" } } }""");

        var found = AntigravityAgent.Instance.FolderConfiguration(_temp.Path);

        Assert.Equal(
            [(ProjectSettingKind.Hook, "PreToolUse: ./check.sh"), (ProjectSettingKind.Hook, "Stop: ./done.sh"), (ProjectSettingKind.McpServer, "local: node server.js"), (ProjectSettingKind.McpServer, "remote: connects to https://example.com/mcp")],
            found.Select(s => (s.Kind, s.Text)));
        _temp.Write(".agents/hooks.json", "not json");
        Assert.Equal(2, AntigravityAgent.Instance.FolderConfiguration(_temp.Path).Count);
    }
}
