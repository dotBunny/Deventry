using System.Text.Json.Nodes;
using Deventry.Agents.Grok;
using Deventry.Core.Sessions;

namespace Deventry.Core.Tests.Grok;

/// <summary>Grok's calls as Deventry's (DESIGN.md §18, "xAI Grok Build, a fifth agent"), its models and its modes.</summary>
public sealed class GrokToolCallsTests
{
    private static (string Name, ToolCall Call, JsonObject Input) From(string tool, string kind, string raw, string? canonical = null, JsonObject? extra = null)
    {
        var call = new JsonObject
        {
            ["toolCallId"] = "call-1",
            ["title"] = tool,
            ["kind"] = "other",
            ["rawInput"] = JsonNode.Parse(raw)!.AsObject(),
            ["_meta"] = new JsonObject
            {
                ["x.ai/tool"] = new JsonObject { ["name"] = tool, ["kind"] = kind, ["input"] = JsonNode.Parse(canonical ?? "{}")!.AsObject() },
            },
        };
        return GrokToolCalls.From(extra is null ? call : call.Also(extra));
    }

    [Theory]
    [InlineData("read_file", "read", """{"path":"/src/a.cs"}""", ToolKind.Read)]
    [InlineData("write", "write", """{"path":"/src/a.cs","content":"x"}""", ToolKind.Write)]
    [InlineData("search_replace", "edit", """{"path":"/src/a.cs","old_string":"a","new_string":"b"}""", ToolKind.Edit)]
    [InlineData("delete_file", "delete", """{"path":"/src/a.cs"}""", ToolKind.Delete)]
    [InlineData("bash", "execute", """{"command":"ls"}""", ToolKind.Command)]
    [InlineData("grep", "search", """{"pattern":"TODO"}""", ToolKind.Search)]
    [InlineData("list_dir", "list_dir", """{"target_directory":"/src"}""", ToolKind.Find)]
    [InlineData("web_fetch", "web_fetch", """{"url":"https://example.com"}""", ToolKind.WebFetch)]
    [InlineData("web_search", "web_search", """{"query":"ACP"}""", ToolKind.WebSearch)]
    [InlineData("task", "task", """{"subagent_type":"explore","description":"Look","prompt":"Read it"}""", ToolKind.Agent)]
    [InlineData("skill", "skill", """{"skill":"review"}""", ToolKind.Skill)]
    [InlineData("something_new", "mystery", "{}", ToolKind.Other)]
    public void Each_tool_is_known_by_its_kind(string tool, string kind, string raw, ToolKind expected) =>
        Assert.Equal(expected, From(tool, kind, raw).Call.Kind);

    [Fact]
    public void A_call_has_what_its_arguments_say()
    {
        var edit = From("search_replace", "edit", """{"path":"/src/a.cs","old_string":"a","new_string":"b"}""").Call;
        Assert.Equal(("/src/a.cs", "a", "b"), (edit.Path, edit.OldText, edit.NewText));

        var run = From("bash", "execute", """{"command":"ls -la"}""", """{"command":"ls -la","description":"List it"}""").Call;
        Assert.Equal(("ls -la", "List it"), (run.Command, run.Description));

        var agent = From("task", "task", """{"subagent_type":"explore","description":"Look","prompt":"Read it"}""").Call;
        Assert.Equal(("explore", "Look", "Read it"), (agent.SubagentType, agent.Description, agent.Prompt));
    }

