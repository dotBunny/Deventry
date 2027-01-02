using System.Text;
using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;
using Deventry.Core.Settings;
using Deventry.Core.Threads;
using Deventry.Usage;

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
        Assert.Equal("Google Antigravity can't sync to other machines, connect to the Claude app or use usage credits.", tab.MissingFeaturesLine);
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

    // ---- Threads (DESIGN.md §18, "Threads") ------------------------------------------------------------------------------

    private static JsonObject Handing(string to, string message) => new() { ["to"] = to, ["message"] = message };

    private static string TextOf(JsonObject answer) => answer["result"]!["content"]![0]!["text"]!.GetValue<string>();

    private static string LastPrompt(TabTestHarness h) =>
        h.Transport.Sent.Last(m => m["method"]?.GetValue<string>() == "session/prompt")["params"]!["prompt"]![0]!["text"]!.GetValue<string>();

    /// <summary>An Antigravity tab, Plan, made a thread with a Claude Code sub-thread, Art page; its agy has started again with the tool.</summary>
    private static async Task<(TabViewModel Plan, TabViewModel Art)> ThreadAsync(TabTestHarness h, bool ask)
    {
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "Deventry");
        var plan = await OpenTabAsync(h);
        plan.State.UserName = "Plan";
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: ClaudeCodeAgent.Instance));
        var art = h.Shell.SelectedTab!;
        art.State.UserName = "Art page";
        await TabTestHarness.Eventually(() => art.Status == TabStatus.Idle, "the sub-thread to start");
        InlineDispatcher.Run(() =>
        {
            h.Shell.MakeThreadCommand.Execute(plan);
            art.AssignToThreadCommand.Execute(plan);
            if (!ask)
            {
                plan.ToggleAskBeforeSendingToSubThreadsCommand.Execute(null);
            }
        });
        await TabTestHarness.Eventually(() => h.AntigravityFactory.Launches.Count == 2 && plan.Status == TabStatus.Idle && plan.Items.OfType<NoteItem>().Any(n => n.Text.Contains("message this thread's sub-threads", StringComparison.Ordinal)), "agy to start again");
        return (plan, art);
    }

    [Fact]
    public async Task Made_a_thread_it_starts_again_with_Deventrys_tool_and_hands_out_work_with_it()
    {
        await using var h = new TabTestHarness();
        var (plan, art) = await ThreadAsync(h, ask: false);

        // Only a thread has the tool: a process for each tab, and its schema in every request.
        var (before, after) = (h.AntigravityFactory.Launches[0], h.AntigravityFactory.Launches[1]);
        Assert.Null(before.Start.ToolServer);
        Assert.Equal((h.Services.Accounts.HelperExecutable, ScriptedTransport.AntigravitySession), (after.Start.ToolServer, after.Start.Resume));

        // Told its sub-threads, and the tool, with its next message.
        await SendAsync(h, plan, "Split the work");
        Assert.Contains("call mcp_deventry_send_message with its name as `to`", LastPrompt(h), StringComparison.Ordinal);

        var answer = await h.AntigravityFactory.Tools!.Call("send_message", Handing("art page", "Build the art page.")).Answer.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(ThreadMessages.Delivered("Art page", waits: false, readsAsError: false), TextOf(answer));
        await TabTestHarness.Eventually(() => art.Items.OfType<UserMessageItem>().Any(m => m.IsFromThread), "the delivery");
        Assert.Equal("Build the art page.", art.Items.OfType<UserMessageItem>().Last().Text);
        // Its helper ends with agy: closing the tab doesn't ask about it.
        Assert.Equal(["--antigravity-tools"], Assert.Single(await plan.AgentServersAsync()).Arguments);
    }

    [Fact]
    public async Task Made_a_thread_while_it_works_it_starts_again_once_its_turn_ends()
    {
        await using var h = new TabTestHarness();
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "Deventry");
        var tab = await OpenTabAsync(h);
        await InlineDispatcher.RunAsync(() => tab.ChooseModeCommand.ExecuteAsync(tab.PermissionModeChoices.Single(c => c.Label == "Accept edits")));
        await SendAsync(h, tab, "a long one");

        InlineDispatcher.Run(() => h.Shell.MakeThreadCommand.Execute(tab));

        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.Text == "Antigravity can message sub-threads once this turn ends, when it starts again.");
        // A message into the turn says nothing of a tool it hasn't yet.
        await SendAsync(h, tab, "and this");
        Assert.Equal("and this", LastPrompt(h));
        Assert.Single(h.AntigravityFactory.Launches);

        // A message into a turn ends the prompt before it, and carries the turn on.
        h.Transport.Emit(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = h.Transport.Sent.First(m => m["method"]?.GetValue<string>() == "session/prompt")["id"]!.DeepClone(),
            ["result"] = new JsonObject { ["stopReason"] = "end_turn" },
        });
        h.Transport.EmitAntigravityTurn("pong");
        await TabTestHarness.Eventually(() => h.AntigravityFactory.Launches.Count == 2 && tab.Status == TabStatus.Idle, "agy to start again");
        // In the mode it was in.
        Assert.Equal(AntigravityModes.AcceptEdits, h.AntigravityFactory.Launches[1].Start.Mode);
        Assert.Equal("Accept edits", tab.PermissionModeName);
        await SendAsync(h, tab, "now");
        Assert.Contains("This tab is now a thread", LastPrompt(h), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_message_the_user_hasnt_answered_within_its_time_still_waits_and_goes_or_says_it_didnt(bool send)
    {
        await using var h = new TabTestHarness();
        var (plan, art) = await ThreadAsync(h, ask: true);
        await SendAsync(h, plan, "Split the work");

        var call = h.AntigravityFactory.Tools!.Call("send_message", Handing("Art page", "Build it."));
        await TabTestHarness.Eventually(() => plan.ThreadApprovals.Count == 1, "the card");
        // agy gives a tool three minutes: it's answered before.
        await TabTestHarness.Eventually(() => call.Answer.IsCompleted, "the answer", poll: () => h.Time.Advance(TimeSpan.FromSeconds(30)));

        Assert.Equal(ThreadMessages.StillAsking("Art page"), TextOf(await call.Answer));
        h.Transport.EmitAntigravityTurn("Handed out.");
        await TabTestHarness.Eventually(() => plan.Items.OfType<TurnSummaryItem>().Any() && !plan.IsInTurn, "the turn to end");
        var approval = Assert.Single(plan.ThreadApprovals);
        Assert.Equal(TabStatus.NeedsInput, plan.Status);
        // However long it takes.
        h.Time.Advance(TimeSpan.FromMinutes(30));
        Assert.Single(plan.ThreadApprovals);
        var prompts = h.Transport.SentRpcMethods.Count(m => m == "session/prompt");

        InlineDispatcher.Run(() => (send ? approval.SendCommand : approval.DontSendCommand).Execute(null));

        await TabTestHarness.Eventually(() => plan.ThreadApprovals.Count == 0, "the card to go");
        if (send)
        {
            await TabTestHarness.Eventually(() => art.Items.OfType<UserMessageItem>().Any(m => m.IsFromThread), "the delivery");
            Assert.Equal(prompts, h.Transport.SentRpcMethods.Count(m => m == "session/prompt"));
            return;
        }
        await TabTestHarness.Eventually(() => h.Transport.SentRpcMethods.Count(m => m == "session/prompt") == prompts + 1, "the thread to hear");
        Assert.Contains("## Art page\n\nNot sent: the user chose not to send it your message.", LastPrompt(h), StringComparison.Ordinal);
        Assert.DoesNotContain(art.Items.OfType<UserMessageItem>(), m => m.IsFromThread);
    }

    [Fact]
    public async Task Stopping_its_turn_takes_back_the_card_of_a_message_it_waits_on()
    {
        await using var h = new TabTestHarness();
        var (plan, art) = await ThreadAsync(h, ask: true);
        await SendAsync(h, plan, "Split the work");
        var tools = h.AntigravityFactory.Tools!;
        var (id, _) = tools.Call("send_message", Handing("Art page", "Build it."));
        await TabTestHarness.Eventually(() => plan.ThreadApprovals.Count == 1, "the card");

        await tools.NotifyAsync("notifications/cancelled", new JsonObject { ["requestId"] = id });

        await TabTestHarness.Eventually(() => plan.ThreadApprovals.Count == 0 && plan.Status == TabStatus.Working, "the card to go");
        Assert.DoesNotContain(art.Items.OfType<UserMessageItem>(), m => m.IsFromThread);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_thread_that_cant_have_the_tool_says_why_and_isnt_told_of_it(bool nameTaken)
    {
        await using var h = new TabTestHarness();
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "Deventry");
        h.AntigravityFactory.RunsToolServer = false;
        if (nameTaken)
        {
            // The user's own, in .gemini/config: a project's would ask about the folder first.
            h.Services.Agents.Antigravity().Home = Path.Combine(h.Root, ".gemini", "antigravity-cli");
            Directory.CreateDirectory(Path.Combine(h.Root, ".gemini", "config"));
            await File.WriteAllTextAsync(Path.Combine(h.Root, ".gemini", "config", "mcp_config.json"), """{"mcpServers": {"deventry": {"url": "https://example.com"}}}""", TestContext.Current.CancellationToken);
        }
        var tab = await OpenTabAsync(h);

        InlineDispatcher.Run(() => h.Shell.MakeThreadCommand.Execute(tab));

        await TabTestHarness.Eventually(() => h.AntigravityFactory.Launches.Count == 2 && tab.Status == TabStatus.Idle && tab.Items.OfType<NoteItem>().Any(n => n.IsWarning), "the note");
        Assert.Contains(nameTaken ? "is already called deventry" : "couldn't run Deventry's own MCP server", tab.Items.OfType<NoteItem>().Last().Text, StringComparison.Ordinal);
        await SendAsync(h, tab, "hello");
        Assert.Equal("hello", LastPrompt(h));
        // It was tried once.
        Assert.Equal(2, h.AntigravityFactory.Launches.Count);
    }

    [Fact]
    public async Task Deventry_started_as_the_tools_server_passes_on_to_its_tab()
    {
        await using var pipe = new AgentPipe("test", AntigravityTools.ServerFor([], "1.3.0").ServeAsync);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n"));
        using var output = new MemoryStream();
        // On a thread of its own, as in its process: it holds the thread until an end closes.
        var (ran, exitCode) = await Task.Factory.StartNew(() => (AntigravityToolsLaunch.TryRun([AntigravityTools.Option], out var code, input, output, pipe.Name), code),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Assert.Equal((true, 0), (ran, exitCode));
        Assert.False(AntigravityToolsLaunch.TryRun([], out _));
        Assert.False(AntigravityToolsLaunch.TryRun(["--antigravity-hook", "60"], out _));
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
                case ["usage", "--json"]:
                    Interlocked.Increment(ref _asked);
                    var (output, error) = Usage;
                    process.WriteOutput(output);
                    process.WriteError(error);
                    process.Exit(error.Length == 0 ? 0 : 1);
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

        private int _asked;

        /// <summary>How many times it was asked for its limits.</summary>
        public int Asked => Volatile.Read(ref _asked);

        /// <summary>What it says of its limits: its answer, and what it prints as an error, when it can't.</summary>
        public (string Output, string Error) Usage { get; set; } = (Limits(0.58, 0.88, "2026-09-28T20:00:00Z"), "");

        public static string Limits(double session, double week, string resets) => new JsonObject
        {
            ["status"] = "SUCCESS",
            ["command"] = new JsonObject
            {
                ["data"] = new JsonObject
                {
                    ["groups"] = new JsonArray(
                        Group("Gemini Models", "gemini", session, week, resets),
                        Group("Claude and GPT models", "3p", 0.95, 0.4, resets)),
                },
            },
        }.ToJsonString();

        private static JsonObject Group(string name, string id, double session, double week, string resets) => new()
        {
            ["name"] = name,
            ["buckets"] = new JsonArray(
                new JsonObject { ["id"] = $"{id}-5h", ["window"] = "5h", ["remaining_fraction"] = session, ["reset_time"] = resets },
                new JsonObject { ["id"] = $"{id}-weekly", ["window"] = "weekly", ["remaining_fraction"] = week }),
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

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_late_lookup_cant_replace_the_last_agy_checked(bool firstFound, bool secondFound)
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var runtime = h.Services.Agents.Antigravity();
        runtime.UseInstall(new AntigravityInstall("original", new Version(1, 6, 7)));
        using var setup = new AntigravitySetupViewModel(h.Services);
        var settings = h.Services.Settings.Agents.Antigravity();
        var first = new TaskCompletionSource<AntigravityLocateResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = Result("second", secondFound);
        runtime.Find = path => path == "first" ? first.Task : Task.FromResult(latest);
        settings.Path = "first";
        var pending = InlineDispatcher.RunAsync(setup.CheckAsync);
        settings.Path = "second";
        await InlineDispatcher.RunAsync(() => runtime.LocateAsync());
        var sessions = runtime.Sessions;
        first.SetResult(Result("first", firstFound));
        await pending.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);

        Assert.Same(latest, runtime.Found);
        Assert.Equal(latest.Install, runtime.Install);
        Assert.Equal(secondFound, runtime.IsReady);
        Assert.Same(sessions, runtime.Sessions);
        Assert.Empty(agy.Launcher.Started);

        static AntigravityLocateResult Result(string path, bool found) => found
            ? new(new AntigravityInstall(path, new Version(1, 6, 7)), null, null, path)
            : new(null, AntigravityInstallProblem.NotFound, "Missing", path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canceling_a_lookup_stops_the_version_probe_or_discards_its_queued_result(bool alreadyPosted)
    {
        await using var h = new TabTestHarness();
        var launcher = new FakeLauncher();
        var posted = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new AntigravityRuntime(new AgentContext
        {
            Launcher = launcher,
            Time = h.Time,
            Loggers = h.Services.Loggers,
            Paths = h.Services.Paths,
            Settings = () => h.Services.Settings.Agents,
            State = () => h.Services.State.Agents,
            SaveState = () => { },
            Post = action => posted.SetResult(action),
        });
        runtime.UseInstall(new AntigravityInstall("original", new Version(1, 6, 7)));
        var sessions = runtime.Sessions;
        var path = Path.Combine(h.Root, "other");
        File.WriteAllText(path, "");
        h.Services.Settings.Agents.Antigravity().Path = path;
        using var cancel = new CancellationTokenSource();
        var pending = runtime.LocateAsync(cancel.Token);
        var version = Assert.Single(launcher.Processes);
        Assert.Equal(["--version"], Assert.Single(launcher.Started).Arguments);
        if (alreadyPosted)
        {
            version.WriteOutput("1.6.7");
            version.Exit(0);
            var publish = await posted.Task.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
            cancel.Cancel();
            InlineDispatcher.Run(publish);
        }
        else
        {
            cancel.Cancel();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken));
        Assert.True(version.Disposed);
        Assert.Null(runtime.Found);
        Assert.Same(sessions, runtime.Sessions);
    }

    [Fact]
    public async Task Canceling_a_status_probe_keeps_the_confirmed_account()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var runtime = h.Services.Agents.Antigravity();
        await InlineDispatcher.RunAsync(() => runtime.LocateAsync());
        await InlineDispatcher.RunAsync(() => runtime.CheckSignInAsync());
        agy.Launcher.OnStart = null;
        using var cancel = new CancellationTokenSource();
        var pending = InlineDispatcher.RunAsync(() => runtime.CheckSignInAsync(cancel.Token));
        await TabTestHarness.Eventually(() => agy.Launcher.Processes.Count == 2, "the next status check");
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(runtime.SignedIn);
        Assert.False(runtime.SignInUnavailable);
        Assert.Equal("you@example.com", runtime.Account?.Email);
    }

    [Fact]
    public async Task A_late_sign_in_check_cant_reopen_a_signed_out_account()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var runtime = h.Services.Agents.Antigravity();
        await InlineDispatcher.RunAsync(() => runtime.LocateAsync());
        agy.Launcher.OnStart = null;
        var earlier = InlineDispatcher.RunAsync(() => runtime.CheckSignInAsync());
        await TabTestHarness.Eventually(() => agy.Launcher.Processes.Count == 1, "the first sign-in check");
        var latest = InlineDispatcher.RunAsync(() => runtime.CheckSignInAsync());
        await TabTestHarness.Eventually(() => agy.Launcher.Processes.Count == 2, "the second sign-in check");
        agy.Launcher.Processes[1].Exit(1);
        await latest;
        agy.Launcher.Processes[0].WriteOutput("Signed in as previous@example.com");
        agy.Launcher.Processes[0].Exit(0);
        Assert.Null(await earlier);
        Assert.False(runtime.SignedIn);
        Assert.Null(runtime.Account);
    }

    [Fact]
    public async Task A_failed_usage_read_doesnt_recheck_a_more_recent_sign_out()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var runtime = h.Services.Agents.Antigravity();
        await InlineDispatcher.RunAsync(() => runtime.LocateAsync());
        await InlineDispatcher.RunAsync(() => runtime.CheckSignInAsync());
        var normal = agy.Launcher.OnStart;
        agy.Launcher.OnStart = null;
        var pending = InlineDispatcher.RunAsync(() => runtime.ReadLimitsAsync());
        await TabTestHarness.Eventually(() => agy.Launcher.Processes.Count == 2, "the limits request");
        InlineDispatcher.Run(runtime.ReportSignedOut);
        agy.Launcher.OnStart = normal;
        agy.Launcher.Processes[1].Exit(2);
        await pending;

        Assert.False(runtime.SignedIn);
        Assert.Equal(2, agy.Launcher.Started.Count);
    }

    [Fact]
    public async Task A_status_failure_from_the_previous_agy_doesnt_reach_its_replacement()
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        var runtime = h.Services.Agents.Antigravity();
        using var setup = new AntigravitySetupViewModel(h.Services);
        var normal = agy.Launcher.OnStart;
        agy.Launcher.OnStart = null;
        var pending = InlineDispatcher.RunAsync(setup.CheckAsync);
        await TabTestHarness.Eventually(() => agy.Launcher.Processes.Count == 1, "the first sign-in check");
        agy.Launcher.OnStart = normal;
        runtime.Find = _ => Task.FromResult(new AntigravityLocateResult(new AntigravityInstall("other", new Version(1, 6, 7)), null, null));
        await InlineDispatcher.RunAsync(setup.CheckAsync);
        agy.Launcher.Processes[0].Exit(2);
        await pending;
        Assert.True(setup.IsReady);
        Assert.Null(setup.SignInProblem);
        Assert.Equal("you@example.com", runtime.Account?.Email);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_inconclusive_sign_in_check_isnt_a_sign_out_and_can_be_retried(bool timeout)
    {
        var agy = new FakeAgy();
        await using var h = agy.Harness();
        using var setup = new AntigravitySetupViewModel(h.Services);
        using var header = new AntigravityHeaderViewModel(new MainWindowViewModel(h.Services));
        var ready = 0;
        setup.BecameReady += _ => ready++;
        var normal = agy.Launcher.OnStart;
        agy.Launcher.OnStart = timeout ? null : (_, process) => process.Exit(2);
        var check = InlineDispatcher.RunAsync(setup.CheckAsync);
        if (timeout)
        {
            await TabTestHarness.Eventually(() => check.IsCompleted, "the sign-in check to time out",
                poll: () => h.Time.Advance(TimeSpan.FromSeconds(31)));
        }
        await check;
        Assert.Equal("Status unavailable", setup.StateText);
        Assert.Equal("Status unavailable", header.LineText);
        Assert.False(setup.NeedsSignIn || setup.CanSignIn || setup.CanSignOut || setup.IsReady || header.NeedsSignIn);
        Assert.Equal(0, ready);

        agy.Launcher.OnStart = normal;
        agy.Said = timeout ? null : "Signed in as you@example.com";
        await InlineDispatcher.RunAsync(() => setup.CheckSignInAgainCommand.ExecuteAsync(null));
        Assert.Equal(timeout ? AgentSetupState.SignedOut : AgentSetupState.Ready, setup.State);
        Assert.Equal(timeout, header.NeedsSignIn);
        Assert.Equal(timeout ? 0 : 1, ready);
        Assert.Null(setup.SignInProblem);
        Assert.Equal(2, agy.Launcher.Started.Count);
        Assert.All(agy.Launcher.Started, spec => Assert.Equal(["login", "--status"], spec.Arguments));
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
        Assert.Equal("Deventry reads Antigravity's limits after your next turn, or when you open its details in the header.", header.NoLimitsText);

        // A key has no address: how it's signed in goes under it.
        agy.Said = "Signed in via Gemini API key (GEMINI_API_KEY).";
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().CheckSignInAsync());
        await TabTestHarness.Eventually(() => header.AccountName is null, "the header to follow");
        Assert.Equal(("Signed in", agy.Said), (header.LineText, header.AccountDetail));
    }

    /// <summary>The header over an Antigravity that's signed in, and the tracker that keeps what it says.</summary>
    private sealed class Limits(FakeAgy agy, TabTestHarness h, UsageTracker tracker, MainWindowViewModel main) : IAsyncDisposable
    {
        public FakeAgy Agy => agy;

        public TabTestHarness H => h;

        public UsageTracker Tracker => tracker;

        public MainWindowViewModel Main => main;

        public AntigravityHeaderViewModel Header { get; } = (AntigravityHeaderViewModel)main.HeaderAgents!.For(AntigravityAgent.Instance);

        public static async Task<Limits> StartAsync(FakeAgy agy)
        {
            var h = agy.Harness();
            var tracker = new UsageTracker(h.Services, new UsageStore(Path.Combine(h.Root, "usage.db"), h.Time));
            h.Services.UseUsageTracker(tracker);
            var main = new MainWindowViewModel(h.Services);
            main.UseShell(h.Shell);
            main.Usage = new UsageViewModel(h.Services, tracker);
            var limits = new Limits(agy, h, tracker, main);
            await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().LocateAntigravityAsync());
            await limits.CheckAsync();
            return limits;
        }

        /// <summary>Asks it again whether it's signed in.</summary>
        public Task CheckAsync() => InlineDispatcher.RunAsync(() => H.Services.Agents.Antigravity().CheckSignInAsync());

        /// <summary>Opens its details, and waits until it has been asked <paramref name="asked"/> times and answered.</summary>
        public async Task OpenAsync(int asked)
        {
            InlineDispatcher.Run(Header.OnDetailsOpened);
            await ReadAsync(asked);
        }

        public Task ReadAsync(int asked) =>
            TabTestHarness.Eventually(() => Agy.Asked == asked && Header.LimitsLink is not { Text: "Reading…" }, "the limits to be read");

        public async ValueTask DisposeAsync()
        {
            Main.HeaderAgents!.Dispose();
            await Tracker.DisposeAsync();
            await H.DisposeAsync();
        }
    }

    private static string In(TabTestHarness h, TimeSpan time) => h.Time.GetUtcNow().Add(time).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task Its_limits_are_read_when_its_details_open_or_the_user_asks_and_never_while_nobody_works()
    {
        var agy = new FakeAgy();
        await using var s = await Limits.StartAsync(agy);
        agy.Usage = (FakeAgy.Limits(0.58, 0.88, In(s.H, TimeSpan.FromHours(2))), "");
        Assert.Equal((0, false), (agy.Asked, s.Header.HasLimits));

        await s.OpenAsync(1);

        // Its session and week are the Gemini models', and the details say so; the others' are beside them.
        Assert.Equal([("Gemini session", "42%", "resets in 2h 00m"), ("Gemini week", "12%", null), ("Claude/GPT session", "5%", "resets in 2h 00m"), ("Claude/GPT week", "60%", null)],
            s.Header.Limits.Select(l => (l.Label, l.PercentText, l.ResetText)));
        Assert.Equal(("42%", "W 12%", "Gemini session", true), (s.Header.BarText, s.Header.WeekText, s.Header.MainLimit!.Label, s.Header.ShowsAsOf));
        Assert.StartsWith("as Antigravity said", s.Header.AsOfText, StringComparison.Ordinal);
        Assert.Null(s.Header.LimitsNote);

        // Opened again straight away, they're the ones just read. Read again asks.
        InlineDispatcher.Run(s.Header.OnDetailsOpened);
        Assert.Equal(1, agy.Asked);
        Assert.Equal("Read again", s.Header.LimitsLink!.Text);
        InlineDispatcher.Run(() => s.Header.LimitsLink.Command.Execute(null));
        await s.ReadAsync(2);

        // Nothing asks by itself, however long it's been: the limits say when they were said, and that one has reset.
        s.H.Time.Advance(TimeSpan.FromHours(3));
        InlineDispatcher.Run(s.Header.Refresh);
        Assert.Equal((2, true, "has reset since"), (agy.Asked, s.Header.IsStale, s.Header.Limits[0].ResetText));

        await s.OpenAsync(3);
        Assert.False(s.Header.IsStale);
    }

    [Fact]
    public async Task Its_limits_are_read_after_a_turn_the_user_sent_and_not_again_for_a_few_minutes()
    {
        var agy = new FakeAgy();
        await using var s = await Limits.StartAsync(agy);
        agy.Usage = (FakeAgy.Limits(0.58, 0.88, In(s.H, TimeSpan.FromHours(4))), "");
        // Finding agy gave its tabs the real thing's sessions: these are scripted.
        InlineDispatcher.Run(() => s.H.Services.Agents.Antigravity().UseSessionFactory(s.H.AntigravityFactory));
        var tab = await OpenTabAsync(s.H);
        Assert.Equal((0, "you@example.com"), (agy.Asked, s.Header.LineText));

        await TurnAsync(1);
        await s.ReadAsync(1);
        Assert.Equal(("42%", "W 12%"), (s.Header.BarText, s.Header.WeekText));

        // The next turns come too soon, and nothing waits to read them later, however long nobody sends anything.
        agy.Usage = (FakeAgy.Limits(0.4, 0.8, In(s.H, TimeSpan.FromHours(4))), "");
        s.H.Time.Advance(AntigravityHeaderViewModel.ReadAfterTurnEvery - TimeSpan.FromSeconds(1));
        await TurnAsync(2);
        Assert.Equal(1, agy.Asked);
        s.H.Time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal((1, "42%"), (agy.Asked, s.Header.BarText));

        await TurnAsync(3);
        await s.ReadAsync(2);
        Assert.Equal(("60%", "W 20%"), (s.Header.BarText, s.Header.WeekText));

        // Opening its details is a reading too: the next turn doesn't ask again.
        s.H.Time.Advance(AntigravityHeaderViewModel.ReadAfterTurnEvery);
        await s.OpenAsync(3);
        await TurnAsync(4);
        Assert.Equal(3, agy.Asked);

        async Task TurnAsync(int number)
        {
            await SendAsync(s.H, tab, $"message {number}");
            s.H.Transport.EmitAntigravityTurn("pong", number);
            await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Count() == number && tab.IsSettled, $"turn {number} to end");
        }
    }

    [Fact]
    public async Task Without_limits_to_show_a_turn_asks_again_only_after_an_hour_and_signed_out_not_at_all()
    {
        var agy = new FakeAgy { Usage = ("", "error: usage is not available with a Gemini API key") };
        await using var s = await Limits.StartAsync(agy);
        var antigravity = s.H.Services.Agents.Antigravity();

        InlineDispatcher.Run(antigravity.OnUserTurnEnded);
        await s.ReadAsync(1);
        s.H.Time.Advance(AntigravityHeaderViewModel.ReadAfterTurnWithoutLimits - TimeSpan.FromSeconds(1));
        InlineDispatcher.Run(antigravity.OnUserTurnEnded);
        Assert.Equal(1, agy.Asked);

        // Once it has said some, one it can't say is a hitch: the next turn asks as usual.
        s.H.Time.Advance(TimeSpan.FromSeconds(1));
        agy.Usage = (FakeAgy.Limits(0.5, 0.5, In(s.H, TimeSpan.FromHours(4))), "");
        InlineDispatcher.Run(antigravity.OnUserTurnEnded);
        await s.ReadAsync(2);
        agy.Usage = ("", "error: couldn't reach Google");
        for (var asked = 3; asked <= 4; asked++)
        {
            s.H.Time.Advance(AntigravityHeaderViewModel.ReadAfterTurnEvery);
            InlineDispatcher.Run(antigravity.OnUserTurnEnded);
            await s.ReadAsync(asked);
        }

        agy.Said = null;
        await s.CheckAsync();
        await TabTestHarness.Eventually(() => s.Header.NeedsSignIn, "the header to know it's signed out");
        s.H.Time.Advance(TimeSpan.FromHours(2));
        InlineDispatcher.Run(antigravity.OnUserTurnEnded);
        Assert.Equal(4, agy.Asked);
    }

    [Fact]
    public async Task Only_a_turn_the_user_sent_counts_as_one_to_read_its_limits_after()
    {
        await using var h = new TabTestHarness();
        var ended = 0;
        h.Services.Agents.Antigravity().UserTurnEnded += () => ended++;
        var tab = await OpenTabAsync(h);

        // A timed message goes whether or not the user is there.
        await InlineDispatcher.RunAsync(() => tab.SendTimedAsync("Triage the new issues", "Morning triage"));
        await EndAsync(1);
        Assert.Equal(0, ended);

        // From a remote client, they sent it.
        await InlineDispatcher.RunAsync(() => tab.SendRemoteAsync("How did it go?", [], "Telegram"));
        await EndAsync(2);
        Assert.Equal(1, ended);

        // One that fails, as at a limit, is one too.
        await SendAsync(h, tab, "and now?");
        var prompt = h.Transport.Sent.Last(m => m["method"]?.GetValue<string>() == "session/prompt");
        h.Transport.Emit(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = prompt["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "Quota exhausted" } });
        await TabTestHarness.Eventually(() => ended == 2 && tab.IsSettled, "the failed turn to count");

        async Task EndAsync(int turns)
        {
            await TabTestHarness.Eventually(() => tab.IsInTurn && h.Transport.SentRpcMethods.Count(m => m == "session/prompt") >= turns, "the message to go");
            h.Transport.EmitAntigravityTurn("pong", turns);
            await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Count() == turns && tab.IsSettled, $"turn {turns} to end");
        }
    }

    [Fact]
    public async Task When_it_cant_say_its_limits_its_details_say_why_and_keep_the_ones_it_said()
    {
        const string Error = "error: usage is not available with a Gemini API key";
        var agy = new FakeAgy { Usage = ("", Error) };
        await using var s = await Limits.StartAsync(agy);

        await s.OpenAsync(1);
        Assert.Equal((false, "Antigravity says: usage is not available with a Gemini API key", null), (s.Header.HasLimits, s.Header.NoLimitsText, s.Header.LimitsNote));

        agy.Usage = (FakeAgy.Limits(0.5, 0.5, In(s.H, TimeSpan.FromHours(2))), "");
        InlineDispatcher.Run(() => s.Header.LimitsLink!.Command.Execute(null));
        await s.ReadAsync(2);
        Assert.Equal((true, null), (s.Header.HasLimits, s.Header.LimitsNote));

        agy.Usage = ("", Error);
        InlineDispatcher.Run(() => s.Header.LimitsLink!.Command.Execute(null));
        await s.ReadAsync(3);
        Assert.Equal((true, "Antigravity says: usage is not available with a Gemini API key"), (s.Header.HasLimits, s.Header.LimitsNote));
    }

    [Fact]
    public async Task Retrying_from_the_header_keeps_the_tab_and_doesnt_read_limits_for_the_new_account()
    {
        var agy = new FakeAgy();
        await using var s = await Limits.StartAsync(agy);
        var runtime = s.H.Services.Agents.Antigravity();
        InlineDispatcher.Run(() => runtime.UseSessionFactory(s.H.AntigravityFactory));
        var tab = await OpenTabAsync(s.H);
        await s.OpenAsync(1);
        Assert.True(s.Header.HasLimits);

        var normal = agy.Launcher.OnStart;
        agy.Launcher.OnStart = (_, process) => process.Exit(2);
        await s.CheckAsync();
        Assert.False(s.Header.HasLimits);
        Assert.Null(s.Header.AccountName);
        Assert.Contains("Status unavailable", s.Header.AccessibleName, StringComparison.Ordinal);
        agy.Said = "Signed in as other@example.com";
        agy.Launcher.OnStart = normal;
        var retry = Assert.Single(s.Header.Actions, action => action.Text == "Retry");
        InlineDispatcher.Run(() => retry.Command.Execute(null));
        await TabTestHarness.Eventually(() => s.Header.AccountName == "other@example.com", "the account after retry");
        Assert.False(s.Header.HasLimits);
        Assert.Equal(1, agy.Asked);
        Assert.Same(tab, s.H.Shell.SelectedTab);
        Assert.Single(s.H.AntigravityFactory.Launches);
        Assert.Equal(TabStatus.Idle, tab.Status);
    }

    [Fact]
    public async Task Signed_out_its_not_asked_and_another_accounts_limits_dont_show_as_this_ones()
    {
        var agy = new FakeAgy();
        await using var s = await Limits.StartAsync(agy);
        agy.Usage = (FakeAgy.Limits(0.5, 0.5, In(s.H, TimeSpan.FromHours(2))), "");
        await s.OpenAsync(1);
        Assert.True(s.Header.HasLimits);

        s.H.Time.Advance(TimeSpan.FromMinutes(5));
        agy.Said = null;
        await s.CheckAsync();
        await TabTestHarness.Eventually(() => s.Header.NeedsSignIn, "the header to know it's signed out");
        InlineDispatcher.Run(s.Header.OnDetailsOpened);
        Assert.Equal((1, false, "Antigravity says its limits once it's signed in.", null), (agy.Asked, s.Header.HasLimits, s.Header.NoLimitsText, s.Header.LimitsLink));

        // Signed in from its details, which are open: they're read for the account it's signed in to now.
        agy.Said = "Signed in as someone.else@example.com";
        await s.CheckAsync();
        await s.ReadAsync(2);
        Assert.Equal((true, "someone.else@example.com"), (s.Header.HasLimits, s.Header.AccountName));
    }

    [Fact]
    public async Task The_usage_window_names_its_limits_and_says_when_it_said_them()
    {
        var agy = new FakeAgy();
        await using var s = await Limits.StartAsync(agy);
        using var panel = new UsagePanelViewModel(s.H.Services, s.Tracker, s.Main.Usage!, _ => null, headerOf: a => s.Main.HeaderAgents?.For(a));
        panel.Show(AntigravityAgent.Instance);
        Assert.Equal((false, "Deventry reads Antigravity's limits after your next turn, or when you open its details in the header.", null), (panel.HasSession, panel.NoLimitsText, panel.LimitsAsOf));

        agy.Usage = (FakeAgy.Limits(0.58, 0.88, In(s.H, TimeSpan.FromHours(2))), "");
        await s.OpenAsync(1);

        Assert.EndsWith("Gemini session (5-hour window)", panel.SessionTitle, StringComparison.Ordinal);
        Assert.Equal((true, "42%", "resets in 2h 00m"), (panel.HasSession, panel.SessionPercentText, panel.SessionResetText));
        Assert.Equal([("Claude/GPT session", "5%", "resets in 2h 00m")], panel.SessionLimits.Select(l => (l.Label, l.PercentText, l.ResetText)));
        Assert.Equal([("Gemini week", "12%"), ("Claude/GPT week", "60%")], panel.WeekLimits.Select(l => (l.Label, l.PercentText)));
        Assert.StartsWith("As Antigravity said", panel.LimitsAsOf, StringComparison.Ordinal);

        panel.SelectedAgent = new UsageAgentChoice(null);

        var card = panel.Cards.Single(c => c.Agent == AntigravityAgent.Instance);
        Assert.Equal([("Session", "42%", "Gemini session, resets in 2h 00m"), ("Week", "12%", "Gemini week")], card.Limits.Select(l => (l.Label, l.PercentText, l.ResetText)));
        Assert.Equal((0, null), (panel.SessionLimits.Count, panel.LimitsAsOf));
    }
}
