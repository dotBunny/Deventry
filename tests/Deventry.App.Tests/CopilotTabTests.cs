using System.Text.Json.Nodes;
using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.App.Tests;

/// <summary>A tab that runs GitHub Copilot (DESIGN.md §18, "GitHub Copilot"), on the harness's scripted ACP session.</summary>
public sealed class CopilotTabTests
{
    [Fact]
    public async Task Settings_only_offers_the_signed_in_accounts_models_and_keeps_login_output_private()
    {
        var launcher = new FakeLauncher();
        await using var h = new TabTestHarness(launcher: launcher);
        var signedIn = false;
        var cliPreferences = false;
        string? logoutReply = null;
        launcher.OnStart = (spec, process) =>
        {
            if (spec.Arguments.Contains("--web-flow"))
            {
                signedIn = true;
                process.WriteOutput("Visit https://example.invalid/login?state=private");
                process.Exit(0);
            }
            else if (spec.ContentLengthFraming && logoutReply is { } reply)
            {
                process.WriteOutput(reply);
            }
            else if (spec.ContentLengthFraming)
            {
                process.WriteOutput(signedIn
                    ? """{"id":1,"result":{"isAuthenticated":true,"login":"octocat","host":"https://github.com"}}"""
                    : """{"id":1,"result":{"isAuthenticated":false}}""");
                process.WriteOutput("""
                    {"id":2,"result":{"models":[{"id":"one","name":"First model","description":"A general-purpose model.","capabilities":{"limits":{"max_context_window_tokens":100000}},
                    "supportedReasoningEfforts":["none","low","high"],"billing":{"tokenPrices":{"batchSize":1000000,"inputPrice":2000000000,"cacheReadPrice":0,
                    "longContext":{"inputPrice":3000000000}}}},{"id":"two","policy":{"state":"disabled"}},{"id":"auto","name":"Auto","supportedReasoningEfforts":["None"]}],"auto":{"defaultTier":"hydrafusion","tiers":[
                    {"id":"balance","displayName":"Standard","description":"Balance cost and quality.","fusionTier":"standard","status":{"enabled":true,"pickerVisible":true}},
                    {"id":"hydrafusion","displayName":"High","description":"Prioritize quality.","fusionTier":"high","status":{"enabled":true,"pickerVisible":true}},
                    {"id":"fast","displayName":"Fast","status":{"enabled":true,"pickerVisible":false}}]}}}
                    """.ReplaceLineEndings(""));
                process.WriteOutput(cliPreferences
                    ? """{"id":3,"error":{"code":-32601,"message":"Unknown method"}}"""
                    : """{"id":3,"result":{"units":[{"modelId":"one","unit":"nano_aiu"}]}}""");
            }
            else if (cliPreferences && spec.Arguments is ["config", "model" or "fusionTier"])
            {
                process.WriteOutput(spec.Arguments[1] == "model" ? "one" : "standard");
                process.Exit(0);
            }
            else
            {
                process.Exit(1);
            }
        };
        h.Services.UseCopilotInstall(new Core.Installation.CopilotInstall("fake-copilot", new Version(1, 0)));
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Copilot };
        var page = settings.Copilot;
        await TabTestHarness.Eventually(() => page.Setup.CanSignIn, "the signed-out account");
        Assert.False(page.CanChooseModel);
        Assert.False(page.CanChooseAutoTier);
        Assert.Single(launcher.Processes.Zip(launcher.Started).Single(p => p.Second.ContentLengthFraming).First.Input);