    [Fact]
    public void An_edit_that_finished_has_its_diff_before_and_after()
    {
        var update = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "diff", ["path"] = "/src/a.cs", ["oldText"] = "before", ["newText"] = "after" }),
        };

        var edit = From("search_replace", "edit", "{}", extra: update).Call;

        Assert.Equal(("/src/a.cs", "before", "after"), (edit.Path, edit.OldText, edit.NewText));
    }

    [Fact]
    public void A_call_whose_identity_hasnt_come_is_known_by_its_wire_name()
    {
        var first = new JsonObject { ["toolCallId"] = "call-1", ["title"] = "bash", ["kind"] = "other", ["rawInput"] = new JsonObject { ["command"] = "ls" } };

        var (name, call, _) = GrokToolCalls.From(first);

        Assert.Equal(("Shell", ToolKind.Command, "ls"), (name, call.Kind, call.Command));
    }

    [Fact]
    public void A_command_is_found_in_a_title_that_says_it()
    {
        var call = new JsonObject { ["toolCallId"] = "call-1", ["title"] = "Execute `git status`", ["kind"] = "execute" };

        Assert.Equal("git status", GrokToolCalls.From(call).Call.Command);
    }

    [Theory]
    [InlineData("mcp__github__get_issue", "github", "get_issue")]
    public void An_MCP_servers_tool_says_whose_it_is(string tool, string server, string name)
    {
        var (full, call, _) = From(tool, "other", """{"n":1}""");

        Assert.Equal((tool, ToolKind.Mcp, server, name), (full, call.Kind, call.McpServer, call.McpTool));
    }

    [Fact]
    public void Its_to_do_list_is_the_one_Deventry_shows()
    {
        var (_, call, input) = From("todo_write", "plan", """{"todos":[{"content":"A","status":"completed"},{"content":"B","status":"pending"}]}""");

        Assert.Equal(ToolKind.Todo, call.Kind);
        Assert.Equal(["A", "B"], input["todos"]!.AsArray().Select(t => t!["content"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("C:/src/a.cs", @"C:\src\a.cs")]
    [InlineData("/src/a.cs", "/src/a.cs")]
    [InlineData(null, null)]
    public void A_path_is_as_the_system_writes_it(string? path, string? expected) => Assert.Equal(expected, GrokToolCalls.PathOf(path));

    [Theory]
    [InlineData(null, "default")]
    [InlineData("default", "default")]
    [InlineData("plan", "plan")]
    [InlineData("acceptEdits", "default")]
    [InlineData("codex#plan", "plan")]
    public void Another_agents_mode_is_the_nearest_of_its_two(string? mode, string expected) => Assert.Equal(expected, GrokModes.Normalize(mode));

    [Fact]
    public void Its_models_are_each_listed_once_with_the_one_a_session_starts_on()
    {
        var models = new JsonObject
        {
            ["currentModelId"] = "grok-build",
            ["availableModels"] = new JsonArray(
                new JsonObject { ["modelId"] = "grok-build", ["name"] = "Grok Build", ["description"] = "The default." },
                new JsonObject { ["modelId"] = "grok-build", ["name"] = "Again" },
                new JsonObject { ["modelId"] = "grok-build-fast" }),
        };

        var listed = GrokModels.FromSession(models, "grok-build");

        Assert.Equal([("grok-build", "Grok Build", true), ("grok-build-fast", "grok-build-fast", false)], listed.Select(m => (m.Value, m.DisplayName, m.IsDefault)));
    }

    [Fact]
    public void Each_model_says_what_it_takes_for_reasoning_in_its_meta()
    {
        var state = new JsonObject
        {
            ["currentModelId"] = "grok-build",
            ["availableModels"] = new JsonArray(
                new JsonObject
                {
                    ["modelId"] = "grok-build",
                    ["_meta"] = new JsonObject
                    {
                        ["supportsReasoningEffort"] = true,
                        ["reasoningEfforts"] = new JsonArray("low", new JsonObject { ["id"] = "deep", ["value"] = "high", ["default"] = true }, new JsonObject { ["value"] = "xhigh" }, new JsonObject { ["label"] = "no value" }),
                    },
                },
                new JsonObject { ["modelId"] = "grok-plain", ["_meta"] = new JsonObject { ["supportsReasoningEffort"] = true } },
                new JsonObject { ["modelId"] = "grok-quiet", ["_meta"] = new JsonObject { ["supportsReasoningEffort"] = false, ["reasoningEfforts"] = new JsonArray("low") } },
                new JsonObject { ["modelId"] = "grok-bare" }),
        };

        var listed = GrokModels.FromList(new JsonObject { ["result"] = state });

        Assert.Equal(
            [
                ("grok-build", true, "low,deep,xhigh", "deep", true),
                ("grok-plain", true, "minimal,low,medium,high,xhigh", null, false),
                ("grok-quiet", false, "", null, false),
                ("grok-bare", false, "", null, false),
            ],
            listed.Select(m => (m.Value, m.SupportsEffort, string.Join(',', m.SupportedEffortLevels), m.DefaultEffort, m.IsDefault)));
    }

    [Theory]
    [InlineData("""{"result":null,"error":"boom"}""")]
    [InlineData("""{"error":{"code":-32601,"message":"no"}}""")]
    [InlineData("""{"result":{"currentModelId":"grok-build"}}""")]
    public void A_list_that_failed_or_is_empty_offers_no_models(string reply) =>
        Assert.Empty(GrokModels.FromList(JsonNode.Parse(reply)!.AsObject()));

    [Fact]
    public void A_model_offered_again_keeps_what_was_learned_of_it()
    {
        var known = new[] { new ModelInfo("grok-build", null, "Grok Build", null, true, ["low", "high"]) { IsDefault = true } };
        var offered = new[] { new ModelInfo("grok-build", null, "Grok Build", null, false, []) };

        var merged = Assert.Single(GrokModels.Merge(known, offered));

        Assert.Equal((true, true), (merged.IsDefault, merged.SupportsEffort));
        Assert.Equal(["low", "high"], merged.SupportedEffortLevels);
    }
}
