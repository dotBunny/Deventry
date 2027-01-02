using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>
/// The start screen (DESIGN.md §11, "The start screen"): Deventry opens on the first agent in the list that's ready, with
/// or without Claude Code, and with none ready shows them all, the one closest to ready chosen.
/// </summary>
public class StartScreenTests
{
    [Fact]
    public async Task Without_Claude_Code_Deventry_opens_on_Codex_and_new_folders_start_Codex_tabs()
    {
        var agents = new FakeAgents { ClaudeInstalled = false, CodexInstalled = true, CodexSignedIn = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        Assert.IsType<ShellViewModel>(main.CurrentPage);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Same(CodexAgent.Instance, AgentsService.ForFolder(h.Services.State, h.WorkFolder, h.Services.NewTabAgent));
        // Nothing asks Claude Code, which isn't there, whether it's signed in; the header has no Claude account to show.
        Assert.DoesNotContain(agents.Runs, r => r.Contains("auth status", StringComparison.Ordinal));
        Assert.Null(main.Account.Status);
    }

    [Fact]
    public async Task With_none_ready_the_start_screen_chooses_the_agent_closest_to_ready()
    {
        var agents = new FakeAgents { ClaudeInstalled = false, CodexInstalled = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        Assert.Equal(["Claude Code", "Codex", "GitHub Copilot", "Google Antigravity", "Grok Build"], start.Agents.Select(a => a.Name));
        Assert.Equal([AgentSetupState.NotInstalled, AgentSetupState.SignedOut, AgentSetupState.NotInstalled, AgentSetupState.NotInstalled, AgentSetupState.NotInstalled], start.Agents.Select(a => a.State));
        Assert.Equal(["Not installed", "Sign-in needed", "Not installed", "Not installed", "Not installed"], start.Agents.Select(a => a.StateText));
        Assert.Equal(["Anthropic", "OpenAI · 0.169.0", "GitHub", "Google", "SpaceXSI"], start.Agents.Select(a => a.Byline));
        var codex = Assert.IsType<CodexSetupViewModel>(start.Selected);
        Assert.Equal("Codex is installed. Sign in to use it.", codex.Summary);
        // The header has no agents to show yet.
        Assert.Null(main.HeaderAgents);
        Assert.Null(main.HeaderUsage);
    }

    [Fact]
    public async Task Claude_Code_is_chosen_among_agents_as_close_to_ready()
    {
        var agents = new FakeAgents { CodexInstalled = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        Assert.Equal([AgentSetupState.SignedOut, AgentSetupState.SignedOut, AgentSetupState.NotInstalled, AgentSetupState.NotInstalled, AgentSetupState.NotInstalled], start.Agents.Select(a => a.State));
        var claude = Assert.IsType<ClaudeCodeSetupViewModel>(start.Selected);
        Assert.Equal($"Anthropic · {FakeAgents.ClaudeVersion}", claude.Byline);
        Assert.Equal(SignInViewModel.NeedsSignInText, claude.SignIn!.Status);
        Assert.NotNull(claude.SignIn.LocalAccount);
        Assert.Null(claude.Install);
    }

    [Fact]
    public async Task Claude_Code_first_in_the_list_opens_Deventry_on_it_though_Codex_is_ready_too()
    {
        var agents = new FakeAgents { CodexInstalled = true, CodexSignedIn = true, CodexSignInHangs = true };
        await using var h = agents.Harness();
        // Claude Code signed out, with an Ollama account, is ready (DESIGN.md §18, "Without a Claude account").
        await h.Services.Accounts.AddLocalAccountAsync("Home", LocalServers.Ollama,
            new LocalServerSettings { Address = FakeLocalServers.OllamaAddress, Model = "qwen3:8b" }, null);
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        Assert.IsType<ShellViewModel>(main.CurrentPage);
        Assert.Same(AgentsService.Default, h.Services.NewTabAgent);
        // Codex is still looked for, in the background, for its tabs.
        await TabTestHarness.Eventually(() => h.Services.Agents.Codex().Install is not null, "Codex to be found");
    }

    [Fact]
    public async Task A_default_agent_that_is_found_starts_new_tabs_though_Claude_Code_is_ready_too_and_its_sign_in_isnt_waited_for()
    {
        var agents = new FakeAgents { CodexInstalled = true, CodexSignedIn = true };
        await using var h = agents.Harness();
        // Claude Code signed out, with an Ollama account, is ready (DESIGN.md §18, "Without a Claude account").
        await h.Services.Accounts.AddLocalAccountAsync("Home", LocalServers.Ollama,
            new LocalServerSettings { Address = FakeLocalServers.OllamaAddress, Model = "qwen3:8b" }, null);
        // Settings → Tabs → Default agent (DESIGN.md §11, "The default agent").
        h.Services.Settings.General.DefaultAgent = CodexAgent.Instance.Kind;
        var main = new MainWindowViewModel(h.Services);

        // Codex never says whether it's signed in, and the window is up all the same.
        await main.StartAsync().WaitAsync(Waiting.Timeout, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.IsType<ShellViewModel>(main.CurrentPage);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        // Asked once, in the background, for the header.
        await TabTestHarness.Eventually(() => agents.Runs.Contains("codex login status"), "the sign-in check");
        Assert.Single(agents.Runs, r => r == "codex login status");
    }

    [Fact]
    public async Task A_default_agent_that_is_not_ready_leaves_Deventry_opening_on_the_first_that_is()
    {
        var agents = new FakeAgents { CodexInstalled = true };
        await using var h = agents.Harness();
        await h.Services.Accounts.AddLocalAccountAsync("Home", LocalServers.Ollama,
            new LocalServerSettings { Address = FakeLocalServers.OllamaAddress, Model = "qwen3:8b" }, null);
        h.Services.Settings.General.DefaultAgent = CodexAgent.Instance.Kind;
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        // Codex is installed but signed out, so it isn't ready: Claude Code, which is, opens it.
        Assert.IsType<ShellViewModel>(main.CurrentPage);
        Assert.Same(AgentsService.Default, h.Services.OpenedOnAgent);
    }

    [Fact]
    public async Task While_no_default_is_chosen_new_tabs_start_the_agent_Deventry_opened_on_though_Claude_Code_is_found()
    {
        var agents = new FakeAgents { CodexInstalled = true, CodexSignedIn = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);

        await main.StartAsync();

        // Claude Code is installed but signed out, so it isn't ready: Codex, which is, opens Deventry and its new tabs.
        Assert.IsType<ShellViewModel>(main.CurrentPage);
        Assert.Null(h.Services.Settings.General.DefaultAgent);
        Assert.Same(CodexAgent.Instance, h.Services.OpenedOnAgent);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);

        // Choosing Claude Code says what to start, though it needs a sign-in; Reset goes back to following what opened.
        h.Services.Settings.General.DefaultAgent = AgentKinds.ClaudeCode;
        Assert.Same(AgentsService.Default, h.Services.NewTabAgent);
        h.Services.Settings.General.DefaultAgent = null;
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
    }

    [Fact]
    public async Task Signing_an_agent_in_on_the_start_screen_opens_Deventry_on_it()
    {
        var agents = new FakeAgents { ClaudeInstalled = false, CodexInstalled = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);
        await main.StartAsync();
        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        var codex = Assert.IsType<CodexSetupViewModel>(start.Selected);

        var signingIn = InlineDispatcher.RunAsync(() => codex.SignInCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => codex.IsBusy, "Codex's sign-in to start");

        // The list says so, and holds the chosen agent while it waits.
        Assert.Equal("Signing in…", codex.StateText);
        Assert.True(codex.NeedsUser);
        agents.CodexLogin.SetResult();
        await signingIn;

        await TabTestHarness.Eventually(() => main.CurrentPage is ShellViewModel, "Deventry to open");
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
    }

    [Fact]
    public async Task Ive_already_signed_in_asks_again_and_opens_Deventry_once_it_is()
    {
        var agents = new FakeAgents { ClaudeInstalled = false, CodexInstalled = true };
        await using var h = agents.Harness();
        var main = new MainWindowViewModel(h.Services);
        await main.StartAsync();
        var codex = Assert.IsType<CodexSetupViewModel>(Assert.IsType<StartViewModel>(main.CurrentPage).Selected);

        await InlineDispatcher.RunAsync(() => codex.CheckSignInAgainCommand.ExecuteAsync(null));
        Assert.IsType<StartViewModel>(main.CurrentPage);

        agents.CodexSignedIn = true;
        await InlineDispatcher.RunAsync(() => codex.CheckSignInAgainCommand.ExecuteAsync(null));

        await TabTestHarness.Eventually(() => main.CurrentPage is ShellViewModel, "Deventry to open");
    }

    [Fact]
    public async Task Copilots_panel_gives_its_install_command_and_looks_where_the_user_points_it()
    {
        var agents = new FakeAgents { ClaudeInstalled = false };
        await using var h = agents.Harness();
        var chosen = Path.Combine(h.Root, "bin", "copilot");
        h.Platform.FileToPick = chosen;
        var looked = new List<string?>();
        var copilotRuntime = h.Services.Agents.Copilot();
        var find = copilotRuntime.Find;
        copilotRuntime.Find = path =>
        {
            looked.Add(path);
            return find(path);
        };
        var main = new MainWindowViewModel(h.Services);
        await main.StartAsync();
        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        var copilot = Assert.IsType<CopilotSetupViewModel>(start.Agents[2]);

        Assert.Equal("GitHub Copilot CLI isn't installed.", copilot.Summary);
        Assert.True(copilot.IsNotInstalled);
        Assert.Equal(Core.ProjectTools.ToolOSExtensions.Current switch
        {
            Core.ProjectTools.ToolOS.Windows => "winget install GitHub.Copilot",
            Core.ProjectTools.ToolOS.MacOS => "brew install --cask copilot-cli",
            _ => "curl -fsSL https://gh.io/copilot-install | bash",
        }, copilot.InstallCommandText);

        await InlineDispatcher.RunAsync(() => copilot.BrowseCommand.ExecuteAsync(null));

        Assert.Equal(chosen, h.Services.Settings.Agents.Copilot().Path);
        Assert.Equal(chosen, looked.Last());
    }
}