        await InlineDispatcher.RunAsync(() => page.Setup.SignInCommand.ExecuteAsync(null));
        Assert.Equal("Signed in as octocat", page.Setup.SignInText);
        Assert.False(page.Setup.CanSignIn);
        Assert.True(page.CanChooseModel);
        Assert.Equal(["Copilot's default", "First model", "Auto (Fusion)"], page.ModelChoices.Select(m => m.Label));
        Assert.Equal(["Copilot's default", "Standard", "High"], page.AutoTierChoices.Select(t => t.Label));
        var paragraph = Environment.NewLine + Environment.NewLine;
        Assert.Equal($"Default: Chosen by Copilot CLI{paragraph}Deventry shows which model once a Copilot tab has started.", page.ModelCaption);
        Assert.True(page.CanChooseAutoTier);
        Assert.Equal($"Default: High{paragraph}Prioritize quality.", page.AutoTierCaption);
        var tip = page.ModelChoices[1].Tip;
        Assert.Contains("Reasoning: low, high", tip, StringComparison.Ordinal);
        Assert.Contains("AI credits per 1M tokens", tip, StringComparison.Ordinal);
        Assert.Contains("Input: 2", tip, StringComparison.Ordinal);
        Assert.Contains("Cached input: 0", tip, StringComparison.Ordinal);
        Assert.Contains("Input: 3", tip, StringComparison.Ordinal);
        Assert.DoesNotContain("Output:", tip, StringComparison.Ordinal);
        page.DefaultAutoTier = page.AutoTierChoices[2];
        Assert.Equal("Prioritize quality.", page.AutoTierCaption);
        Assert.Equal("hydrafusion", h.Services.Settings.Copilot.DefaultAutoTier);
        page.DefaultModel = page.ModelChoices[1];
        Assert.StartsWith("A general-purpose model.", page.ModelCaption, StringComparison.Ordinal);
        Assert.Contains("AI credits per 1M tokens", page.ModelCaption, StringComparison.Ordinal);
        Assert.Equal("one", h.Services.Settings.Copilot.DefaultModel);
        Assert.False(page.CanChooseAutoTier);
        Assert.Equal($"Only applies when the model is Auto (Fusion).{paragraph}Prioritize quality.", page.AutoTierCaption);
        Assert.Equal(["The model's default", "Low", "High"], page.EffortChoices.Select(c => c.Label));
        page.DefaultEffort = page.EffortChoices[2];
        page.DefaultModel = page.ModelChoices[2];
        Assert.Equal("Copilot Fusion chooses a model for each turn using your routing preference.", page.ModelCaption);
        Assert.False(page.CanChooseEffort);
        Assert.Null(Assert.Single(page.EffortChoices).Value);
        Assert.Null(h.Services.Settings.Copilot.DefaultEffort);
        Assert.True(page.CanChooseAutoTier);
        page.DefaultModel = page.ModelChoices[0];
        Assert.Null(h.Services.Settings.Copilot.DefaultModel);

        // Coming back to the page keeps what was found; Check again asks Copilot again.
        var checks = launcher.Started.Count;
        page.OnShown();
        Assert.Equal(checks, launcher.Started.Count);

        page.DefaultAutoTier = page.AutoTierChoices[0];

        // Without the CLI's preference, the default is the model Copilot last started a new tab on.
        h.Services.RememberModels(CopilotAgent.Instance, [new ModelInfo("one", null, "First model", null, false, []) { IsDefault = true }]);
        Assert.StartsWith("Default: First model", page.ModelCaption, StringComparison.Ordinal);
        Assert.False(page.CanChooseAutoTier);

        cliPreferences = true;
        InlineDispatcher.Run(() => page.Setup.CheckAgainCommand.Execute(null));
        var expected = $"Default: First model{paragraph}A general-purpose model.{paragraph}Context window: {100000:N0} tokens";
        await TabTestHarness.Eventually(() => page.ModelCaption == expected, "the CLI's new model preference and usage");
        Assert.Equal($"Only applies when the model is Auto (Fusion).{paragraph}Default: Standard{paragraph}Balance cost and quality.", page.AutoTierCaption);
        Assert.False(page.CanChooseAutoTier);
        Assert.True(page.CanChooseModel);
        Assert.DoesNotContain("AI credits", page.ModelChoices[1].Tip, StringComparison.Ordinal);
        Assert.Contains("model prices", page.Setup.ModelNote, StringComparison.Ordinal);

