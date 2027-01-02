using System.Text.Json.Nodes;
using Deventry.Agents.Grok;
using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;

namespace Deventry.App.Tests;

/// <summary>
/// A tab that runs Grok Build (DESIGN.md §18, "xAI Grok Build, a fifth agent"), on the harness's scripted ACP, and its
/// panel and page: finding it, installing it with SpaceXSI's own installer, signing in and out.
/// </summary>
public sealed class GrokTabTests
{
    private static async Task<TabViewModel> OpenTabAsync(TabTestHarness h)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: GrokAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Grok tab to start");
        return tab;
    }

    // ---- Its tab ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_grok_tab_starts_grok_and_its_turn_shows_like_any_other()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenTabAsync(h);

        Assert.Equal(("Grok", "IconAgentGrok"), (tab.AgentShortName, tab.ReplyIconKey));
        var start = Assert.Single(h.GrokFactory.Launches).Start;
        Assert.Equal((h.WorkFolder, GrokModes.Agent), (start.WorkingDirectory, start.Mode));
        Assert.Equal(ScriptedTransport.GrokSession, tab.State.SessionId);
        Assert.Equal(("Agent", "Grok Build"), (tab.PermissionModeName, tab.ModelName));
        Assert.Equal(["Agent", "Plan"], tab.PermissionModeChoices.Select(c => c.Label));
        // It signed in with what the user already had, before it took a session.
        Assert.Equal(["initialize", "authenticate", "session/new"], h.Transport.SentRpcMethods.Take(3));
        Assert.Equal("cached_token", h.Transport.Sent.Single(m => m["method"]?.GetValue<string>() == "authenticate")["params"]!["methodId"]!.GetValue<string>());

        tab.ComposerText = "hello";
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Contains("session/prompt"), "the message to go to Grok");
        h.Transport.EmitGrokTurn("pong");

        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any() && tab.IsSettled, "the turn to end");
        Assert.Equal("pong", tab.Items.OfType<AssistantTextItem>().Last().Text);
        Assert.Equal(TabStatus.Idle, tab.Status);
    }

    [Fact]
    public async Task A_tab_that_needs_a_sign_in_says_so_and_starts_once_restarted()
    {
        await using var h = new TabTestHarness();
        var signedIn = h.Transport.GrokAnswers["authenticate"];
        // Grok offered no method that needs no browser, as one with no cached sign-in and no API key does.
        h.Transport.GrokAnswers["initialize"] = _ => new JsonObject { ["authMethods"] = new JsonArray(new JsonObject { ["id"] = "grok.com" }) };
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: GrokAgent.Instance));
        var tab = h.Shell.SelectedTab!;

        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Error, "the start to fail");

        Assert.Equal("Grok Build isn't signed in", tab.ErrorMessage);
        Assert.DoesNotContain("authenticate", h.Transport.SentRpcMethods);
        Assert.DoesNotContain("session/new", h.Transport.SentRpcMethods);
        _ = signedIn;
    }

    // ---- Its panel and page ----------------------------------------------------------------------------------------------

    /// <summary>A <c>grok</c> that's signed in until <c>grok logout</c>, and answers <c>initialize</c> with the methods that says.</summary>
    private sealed class FakeGrokProgram
    {
        private volatile bool _signedIn = true;

        public FakeGrokProgram() => Launcher.OnStart = (spec, process) =>
        {
            switch (spec.Arguments)
            {
                case ["--no-auto-update", "agent", "--no-leader", "stdio"]:
                    var methods = new JsonArray();
                    if (_signedIn)
                    {
                        methods.Add(new JsonObject { ["id"] = "cached_token" });
                    }
                    if (KeyInEnvironment)
                    {
                        methods.Add(new JsonObject { ["id"] = "xai.api_key" });
                    }
                    methods.Add(new JsonObject { ["id"] = "grok.com" });
                    process.WriteOutput(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["result"] = new JsonObject { ["authMethods"] = methods } }.ToJsonString());
                    // What _x.ai/models/list answers, for a run that asks it after initialize.
                    process.WriteOutput(new JsonObject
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
                                        ["_meta"] = new JsonObject { ["supportsReasoningEffort"] = true, ["reasoningEfforts"] = new JsonArray("low", "medium", "high") },
                                    },
                                    new JsonObject { ["modelId"] = "grok-build-mini", ["name"] = "Grok Build Mini" }),
                            },
                        },
                    }.ToJsonString());
                    process.Exit(0);
                    break;
                case ["--no-auto-update", "login"]:
                    _signedIn = true;
                    process.Exit(0);
                    break;
                case ["--no-auto-update", "logout"]:
                    _signedIn = false;
                    process.Exit(0);
                    break;
            }
        };

        public FakeLauncher Launcher { get; } = new();

        public bool SignedIn
        {
            get => _signedIn;
            set => _signedIn = value;
        }

        public bool KeyInEnvironment { get; init; }

        public TabTestHarness Harness()
        {
            var h = new TabTestHarness(launcher: Launcher);
            h.Services.Agents.Grok().Find = _ => Task.FromResult(new GrokLocateResult(new GrokInstall(Path.Combine(h.Root, "grok"), new Version(2, 0, 31)), null, null));
            return h;
        }
    }

    [Fact]
    public async Task Its_panel_signs_it_in_and_out()
    {
        var grok = new FakeGrokProgram { SignedIn = false };
        await using var h = grok.Harness();
        using var setup = new GrokSetupViewModel(h.Services);
        Assert.Equal((AgentSetupState.Looking, "Looking for Grok Build…"), (setup.State, setup.Summary));

        await InlineDispatcher.RunAsync(setup.CheckAsync);
        Assert.Equal((AgentSetupState.SignedOut, "2.0.31", true), (setup.State, setup.Version, setup.CanSignIn));

        await InlineDispatcher.RunAsync(() => setup.SignInCommand.ExecuteAsync(null));
        Assert.Equal(AgentSetupState.Ready, setup.State);
        Assert.Equal("Signed in", setup.SignInText);
        Assert.Contains(grok.Launcher.Started, s => s.Arguments is ["--no-auto-update", "login"]);

        setup.SignOut.Ask();
        await InlineDispatcher.RunAsync(() => setup.SignOut.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal((AgentSetupState.SignedOut, false, null), (setup.State, setup.CanSignOut, setup.SignInProblem));
        Assert.Equal("Grok isn't signed in.", setup.SignInText);
    }

    [Fact]
    public async Task Signing_out_with_a_key_in_the_environment_says_its_still_signed_in()
    {
        var grok = new FakeGrokProgram { SignedIn = true, KeyInEnvironment = true };
        await using var h = grok.Harness();
        using var setup = new GrokSetupViewModel(h.Services);
        await InlineDispatcher.RunAsync(setup.CheckAsync);

        setup.SignOut.Ask();
        await InlineDispatcher.RunAsync(() => setup.SignOut.ConfirmCommand.ExecuteAsync(null));

        Assert.Equal(AgentSetupState.Ready, setup.State);
        Assert.Equal("Signed in with an API key (XAI_API_KEY)", setup.SignInText);
        Assert.Contains("XAI_API_KEY", setup.SignInProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_grok_that_cant_say_whether_its_signed_in_is_used_as_if_it_were()
    {
        // Nothing answers initialize: a launcher that starts nothing has the process end without a word.
        var launcher = new FakeLauncher { OnStart = (_, process) => process.Exit(1) };
        await using var h = new TabTestHarness(launcher: launcher);
        h.Services.Agents.Grok().Find = _ => Task.FromResult(new GrokLocateResult(new GrokInstall(Path.Combine(h.Root, "grok"), new Version(2, 0, 31)), null, null));
        using var setup = new GrokSetupViewModel(h.Services);

        await InlineDispatcher.RunAsync(setup.CheckAsync);

        Assert.Equal(AgentSetupState.Ready, setup.State);
        Assert.Contains("couldn't tell whether it's signed in", setup.Summary, StringComparison.Ordinal);
        Assert.False(setup.CanSignOut);
    }

    [Fact]
    public async Task Without_grok_it_offers_to_install_it_with_its_own_installer_and_finds_it_once_it_has()
    {
        await using var h = new TabTestHarness();
        var installed = false;
        var program = Path.Combine(h.Root, "bin", "grok");
        h.Services.Agents.Grok().Find = _ => Task.FromResult(installed
            ? new GrokLocateResult(new GrokInstall(program, new Version(2, 0, 31)), null, null)
            : new GrokLocateResult(null, GrokInstallProblem.NotFound, "Grok Build (grok) wasn't found on PATH."));
        h.GrokInstaller.OnInstall = () => installed = true;
        await h.Services.Agents.Grok().LocateGrokAsync();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.AgentPages.OfType<GrokPage>().Single();
        var setup = page.Setup;

        Assert.Equal((AgentSetupState.NotInstalled, true, false), (setup.State, setup.CanInstall, setup.CanSignIn));
        Assert.Equal(GrokInstaller.WindowsCommand, setup.InstallCommandText);
        Assert.Equal("Grok signs in once Deventry has found it.", setup.SignInText);
        // Nothing runs until it's clicked.
        Assert.Equal(0, h.GrokInstaller.Installs);

        await InlineDispatcher.RunAsync(() => setup.InstallCommand.ExecuteAsync(null));

        Assert.Equal(1, h.GrokInstaller.Installs);
        Assert.Equal("Grok Build is installed.", setup.InstallOutput);
        await TabTestHarness.Eventually(() => setup.IsInstalled, "Grok to be found");
        Assert.Equal("2.0.31", setup.Version);
        Assert.False(setup.CanInstall);
    }

    [Fact]
    public async Task A_failed_install_says_why_and_offers_it_again()
    {
        await using var h = new TabTestHarness();
        h.GrokInstaller.Fails = true;
        await h.Services.Agents.Grok().LocateGrokAsync();
        using var setup = new GrokSetupViewModel(h.Services);

        await InlineDispatcher.RunAsync(() => setup.InstallCommand.ExecuteAsync(null));

        Assert.StartsWith("Downloading Grok Build...", setup.InstallOutput, StringComparison.Ordinal);
        Assert.Contains("'irm https://x.ai/cli/unified/install.ps1 | iex' failed", setup.InstallOutput, StringComparison.Ordinal);
        Assert.True(setup.CanInstall);
    }

    [Fact]
    public async Task Choosing_a_program_names_it_in_Settings_and_looks_there()
    {
        await using var h = new TabTestHarness();
        var looked = new List<string?>();
        h.Services.Agents.Grok().Find = path =>
        {
            looked.Add(path);
            return Task.FromResult(new GrokLocateResult(null, GrokInstallProblem.NotFound, "Grok Build (grok) wasn't found on PATH."));
        };
        using var setup = new GrokSetupViewModel(h.Services);
        var chosen = h.Platform.FileToPick = Path.Combine(h.Root, "bin", "grok");

        await InlineDispatcher.RunAsync(() => setup.BrowseCommand.ExecuteAsync(null));

        Assert.Equal((chosen, chosen), (h.Services.Settings.Agents.Grok().Path, looked[^1]));
    }

    [Fact]
    public async Task Its_page_asks_about_the_sign_in_again_once_another_grok_is_found()
    {
        var grok = new FakeGrokProgram();
        await using var h = grok.Harness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.AgentPages.OfType<GrokPage>().Single();
        Assert.Equal("Grok signs in once Deventry has found it.", page.SignIn.SignInText);

        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().LocateGrokAsync());

        await TabTestHarness.Eventually(() => page.SignIn.CanSignOut, "the sign-in of the grok just found");
        Assert.Equal("Signed in", page.SignIn.SignInText);
    }

    [Fact]
    public async Task Its_page_lists_the_models_and_efforts_grok_offers_once_its_signed_in_with_no_tab_started()
    {
        var grok = new FakeGrokProgram();
        await using var h = grok.Harness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.AgentPages.OfType<GrokPage>().Single();
        Assert.Equal(["Grok's default"], page.ModelChoices.Select(c => c.Label));

        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().LocateGrokAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().CheckSignInAsync());

        await TabTestHarness.Eventually(() => h.Services.KnownModels(GrokAgent.Instance).Count == 2, "Grok's models, asked for without a session");
        Assert.Empty(h.Shell.AllTabs);
        await TabTestHarness.Eventually(() => page.ModelChoices.Count == 3, "the page to read them");
        Assert.Equal(["Grok's default", "Grok Build", "Grok Build Mini"], page.ModelChoices.Select(c => c.Label));

        page.DefaultModel = page.ModelChoices.Single(c => c.Value == "grok-build");
        Assert.Equal(["The model's default", "Low", "Medium", "High"], page.EffortChoices.Select(c => c.Label));
        page.DefaultModel = page.ModelChoices.Single(c => c.Value == "grok-build-mini");
        Assert.Equal(["The model's default"], page.EffortChoices.Select(c => c.Label));
    }

    [Fact]
    public async Task The_header_says_how_grok_is_signed_in_as_it_says_no_more()
    {
        var grok = new FakeGrokProgram { SignedIn = false, KeyInEnvironment = true };
        await using var h = grok.Harness();
        var main = new MainWindowViewModel(h.Services);
        using var header = new GrokHeaderViewModel(main);
        Assert.Null(header.SignedIn);
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().LocateGrokAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().CheckSignInAsync());

        await TabTestHarness.Eventually(() => header.SignedIn == true, "the header to know");
        Assert.Equal((null, "Signed in with an API key (XAI_API_KEY)"), (header.AccountName, header.AccountDetail));
    }
}
