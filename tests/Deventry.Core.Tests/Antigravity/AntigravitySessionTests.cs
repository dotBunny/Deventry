using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>
/// What's Antigravity's own in its session over ACP (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), with its
/// messages as <c>agy</c> 1.6.7 sends them. What every ACP agent's session does is in <c>AcpTurnTests</c>.
/// </summary>
public sealed class AntigravitySessionTests : IAsyncDisposable
{
    private const string SessionId = "5d0c1c0e-0b52-4a55-9a0b-3f1f7e0a9d11";
    private const string Folder = @"C:\Demo\starfall";
    private readonly FakeTransport _transport = new();
    private readonly AntigravitySession _session;

    public AntigravitySessionTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject
        {
            ["agentInfo"] = new JsonObject { ["name"] = "Antigravity ACP Server", ["version"] = "1.6.7" },
            ["agentCapabilities"] = new JsonObject { ["loadSession"] = true, ["sessionCapabilities"] = new JsonObject { ["fork"] = new JsonObject() } },
        };
        _transport.AutoRespondRpc["session/new"] = _ =>
        {
            var started = DemoAntigravity.Started("gemini-4-neon", "high", AntigravityModes.Ask);
            started["sessionId"] = SessionId;
            return started;
        };
        // A loaded session says nothing of its id, and is back at the defaults.
        _transport.AutoRespondRpc["session/load"] = _ => DemoAntigravity.Started("gemini-4-neon", "high", AntigravityModes.Ask);
        _transport.AutoRespondRpc["session/set_mode"] = _ => [];
        var (model, effort) = ("gemini-4-neon", "high");
        _transport.AutoRespondRpc["session/set_config_option"] = p =>
        {
            (model, effort) = p.GetString("configId") == "model" ? (p.GetString("value")!, effort) : (model, p.GetString("value")!);
            return new JsonObject { ["configOptions"] = DemoAntigravity.ConfigOptions(model, effort) };
        };
        _session = new AntigravitySession(_transport, new FakeTimeProvider());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _session.DisposeAsync();

    private static AntigravityStartOptions Options { get; } = new() { WorkingDirectory = Folder };

    private Task<JsonObject> SentAsync(string method, Func<JsonObject, bool>? match = null) =>
        _transport.WaitForSentAsync(s => s.GetString("method") == method && (match is null || match(s["params"]!.AsObject())));

    private Task<JsonObject> AnswerToAsync(string id) => _transport.WaitForSentAsync(s => s.GetString("id") == id && s["result"] is not null);

    private void Update(JsonObject update, string session = SessionId) => _transport.EmitJson(new JsonObject
    {
        ["jsonrpc"] = "2.0", ["method"] = "session/update", ["params"] = new JsonObject { ["sessionId"] = session, ["update"] = update },
    });

    private void Request(string id, string method, JsonObject parameters)
    {
        parameters["sessionId"] = SessionId;
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
    }

    private void Ask(string id, JsonObject toolCall) => Request(id, "session/request_permission", new JsonObject
    {
        ["toolCall"] = toolCall,
        ["options"] = new JsonArray(
            new JsonObject { ["optionId"] = "allow", ["name"] = "Allow", ["kind"] = "allow_once" },
            new JsonObject { ["optionId"] = "deny", ["name"] = "Deny", ["kind"] = "reject_once" }),
    });

