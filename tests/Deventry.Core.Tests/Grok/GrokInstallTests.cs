using System.Text.Json.Nodes;
using Deventry.Agents.Grok;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;
using Deventry.Core.Settings;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Grok;

/// <summary>
/// Installing Grok Build, finding it, its sign-in and its updates (DESIGN.md §18, "xAI Grok Build, a fifth agent"). Nothing
/// here runs a real <c>grok</c> or its real installer: the launcher and the release feed are fakes.
/// </summary>
public sealed class GrokInstallTests : IDisposable
{
    private readonly TempFolder _temp = new("deventry-grok");
    private readonly FakeHttpHandler _feed = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FakeProcessLauncher Answering(int exitCode, string output, string error = "") => new() { Respond = _ => new ProcessResult(exitCode, output, error) };

    // ---- Installing it ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Windows_runs_the_PowerShell_command_from_Groks_docs()
    {
        var installer = Installer(ToolOS.Windows, new FakeProcessLauncher(), new Probe { ["powershell.exe"] = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe" });

        Assert.Equal("irm https://x.ai/cli/unified/install.ps1 | iex", installer.CommandText);
        Assert.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", installer.Command.FileName);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-Command"], installer.Command.Arguments.Take(3));
        Assert.EndsWith("; irm https://x.ai/cli/unified/install.ps1 | iex", installer.Command.Arguments[3]);
    }

    [Theory]
    [InlineData(ToolOS.MacOS)]
    [InlineData(ToolOS.Linux)]
    public void macOS_and_Linux_run_the_shell_command_from_Groks_docs(ToolOS os)
    {
        var installer = Installer(os, new FakeProcessLauncher(), new Probe());

        Assert.Equal("curl -fsSL https://x.ai/cli/unified/install.sh | bash", installer.CommandText);
        Assert.Equal(["-c", "set -o pipefail; curl -fsSL https://x.ai/cli/unified/install.sh | bash"], installer.Command.Arguments);
    }

