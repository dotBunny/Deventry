using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary>
/// A tab that runs Google Antigravity CLI (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), on the harness's
/// scripted ACP, and its panel, page and header.
/// </summary>
public sealed class AntigravityTabTests
{
    private static async Task<TabViewModel> OpenTabAsync(TabTestHarness h)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: AntigravityAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Antigravity tab to start");
        return tab;
    }

    private static async Task SendAsync(TabTestHarness h, TabViewModel tab, string text)
    {
        var sent = h.Transport.SentRpcMethods.Count(m => m == "session/prompt");
        tab.ComposerText = text;
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Count(m => m == "session/prompt") == sent + 1, $"“{text}” to go to Antigravity");
    }

    // ---- Its tab ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_antigravity_tab_starts_agy_and_its_turn_shows_like_any_other()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenTabAsync(h);

        Assert.Equal(("Antigravity", "IconAgentAntigravity"), (tab.AgentShortName, tab.ReplyIconKey));
        Assert.Equal(h.WorkFolder, Assert.Single(h.AntigravityFactory.Launches).Start.WorkingDirectory);
        Assert.Equal(ScriptedTransport.AntigravitySession, tab.State.SessionId);
        Assert.Equal(("Ask", "Gemini 4 Neon"), (tab.PermissionModeName, tab.ModelName));
        Assert.Equal(["Ask", "Accept edits", "Plan"], tab.PermissionModeChoices.Select(c => c.Label));

        await SendAsync(h, tab, "hello");
        h.Transport.EmitAntigravityTurn("pong");

        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any() && tab.IsSettled, "the turn to end");
        Assert.Equal("pong", tab.Items.OfType<AssistantTextItem>().Last().Text);
        Assert.Equal(TabStatus.Idle, tab.Status);
        Assert.Equal("Google Antigravity can't sync to other machines, be a thread, connect to the Claude app or use usage credits.", tab.MissingFeaturesLine);
        Assert.Equal("Deventry doesn't have Google Antigravity's prices: these are its tokens alone, with no cost.", tab.Tokens.NoCostNote);
    }

    [Fact]
    public async Task Its_calls_are_held_by_Deventrys_hook_which_asks_the_tab()
    {
        await using var h = new TabTestHarness();
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "Deventry");
        h.Services.Settings.Agents.Subagents = SubagentUse.DontAllow;
        var tab = await OpenTabAsync(h);

        var launch = Assert.Single(h.AntigravityFactory.Launches);
        Assert.Contains(ToolGateKind.FileChange, launch.Start.Gates);
        Assert.Contains(ToolGateKind.Subagent, launch.Start.Gates);
        Assert.Contains("--antigravity-hook", await File.ReadAllTextAsync(Path.Combine(launch.SessionFolder!, ".agents", "hooks.json"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.DoesNotContain(tab.Items.OfType<NoteItem>(), n => n.IsWarning);

        var pipe = launch.EnvironmentOverrides[AntigravityHooks.PipeVariable]!;
        Assert.Empty(await HookAsync("write_file", new JsonObject { ["Path"] = Path.Combine(h.WorkFolder, "a.cs") }));
        Assert.Equal("deny", (await HookAsync("invoke_subagent", []))["decision"]!.GetValue<string>());

        // As agy runs it, in a process of its own: its own thread here, as it waits for the tab's answer.
        Task<JsonObject> HookAsync(string tool, JsonObject args) => Task.Factory.StartNew(() =>
        {
            var input = new JsonObject
            {
                ["toolCall"] = new JsonObject { ["id"] = "call-1", ["name"] = tool, ["args"] = args },
                ["conversationId"] = ScriptedTransport.AntigravitySession,
                ["rootConversationId"] = ScriptedTransport.AntigravitySession,
                ["cwd"] = h.WorkFolder,
            };
            using var output = new StringWriter();
            Assert.True(AntigravityHookLaunch.TryRun([AntigravityHooks.Option, "60"], out var exitCode, new StringReader(input.ToJsonString()), output, pipe));
            Assert.Equal(0, exitCode);
            return JsonNode.Parse(output.ToString())!.AsObject();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    [Fact]
    public void Deventry_started_any_other_way_isnt_the_hook()
    {
        using var output = new StringWriter();

        Assert.False(AntigravityHookLaunch.TryRun(["--folder", "60"], out _, new StringReader(""), output));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public async Task A_tab_whose_calls_cant_be_held_says_what_that_means()
    {
        await using var h = new TabTestHarness();
        h.Services.Accounts.HelperExecutable = "/home/$USER/Deventry";

        var tab = await OpenTabAsync(h);

        Assert.Empty(Assert.Single(h.AntigravityFactory.Launches).Start.Gates);
        Assert.Contains("can't hold Antigravity's tool calls", Assert.Single(tab.Items.OfType<NoteItem>(), n => n.IsWarning).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Allowing_all_edits_from_a_card_puts_the_tab_in_Accept_edits()
    {
        await using var h = new TabTestHarness();
        var tab = await OpenTabAsync(h);
        await SendAsync(h, tab, "write it");
        var call = DemoAntigravity.Call("call-1", "write_file", "edit", "File a.cs", new JsonObject { ["Path"] = Path.Combine(h.WorkFolder, "a.cs"), ["Content"] = "class A;" });
        h.Transport.EmitAntigravityUpdate(call);
        h.Transport.Emit(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "ask-1",
            ["method"] = "session/request_permission",
            ["params"] = new JsonObject
            {
                ["sessionId"] = ScriptedTransport.AntigravitySession,
                ["toolCall"] = call.DeepClone(),
                ["options"] = new JsonArray(
                    new JsonObject { ["optionId"] = "allow", ["name"] = "Allow", ["kind"] = "allow_once" },
                    new JsonObject { ["optionId"] = "deny", ["name"] = "Deny", ["kind"] = "reject_once" }),
            },
        });
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.NeedsInput, "the card");
        var card = tab.Items.OfType<PermissionItem>().Single();
        Assert.Equal("Allow all edits this session", card.ModeAction);

        await InlineDispatcher.RunAsync(() => { card.AllowWithModeCommand.Execute(null); return Task.CompletedTask; });

        await TabTestHarness.Eventually(() => tab.PermissionMode == AntigravityModes.AcceptEdits, "the mode to change");
        Assert.Equal("Accept edits", tab.PermissionModeName);
        Assert.Equal(AntigravityModes.AcceptEdits, h.Transport.Sent.Last(m => m["method"]?.GetValue<string>() == "session/set_mode")["params"]!["modeId"]!.GetValue<string>());
        h.Transport.EmitAntigravityTurn("done", step: 3);
        await TabTestHarness.Eventually(() => tab.IsSettled && tab.Status == TabStatus.Idle, "the turn to end");
    }

    [Fact]
    public async Task A_restored_tab_loads_its_session_and_a_copy_goes_on_from_its_point()
    {
        await using var h = new TabTestHarness();
        h.Transport.AntigravityAnswers["session/load"] = p =>
        {
            var session = p["sessionId"]!.GetValue<string>();
            h.Transport.EmitAntigravityUpdate(DemoAntigravity.Message("user_message_chunk", null, "Fix the build"), session);
            h.Transport.EmitAntigravityUpdate(DemoAntigravity.Message("agent_message_chunk", 2, "Fixed it."), session);
            return DemoAntigravity.Started(DemoAntigravity.Model, DemoAntigravity.Effort, AntigravityModes.Ask);
        };
        h.Services.State.Tabs = [new TabState { Folder = h.WorkFolder, SessionId = "earlier", Agent = AntigravityAgent.KindName, ForkOnNextStart = true, ResumeAt = "step-2" }];
        h.Shell.Restore(null);
        var tab = h.Shell.AllTabs.Single();

        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.Items.OfType<AssistantTextItem>().Any(), "the earlier conversation to show");

        var start = Assert.Single(h.AntigravityFactory.Launches).Start;
        Assert.Equal(("earlier", true, "step-2"), (start.Resume, start.Fork, start.ForkAt));
        Assert.Equal(["Fix the build"], tab.Items.OfType<UserMessageItem>().Select(i => i.Text));
        Assert.Equal(["Fixed it."], tab.Items.OfType<AssistantTextItem>().Select(i => i.Text));
        Assert.Contains("session/fork", h.Transport.SentRpcMethods);
    }

    [Fact]
    public async Task A_tab_that_needs_a_sign_in_says_so_and_starts_once_restarted()
    {
        await using var h = new TabTestHarness();
        var signedIn = h.Transport.AntigravityAnswers["session/new"];
        h.Transport.AntigravityAnswers["session/new"] = _ => ScriptedTransport.RpcError("Authentication required", -32000);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: AntigravityAgent.Instance));
        var tab = h.Shell.SelectedTab!;

        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Error, "the start to fail");

        Assert.Equal("Google Antigravity isn't signed in", tab.ErrorMessage);
        h.Transport.AntigravityAnswers["session/new"] = signedIn;
        await InlineDispatcher.RunAsync(() => tab.RestartCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle, "the start once signed in");
    }

    // ---- A group's menu --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_groups_menu_lists_the_agents_found_once_theres_one_besides_Claude_Code()
    {
        await using var h = new TabTestHarness();
        await h.OpenTabAsync();
        var group = h.Shell.Groups.Single();

        Assert.Equal(["New Claude Code tab here", "New Codex tab here", "New GitHub Copilot tab here", "New Google Antigravity tab here"], h.Shell.NewAgentTabEntries.Select(e => e.Header));

        await InlineDispatcher.RunAsync(() => h.Shell.NewAgentTabEntries[^1].Command.ExecuteAsync(group));

        Assert.Same(AntigravityAgent.Instance, h.Shell.SelectedTab!.Agent);
        // The folder's next new tab too.
        Assert.Same(AntigravityAgent.Instance, h.Shell.UsualAgentFor(h.WorkFolder));
    }

    [Fact]
    public async Task A_groups_menu_lists_no_agents_while_Claude_Code_is_the_only_one()
    {
        // As Deventry starts on a computer with Claude Code alone: no other agent's sessions can start.
        await using var h = new TabTestHarness();
        foreach (var agent in AgentsService.AllTypes.Skip(1))
        {
            await InlineDispatcher.RunAsync(() => AgentsService.LocateAsync(h.Services, LoseAgent(h, agent)));
        }

        Assert.Equal([AgentsService.Default], h.Shell.ReadyAgents());
        Assert.Empty(h.Shell.NewAgentTabEntries);
    }

    /// <summary>The harness's other agents are ready without being found: one found and then gone isn't.</summary>
    private static IAgentRuntime LoseAgent(TabTestHarness h, IAgentType agent)
    {
        switch (h.Services.Agents.For(agent))
        {
            case Deventry.Agents.Codex.CodexRuntime codex:
                codex.UseInstall(new Deventry.Agents.Codex.CodexInstall("codex", new Version(1, 0)));
                break;
            case Deventry.Agents.Copilot.CopilotRuntime copilot:
                copilot.UseInstall(new Deventry.Agents.Copilot.CopilotInstall("copilot", new Version(1, 0)));
                break;
            case AntigravityRuntime antigravity:
                antigravity.UseInstall(new AntigravityInstall("agy", new Version(1, 6, 7)));
                break;
        }
        return h.Services.Agents.For(agent);
    }

    // ---- Its panel, page and header --------------------------------------------------------------------------------------

    /// <summary>An <c>agy</c> that's signed in as <see cref="Said"/> says, until <c>agy logout</c>.</summary>
    private sealed class FakeAgy
    {
        private volatile string? _said = "Signed in as you@example.com";

        public FakeAgy() => Launcher.OnStart = (spec, process) =>
        {
            switch (spec.Arguments)
            {
                case ["login", "--status"]:
                    process.WriteOutput(_said ?? "Not signed in.");
                    process.Exit(_said is null ? 1 : 0);
                    break;
                case ["login"]:
                    _said = "Signed in as you@example.com";
                    process.Exit(0);
                    break;
                case ["logout"]:
                    _said = KeyInEnvironment ? "Signed in via Gemini API key (GEMINI_API_KEY)." : null;
                    process.Exit(0);
                    break;
            }
        };

        public FakeLauncher Launcher { get; } = new();

        public bool KeyInEnvironment { get; init; }

        public string? Said
        {
            get => _said;
            set => _said = value;
        }

        public TabTestHarness Harness()
        {
            var h = new TabTestHarness(launcher: Launcher);
            h.Services.Agents.Antigravity().Find = _ => Task.FromResult(new AntigravityLocateResult(new AntigravityInstall(Path.Combine(h.Root, "agy"), new Version(1, 6, 7)), null, null));
            return h;
        }
    }

    [Fact]
    public async Task Its_panel_signs_it_in_and_out()
    {
        var agy = new FakeAgy { Said = null };
        await using var h = agy.Harness();
        using var setup = new AntigravitySetupViewModel(h.Services);
        Assert.Equal((AgentSetupState.Looking, "Looking for Google Antigravity CLI…"), (setup.State, setup.Summary));

        await InlineDispatcher.RunAsync(setup.CheckAsync);
        Assert.Equal((AgentSetupState.SignedOut, "1.6.7", true), (setup.State, setup.Version, setup.CanSignIn));

        await InlineDispatcher.RunAsync(() => setup.SignInCommand.ExecuteAsync(null));
        Assert.Equal((AgentSetupState.Ready, "Signed in to Google as you@example.com."), (setup.State, setup.Summary));
        Assert.Equal("Signed in as you@example.com.", setup.SignInText);

        setup.SignOut.Ask();
        await InlineDispatcher.RunAsync(() => setup.SignOut.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal((AgentSetupState.SignedOut, false, null), (setup.State, setup.CanSignOut, setup.SignInProblem));
        Assert.Equal("Antigravity isn't signed in.", setup.SignInText);
    }

    [Fact]
    public async Task Signing_out_with_a_key_in_the_environment_says_its_still_signed_in()
    {
        var agy = new FakeAgy { KeyInEnvironment = true };
        await using var h = agy.Harness();
        using var setup = new AntigravitySetupViewModel(h.Services);
        await InlineDispatcher.RunAsync(setup.CheckAsync);

        setup.SignOut.Ask();
        await InlineDispatcher.RunAsync(() => setup.SignOut.ConfirmCommand.ExecuteAsync(null));

        Assert.Equal(AgentSetupState.Ready, setup.State);
        Assert.Equal("Signed in via Gemini API key (GEMINI_API_KEY).", setup.SignInText);
        Assert.Contains("an API key in your environment", setup.SignInProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Its_panel_gives_the_command_that_installs_it_or_updates_one_thats_too_old()
    {
        await using var h = new TabTestHarness();
        var looked = new List<string?>();
        var old = false;
        h.Services.Agents.Antigravity().Find = path =>
        {
            looked.Add(path);
            return Task.FromResult(old
                ? new AntigravityLocateResult(new AntigravityInstall("agy", new Version(1, 5, 2)), AntigravityInstallProblem.TooOld, "Google Antigravity CLI 1.5.2 is too old: Deventry needs 1.5.28 or later.", "agy")
                : new AntigravityLocateResult(null, AntigravityInstallProblem.NotFound, "Google Antigravity CLI (agy) wasn't found on PATH."));
        };
        using var setup = new AntigravitySetupViewModel(h.Services);

        await InlineDispatcher.RunAsync(setup.CheckAsync);
        Assert.Equal((AgentSetupState.NotInstalled, "Google Antigravity CLI isn't installed.", null), (setup.State, setup.Summary, setup.Detail));
        Assert.Equal(AntigravityLocator.InstallCommand, setup.InstallCommandText);
        Assert.StartsWith(OperatingSystem.IsWindows() ? "Install it in PowerShell" : "Install it in a terminal", setup.LookAgainHint, StringComparison.Ordinal);

        old = true;
        var chosen = h.Platform.FileToPick = Path.Combine(h.Root, "bin", "agy");
        await InlineDispatcher.RunAsync(() => setup.BrowseCommand.ExecuteAsync(null));

        Assert.Equal((chosen, chosen), (h.Services.Settings.Agents.Antigravity().Path, looked[^1]));
        Assert.Equal((AgentSetupState.NeedsUpdate, "1.5.2", "agy update"), (setup.State, setup.Version, setup.InstallCommandText));
        Assert.Contains("needs 1.5.28 or later", setup.Detail, StringComparison.Ordinal);
        Assert.False(setup.IsInstalled || setup.CanSignIn);
    }

    [Fact]
    public async Task Its_page_asks_about_the_sign_in_again_once_another_agy_is_found()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.AgentPages.OfType<AntigravityPage>().Single();
        Assert.Equal("Antigravity signs in once Deventry has found it.", page.SignIn.SignInText);

        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().LocateAntigravityAsync());

        await TabTestHarness.Eventually(() => page.SignIn.CanSignOut, "the sign-in of the agy just found");
        Assert.Equal("Signed in as you@example.com.", page.SignIn.SignInText);
    }

    [Fact]
    public async Task The_header_says_who_its_signed_in_as_and_where_its_limits_are()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var main = new MainWindowViewModel(h.Services);
        using var header = new AntigravityHeaderViewModel(main);
        Assert.Null(header.SignedIn);

        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().LocateAntigravityAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().CheckSignInAsync());

        await TabTestHarness.Eventually(() => header.SignedIn == true, "the header to know");
        Assert.Equal(("you@example.com", "you@example.com", null, null), (header.AccountName, header.LineText, header.AccountDetail, header.PlanText));
        Assert.Equal("Deventry doesn't show Antigravity's limits yet: /usage in agy does.", header.NoLimitsText);

        // A key has no address: how it's signed in goes under it.
        agy.Said = "Signed in via Gemini API key (GEMINI_API_KEY).";
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().CheckSignInAsync());
        await TabTestHarness.Eventually(() => header.AccountName is null, "the header to follow");
        Assert.Equal(("Signed in", agy.Said), (header.LineText, header.AccountDetail));
    }
}
