using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Processes;

namespace Deventry.App.Tests;

/// <summary>Settings → Agents → Claude Code → Use my login shell's environment, and what Diagnostics says (DESIGN.md §13, §14).</summary>
public class LoginShellSettingsTests
{
    private const string Secret = "ghp_do-not-show-me";

    [Fact]
    public async Task Diagnostics_name_the_shell_and_what_it_changed_but_never_a_value()
    {
        var shell = new FakeLoginShell();
        await using var h = new TabTestHarness(loginShell: shell);
        h.Services.UserEnvironment.Start();
        await h.Services.UserEnvironment.GetAsync(TestContext.Current.CancellationToken);
        var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = "Advanced" };

        Assert.StartsWith("Used: /bin/zsh, read in 0.25 s.", settings.Advanced.LoginShellText, StringComparison.Ordinal);
        Assert.Contains("GITHUB_TOKEN", settings.Advanced.LoginShellText, StringComparison.Ordinal);
        await settings.Advanced.CopyDiagnosticsCommand.ExecuteAsync(null);

        Assert.Contains("Login shell environment: Used: /bin/zsh", h.Platform.Clipboard, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, h.Platform.Clipboard, StringComparison.Ordinal);
        Assert.DoesNotContain("/opt/homebrew/bin", h.Platform.Clipboard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Turning_it_on_reads_the_shell_then_and_off_says_so()
    {
        var shell = new FakeLoginShell();
        await using var h = new TabTestHarness(s => s.Agents.UseLoginShellEnvironment = false, loginShell: shell);
        h.Services.UserEnvironment.Start();
        var settings = new SettingsViewModel(h.Services, null);

        Assert.False(settings.ClaudeCode.UseLoginShellEnvironment);
        Assert.Equal(0, shell.Reads);
        Assert.Equal("Not used: turned off in Settings → Agents → Claude Code → Use my login shell's environment.", settings.Advanced.LoginShellText);

        settings.ClaudeCode.UseLoginShellEnvironment = true;
        var environment = await h.Services.UserEnvironment.GetAsync(TestContext.Current.CancellationToken);

        Assert.True(h.Services.Settings.Agents.UseLoginShellEnvironment);
        Assert.Equal(1, shell.Reads);
        Assert.Equal("/opt/homebrew/bin:/usr/bin", environment!["PATH"]);
    }

    [Fact]
    public async Task Reset_to_defaults_turns_it_back_on()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no login shell to read, so Settings doesn't show it.");
        await using var h = new TabTestHarness(s => s.Agents.UseLoginShellEnvironment = false);
        var settings = new SettingsViewModel(h.Services, null);

        settings.ClaudeCode.ResetAllSections();

        Assert.True(h.Services.Settings.Agents.UseLoginShellEnvironment);
        Assert.True(settings.ClaudeCode.UseLoginShellEnvironment);
    }

    [Fact]
    public async Task Only_macOS_and_Linux_show_it_and_find_it_in_search()
    {
        await using var h = new TabTestHarness();
        var settings = new SettingsViewModel(h.Services, null);

        Assert.Equal(!OperatingSystem.IsWindows(), ClaudeCodePage.ShowLoginShellSetting);
        var found = settings.SearchResultsFor("login shell");
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.Equal("agents.useLoginShellEnvironment", found[0].Key);
        }
    }

    [Fact]
    public async Task An_agents_folder_follows_the_login_shells_variable_as_its_processes_get_it()
    {
        // A variable Deventry's own environment hasn't got, as a Deventry started from the Dock hasn't CODEX_HOME.
        const string Variable = "TEST_AGENT_HOME_FOR_A_TEST";
        Assert.Null(Environment.GetEnvironmentVariable(Variable));
        var shell = new FakeLoginShell { Extra = { [Variable] = "/Users/me/.codex-work" } };
        await using var h = new TabTestHarness(loginShell: shell);
        var homes = new List<string?>();

        Agents.AgentHome.Follow(h.Services, Variable, home => { lock (homes) { homes.Add(home); } });

        await Waiting.UntilAsync(() => { lock (homes) { return homes.Count == 2; } }, "the login shell's folder");
        Assert.Equal([null, "/Users/me/.codex-work"], homes);
    }

    private sealed class FakeLoginShell : ILoginShell
    {
        private int _reads;

        /// <summary>Variables the shell sets beyond these tests' own.</summary>
        public Dictionary<string, string> Extra { get; } = [];

        public string Shell => "/bin/zsh";

        public LoginShellOutcome? NotNeeded => null;

        public int Reads => Volatile.Read(ref _reads);

        public Task<LoginShellResult> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _reads);
            var variables = new Dictionary<string, string>(Extra)
            {
                ["PATH"] = "/opt/homebrew/bin:/usr/bin",
                ["GITHUB_TOKEN"] = Secret,
            };
            return Task.FromResult(new LoginShellResult(LoginShellOutcome.Used, Shell, TimeSpan.FromMilliseconds(250), variables));
        }
    }
}
