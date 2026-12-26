using System.Text.Json.Nodes;
using Deventry.Agents.Codex;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Codex;

/// <summary>
/// A Codex tab's session over <c>codex app-server</c> (DESIGN.md §18, "Codex, a second agent"): the test plays Codex's
/// side of the JSON-RPC, with the shapes the spike recorded against Codex 0.169.0.
/// </summary>
public sealed class CodexSessionTests
{
    private const string Thread = "01a1eb89-43e5-71e3-8bc3-b1e0d1c53852";
    private const string Turn = "01a1eb89-447c-72e1-8cb0-782d932971f2";

    private readonly FakeTransport _transport = new();
    private readonly FakeTimeProvider _time = new();

    public CodexSessionTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["userAgent"] = "deventry/0.169.0 (Windows 10.0.26300; x86_64)", ["platformOs"] = "windows" };
        _transport.AutoRespondRpc["model/list"] = _ => new JsonObject
        {
            ["data"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "gpt-6.1-sol",
                    ["model"] = "gpt-6.1-sol",
                    ["displayName"] = "GPT-6.1-Sol",
                    ["description"] = "Latest workhorse model",
                    ["hidden"] = false,
                    ["isDefault"] = true,
                    ["defaultReasoningEffort"] = "high",
                    ["supportedReasoningEfforts"] = new JsonArray(new JsonObject { ["reasoningEffort"] = "low" }, new JsonObject { ["reasoningEffort"] = "high" }),
                },
                new JsonObject { ["id"] = "hidden-one", ["displayName"] = "Hidden", ["hidden"] = true }),
        };
        _transport.AutoRespondRpc["account/read"] = _ => new JsonObject { ["account"] = new JsonObject { ["type"] = "chatgpt", ["email"] = "dev@example.com", ["planType"] = "pro" } };
        _transport.AutoRespondRpc["thread/start"] = _ => new JsonObject
        {
            ["thread"] = new JsonObject { ["id"] = Thread, ["path"] = $"C:\\codex\\sessions\\rollout-{Thread}.jsonl" },
            ["model"] = "gpt-6.1-sol",
            ["reasoningEffort"] = "low",
        };
        _transport.AutoRespondRpc["thread/read"] = p => new JsonObject { ["thread"] = new JsonObject { ["id"] = p.GetString("threadId") } };
        _transport.AutoRespondRpc["turn/start"] = _ => new JsonObject { ["turn"] = new JsonObject { ["id"] = Turn, ["status"] = "inProgress" } };
        _transport.AutoRespondRpc["thread/settings/update"] = _ => [];
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<CodexSession> StartedAsync(string mode = CodexModes.Auto)
    {
        var session = new CodexSession(_transport, _time);
        await session.StartAsync(new CodexStartOptions { WorkingDirectory = @"C:\Demo\starfall", Mode = mode, ClientVersion = "1.2.0" }, Token);
        return session;
    }

    private void Notify(string method, JsonObject parameters) => _transport.EmitJson(new JsonObject { ["method"] = method, ["params"] = parameters });

    private void TurnStarted() => Notify("turn/started", new JsonObject { ["threadId"] = Thread, ["turn"] = new JsonObject { ["id"] = Turn, ["status"] = "inProgress" } });

    private void TurnCompleted(string status = "completed", string? error = null) => Notify("turn/completed", new JsonObject
    {
        ["threadId"] = Thread,
        ["turn"] = new JsonObject { ["id"] = Turn, ["status"] = status, ["error"] = error is null ? null : new JsonObject { ["message"] = error }, ["durationMs"] = 406 },
    });

    private void Item(string method, JsonObject item, string thread = Thread) => Notify(method, new JsonObject { ["threadId"] = thread, ["turnId"] = Turn, ["item"] = item });

    [Fact]
    public async Task Starting_says_who_Deventry_is_and_starts_a_thread_as_the_mode_says()
    {
        await using var session = await StartedAsync();

        var initialize = _transport.Sent.First(s => s.GetString("method") == "initialize");
        Assert.Equal("deventry", initialize["params"]!["clientInfo"]!["name"]!.GetValue<string>());
        Assert.True(initialize["params"]!["capabilities"]!["experimentalApi"]!.GetValue<bool>());
        Assert.Contains(_transport.Sent, s => s.GetString("method") == "initialized" && s["id"] is null);
        var start = _transport.Sent.First(s => s.GetString("method") == "thread/start")["params"]!.AsObject();
        Assert.Equal(@"C:\Demo\starfall", start.GetString("cwd"));
        Assert.Equal("on-request", start.GetString("approvalPolicy"));
        Assert.Equal("workspace-write", start.GetString("sandbox"));

        Assert.Equal(Thread, session.SessionId);
        Assert.Equal("gpt-6.1-sol", session.Model);
        Assert.Equal("0.169.0", session.Version);
        Assert.Equal(SessionState.Idle, session.State);
        var model = Assert.Single(session.Initialization!.Models);
        Assert.Equal(["low", "high"], model.SupportedEffortLevels);
        Assert.True(model.IsDefault);
        Assert.Equal("high", model.DefaultEffort);
        Assert.Equal("dev@example.com", session.Initialization.Account.Email);
        Assert.Equal("Codex", session.Agent.Name);
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method")?.StartsWith("skills/", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("thread/start")]
    [InlineData("thread/resume")]
    [InlineData("thread/fork")]
    public async Task A_tabs_extra_skills_are_process_roots_before_opening_the_thread(string method)
    {
        using var files = new TempFolder();
        var folder = files.CreateFolder("skills with spaces");
        var project = Path.GetFullPath("project");
        _transport.AutoRespondRpc["skills/extraRoots/set"] = _ => [];
        _transport.AutoRespondRpc[method] = _ => new JsonObject { ["thread"] = new JsonObject { ["id"] = Thread } };
        var starter = new CodexSessionStarter(new SessionFactory(_transport, _time), new Dictionary<string, string?>());

        await using var session = await starter.StartAsync(new AgentLaunch
        {
            WorkingDirectory = project,
            Resume = method == "thread/start" ? null : Thread,
            Fork = method == "thread/fork",
            Skills = new() { Folders = [folder, Path.Combine(folder, "."), files.Combine("missing")] },
        }, Token);

        var sent = _transport.Sent;
        var requests = sent.Select(s => s.GetString("method")).ToList();
        Assert.True(requests.IndexOf("initialized") < requests.IndexOf("skills/extraRoots/set"));
        Assert.True(requests.IndexOf("skills/extraRoots/set") < requests.IndexOf(method));
        var roots = Assert.Single(sent, s => s.GetString("method") == "skills/extraRoots/set");
        Assert.Equal([folder], roots.GetObject("params")!.GetStringList("extraRoots"));
        Assert.DoesNotContain(sent, s => s.GetString("method") is "skills/config/write" or "skills/list" or "turn/start");
    }

    private sealed class SessionFactory(FakeTransport transport, TimeProvider time) : ICodexSessionFactory
    {
        public async Task<CodexSession> StartAsync(CodexLaunchOptions options, CancellationToken cancellationToken = default)
        {
            var session = new CodexSession(transport, time);
            await session.StartAsync(options.Start, cancellationToken);
            return session;
        }
    }

    [Fact]
    public async Task Skills_follow_the_reported_thread_folder_preserve_collisions_and_report_root_errors()
    {
        _transport.AutoRespondRpc["thread/start"] = _ => new JsonObject { ["cwd"] = "actual", ["thread"] = new JsonObject { ["id"] = Thread } };
        _transport.AutoRespondRpc["skills/list"] = _ => JsonNode.Parse("""
            {"data":[{"cwd":"actual","skills":[
              {"name":"review","description":"Review this project","scope":"repo","path":"a","enabled":false},
              {"name":"review","interface":{"shortDescription":"Review files"},"scope":"user","path":"b","pluginId":"tools@work","enabled":true},
              {"name":"other","scope":"future"},42],"errors":[{"path":"bad","message":"Invalid header"}]}]}
            """)!.AsObject();
        await using var session = await StartedAsync();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SkillsChanged += () => changed.TrySetResult();
        Notify("skills/changed", []);
        await changed.Task.WaitAsync(Waiting.Timeout, Token);
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method") == "skills/list");

        var result = await session.ReadSkillsAsync(Token);
        var list = Assert.Single(_transport.Sent, s => s.GetString("method") == "skills/list").GetObject("params")!;
        Assert.Equal(["actual"], list.GetStringList("cwds"));
        Assert.False(list.GetBool("forceReload"));
        Assert.Equal(["review", "review", "other"], result.Skills.Select(s => s.Name));
        Assert.True(result.Skills[0].Project);
        Assert.False(result.Skills[0].Enabled);
        Assert.Equal(("Review files", "tools@work", "b"), (result.Skills[1].Description, result.Skills[1].Plugin, result.Skills[1].Path));
        Assert.Null(result.Skills[2].Enabled);
        Assert.Contains("bad: Invalid header", result.Notice);
    }

    [Fact]
    public async Task Only_an_idle_reload_replaces_or_clears_the_roots_and_forces_a_rescan()
    {
        _transport.AutoRespondRpc["skills/extraRoots/set"] = _ => [];
        _transport.AutoRespondRpc["skills/list"] = SkillList;
        await using var session = await StartedAsync();
        using var files = new TempFolder();
        var root = files.CreateFolder("attached");
        await session.ReloadSkillsAsync(new() { Folders = [root] }, Token);
        await session.ReloadSkillsAsync(new(), Token);
        TurnStarted();
        await session.ReadUntilAsync<TurnStarted>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReloadSkillsAsync(new(), Token));

        var sent = _transport.Sent;
        var sets = sent.Where(s => s.GetString("method") == "skills/extraRoots/set").ToArray();
        Assert.Equal(2, sets.Length);
        Assert.Equal([root], sets[0].GetObject("params")!.GetStringList("extraRoots"));
        Assert.Empty(sets[1].GetObject("params")!.GetArray("extraRoots")!);
        Assert.Equal([true, true], sent.Where(s => s.GetString("method") == "skills/list").Select(s => s.GetObject("params")!.GetBool("forceReload")));
        Assert.DoesNotContain(sent, s => s.GetString("method") is "turn/start" or "skills/config/write");
    }

    [Fact]
    public async Task A_missing_or_replaced_root_is_not_passed_to_codex()
    {
        using var files = new TempFolder();
        using var link = FolderLinks.Create(files.Combine("linked"), files.CreateFolder("other"));
        var folders = new[] { files.Combine("linked"), files.Combine("missing") };
        _transport.AutoRespondRpc["skills/list"] = SkillList;
        _transport.AutoRespondRpc["skills/extraRoots/set"] = _ => [];
        await using var session = new CodexSession(_transport, _time);
        await session.StartAsync(new CodexStartOptions { WorkingDirectory = files.Path, SkillFolders = folders }, Token);
        Assert.Contains("Skipped", (await session.ReadSkillsAsync(Token)).Notice);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReloadSkillsAsync(new() { Folders = folders }, Token));
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method") == "skills/extraRoots/set");
    }

    [Fact]
    public async Task A_server_without_extra_roots_can_still_start_and_show_its_native_skills_with_a_warning()
    {
        using var files = new TempFolder();
        _transport.AutoRespondRpc["skills/list"] = SkillList;
        await using var session = new CodexSession(_transport, _time);
        var starting = session.StartAsync(new CodexStartOptions { WorkingDirectory = "project", SkillFolders = [files.CreateFolder("skills")] }, Token);
        var set = await _transport.WaitForSentAsync(s => s.GetString("method") == "skills/extraRoots/set");
        _transport.EmitJson(new JsonObject { ["id"] = set["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Unknown method" } });
        await starting;

        Assert.False(session.CanReloadSkills);
        Assert.Equal(SessionState.Idle, session.State);
        Assert.Contains("extra skill folders", (await session.ReadSkillsAsync(Token)).Notice);
    }

    private static JsonObject SkillList(JsonObject request) => new()
    {
        ["data"] = new JsonArray(new JsonObject { ["cwd"] = request.GetStringList("cwds").Single(), ["skills"] = new JsonArray() }),
    };

    [Fact]
    public async Task Resuming_resumes_the_thread_by_its_id()
    {
        _transport.AutoRespondRpc["thread/resume"] = p => new JsonObject { ["thread"] = new JsonObject { ["id"] = p.GetString("threadId") }, ["model"] = "gpt-6.1-sol" };
        await using var session = new CodexSession(_transport, _time);

        await session.StartAsync(new CodexStartOptions { WorkingDirectory = "/repo", Resume = Thread, Mode = CodexModes.FullAccess }, Token);

        var resume = _transport.Sent.First(s => s.GetString("method") == "thread/resume")["params"]!.AsObject();
        Assert.Equal(Thread, resume.GetString("threadId"));
        Assert.Equal("never", resume.GetString("approvalPolicy"));
        Assert.Equal("danger-full-access", resume.GetString("sandbox"));
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method") == "thread/start");
        Assert.Equal(Thread, session.SessionId);
    }

    [Fact]
    public async Task A_thread_codex_doesnt_have_is_missing()
    {
        _transport.AutoRespondRpc.Remove("thread/read");
        await using var session = new CodexSession(_transport, _time);
        var starting = session.StartAsync(new CodexStartOptions { WorkingDirectory = "/repo", Resume = Thread }, Token);
        var read = await _transport.WaitForSentAsync(s => s.GetString("method") == "thread/read");
        _transport.EmitJson(new JsonObject { ["id"] = read["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32600, ["message"] = $"no rollout found for thread id {Thread}" } });

        var missing = await Assert.ThrowsAsync<CodexThreadMissingException>(() => starting);
        Assert.Equal(Thread, missing.ThreadId);
        Assert.DoesNotContain(_transport.Sent, s => s.GetString("method") == "thread/resume");
    }

    [Fact]
    public async Task A_thread_codex_wont_resume_fails_with_codexs_error()
    {
        await using var session = new CodexSession(_transport, _time);
        var starting = session.StartAsync(new CodexStartOptions { WorkingDirectory = "/repo", Resume = Thread }, Token);
        var resume = await _transport.WaitForSentAsync(s => s.GetString("method") == "thread/resume");
        _transport.EmitJson(new JsonObject { ["id"] = resume["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32600, ["message"] = "model provider mismatch", ["data"] = new JsonObject { ["type"] = "modelProviderMismatch" } } });

        await Assert.ThrowsAsync<CodexRequestException>(() => starting);
    }

    [Fact]
    public async Task The_earlier_turns_read_back_as_they_happened()
    {
        var page = 0;
        _transport.AutoRespondRpc["thread/turns/list"] = p => ++page == 1
            ? new JsonObject
            {
                ["data"] = new JsonArray(new JsonObject
                {
                    ["id"] = Turn,
                    ["items"] = new JsonArray(
                        new JsonObject { ["type"] = "userMessage", ["id"] = "u1", ["clientId"] = "sent-1", ["startedAtMs"] = 1_790_000_000_000, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Read the README" }) },
                        new JsonObject { ["type"] = "reasoning", ["id"] = "r1", ["summary"] = new JsonArray("Looking at it.") },
                        new JsonObject
                        {
                            ["type"] = "commandExecution",
                            ["id"] = "exec-1",
                            ["command"] = "cat README.md",
                            ["commandActions"] = new JsonArray(new JsonObject { ["type"] = "read", ["command"] = "cat README.md", ["name"] = "README.md", ["path"] = "/repo/README.md" }),
                            ["status"] = "completed",
                            ["aggregatedOutput"] = "# Starfall\n",
                            ["exitCode"] = 0,
                        }),
                }),
                ["nextCursor"] = "page-2",
            }
            : new JsonObject
            {
                ["data"] = new JsonArray(new JsonObject
                {
                    ["id"] = "turn-2",
                    ["items"] = new JsonArray(
                        new JsonObject { ["type"] = "agentMessage", ["id"] = "m1", ["text"] = "It's about Starfall." },
                        new JsonObject { ["type"] = "contextCompaction", ["id"] = "c1" }),
                }),
                ["nextCursor"] = null,
            };
        await using var session = await StartedAsync();

        var turns = await session.ReadTurnsAsync(Token);

        var lists = _transport.Sent.Where(s => s.GetString("method") == "thread/turns/list").Select(s => s["params"]!.AsObject()).ToArray();
        Assert.Equal([null, "page-2"], lists.Select(l => l.GetString("cursor")));
        Assert.All(lists, l => Assert.Equal((Thread, "asc", "full"), (l.GetString("threadId"), l.GetString("sortDirection"), l.GetString("itemsView"))));
        var prompt = Assert.IsType<PromptReplayed>(turns[0].Event);
        Assert.Equal(("Read the README", "sent-1"), (prompt.Message.PromptText, prompt.Message.Uuid));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_790_000_000_000), turns[0].Time);
        Assert.IsType<ThinkingBlock>(Assert.IsType<AssistantMessageReceived>(turns[1].Event).Message.Content.Single());
        Assert.Equal(ToolKind.Read, Assert.IsType<ToolUseBlock>(Assert.IsType<AssistantMessageReceived>(turns[2].Event).Message.Content.Single()).Call.Kind);
        Assert.Equal("# Starfall\n", Assert.IsType<ToolResultBlock>(Assert.IsType<ToolResultsReceived>(turns[3].Event).Message.Content.Single()).Text);
        Assert.Equal("It's about Starfall.", Assert.IsType<TextBlock>(Assert.IsType<AssistantMessageReceived>(turns[4].Event).Message.Content.Single()).Text);
        Assert.Equal("compact_boundary", Assert.IsType<SystemNotice>(turns[5].Event).Message.Subtype);
        Assert.Equal(6, turns.Count);
    }

    [Fact]
    public async Task A_turn_streams_its_reply_and_ends_with_what_it_spent()
    {
        await using var session = await StartedAsync();

        await session.SendUserMessageAsync("hello", [], null, new MessageStamp("msg-1", true), Token);
        var turnStart = _transport.Sent.First(s => s.GetString("method") == "turn/start")["params"]!.AsObject();
        Assert.Equal("hello", turnStart["input"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("msg-1", turnStart.GetString("clientUserMessageId"));
        Assert.Equal(SessionState.Working, session.State);

        TurnStarted();
        Item("item/completed", new JsonObject { ["type"] = "userMessage", ["id"] = "u1", ["clientId"] = "msg-1", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "hello" }) });
        Notify("item/agentMessage/delta", new JsonObject { ["threadId"] = Thread, ["itemId"] = "m1", ["delta"] = "po" });
        Notify("item/agentMessage/delta", new JsonObject { ["threadId"] = Thread, ["itemId"] = "m1", ["delta"] = "ng" });
        Item("item/completed", new JsonObject { ["type"] = "agentMessage", ["id"] = "m1", ["text"] = "pong" });
        Notify("thread/tokenUsage/updated", new JsonObject
        {
            ["threadId"] = Thread,
            ["turnId"] = Turn,
            ["tokenUsage"] = new JsonObject
            {
                ["total"] = new JsonObject { ["inputTokens"] = 1200, ["cachedInputTokens"] = 800, ["cacheWriteInputTokens"] = 0, ["outputTokens"] = 40, ["reasoningOutputTokens"] = 12 },
                ["last"] = new JsonObject { ["inputTokens"] = 1200, ["cachedInputTokens"] = 800, ["outputTokens"] = 40 },
                ["modelContextWindow"] = 258400,
            },
        });
        TurnCompleted();

        var (completed, seen) = await session.ReadUntilAsync<TurnCompleted>();
        Assert.Contains(seen, e => e is TurnStarted);
        Assert.Equal("msg-1", seen.OfType<PromptReplayed>().Single().Message.Uuid);
        Assert.Equal("pong", string.Concat(seen.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Equal("pong", seen.OfType<AssistantMessageReceived>().Single().Message.Content.OfType<TextBlock>().Single().Text);
        Assert.False(completed.Result.IsError);
        Assert.Equal("pong", completed.Result.Result);
        var spent = completed.Usage.Models["gpt-6.1-sol"];
        Assert.Equal((400, 800, 40), (spent.Input, spent.CacheRead, spent.Output));
        await session.ReadUntilAsync<StateChanged>(s => s.State == SessionState.Idle);
        Assert.Equal(SessionState.Idle, session.State);

        var context = await session.GetContextUsageAsync(Token);
        Assert.Equal((1200, 258400), (context.TotalTokens, context.MaxTokens));
        // A model OpenAI's prices don't list is spent without a cost.
        Assert.Equal(0, spent.CostUsd);
    }

    [Fact]
    public async Task A_turn_on_a_listed_model_costs_its_tokens_at_openais_api_price()
    {
        _transport.AutoRespondRpc["thread/start"] = _ => new JsonObject { ["thread"] = new JsonObject { ["id"] = Thread }, ["model"] = "gpt-5.5" };
        await using var session = await StartedAsync();
        await session.SendUserMessageAsync("hello", [], null, new MessageStamp("msg-1", true), Token);

        TurnStarted();
        Notify("thread/tokenUsage/updated", new JsonObject
        {
            ["threadId"] = Thread,
            ["turnId"] = Turn,
            ["tokenUsage"] = new JsonObject { ["total"] = new JsonObject { ["inputTokens"] = 1200, ["cachedInputTokens"] = 800, ["outputTokens"] = 40 } },
        });
        TurnCompleted();

        var (completed, _) = await session.ReadUntilAsync<TurnCompleted>();
        // 400 fresh at $5, 800 cached at $1 and 40 out at $30, a million each (DESIGN.md §6, "Each agent's usage").
        Assert.Equal(0.004, completed.Usage.Models["gpt-5.5"].CostUsd, 9);
    }

    [Fact]
    public async Task A_command_is_a_call_of_the_kind_Codex_says_it_is()
    {
        await using var session = await StartedAsync();
        TurnStarted();

        Item("item/started", new JsonObject
        {
            ["type"] = "commandExecution",
            ["id"] = "exec-1",
            ["command"] = "\"C:\\\\Windows\\\\System32\\\\WindowsPowerShell\\\\v1.0\\\\powershell.exe\" -Command 'Get-Content README.md'",
            ["cwd"] = @"C:\Demo\starfall",
            ["status"] = "inProgress",
            ["commandActions"] = new JsonArray(new JsonObject { ["type"] = "read", ["command"] = "Get-Content README.md", ["name"] = "README.md", ["path"] = @"C:\Demo\starfall\README.md" }),
        });
        Item("item/completed", new JsonObject { ["type"] = "commandExecution", ["id"] = "exec-1", ["status"] = "completed", ["aggregatedOutput"] = "# Starfall\n", ["exitCode"] = 0 });

        var (results, seen) = await session.ReadUntilAsync<ToolResultsReceived>();
        var use = seen.OfType<AssistantMessageReceived>().Single().Message.Content.OfType<ToolUseBlock>().Single();
        Assert.Equal("exec-1", use.Id);
        Assert.Equal(ToolKind.Read, use.Call.Kind);
        Assert.Equal(@"C:\Demo\starfall\README.md", use.Call.Path);
        Assert.Equal("Get-Content README.md", use.Call.Command);
        var result = Assert.Single(results.Message.Content.OfType<ToolResultBlock>());
        Assert.Equal(("exec-1", "# Starfall\n", false, 0), (result.ToolUseId, result.Text, result.IsError, result.ExitCode));
    }

    [Fact]
    public async Task A_file_change_is_a_call_for_each_file()
    {
        await using var session = await StartedAsync();
        TurnStarted();

        Item("item/started", new JsonObject
        {
            ["type"] = "fileChange",
            ["id"] = "patch-1",
            ["status"] = "inProgress",
            ["changes"] = new JsonArray(
                new JsonObject { ["path"] = "/repo/README.md", ["kind"] = new JsonObject { ["type"] = "update", ["move_path"] = null }, ["diff"] = "@@ -1 +1 @@\n-# Old\n+# New\n" },
                new JsonObject { ["path"] = "/repo/notes.txt", ["kind"] = new JsonObject { ["type"] = "add" }, ["diff"] = "written\n" }),
        });
        Item("item/completed", new JsonObject { ["type"] = "fileChange", ["id"] = "patch-1", ["status"] = "completed", ["changes"] = new JsonArray(new JsonObject(), new JsonObject()) });

        var (results, seen) = await session.ReadUntilAsync<ToolResultsReceived>();
        var uses = seen.OfType<AssistantMessageReceived>().Single().Message.Content.OfType<ToolUseBlock>().ToArray();
        Assert.Equal(["patch-1:0", "patch-1:1"], uses.Select(u => u.Id));
        Assert.Equal((ToolKind.Edit, "/repo/README.md", "@@ -1 +1 @@\n-# Old\n+# New\n"), (uses[0].Call.Kind, uses[0].Call.Path, uses[0].Call.Hunks));
        Assert.Equal((ToolKind.Write, "written\n"), (uses[1].Call.Kind, uses[1].Call.Content));
        Assert.Equal(["patch-1:0", "patch-1:1"], results.Message.Content.OfType<ToolResultBlock>().Select(r => r.ToolUseId));
    }

    [Theory]
    [InlineData("allow", "accept")]
    [InlineData("always", "acceptForSession")]
    [InlineData("deny", "decline")]
    [InlineData("stop", "cancel")]
    public async Task An_approval_is_a_permission_card_and_its_answer_goes_back(string answer, string decision)
    {
        await using var session = await StartedAsync();
        TurnStarted();

        _transport.EmitJson(new JsonObject
        {
            ["method"] = "item/commandExecution/requestApproval",
            ["id"] = 7,
            ["params"] = new JsonObject
            {
                ["threadId"] = Thread,
                ["turnId"] = Turn,
                ["itemId"] = "exec-2",
                ["command"] = "\"powershell.exe\" -Command 'git push'",
                ["reason"] = "It needs the network.",
                ["commandActions"] = new JsonArray(new JsonObject { ["type"] = "unknown", ["command"] = "git push" }),
            },
        });
        var (requested, _) = await session.ReadUntilAsync<PermissionRequested>();
        var request = requested.Request;
        Assert.Equal((ToolKind.Command, "git push", "exec-2", "It needs the network."), (request.Call.Kind, request.Call.Command, request.ToolUseId, request.DecisionReason));

        switch (answer)
        {
            case "allow": request.Allow(); break;
            case "always": request.AllowAlways([], PermissionRequest.Session); break;
            case "deny": request.Deny("No"); break;
            default: request.Deny("Stop", interrupt: true); break;
        }

        var response = await _transport.WaitForSentAsync(s => s["id"]?.ToJsonString() == "7" && s["result"] is not null);
        Assert.Equal(decision, response["result"]!["decision"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_question_is_a_question_card_answered_by_its_id()
    {
        await using var session = await StartedAsync(CodexModes.Plan);
        TurnStarted();

        _transport.EmitJson(new JsonObject
        {
            ["method"] = "item/tool/requestUserInput",
            ["id"] = 8,
            ["params"] = new JsonObject
            {
                ["threadId"] = Thread,
                ["turnId"] = Turn,
                ["itemId"] = "ask-1",
                ["isBlocking"] = true,
                ["questions"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "levels",
                        ["header"] = "Scope",
                        ["question"] = "Which levels?",
                        ["options"] = new JsonArray(new JsonObject { ["label"] = "All", ["description"] = "Every level" }, new JsonObject { ["label"] = "Two", ["description"] = "Level two" }),
                    },
                    new JsonObject { ["id"] = "name", ["header"] = "Name", ["question"] = "What's it called?", ["isOther"] = true }),
            },
        });
        var (requested, _) = await session.ReadUntilAsync<PermissionRequested>();
        var request = requested.Request;
        Assert.Equal((CodexSession.QuestionTool, ToolKind.Question), (request.ToolName, request.Call.Kind));
        var questions = request.Input["questions"]!.AsArray();
        Assert.Equal(["Which levels?", "What's it called?"], questions.Select(q => q!["question"]!.GetValue<string>()));
        Assert.Equal(["All", "Two"], questions[0]!["options"]!.AsArray().Select(o => o!["label"]!.GetValue<string>()));

        var answered = (JsonObject)request.Input.DeepClone();
        answered["answers"] = new JsonObject { ["Which levels?"] = "Two", ["What's it called?"] = "Grapple" };
        request.Allow(answered);

        var response = await _transport.WaitForSentAsync(s => s["id"]?.ToJsonString() == "8" && s["result"] is not null);
        Assert.Equal("Two", response["result"]!["answers"]!["levels"]!["answers"]![0]!.GetValue<string>());
        Assert.Equal("Grapple", response["result"]!["answers"]!["name"]!["answers"]![0]!.GetValue<string>());
    }

    [Theory]
    [InlineData("auto", CodexModes.Auto)]
    [InlineData("default", CodexModes.ReadOnly)]
    public async Task A_plan_is_a_plan_card_and_approving_it_carries_it_out_in_the_mode_chosen(string chosen, string mode)
    {
        await using var session = await StartedAsync(CodexModes.Plan);
        TurnStarted();

        Item("item/completed", new JsonObject { ["type"] = "plan", ["id"] = "plan-1", ["text"] = "1. Add the hook\n2. Test it" });
        var (requested, _) = await session.ReadUntilAsync<PermissionRequested>();
        Assert.Equal((CodexSession.PlanTool, "1. Add the hook\n2. Test it"), (requested.Request.ToolName, requested.Request.Input["plan"]!.GetValue<string>()));
        TurnCompleted();
        await session.ReadUntilAsync<TurnCompleted>();

        requested.Request.AllowAndSetMode(chosen);

        var start = await _transport.WaitForSentAsync(s => s.GetString("method") == "turn/start");
        Assert.Equal(CodexSession.ImplementPlan, start["params"]!["input"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(mode, session.PermissionMode);
        var update = _transport.Sent.Last(s => s.GetString("method") == "thread/settings/update")["params"]!.AsObject();
        Assert.Equal(CodexModes.SandboxPolicy(mode)["type"]!.GetValue<string>(), update["sandboxPolicy"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_plan_sent_back_with_feedback_sends_it_and_a_new_message_withdraws_one_still_waiting()
    {
        await using var session = await StartedAsync(CodexModes.Plan);
        TurnStarted();
        Item("item/completed", new JsonObject { ["type"] = "plan", ["id"] = "plan-1", ["text"] = "1. Add the hook" });
        var (first, _) = await session.ReadUntilAsync<PermissionRequested>();
        TurnCompleted();
        await session.ReadUntilAsync<TurnCompleted>();

        first.Request.Deny("The user wants to keep planning and said: Test it too.");

        var start = await _transport.WaitForSentAsync(s => s.GetString("method") == "turn/start");
        Assert.Equal("Test it too.", start["params"]!["input"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(CodexModes.Plan, session.PermissionMode);

        TurnStarted();
        Item("item/completed", new JsonObject { ["type"] = "plan", ["id"] = "plan-2", ["text"] = "1. Add the hook\n2. Test it" });
        var (second, _) = await session.ReadUntilAsync<PermissionRequested>();
        TurnCompleted();
        await session.ReadUntilAsync<TurnCompleted>();
        await session.SendUserMessageAsync("Actually, do the wall jump first", Token);
        var (withdrawn, _) = await session.ReadUntilAsync<PermissionCancelled>();
        Assert.Equal(second.Request.RequestId, withdrawn.RequestId);
    }

    [Fact]
    public async Task The_turns_steps_are_the_to_do_list_as_claude_codes_are()
    {
        await using var session = await StartedAsync();
        TurnStarted();

        Notify("turn/plan/updated", new JsonObject
        {
            ["threadId"] = Thread,
            ["turnId"] = Turn,
            ["plan"] = new JsonArray(
                new JsonObject { ["step"] = "Read the code", ["status"] = "completed" },
                new JsonObject { ["step"] = "Add the hook", ["status"] = "inProgress" },
                new JsonObject { ["step"] = "Test it", ["status"] = "pending" }),
        });

        var (results, seen) = await session.ReadUntilAsync<ToolResultsReceived>();
        var use = seen.OfType<AssistantMessageReceived>().Single().Message.Content.OfType<ToolUseBlock>().Single();
        Assert.Equal((CodexSession.TodoTool, ToolKind.Todo), (use.Name, use.Call.Kind));
        Assert.Equal(["completed", "in_progress", "pending"], use.Input["todos"]!.AsArray().Select(t => t!["status"]!.GetValue<string>()));
        Assert.Equal(use.Id, results.Message.Content.OfType<ToolResultBlock>().Single().ToolUseId);
    }

    [Fact]
    public async Task A_subagent_is_an_agent_call_its_threads_work_shows_under_and_its_last_reply_reports()
    {
        const string Child = "01a1eb89-5555-71e3-8bc3-b1e0d1c53852";
        _transport.AutoRespondRpc["turn/interrupt"] = _ => [];
        await using var session = await StartedAsync();
        TurnStarted();

        Item("item/started", new JsonObject { ["type"] = "collabAgentToolCall", ["id"] = "spawn-1", ["tool"] = "spawnAgent", ["prompt"] = "Look through the level code\nand report", ["senderThreadId"] = Thread, ["receiverThreadIds"] = new JsonArray(), ["status"] = "inProgress" });
        Item("item/completed", new JsonObject { ["type"] = "collabAgentToolCall", ["id"] = "spawn-1", ["tool"] = "spawnAgent", ["prompt"] = "Look through the level code\nand report", ["senderThreadId"] = Thread, ["receiverThreadIds"] = new JsonArray(Child), ["status"] = "completed" });
        var (started, seen) = await session.ReadUntilAsync<SystemNotice>();
        var agent = seen.OfType<AssistantMessageReceived>().Single().Message.Content.OfType<ToolUseBlock>().Single();
        Assert.Equal(("spawn-1", ToolKind.Agent, "Look through the level code", "Look through the level code\nand report"), (agent.Id, agent.Call.Kind, agent.Call.Description, agent.Call.Prompt));
        Assert.Equal(("task_started", Child, "spawn-1", "local_agent"), (started.Message.Subtype, started.Message.Raw.GetString("task_id"), started.Message.Raw.GetString("tool_use_id"), started.Message.Raw.GetString("task_type")));

        Notify("turn/started", new JsonObject { ["threadId"] = Child, ["turn"] = new JsonObject { ["id"] = "child-turn", ["status"] = "inProgress" } });
        Item("item/started", new JsonObject { ["type"] = "commandExecution", ["id"] = "exec-c1", ["command"] = "ls levels", ["commandActions"] = new JsonArray(new JsonObject { ["type"] = "listFiles", ["command"] = "ls levels", ["path"] = "levels" }), ["status"] = "inProgress" }, Child);
        var (childCall, _) = await session.ReadUntilAsync<AssistantMessageReceived>();
        Assert.Equal("spawn-1", childCall.Message.ParentToolUseId);
        // The main turn goes on: the subagent's turn isn't it.
        Assert.Equal(SessionState.Working, session.State);

        await session.StopTaskAsync(Child, Token);
        var interrupt = _transport.Sent.Last(s => s.GetString("method") == "turn/interrupt")["params"]!.AsObject();
        Assert.Equal((Child, "child-turn"), (interrupt.GetString("threadId"), interrupt.GetString("turnId")));

        Item("item/completed", new JsonObject { ["type"] = "agentMessage", ["id"] = "m-c1", ["text"] = "Found three levels." }, Child);
        Notify("turn/completed", new JsonObject { ["threadId"] = Child, ["turn"] = new JsonObject { ["id"] = "child-turn", ["status"] = "completed" } });
        var (report, after) = await session.ReadUntilAsync<ToolResultsReceived>(r => r.Message.Content.OfType<ToolResultBlock>().Any(b => b.ToolUseId == "spawn-1"));
        Assert.Equal("spawn-1", after.OfType<AssistantMessageReceived>().Single(a => a.Message.Content.OfType<TextBlock>().Any()).Message.ParentToolUseId);
        Assert.Equal("Found three levels.", report.Message.Content.OfType<ToolResultBlock>().Single().Text);
        Assert.Null(report.Message.ParentToolUseId);
        var (ended, _) = await session.ReadUntilAsync<SystemNotice>();
        Assert.Equal(("task_notification", "completed", Child), (ended.Message.Subtype, ended.Message.Raw.GetString("status"), ended.Message.Raw.GetString("task_id")));
        Assert.Equal(SessionState.Working, session.State);
    }

    [Fact]
    public async Task A_subagent_read_back_is_its_call_with_the_report_a_later_wait_gave()
    {
        const string Child = "01a1eb89-5555-71e3-8bc3-b1e0d1c53852";
        _transport.AutoRespondRpc["thread/turns/list"] = _ => new JsonObject
        {
            ["data"] = new JsonArray(new JsonObject
            {
                ["id"] = Turn,
                ["items"] = new JsonArray(
                    new JsonObject { ["type"] = "collabAgentToolCall", ["id"] = "spawn-1", ["tool"] = "spawnAgent", ["prompt"] = "Count the levels", ["receiverThreadIds"] = new JsonArray(Child), ["status"] = "completed" },
                    new JsonObject
                    {
                        ["type"] = "collabAgentToolCall",
                        ["id"] = "wait-1",
                        ["tool"] = "wait",
                        ["receiverThreadIds"] = new JsonArray(Child),
                        ["status"] = "completed",
                        ["agentsStates"] = new JsonObject { [Child] = new JsonObject { ["status"] = "completed", ["message"] = "Three." } },
                    }),
            }),
        };
        await using var session = await StartedAsync();

        var turns = await session.ReadTurnsAsync(Token);

        var agent = Assert.IsType<AssistantMessageReceived>(turns[0].Event).Message.Content.OfType<ToolUseBlock>().Single();
        Assert.Equal((ToolKind.Agent, "Count the levels"), (agent.Call.Kind, agent.Call.Prompt));
        var report = Assert.IsType<ToolResultsReceived>(turns[1].Event).Message.Content.OfType<ToolResultBlock>().Single();
        Assert.Equal(("spawn-1", "Three."), (report.ToolUseId, report.Text));
        Assert.Equal(2, turns.Count);
    }

    [Fact]
    public async Task A_call_to_deventrys_own_tool_is_answered_as_the_tab_says_or_refused_without_it()
    {
        await using var session = await StartedAsync();
        _transport.EmitJson(new JsonObject { ["method"] = "item/tool/call", ["id"] = 51, ["params"] = new JsonObject { ["threadId"] = Thread, ["tool"] = CodexTools.SendMessage, ["arguments"] = new JsonObject() } });
        var refused = await _transport.WaitForSentAsync(s => s["id"]?.ToJsonString() == "51" && s["result"] is not null);
        Assert.False(refused["result"]!["success"]!.GetValue<bool>());

        CodexToolCall? asked = null;
        session.ToolHandler = (call, _) =>
        {
            asked = call;
            return Task.FromResult(new CodexToolAnswer("Sent.", true));
        };
        _transport.EmitJson(new JsonObject { ["method"] = "item/tool/call", ["id"] = 52, ["params"] = new JsonObject { ["threadId"] = Thread, ["tool"] = CodexTools.SendMessage, ["arguments"] = new JsonObject { ["to"] = "Art" } } });

        var answered = await _transport.WaitForSentAsync(s => s["id"]?.ToJsonString() == "52" && s["result"] is not null);
        Assert.Equal(("Sent.", true), (answered["result"]!["contentItems"]![0]!["text"]!.GetValue<string>(), answered["result"]!["success"]!.GetValue<bool>()));
        Assert.Equal((CodexTools.SendMessage, "Art", Thread), (asked!.Tool, asked.Arguments.GetString("to"), asked.ThreadId));
    }

    [Fact]
    public async Task An_approval_Codex_withdraws_takes_its_card_away()
    {
        await using var session = await StartedAsync();
        TurnStarted();
        _transport.EmitJson(new JsonObject
        {
            ["method"] = "item/fileChange/requestApproval",
            ["id"] = 8,
            ["params"] = new JsonObject { ["threadId"] = Thread, ["turnId"] = Turn, ["itemId"] = "patch-2" },
        });
        await session.ReadUntilAsync<PermissionRequested>();

        Notify("serverRequest/resolved", new JsonObject { ["threadId"] = Thread, ["requestId"] = 8 });

        var (cancelled, _) = await session.ReadUntilAsync<PermissionCancelled>();
        Assert.Equal("8", cancelled.RequestId);
    }

    [Fact]
    public async Task A_stopped_turn_ends_as_stopped_and_a_failed_one_says_why()
    {
        await using var session = await StartedAsync();
        TurnStarted();
        TurnCompleted("interrupted");
        var (stopped, _) = await session.ReadUntilAsync<TurnCompleted>();
        Assert.Equal("aborted_streaming", stopped.Result.TerminalReason);

        TurnStarted();
        TurnCompleted("failed", "You've hit your usage limit.");
        var (failed, _) = await session.ReadUntilAsync<TurnCompleted>();
        Assert.True(failed.Result.IsError);
        Assert.Equal("You've hit your usage limit.", failed.Result.Result);
    }

    [Fact]
    public async Task Stopping_interrupts_the_running_turn()
    {
        _transport.AutoRespondRpc["turn/interrupt"] = _ => [];
        await using var session = await StartedAsync();
        TurnStarted();
        await session.ReadUntilAsync<TurnStarted>();

        await session.InterruptAsync(Token);

        var interrupt = _transport.Sent.First(s => s.GetString("method") == "turn/interrupt")["params"]!.AsObject();
        Assert.Equal((Thread, Turn), (interrupt.GetString("threadId"), interrupt.GetString("turnId")));
    }

    [Fact]
    public async Task A_message_sent_while_it_works_joins_the_turn()
    {
        _transport.AutoRespondRpc["turn/steer"] = _ => new JsonObject { ["turnId"] = Turn };
        await using var session = await StartedAsync();
        await session.SendUserMessageAsync("first", [], null, null, Token);
        TurnStarted();
        await session.ReadUntilAsync<TurnStarted>();

        await session.SendUserMessageAsync("and also this", [], null, null, Token);

        var steer = _transport.Sent.First(s => s.GetString("method") == "turn/steer")["params"]!.AsObject();
        Assert.Equal(Turn, steer.GetString("expectedTurnId"));
        Assert.Single(_transport.Sent, s => s.GetString("method") == "turn/start");
    }

    [Fact]
    public async Task An_image_goes_as_a_data_address()
    {
        await using var session = await StartedAsync();

        await session.SendUserMessageAsync("look", [new MessageImage("image/png", [1, 2, 3])], null, null, Token);

        var input = _transport.Sent.First(s => s.GetString("method") == "turn/start")["params"]!["input"]!.AsArray();
        Assert.Equal("data:image/png;base64,AQID", input[1]!["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task Changing_the_mode_changes_the_sandbox_and_when_it_asks()
    {
        await using var session = await StartedAsync();

        await session.SetPermissionModeAsync(CodexModes.ReadOnly, Token);

        var update = _transport.Sent.Last(s => s.GetString("method") == "thread/settings/update")["params"]!.AsObject();
        Assert.Equal("readOnly", update["sandboxPolicy"]!["type"]!.GetValue<string>());
        Assert.Equal("on-request", update.GetString("approvalPolicy"));
        Assert.Equal(CodexModes.ReadOnly, session.PermissionMode);
    }

    [Fact]
    public async Task Another_threads_events_and_a_bad_line_dont_get_in()
    {
        await using var session = await StartedAsync();
        TurnStarted();

        _transport.Emit("{not json");
        Item("item/completed", new JsonObject { ["type"] = "agentMessage", ["id"] = "sub", ["text"] = "from a subagent" }, thread: "another-thread");
        Item("item/completed", new JsonObject { ["type"] = "agentMessage", ["id"] = "m1", ["text"] = "mine" });

        var (reply, seen) = await session.ReadUntilAsync<AssistantMessageReceived>();
        Assert.Equal("mine", reply.Message.Content.OfType<TextBlock>().Single().Text);
        Assert.Single(seen.OfType<ProtocolError>());
        Assert.Equal(1, session.ProtocolErrorCount);
    }

    [Fact]
    public async Task A_request_Deventry_doesnt_handle_is_refused()
    {
        await using var session = await StartedAsync();

        _transport.EmitJson(new JsonObject { ["method"] = "attestation/generate", ["id"] = 9, ["params"] = new JsonObject() });

        var refusal = await _transport.WaitForSentAsync(s => s["id"]?.ToJsonString() == "9" && s["error"] is not null);
        Assert.Equal(-32601, refusal["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Its_exit_ends_the_session()
    {
        await using var session = await StartedAsync();

        _transport.Exit(1, "boom");

        var (exited, _) = await session.ReadUntilAsync<SessionExited>();
        Assert.Equal(1, exited.Exit.ExitCode);
        Assert.Equal(SessionState.Exited, session.State);
    }
}