    private void End(JsonObject prompt, string stopReason = "end_turn", JsonObject? usage = null)
    {
        var result = new JsonObject { ["stopReason"] = stopReason };
        if (usage is not null)
        {
            result["usage"] = usage;
        }
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = prompt["id"]!.DeepClone(), ["result"] = result });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_call_to_Deventrys_own_tool_goes_ahead_and_anyone_elses_of_the_name_asks(bool hasServer)
    {
        await _session.StartAsync(Options with { ToolServer = hasServer ? "/opt/deventry/Deventry" : null }, Token);
        await SendAsync("hand it out");
        var call = DemoAntigravity.Call("call-1", AntigravityTools.SendMessage, "other", "Run " + AntigravityTools.SendMessage, new JsonObject { ["to"] = "Art", ["message"] = "Hi" });
        Update(call);

        Ask("ask-1", call.DeepClone().AsObject());

        var events = _session.Events;
        PermissionRequest? card = null;
        if (!hasServer)
        {
            await foreach (var e in events.ReadAllAsync(Token))
            {
                if (e is PermissionRequested asked)
                {
                    card = asked.Request;
                    break;
                }
            }
            card!.Deny("No.");
        }
        Assert.Equal(hasServer ? "allow" : "deny", (await AnswerToAsync("ask-1"))["result"]!["outcome"]!["optionId"]!.GetValue<string>());
        // Shown as Claude Code's own tool for it is.
        Assert.True(card is null || card.ToolName == "SendMessage");
    }

    private async Task<JsonObject> SendAsync(string text)
    {
        await _session.SendUserMessageAsync(text, [], null, new MessageStamp($"id-{text}", true), Token);
        return await SentAsync("session/prompt", p => p["prompt"]![0]!["text"]!.GetValue<string>() == text);
    }

    private static JsonObject Write(string id, string path, string content, JsonObject? artifact = null)
    {
        var args = new JsonObject { ["Path"] = path, ["Content"] = content };
        if (artifact is not null)
        {
            args["ArtifactMetadata"] = artifact;
        }
        return DemoAntigravity.Call(id, AntigravityToolCalls.WriteTool, "edit", "File " + path, args);
    }

    private static JsonObject Written(JsonObject call, string path, string? before, string after)
    {
        var update = DemoAntigravity.Finished(call, "tool_call_update");
        var diff = new JsonObject { ["type"] = "diff", ["path"] = path, ["newText"] = after };
        if (before is not null)
        {
            diff["oldText"] = before;
        }
        update["content"] = new JsonArray(diff);
        return update;
    }

    // ---- Starting --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_new_session_has_its_models_with_their_levels_and_is_set_to_what_the_tab_chose()
    {
        await _session.StartAsync(Options with { Model = "gemini-3.8-flash", Effort = "low", Mode = AntigravityModes.Plan }, Token);

        Assert.Equal((SessionId, "1.6.7", SessionState.Idle), (_session.SessionId, _session.Version, _session.State));
        Assert.Equal(("gemini-3.8-flash", "low", AntigravityModes.Plan), (_session.Model, _session.Effort, _session.PermissionMode));
        var models = _session.Initialization!.Models;
        Assert.Equal(["Gemini 4 Neon", "Gemini 4 Carbon", "Gemini 3.8 Flash"], models.Select(m => m.DisplayName));
        Assert.Equal(["low", "medium", "high", "xhigh"], models[0].SupportedEffortLevels);
        Assert.Equal("gemini-4-neon", Assert.Single(models, m => m.IsDefault).Value);
        Assert.Equal([("model", "gemini-3.8-flash"), ("thought_level", "low")], _transport.Sent.Where(s => s.GetString("method") == "session/set_config_option")
            .Select(s => (s["params"]!["configId"]!.GetValue<string>(), s["params"]!["value"]!.GetValue<string>())));
    }

    [Fact]
    public async Task A_loaded_session_is_set_again_to_what_it_lost_and_hands_back_its_conversation()
    {
        _transport.AutoRespondRpc["session/load"] = _ =>
        {
            // A prompt comes whole, without an id, and a finished call as one that has ended.
            Update(DemoAntigravity.Message("user_message_chunk", null, "Fix the build\n"));
            Update(DemoAntigravity.Finished(DemoAntigravity.Call("call-1", "read_file", "read", "File a.cs", new JsonObject { ["Path"] = Folder + @"\a.cs" }), "tool_call", "class A;"));
            Update(DemoAntigravity.Message("agent_message_chunk", 2, "Done."));
            return DemoAntigravity.Started("gemini-4-neon", "high", AntigravityModes.Ask);
        };

        await _session.StartAsync(Options with { Resume = SessionId, Model = "gemini-4-carbon", Effort = "medium", Mode = AntigravityModes.AcceptEdits }, Token);

        Assert.Equal((SessionId, "gemini-4-carbon", "medium", AntigravityModes.AcceptEdits), (_session.SessionId, _session.Model, _session.Effort, _session.PermissionMode));
        var turns = (await _session.ReadTurnsAsync(Token)).Select(t => t.Event).ToList();
        Assert.Equal("Fix the build", Assert.IsType<PromptReplayed>(turns[0]).Message.PromptText);
        Assert.Equal(ToolKind.Read, Assert.IsType<ToolUseBlock>(Assert.Single(Assert.IsType<AssistantMessageReceived>(turns[1]).Message.Content)).Call.Kind);
        Assert.IsType<ToolResultsReceived>(turns[2]);
        var reply = Assert.IsType<AssistantMessageReceived>(turns[3]).Message;
        // A point a copy can go on from.
        Assert.Equal("step-2", reply.Uuid);
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method") == "session/fork");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("step-4")]
    public async Task A_copy_is_forked_at_its_point_and_then_loaded(string? point)
    {
        const string Copy = "9a1e2d3c-4b5a-4678-9abc-def012345678";
        _transport.AutoRespondRpc["session/fork"] = _ => new JsonObject { ["sessionId"] = Copy };

        await _session.StartAsync(Options with { Resume = SessionId, Fork = true, ForkAt = point }, Token);

        Assert.Equal(Copy, _session.SessionId);
        var fork = (await SentAsync("session/fork"))["params"]!.AsObject();
        Assert.Equal((SessionId, Folder), (fork.GetString("sessionId"), fork.GetString("cwd")));
        Assert.Equal(point, fork.GetObject("_meta")?["jetbrains"]!["air"]!["fork"]!["messageId"]!.GetValue<string>());
        Assert.Equal(Copy, (await SentAsync("session/load"))["params"]!["sessionId"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("step-0", true)]
    [InlineData("step-12", true)]
    [InlineData("step--1", false)]
    [InlineData("step-", false)]
    [InlineData("msg_01", false)]
    [InlineData(null, false)]
    public void A_point_is_a_step(string? point, bool isOne) => Assert.Equal(isOne, AntigravitySession.IsPoint(point));

    [Fact]
    public async Task A_point_after_subagents_says_why_it_cant_be_gone_back_to()
    {
        var starting = _session.StartAsync(Options with { Resume = SessionId, Fork = true, ForkAt = "step-9" }, Token);
        var fork = await SentAsync("session/fork");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = fork["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "forking is not supported for conversations that have invoked subagents" },
        });

        Assert.Contains("used subagents", (await Assert.ThrowsAsync<NotSupportedException>(() => starting)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-32000, typeof(AntigravitySignInRequiredException))]
    [InlineData(-32002, typeof(AgentSessionMissingException))]
    public async Task A_session_that_cant_start_says_whether_its_the_sign_in_or_gone(int code, Type expected)
    {
        _transport.AutoRespondRpc.Remove("session/load");
        var starting = _session.StartAsync(Options with { Resume = SessionId }, Token);
        var load = await SentAsync("session/load");
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = load["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = "No" } });

        Assert.IsType(expected, await Record.ExceptionAsync(() => starting));
    }

    // ---- Turns -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_turns_tokens_count_its_thinking_as_output()
    {
        await _session.StartAsync(Options, Token);
        var prompt = await SendAsync("hello");
        Update(DemoAntigravity.Message("agent_message_chunk", 2, "\npong"));
        End(prompt, usage: new JsonObject { ["inputTokens"] = 600, ["outputTokens"] = 20, ["cachedReadTokens"] = 400, ["cachedWriteTokens"] = 0, ["thoughtTokens"] = 30, ["totalTokens"] = 1050 });

        var (done, seen) = await _session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(new UsageCounts(600, 50, 0, 400, 0), done.Usage.Models["gemini-4-neon"]);
        var reply = Assert.Single(seen.OfType<AssistantMessageReceived>()).Message;
        Assert.Equal(("step-2", "pong"), (reply.Uuid, done.Result.Result));
    }

    [Theory]
    [InlineData("\n⚠ agent executor error: The model is overloaded.\n", "The model is overloaded.")]
    [InlineData("⚠ agent executor error:", "Google Antigravity couldn't finish the turn.")]
    public async Task A_failed_turn_which_it_ends_as_if_it_went_well_is_a_failure(string said, string reason)
    {
        await _session.StartAsync(Options, Token);
        var prompt = await SendAsync("hello");
        Update(DemoAntigravity.Message("agent_message_chunk", 2, said));
        End(prompt);

        var (done, seen) = await _session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(TurnOutcome.Failed, done.Result.Outcome);
        Assert.Equal(reason, done.Result.Result);
        Assert.Empty(seen.OfType<TextDelta>());
    }

    [Fact]
    public async Task A_reply_that_quotes_the_error_is_a_reply()
    {
        await _session.StartAsync(Options, Token);
        var prompt = await SendAsync("hello");
        Update(DemoAntigravity.Message("agent_message_chunk", 2, "The log says agent executor error: overloaded."));
        End(prompt);

        Assert.Equal(TurnOutcome.Completed, (await _session.ReadUntilAsync<TurnCompleted>()).Match.Result.Outcome);
    }

    [Fact]
    public async Task A_message_during_a_turn_steers_it_and_the_turn_ends_once()
    {
        await _session.StartAsync(Options, Token);
        var first = await SendAsync("first");

        var second = await SendAsync("second");
        // The first prompt ends as the second goes in, and says nothing of its tokens.
        End(first);
        Update(DemoAntigravity.Message("agent_message_chunk", 4, "both"));
        End(second, usage: new JsonObject { ["inputTokens"] = 10, ["outputTokens"] = 2 });

        var (done, seen) = await _session.ReadUntilAsync<TurnCompleted>();
        Assert.Equal("both", done.Result.Result);
        Assert.Equal(["id-first", "id-second"], seen.OfType<PromptReplayed>().Select(p => p.Message.Uuid));
        Assert.Single(seen.OfType<TurnStarted>());
    }

    [Fact]
    public async Task A_message_sent_while_a_permission_waits_goes_once_its_answered()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("first");
        Ask("7", DemoAntigravity.Call("call-3", AntigravityToolCalls.CommandTool, "execute", "git push", new JsonObject { ["CommandLine"] = "git push", ["toolSummary"] = "Push the branch" }));
        var (asked, _) = await _session.ReadUntilAsync<PermissionRequested>();

        await _session.SendUserMessageAsync("second", [], null, new MessageStamp("id-second", true), Token);
        Assert.Single(_transport.Sent, s => s.GetString("method") == "session/prompt");
        Assert.Equal(("git push", "Push the branch"), (asked.Request.Call.Command, asked.Request.Call.Description));
        // A command always asks: there's no mode to offer.
        Assert.Null(asked.Request.SuggestedMode);
        asked.Request.Allow();

        await SentAsync("session/prompt", p => p["prompt"]![0]!["text"]!.GetValue<string>() == "second");
        Assert.Equal("allow", (await AnswerToAsync("7"))["result"]!["outcome"]!["optionId"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_message_it_refused_for_now_goes_again_once_it_has_got_further_and_is_told_once()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("first");
        var second = await SendAsync("second");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = second["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "Internal error: agent is waiting for a permission or question" },
        });
        Ask("7", Write("call-3", Folder + @"\a.cs", "class A;"));
        var (asked, before) = await _session.ReadUntilAsync<PermissionRequested>();

        asked.Request.Deny("No");

        var again = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt" && s["id"]!.ToJsonString() != second["id"]!.ToJsonString()
            && s["params"]!["prompt"]![0]!["text"]!.GetValue<string>() == "second");
        Assert.Equal("deny", (await AnswerToAsync("7"))["result"]!["outcome"]!["optionId"]!.GetValue<string>());
        End(again);
        Assert.Single(before.OfType<PromptReplayed>(), p => p.Message.Uuid == "id-second");
    }

    [Fact]
    public async Task A_refusal_that_crosses_the_users_answer_sends_the_message_again_at_once()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("first");
        var second = await SendAsync("second");
        Ask("7", Write("call-3", Folder + @"\a.cs", "class A;"));
        (await _session.ReadUntilAsync<PermissionRequested>()).Match.Request.Allow();
        // The command it allowed finished too: nothing more would say that it got further.
        await AnswerToAsync("7");
        var call = Write("call-3", Folder + @"\a.cs", "class A;");
        Update(call);
        Update(Written(call, Folder + @"\a.cs", null, "class A;"));
        await _session.ReadUntilAsync<ToolResultsReceived>();

        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = second["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "Internal error: agent is waiting for a permission or question" },
        });

        await _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt" && s["id"]!.ToJsonString() != second["id"]!.ToJsonString()
            && s["params"]!["prompt"]![0]!["text"]!.GetValue<string>() == "second");
    }

    // ---- Edits -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_edits_card_can_allow_them_all_which_switches_before_its_answered()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("go");
        Ask("7", Write("call-3", Folder + @"\a.cs", "class A;"));
        var (asked, _) = await _session.ReadUntilAsync<PermissionRequested>();
        Assert.Equal((ToolKind.Write, Folder + @"\a.cs", "acceptEdits"), (asked.Request.Call.Kind, asked.Request.Call.Path, asked.Request.SuggestedMode));

        asked.Request.AllowAndSetMode("acceptEdits");

        await AnswerToAsync("7");
        var sent = _transport.Sent.ToList();
        Assert.True(sent.FindIndex(s => s.GetString("method") == "session/set_mode") < sent.FindIndex(s => s.GetString("id") == "7"));
        Assert.Equal(AntigravityModes.AcceptEdits, _session.PermissionMode);
        await _session.ReadUntilAsync<SystemNotice>();
        // Its own word of it says nothing new, and an edit it still asks about has no mode to offer.
        Update(new JsonObject { ["sessionUpdate"] = "current_mode_update", ["currentModeId"] = AntigravityModes.AcceptEdits });
        Ask("8", Write("call-4", @"C:\Elsewhere\b.cs", "class B;"));
        var (next, between) = await _session.ReadUntilAsync<PermissionRequested>();
        Assert.Null(next.Request.SuggestedMode);
        Assert.Empty(between.OfType<SystemNotice>());
    }

    [Fact]
    public async Task A_finished_change_has_the_file_as_it_left_it()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("go");
        var path = Folder + @"\a.cs";
        var call = DemoAntigravity.Call("call-3", AntigravityToolCalls.EditTool, "edit", "File a.cs", new JsonObject { ["Path"] = "C:/Demo/starfall/a.cs", ["Target"] = "one", ["Replacement"] = "two" });
        Update(call);
        Update(Written(call, "/C:/Demo/starfall/a.cs", "one\nthree\n", "two\nthree\n"));

        var (result, seen) = await _session.ReadUntilAsync<ToolResultsReceived>();

        var use = Assert.IsType<ToolUseBlock>(Assert.Single(Assert.Single(seen.OfType<AssistantMessageReceived>()).Message.Content));
        Assert.Equal((ToolKind.Edit, path, "one", "two"), (use.Call.Kind, use.Call.Path, use.Call.OldText, use.Call.NewText));
        Assert.Equal(("two\nthree\n", true), FileAfter.Of(use.Call, use.Input, result.Message.ToolUseResult as JsonObject, null, baseKnown: false));
    }

    // ---- Questions and plans ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Its_questions_are_a_question_card_whose_answers_go_back_in_its_form()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("ask me");
        Request("9", "elicitation/create", AntigravityQuestionsTests.Form());
        var (asked, _) = await _session.ReadUntilAsync<PermissionRequested>();
        Assert.Equal((AgentCards.QuestionTool, ToolKind.Question, "call-5"), (asked.Request.ToolName, asked.Request.Call.Kind, asked.Request.ToolUseId));

        var answered = asked.Request.Input.DeepClone().AsObject();
        answered["answers"] = new JsonObject { ["Which engine?"] = "Unreal" };
        asked.Request.Allow(answered);

        var result = (await AnswerToAsync("9"))["result"]!.AsObject();
        Assert.Equal("""{"action":"accept","content":{"q1":"1"}}""", result.ToJsonString());
    }

    [Fact]
    public async Task A_question_sent_back_is_declined_and_one_stopped_is_cancelled()
    {
        await _session.StartAsync(Options, Token);
        await SendAsync("ask me");
        Request("9", "elicitation/create", AntigravityQuestionsTests.Form());
        (await _session.ReadUntilAsync<PermissionRequested>()).Match.Request.Deny("No");
        Request("10", "elicitation/create", AntigravityQuestionsTests.Form());
        await _session.ReadUntilAsync<PermissionRequested>();
        await _session.InterruptAsync(Token);

        Assert.Equal("decline", (await AnswerToAsync("9"))["result"]!["action"]!.GetValue<string>());
        Assert.Equal("cancel", (await AnswerToAsync("10"))["result"]!["action"]!.GetValue<string>());
    }

    private async Task<PermissionRequest> PlanAsync(string text = "1. Add the hook")
    {
        await _session.StartAsync(Options with { Mode = AntigravityModes.Plan }, Token);
        var prompt = await SendAsync("plan it");
        var plan = @"C:\Users\me\.gemini\antigravity-cli\brain\x\plan.md";
        var draft = Write("call-3", plan, "A draft", new JsonObject { ["RequestFeedback"] = true });
        Update(draft);
        Update(Written(draft, plan, null, "A draft"));
        var call = Write("call-4", plan, text, new JsonObject { ["RequestFeedback"] = true });
        Update(call);
        Update(Written(call, plan, "A draft", text));
        End(prompt);
        // The last it wrote, as its turn ends.
        var (asked, seen) = await _session.ReadUntilAsync<PermissionRequested>();
        Assert.Empty(seen.OfType<PermissionRequested>().SkipLast(1));
        Assert.All(seen.OfType<AssistantMessageReceived>().SelectMany(m => m.Message.Content).OfType<ToolUseBlock>(), u => Assert.True(u.Call.IsAgentsOwnFile));
        return asked.Request;
    }

    [Theory]
    [InlineData("acceptEdits", AntigravityModes.AcceptEdits)]
    [InlineData("default", AntigravityModes.Ask)]
    public async Task A_plan_is_a_plan_card_and_approving_it_carries_it_out_in_the_mode_chosen(string chosen, string mode)
    {
        var plan = await PlanAsync();
        Assert.Equal((AgentCards.PlanTool, "1. Add the hook"), (plan.ToolName, plan.Input["plan"]!.GetValue<string>()));

        plan.AllowAndSetMode(chosen);

        await SentAsync("session/prompt", p => p["prompt"]![0]!["text"]!.GetValue<string>() == AgentCards.ImplementPlan);
        Assert.Equal(mode, _session.PermissionMode);
    }

    [Fact]
    public async Task A_plan_sent_back_sends_the_feedback_and_stays_in_plan()
    {
        var plan = await PlanAsync();

        plan.Deny("The user sent the plan back and said: Use a timer");

        await SentAsync("session/prompt", p => p["prompt"]![0]!["text"]!.GetValue<string>() == "Use a timer");
        Assert.Equal(AntigravityModes.Plan, _session.PermissionMode);
    }

    [Fact]
    public async Task A_new_message_takes_back_a_plan_still_waiting()
    {
        var plan = await PlanAsync();

        await SendAsync("never mind");

        Assert.Equal(plan.RequestId, (await _session.ReadUntilAsync<PermissionCancelled>()).Match.RequestId);
        Assert.True(plan.IsCancelled);
    }

    // ---- Subagents -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_subagents_calls_go_in_its_group_which_lasts_until_the_turn_ends()
    {
        const string Agent = "0c6b1a52-7a4e-4e0e-8d4f-111122223333";
        await _session.StartAsync(Options, Token);
        var prompt = await SendAsync("go");
        var start = DemoAntigravity.Call("call-3", AntigravityToolCalls.SubagentTool, "other", "Run invoke_subagent",
            new JsonObject { ["TypeName"] = "self", ["Role"] = "Reader", ["Prompt"] = "Read it" });
        Update(start);
        Update(DemoAntigravity.Finished(start, "tool_call_update", "Started."));
        var read = DemoAntigravity.Call($"{Agent}:call-1", "read_file", "read", "File a.cs", new JsonObject { ["Path"] = Folder + @"\a.cs" });
        Update(read);
        Update(DemoAntigravity.Finished(read, "tool_call_update", "class A;"));
        Update(DemoAntigravity.Message("agent_message_chunk", 6, "It read it."));
        End(prompt);

        var (_, seen) = await _session.ReadUntilAsync<TurnCompleted>();

        var calls = seen.OfType<AssistantMessageReceived>().Select(m => m.Message).Where(m => m.Content is [ToolUseBlock]).ToList();
        Assert.Equal([null, "call-3"], calls.Select(c => c.ParentToolUseId));
        Assert.Equal("Reader", Assert.IsType<ToolUseBlock>(calls[0].Content[0]).Call.Description);
        // Its call's result says only that it started, so it's told as the turn ends.
        Assert.Equal([$"{Agent}:call-1", "call-3"], seen.OfType<ToolResultsReceived>().Select(r => Assert.IsType<ToolResultBlock>(Assert.Single(r.Message.Content)).ToolUseId));
    }

    [Fact]
    public async Task A_turn_that_made_a_call_and_said_nothing_is_still_a_point_to_go_back_to()
    {
        await _session.StartAsync(Options, Token);
        var prompt = await SendAsync("first");
        Update(DemoAntigravity.Message("agent_message_chunk", 2, "Done."));
        End(prompt);
        await _session.ReadUntilAsync<TurnCompleted>();
        await SendAsync("second");
        var call = DemoAntigravity.Call("call-4", AntigravityToolCalls.CommandTool, "execute", "git push", new JsonObject { ["CommandLine"] = "git push" });
        Update(call);
        var denied = DemoAntigravity.Finished(call, "tool_call_update", "The user denied it.");
        denied["status"] = "failed";
        Update(denied);

        var (result, _) = await _session.ReadUntilAsync<ToolResultsReceived>();

        // Any step of a turn stands for it: the one after the last reply is in this one.
        Assert.Equal("step-3", result.Message.Uuid);
    }
}