    [Fact]
    public async Task A_run_asks_nothing_shows_its_lines_plain_and_succeeds()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, "Downloading grok...\n\x1B[32mInstalled\x1B[0m grok 2.0.31\n", "") };
        var lines = new List<string>();

        var result = await Installer(ToolOS.Linux, launcher, new Probe { ["bash"] = "/usr/bin/bash" })
            .InstallAsync(line => { lock (lines) { lines.Add(line); } }, Token);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("Grok Build is installed.", result.Message);
        Assert.Contains("Installed grok 2.0.31", lines);
        var started = Assert.Single(launcher.Started);
        Assert.Equal("/usr/bin/bash", started.FileName);
        Assert.Equal(_temp.Combine("utility"), started.WorkingDirectory);
    }

    [Fact]
    public async Task A_failed_run_says_why()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "", "Installer failed: checksum mismatch\n") };

        var result = await Installer(ToolOS.Windows, launcher, new Probe()).InstallAsync(cancellationToken: Token);

        Assert.False(result.Succeeded);
        Assert.Equal("'irm https://x.ai/cli/unified/install.ps1 | iex' failed (exit code 1). Installer failed: checksum mismatch", result.Message);
    }

    [Fact]
    public async Task A_network_that_blocks_x_ai_is_told_where_the_same_files_are()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(6, "", "curl: (6) Could not resolve host: x.ai\n") };

        var result = await Installer(ToolOS.MacOS, launcher, new Probe()).InstallAsync(cancellationToken: Token);

        Assert.False(result.Succeeded);
        Assert.Contains("storage.googleapis.com/grok-build-public-artifacts/cli/unified/", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_system_without_glibc_is_told_so()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "", "error: musl libc is not supported\n") };

        var result = await Installer(ToolOS.Linux, launcher, new Probe()).InstallAsync(cancellationToken: Token);

        Assert.Contains("glibc 2.28", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shell_that_cant_start_is_said_and_never_thrown()
    {
        var launcher = new FakeProcessLauncher { StartFailure = new System.ComponentModel.Win32Exception("not found") };

        var result = await Installer(ToolOS.Linux, launcher, new Probe()).InstallAsync(cancellationToken: Token);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Couldn't run 'curl -fsSL https://x.ai/cli/unified/install.sh | bash': ", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_it_ends_the_run_and_says_to_install_again()
    {
        var launcher = new FakeProcessLauncher();
        using var cancel = new CancellationTokenSource();

        var install = Installer(ToolOS.Linux, launcher, new Probe()).InstallAsync(cancellationToken: cancel.Token);
        await Waiting.UntilAsync(() => launcher.Started.Count == 1, "the install to start");
        await cancel.CancelAsync();
        var result = await install.WaitAsync(Waiting.Timeout, Token);

        Assert.False(result.Succeeded);
        Assert.Equal("The install was cancelled before it finished. Install again to retry.", result.Message);
    }

    private GrokInstaller Installer(ToolOS os, FakeProcessLauncher launcher, Probe probe) =>
        new(os, _temp.Combine("utility"), launcher, TimeProvider.System, probe);

    /// <summary>Programs on the user's PATH, by name; no other files.</summary>
    private sealed class Probe : Dictionary<string, string>, IFileProbe
    {
        public bool FileExists(string path) => ContainsValue(path);

        public string? FindOnPath(string fileName) => TryGetValue(fileName, out var path) ? path : null;

        public string ExpandEnvironmentVariables(string path) => path;
    }

    // ---- Finding it ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("grok 2.0.31\n", "2.0.31")]
    [InlineData("2.0.31", "2.0.31")]
    [InlineData("grok-build v2.1.0 (abc123)", "2.1.0")]
    [InlineData("usage: grok", null)]
    public async Task One_thats_found_says_its_version_and_whether_Deventry_can_read_it(string printed, string? version)
    {
        var grok = _temp.Write("grok.exe", "");
        var launcher = Answering(0, printed);

        var result = await new GrokLocator(launcher, new FakeTimeProvider()).LocateAsync(grok, Token);

        Assert.Equal(version, result.Install?.Version.ToString());
        Assert.Equal((version is not null, version is null ? GrokInstallProblem.VersionUnreadable : (GrokInstallProblem?)null, grok), (result.IsUsable, result.Problem, result.FoundPath));
        Assert.Equal(["--version"], Assert.Single(launcher.Started).Arguments);
    }

    [Fact]
    public async Task A_path_that_isnt_there_is_said_and_nothing_runs()
    {
        var launcher = new FakeProcessLauncher();

        var result = await new GrokLocator(launcher, new FakeTimeProvider()).LocateAsync(_temp.Combine("gone.exe"), Token);

        Assert.Equal(GrokInstallProblem.NotFound, result.Problem);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task One_that_wont_start_is_said()
    {
        var grok = _temp.Write("grok.exe", "");
        var launcher = new FakeProcessLauncher { StartFailure = new System.ComponentModel.Win32Exception("blocked") };

        var result = await new GrokLocator(launcher, new FakeTimeProvider()).LocateAsync(grok, Token);

        Assert.Equal(GrokInstallProblem.VersionUnreadable, result.Problem);
        Assert.Contains("blocked", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "home", "home/.grok")]
    [InlineData("", "home", "home/.grok")]
    [InlineData("elsewhere", "home", "elsewhere")]
    public void Its_home_is_GROK_HOME_else_dot_grok(string? grokHome, string profile, string expected) =>
        Assert.Equal(Path.Combine(expected.Split('/')), GrokLocator.HomeFor(profile, grokHome));

    // ---- Its sign-in -----------------------------------------------------------------------------------------------------

    private static string Initialized(params string[] methods) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["result"] = new JsonObject { ["authMethods"] = new JsonArray([.. methods.Select(id => (JsonNode)new JsonObject { ["id"] = id })]) },
        }.ToJsonString();

    [Theory]
    [InlineData(new[] { "cached_token", "grok.com", "oidc" }, true, "Signed in")]
    [InlineData(new[] { "xai.api_key", "grok.com" }, true, "Signed in with an API key (XAI_API_KEY)")]
    [InlineData(new[] { "grok.com", "oidc" }, false, "Not signed in")]
    public async Task It_says_whether_its_signed_in_by_the_methods_it_offers(string[] methods, bool signedIn, string text)
    {
        var launcher = Answering(0, Initialized(methods));

        var status = await new GrokAuth("grok", _temp.Path, launcher, new FakeTimeProvider()).GetStatusAsync(Token);

        Assert.Equal((signedIn, text), (status.SignedIn, status.Text));
        Assert.Equal(signedIn, status.Account is not null);
        var started = Assert.Single(launcher.Started);
        Assert.Equal(["--no-auto-update", "agent", "--no-leader", "stdio"], started.Arguments);
        Assert.Equal(_temp.Path, started.WorkingDirectory);
        // It asks what's offered and never signs anything in, which could open a browser.
        var sent = Assert.Single(launcher.Processes).Input.Select(line => JsonNode.Parse(line)!["method"]!.GetValue<string>());
        Assert.Equal(["initialize"], sent);
    }

    [Fact]
    public async Task It_lists_its_models_with_a_request_of_its_own_and_no_session()
    {
        var listed = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["result"] = new JsonObject
            {
                ["result"] = new JsonObject
                {
                    ["currentModelId"] = "grok-build",
                    ["availableModels"] = new JsonArray(
                        new JsonObject
                        {
                            ["modelId"] = "grok-build",
                            ["name"] = "Grok Build",
                            ["_meta"] = new JsonObject { ["supportsReasoningEffort"] = true, ["reasoningEfforts"] = new JsonArray("low", "high") },
                        },
                        new JsonObject { ["modelId"] = "grok-mini" }),
                },
            },
        }.ToJsonString();
        var launcher = Answering(0, Initialized("cached_token") + "\n" + listed);

        var models = await new GrokAuth("grok", _temp.Path, launcher, new FakeTimeProvider()).GetModelsAsync(Token);

        Assert.Equal([("grok-build", true, true, "low,high"), ("grok-mini", false, false, "")],
            models.Select(m => (m.Value, m.IsDefault, m.SupportsEffort, string.Join(',', m.SupportedEffortLevels))));
        Assert.Equal(["--no-auto-update", "agent", "--no-leader", "stdio"], Assert.Single(launcher.Started).Arguments);
        // Grok's extension to ACP goes with its underscore, and nothing is signed in or started.
        var sent = Assert.Single(launcher.Processes).Input.Select(line => JsonNode.Parse(line)!["method"]!.GetValue<string>());
        Assert.Equal(["initialize", "_x.ai/models/list"], sent);
    }

    [Fact]
    public async Task A_grok_that_cant_list_its_models_offers_none_and_one_that_ends_is_said()
    {
        var refused = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "no such method" } }.ToJsonString();

        var none = await new GrokAuth("grok", _temp.Path, Answering(0, Initialized("cached_token") + "\n" + refused), new FakeTimeProvider()).GetModelsAsync(Token);

        Assert.Empty(none);
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            new GrokAuth("grok", _temp.Path, Answering(1, Initialized("cached_token")), new FakeTimeProvider()).GetModelsAsync(Token));
    }

    [Fact]
    public void A_tabs_command_line_keeps_its_options_before_agent_and_turns_subagents_off_when_told_to()
    {
        Assert.Equal(["--no-auto-update", "agent", "--no-leader", "stdio"], GrokArguments.ForSession([], SubagentUse.ClaudeDecides));
        Assert.Equal(["--no-auto-update", "--no-subagents", "--verbose", "agent", "--no-leader", "stdio"], GrokArguments.ForSession(["--verbose"], SubagentUse.DontAllow));
    }

    [Fact]
    public async Task One_that_ends_without_saying_is_not_guessed_at()
    {
        var launcher = Answering(1, "", "unknown command");

        await Assert.ThrowsAsync<EndOfStreamException>(() => new GrokAuth("grok", _temp.Path, launcher, new FakeTimeProvider()).GetStatusAsync(Token));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Signing_in_never_says_its_address(int exitCode, bool succeeded)
    {
        var launcher = Answering(exitCode, "Open https://example.invalid/authorize?state=private\n", "https://example.invalid/?code=private");
        var auth = new GrokAuth("grok", _temp.Path, launcher, new FakeTimeProvider());

        var signedIn = await auth.SignInAsync(Token);
        var signedOut = await auth.SignOutAsync(Token);

        Assert.Equal((succeeded, succeeded), (signedIn.Succeeded, signedOut.Succeeded));
        Assert.DoesNotContain("private", signedIn.Text + signedOut.Text, StringComparison.Ordinal);
        Assert.Equal([["--no-auto-update", "login"], ["--no-auto-update", "logout"]], launcher.Started.Select(s => s.Arguments));
    }

    // ---- Its updates -----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("2.0.32\n", "2.0.32", true)]
    [InlineData("2.0.31", null, true)]
    [InlineData("<html>", null, false)]
    public async Task Whats_out_is_the_feeds_own_pointer(string text, string? available, bool knows)
    {
        _feed.OnJson(GrokUpdates.LatestUrl, text);

        var check = await Updater("/home/me/.grok/bin/grok").CheckAsync(Token);

        Assert.Equal((new Version(2, 0, 31), available, knows), (check.InstalledVersion, check.AvailableVersion?.ToString(), check.KnowsLatest));
    }

    [Theory]
    [InlineData(@"C:\Users\me\.grok\bin\grok.exe", "Its installer")]
    [InlineData("/home/me/.local/bin/grok", "Its installer")]
    [InlineData("/opt/tools/grok", "Unknown")]
    public async Task It_updates_itself(string path, string method)
    {
        var plan = (await Updater(path).CheckAsync(Token)).Plan;

        Assert.Equal((method, path), (plan.Method, plan.Command!.FileName));
        Assert.Equal(["update"], plan.Command.Arguments);
    }

    [Fact]
    public void WinGets_copy_is_updated_by_WinGet()
    {
        var plan = GrokUpdates.PlanFor(@"C:\Users\me\AppData\Local\Microsoft\WinGet\Links\grok.exe", null, new NoFiles());

        Assert.Equal((AgentUpdateKind.Manual, "WinGet", "winget upgrade --id xAI.GrokBuild"), (plan.Kind, plan.Method, plan.ManualCommand));
    }

    private AgentProgramUpdater Updater(string path) => new(GrokUpdates.Program, path, _temp.Path, Answering(0, "grok 2.0.31"), TimeProvider.System,
        environmentOverrides: GrokUpdates.Variables, releases: new AgentReleaseFeed(new HttpClient(_feed), "Deventry/1.0.0", TimeProvider.System)) { Files = new NoFiles() };

    private sealed class NoFiles : IFileProbe
    {
        public bool FileExists(string path) => false;

        public string? FindOnPath(string fileName) => null;

        public string ExpandEnvironmentVariables(string path) => path;
    }
}