        logoutReply = """{"id":1,"error":{"code":-32603,"message":"Request account.logoutCurrent failed with message: The current account is not managed by Copilot and cannot be logged out"}}""";
        await InlineDispatcher.RunAsync(() => page.Setup.SignOutCommand.ExecuteAsync(null));
        Assert.Contains("GH_TOKEN", page.Setup.SignOutNote, StringComparison.Ordinal);
        Assert.True(page.Setup.IsSignedIn);

        logoutReply = """{"id":1,"result":true}""";
        signedIn = false;
        await InlineDispatcher.RunAsync(() => page.Setup.SignOutCommand.ExecuteAsync(null));
        logoutReply = null;
        await TabTestHarness.Eventually(() => page.Setup.CanSignIn, "the sign-out");
        Assert.Null(page.Setup.SignOutNote);
        Assert.False(page.CanChooseModel);
        Assert.Single(page.ModelChoices);
    }

    [Fact]
    public async Task Copilot_update_check_runs_the_version_command_without_installing_an_update()
    {
        var launcher = new FakeLauncher
        {
            OnStart = (spec, process) =>
            {
                if (spec.Arguments.SequenceEqual(["version"]))
                {
                    process.WriteOutput("Copilot CLI 1.0.0");
                    process.Exit(0);
                }
                else
                {
                    process.Exit(1);
                }
            },
        };
        await using var h = new TabTestHarness(launcher: launcher);

        h.Services.UseCopilotInstall(new Core.Installation.CopilotInstall("fake-copilot", new Version(1, 0)));
        await TabTestHarness.Eventually(() => h.Services.CopilotUpdates.LastChecked is not null, "the automatic Copilot version check");

        var check = Assert.Single(launcher.Started, spec => spec.Arguments.SequenceEqual(["version"]));
        Assert.Equal("false", check.Environment!["COPILOT_AUTO_UPDATE"]);
        Assert.Equal("Copilot CLI 1.0.0", h.Services.CopilotUpdates.Status);
    }

    [Fact]
    public async Task A_copilot_tab_on_auto_starts_with_the_enterprise_host_and_auto_routing()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        h.Services.Settings.Copilot.AccountType = Core.Copilot.CopilotAccountTypes.Enterprise;
        h.Services.Settings.Copilot.EnterpriseHost = "example.ghe.com";
        h.Services.Settings.Copilot.DefaultAutoTier = "hydrafusion";

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");

        var launch = Assert.Single(h.CopilotFactory.Launches);
        Assert.Equal("hydrafusion", launch.AutoTier);
        Assert.Equal("https://example.ghe.com", launch.EnvironmentOverrides["COPILOT_GH_HOST"]);
    }

    [Fact]
    public async Task A_copilot_tab_with_subagents_turned_off_starts_without_its_subagent_tools()
    {
        await using var h = new TabTestHarness(s => s.ClaudeCode.Subagents = Core.Settings.SubagentUse.DontAllow);
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");
        Assert.True(Assert.Single(h.CopilotFactory.Launches).NoSubagents);

        // Copilot reads its tools only when it starts: turning subagents back on starts it again, keeping the conversation.
        var previous = tab.State.Overrides;
        tab.State.Overrides = new Core.Settings.TabOverrides { Subagents = Core.Settings.SubagentUse.ClaudeDecides };
        await InlineDispatcher.RunAsync(() => tab.ApplyOverridesAsync(previous));
        await TabTestHarness.Eventually(() => h.CopilotFactory.Launches.Count == 2 && tab.Status == TabStatus.Idle && tab.IsSettled,
            "Copilot to start again");

        var again = h.CopilotFactory.Launches[1];
        Assert.False(again.NoSubagents);
        Assert.Equal(ScriptedTransport.CopilotSessionId, again.Start.Resume);
        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.Text == "Started Copilot again to give it its subagent tools back.");
    }

    [Fact]
    public async Task A_copilot_tab_wont_start_on_github_com_when_the_enterprise_host_is_missing()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        h.Services.Settings.Copilot.AccountType = Core.Copilot.CopilotAccountTypes.Enterprise;

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Error, "the Copilot tab to refuse to start");

        Assert.Empty(h.CopilotFactory.Launches);
        Assert.Contains("GitHub Enterprise host", tab.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_copilot_tab_uses_its_own_model_and_mode_defaults()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        h.Services.Settings.NewTabs.DefaultModel = "claude-model";
        h.Services.Settings.Copilot.DefaultModel = "copilot-model";
        h.Services.Settings.Copilot.DefaultEffort = "none";
        h.Services.Settings.NewTabs.DefaultPermissionMode = PermissionModeInfo.Manual;
        h.Services.Settings.Copilot.DefaultMode = Core.Copilot.CopilotModes.Autopilot;
        h.Services.Settings.Sessions.SyncNewTabs = true;

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder,
            overrides: new Core.Settings.TabOverrides { Effort = "None" }, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");

        var start = Assert.Single(h.CopilotFactory.Launches).Start;
        Assert.Equal("copilot-model", start.Model);
        Assert.Equal(Core.Copilot.CopilotModes.Autopilot, start.Mode);
        Assert.Null(start.Effort);
        Assert.Null(tab.State.Overrides.Effort);
        Assert.Equal(Core.Copilot.CopilotModes.Autopilot, tab.PermissionMode);
        Assert.False(tab.OffersSessionLibrary);
        Assert.False(tab.SyncToLibrary);
        tab.SetSyncToLibrary(true);
        Assert.False(tab.SyncToLibrary);
    }

    [Fact]
    public async Task A_copilot_tab_shows_project_configuration_before_starting()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        File.WriteAllText(Path.Combine(h.WorkFolder, ".mcp.json"), """{"mcpServers":{"project":{"command":"node","args":["server.js"]}}}""");

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.IsReviewingCopilotConfiguration, "the Copilot project configuration review");

        Assert.Equal(TabStatus.NeedsInput, tab.Status);
        Assert.Empty(h.CopilotFactory.Launches);
        Assert.Contains(tab.CopilotConfigurationRows!, row => row.Kind == "MCP server");

        await InlineDispatcher.RunAsync(() => tab.StartWithCopilotConfigurationCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start after review");
        Assert.Single(h.CopilotFactory.Launches);
    }

    [Fact]
    public async Task History_discovers_a_local_copilot_conversation_and_replays_it_without_sending_a_prompt()
    {
        await using var h = new TabTestHarness(s => s.Sidebar.ShowClaudeProjects = true);
        const string id = "39b51f6a-6d3a-40c1-bc56-31b7e3227c92";
        var home = h.Services.CopilotHome = Path.Combine(h.Root, "copilot-home");
        var folder = Directory.CreateDirectory(Path.Combine(home, "session-state", id)).FullName;
        var journal = Path.Combine(folder, "events.jsonl");
        string[] lines =
        [
            new JsonObject { ["type"] = "session.start", ["data"] = new JsonObject { ["sessionId"] = id, ["context"] = new JsonObject { ["cwd"] = h.WorkFolder, ["branch"] = "dev" } } }.ToJsonString(),
            """{"type":"user.message","data":{"content":"First question","transformedContent":"private context"}}""",
            """{"type":"assistant.message","data":{"content":"Original answer"}}""",
            """{"type":"user.message","agentId":"subagent","data":{"content":"internal instructions"}}""",
            """{"type":"user.message","data":{"content":"A follow-up question"}}""",
            "{partial",
        ];
        await File.WriteAllLinesAsync(journal, lines, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "workspace.yaml"), "name: 'A project conversation'\nsummary: 'A different summary'\n", TestContext.Current.CancellationToken);
        h.WriteTranscript("claude", new JsonObject
        {
            ["type"] = "user", ["sessionId"] = "claude", ["cwd"] = h.WorkFolder,
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = "Another conversation" },
        }.ToJsonString());
        InlineDispatcher.Run(() => h.Shell.Restore(null));
        await TabTestHarness.Eventually(() => h.Shell.Groups.Any(g => g.PastSessions.Count == 2), "both agents' past sessions in the same folder");
        h.OpenHistory();
        var history = h.Shell.History!;
        await TabTestHarness.Eventually(() => !history.IsLoading, "History to find Copilot's own sessions");
        Assert.Equal(2, history.AllCount);
        await InlineDispatcher.RunAsync(() =>
        {
            h.Shell.AgentFilter = SessionAgentFilter.For(AgentKinds.Copilot);
            return history.Filtering;
        });
        Assert.Equal(1, history.AllCount);
        Assert.Equal(h.WorkFolder, Assert.Single(history.Chips).Folder);
        Assert.Equal(id, Assert.Single(Assert.Single(h.Shell.Groups).PastSessions).Entry.SessionId);
        var entry = Assert.Single(history.Groups.SelectMany(g => g.Entries));
        Assert.Equal((AgentKinds.Copilot, id, "A project conversation", "dev", h.WorkFolder, 3),
            (entry.Agent, entry.SessionId, entry.Title, entry.Branch, entry.Folder, entry.MessageCount));
        Assert.Equal("First question", entry.FirstPrompt);
        Assert.Equal(["First question", "A follow-up question"], entry.Prompts!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(h.CopilotFactory.Launches);

        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        h.Transport.RpcAnswers["session/load"] = _ =>
        {
            Chunk("other", "user_message_chunk", "Ignore this");
            Chunk(id, "user_message_chunk", "First question");
            Chunk(id, "agent_message_chunk", "Original ", "a1");
            Chunk(id, "agent_message_chunk", "answer", "a1");
            Update(id, new JsonObject { ["sessionUpdate"] = "tool_call", ["toolCallId"] = "read1", ["title"] = "view" });
            Update(id, new JsonObject { ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = "read1", ["status"] = "completed" });
            Chunk(id, "user_message_chunk", "A follow-up question");
            return new JsonObject();
        };
        await InlineDispatcher.RunAsync(() => history.OpenCommand.ExecuteAsync(entry));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the native session to replay");
        Assert.Equal((id, h.WorkFolder), (Assert.Single(h.CopilotFactory.Launches).Start.Resume, tab.Folder));
        Assert.Equal(["First question", "A follow-up question"], tab.Items.OfType<UserMessageItem>().Select(m => m.Text));
        Assert.Equal("Original answer", Assert.Single(tab.Items.OfType<AssistantTextItem>()).Text);
        Assert.True(Assert.Single(Assert.Single(tab.Items.OfType<ToolGroupItem>()).Calls).IsComplete);
        Assert.DoesNotContain("session/prompt", h.Transport.SentRpcMethods);
        Assert.DoesNotContain("session/new", h.Transport.SentRpcMethods);
        Assert.Empty(tab.Items.OfType<TurnSummaryItem>());
        Assert.False(tab.SyncToLibrary);
        Assert.Equal(lines, await File.ReadAllLinesAsync(journal, TestContext.Current.CancellationToken));

        await InlineDispatcher.RunAsync(async () =>
        {
            tab.ComposerText = "Continue this conversation";
            await tab.SendCommand.ExecuteAsync(null);
        });
        var sent = Assert.Single(h.Transport.Sent, m => m.GetString("method") == "session/prompt");
        Assert.Equal(id, sent.GetObject("params")?.GetString("sessionId"));
        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any() && tab.IsSettled, "the first new turn to finish");

        void Chunk(string session, string type, string text, string? messageId = null) => Update(session, new JsonObject
        {
            ["sessionUpdate"] = type, ["messageId"] = messageId, ["content"] = new JsonObject { ["type"] = "text", ["text"] = text },
        });

        void Update(string session, JsonObject update) =>
            h.Transport.Emit(new JsonObject { ["method"] = "session/update", ["params"] = new JsonObject
            {
                ["sessionId"] = session, ["update"] = update,
            } });
    }

    [Fact]
    public async Task A_copilot_session_opened_from_history_isnt_connected_to_the_claude_app()
    {
        await using var h = new TabTestHarness(s => s.ClaudeCode.ConnectNewTabsToClaudeApp = true);
        const string id = "6f1c2a3b-4d5e-4f60-8a9b-0c1d2e3f4a5b";
        var home = h.Services.CopilotHome = Path.Combine(h.Root, "copilot-home");
        var folder = Directory.CreateDirectory(Path.Combine(home, "session-state", id)).FullName;
        await File.WriteAllLinesAsync(Path.Combine(folder, "events.jsonl"),
        [
            new JsonObject { ["type"] = "session.start", ["data"] = new JsonObject { ["sessionId"] = id, ["context"] = new JsonObject { ["cwd"] = h.WorkFolder } } }.ToJsonString(),
            """{"type":"user.message","data":{"content":"A question"}}""",
        ], TestContext.Current.CancellationToken);
        InlineDispatcher.Run(() => h.Shell.Restore(null));
        h.OpenHistory();
        var history = h.Shell.History!;
        await TabTestHarness.Eventually(() => !history.IsLoading && history.AllCount == 1, "History to find Copilot's session");
        var entry = Assert.Single(history.Groups.SelectMany(g => g.Entries));
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);

        await InlineDispatcher.RunAsync(() => history.OpenCommand.ExecuteAsync(entry));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the session to open");

        // The Claude app reaches only Claude Code's sessions (DESIGN.md §18, "Remote Control").
        Assert.True(tab.IsCopilot);
        Assert.False(tab.RemoteControl.IsOn);
    }

    [Fact]
    public async Task A_copilot_tab_names_the_model_copilot_chose_and_goes_back_to_it()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        // Copilot CLI lists Auto twice, the second time with its usage, and starts on a model of its own choosing.
        var started = h.Transport.RpcAnswers["session/new"];
        h.Transport.RpcAnswers["session/new"] = parameters =>
        {
            var result = started(parameters)!;
            result["models"] = new JsonObject
            {
                ["currentModelId"] = "claude-sonnet-5.5",
                ["availableModels"] = new JsonArray(
                    new JsonObject { ["modelId"] = "auto", ["name"] = "Auto" },
                    new JsonObject { ["modelId"] = "claude-sonnet-5.5", ["name"] = "Claude Sonnet 5.5" },
                    new JsonObject { ["modelId"] = "auto", ["name"] = "Auto", ["_meta"] = new JsonObject { ["copilotUsage"] = "1x" } }),
            };
            return result;
        };

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");

        Assert.Equal(["auto", "claude-sonnet-5.5"], tab.Models.Select(m => m.Value));
        Assert.Equal("Usage: 1x", tab.Models[0].UsageDetails);
        Assert.Equal(["Auto (Fusion)", "Default - Claude Sonnet 5.5"], tab.ModelMenu.Select(m => m.Name));
        Assert.Equal("Claude Sonnet 5.5 · Default", tab.ModelBadge);
        Assert.Equal("claude-sonnet-5.5", h.Services.KnownDefaultModel(CopilotAgent.Instance));

        var previous = tab.State.Overrides;
        tab.State.Overrides = new Core.Settings.TabOverrides { Model = "auto" };
        await tab.ApplyOverridesAsync(previous);
        previous = tab.State.Overrides;
        tab.State.Overrides = new Core.Settings.TabOverrides();
        await tab.ApplyOverridesAsync(previous);

        var models = h.Transport.Sent.Where(m => m["method"]?.GetValue<string>() == "session/set_config_option" && m["params"]?["configId"]?.GetValue<string>() == "model")
            .Select(m => m["params"]?["value"]?.GetValue<string>());
        Assert.Equal(["auto", "claude-sonnet-5.5"], models);
        Assert.Equal("Claude Sonnet 5.5", tab.ModelName);
    }

    [Fact]
    public async Task A_copilot_tab_starts_copilot_and_its_turn_shows_like_any_other()
    {
        await using var h = new TabTestHarness();
        Assert.False(h.Shell.IsCopilotAvailable);
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);

        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");

        Assert.True(tab.IsCopilot);
        Assert.True(h.Shell.IsCopilotAvailable);
        Assert.Equal("Copilot", tab.AgentShortName);
        Assert.StartsWith("Message Copilot…", tab.ComposerPlaceholder, StringComparison.Ordinal);
        Assert.Equal("IconAgentCopilot", tab.ReplyIconKey);
        var launch = Assert.Single(h.CopilotFactory.Launches);
        Assert.Equal(h.WorkFolder, launch.Start.WorkingDirectory);
        Assert.Equal(ScriptedTransport.CopilotSessionId, tab.State.SessionId);
        var instructionDirectories = Assert.IsType<string>(launch.EnvironmentOverrides["COPILOT_CUSTOM_INSTRUCTIONS_DIRS"]);
        Assert.Contains(Path.Combine(h.Services.Paths.DataDirectory, "copilot-instructions"), instructionDirectories, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(Path.Combine(h.Services.Paths.DataDirectory, "copilot-instructions"), "AGENTS.md", SearchOption.AllDirectories));
        Assert.Empty(h.Factory.Launches);
        Assert.Empty(h.CodexFactory.Launches);

        tab.ComposerText = "hello";
        await tab.SendCommand.ExecuteAsync(null);

        Assert.Contains("session/prompt", h.Transport.SentRpcMethods);
        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Any(), "the turn to end");
        Assert.Equal(TabStatus.Idle, tab.Status);
    }

    [Fact]
    public async Task A_copilot_tab_that_stops_unexpectedly_says_copilot_stopped()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");

        h.Transport.Exit(3);
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Error, "the error");

        Assert.Equal("GitHub Copilot stopped unexpectedly (exit code 3).", h.Notifier.Last("ProcessError:")!.Body);
        Assert.Equal("GitHub Copilot stopped unexpectedly (exit code 3)", tab.ErrorMessage);
        Assert.Contains(tab.Items.OfType<NoteItem>(), n => n.Text == "GitHub Copilot exited (exit code 3).");
    }

    [Fact]
    public async Task Restoring_files_before_a_copilot_message_puts_back_what_its_turns_changed()
    {
        await using var h = new TabTestHarness();
        h.Services.UseCopilotSessionFactory(h.CopilotFactory);
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: CopilotAgent.Instance));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the Copilot tab to start");
        var notes = Path.Combine(h.WorkFolder, "notes.md");
        var added = Path.Combine(h.WorkFolder, "added.md");
        await File.WriteAllTextAsync(notes, "one\n", TestContext.Current.CancellationToken);
        var answer = h.Transport.RpcAnswers["session/prompt"];
        var prompts = 0;
        h.Transport.RpcAnswers["session/prompt"] = parameters =>
        {
            if (Interlocked.Increment(ref prompts) == 1)
            {
                // Copilot's edit tool names a find-and-replace, and its create the whole file: neither says what was there.
                Call("edit-1", new JsonObject { ["path"] = notes, ["old_str"] = "one", ["new_str"] = "two" });
                Call("create-1", new JsonObject { ["path"] = added, ["file_text"] = "new\n" });
                File.WriteAllText(notes, "two\n");
                File.WriteAllText(added, "new\n");
                Done("edit-1");
                Done("create-1");
            }
            return answer(parameters);
        };

        await InlineDispatcher.RunAsync(async () =>
        {
            tab.ComposerText = "Change the notes";
            await tab.SendCommand.ExecuteAsync(null);
        });
        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().SingleOrDefault() is { Files.Count: 2 } && tab.IsSettled, "the turn's files");
        await InlineDispatcher.RunAsync(async () =>
        {
            tab.ComposerText = "Thanks";
            await tab.SendCommand.ExecuteAsync(null);
        });
        await TabTestHarness.Eventually(() => tab.Items.OfType<TurnSummaryItem>().Count() == 2 && tab.IsSettled, "the second turn");

        // Copilot can't carry its session on from a later message, so only the first can be gone back to.
        Assert.False(tab.CopiesSessions);
        Assert.Equal([true, false], tab.Items.OfType<UserMessageItem>().Select(m => m.CanGoBack));

        await InlineDispatcher.RunAsync(() => tab.RestoreFilesBeforeCommand.ExecuteAsync(tab.Items.OfType<UserMessageItem>().First()));
        await TabTestHarness.Eventually(() => h.Shell.Confirmation is not null, "the question");
        Assert.StartsWith("Deventry puts notes.md and added.md back", h.Shell.Confirmation!.Message, StringComparison.Ordinal);
        await InlineDispatcher.RunAsync(() => h.Shell.Confirmation!.ConfirmCommand.ExecuteAsync(null));

        await TabTestHarness.Eventually(() => tab.Items.OfType<NoteItem>().Any(n => n.Text.StartsWith("Put notes.md and added.md back", StringComparison.Ordinal)), "the files back");
        Assert.Equal("one\n", await File.ReadAllTextAsync(notes, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(added));

        void Call(string id, JsonObject input) => Update(new JsonObject
        {
            ["sessionUpdate"] = "tool_call", ["toolCallId"] = id, ["kind"] = "edit", ["status"] = "in_progress", ["rawInput"] = input,
        });

        void Done(string id) => Update(new JsonObject { ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = id, ["status"] = "completed" });

        void Update(JsonObject update) => h.Transport.Emit(new JsonObject
        {
            ["method"] = "session/update",
            ["params"] = new JsonObject { ["sessionId"] = ScriptedTransport.CopilotSessionId, ["update"] = update },
        });
    }

    /// <summary>
    /// The header names Copilot's account while a Copilot tab is selected (DESIGN.md §18): the login, the GitHub Enterprise
    /// host and where a sign-in Copilot didn't make comes from, with its plan on that host, and nothing once it signs out.
    /// </summary>
    [Fact]
    public async Task The_header_names_Copilots_account_with_its_host_and_where_its_sign_in_comes_from()
    {
        await using var h = new TabTestHarness();
        using var account = new CopilotAccountViewModel(h.Services);
        Assert.Equal(("GitHub Copilot", null), (account.HeaderName, account.BillingUrl));

        InlineDispatcher.Run(() => h.Services.UseCopilotAccount(new Deventry.Core.Auth.CopilotAccountStatus(true, [])
        {
            Login = "octocat", Host = "https://example.ghe.com", AuthType = "env",
        }));
        Assert.Equal(("octocat", "on example.ghe.com", "https://example.ghe.com/settings/copilot"), (account.HeaderName, account.HostText, account.BillingUrl));
        Assert.Contains("GH_TOKEN", account.SourceNote, StringComparison.Ordinal);

        await InlineDispatcher.RunAsync(() => account.OpenBillingCommand.ExecuteAsync(null));
        Assert.Equal(["https://example.ghe.com/settings/copilot"], h.Platform.OpenedUrls);

        InlineDispatcher.Run(() => h.Services.UseCopilotAccount(new Deventry.Core.Auth.CopilotAccountStatus(false, [])));
        Assert.Equal(("GitHub Copilot", null, null, null), (account.HeaderName, account.HostText, account.SourceNote, account.BillingUrl));
    }

    /// <summary>
    /// Once Copilot is found at launch, the header asks it which account it's signed in to, so it names it before Settings
    /// opens or a Copilot tab starts (DESIGN.md §18).
    /// </summary>
    [Fact]
    public async Task The_header_asks_Copilot_for_its_account_once_Copilot_is_found()
    {
        var launcher = new FakeLauncher
        {
            OnStart = (spec, process) =>
            {
                if (spec.ContentLengthFraming)
                {
                    process.WriteOutput("""{"id":1,"result":{"isAuthenticated":true,"login":"octocat"}}""");
                }
                else
                {
                    process.Exit(1);
                }
            },
        };
        await using var h = new TabTestHarness(launcher: launcher);
        using var account = new CopilotAccountViewModel(h.Services);
        h.Services.FindCopilot = _ => Task.FromResult(new Core.Installation.CopilotLocateResult(new Core.Installation.CopilotInstall("fake-copilot", new Version(1, 0)), null, null));

        await InlineDispatcher.RunAsync(() => h.Services.LocateCopilotAsync());
        await TabTestHarness.Eventually(() => account.HeaderName == "octocat" && !h.Services.IsCheckingCopilotAccount, "the account Copilot said");
    }
}
