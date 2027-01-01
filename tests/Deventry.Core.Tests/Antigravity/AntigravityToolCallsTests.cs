using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>Antigravity's calls as Deventry's, its models and modes, and which subagent is which.</summary>
public sealed class AntigravityToolCallsTests
{
    private static (string Name, ToolCall Call, JsonObject Input) From(string tool, string args, string? kind = null, string? title = null)
    {
        var call = DemoAntigravity.Call("call-1", tool, kind ?? "other", title ?? $"Run {tool}", JsonNode.Parse(args)!.AsObject());
        return AntigravityToolCalls.From(call);
    }

    [Theory]
    [InlineData("read_file", """{"Path":"/src/a.cs","StartLine":40}""", ToolKind.Read)]
    [InlineData("write_file", """{"Path":"/src/a.cs","Content":"x"}""", ToolKind.Write)]
    [InlineData("write_file", """{"Path":"/src/a.cs","Content":"x","Append":true}""", ToolKind.Edit)]
    [InlineData("edit_file", """{"Path":"/src/a.cs","Target":"x","Replacement":"y"}""", ToolKind.Edit)]
    [InlineData("run_command", """{"CommandLine":"ls"}""", ToolKind.Command)]
    [InlineData("manage_task", """{"Action":"status"}""", ToolKind.CommandOutput)]
    [InlineData("search_web", """{"query":"ACP"}""", ToolKind.WebSearch)]
    [InlineData("update_steps", """{"steps":[]}""", ToolKind.Todo)]
    [InlineData("ask_question", """{"questions":[]}""", ToolKind.Question)]
    [InlineData("invoke_subagent", """{"TypeName":"self","Role":"Reader"}""", ToolKind.Agent)]
    [InlineData("swarm", "{}", ToolKind.Other)]
    public void Each_tool_is_known_by_its_name(string tool, string args, ToolKind kind) => Assert.Equal(kind, From(tool, args).Call.Kind);

    [Fact]
    public void A_call_has_what_its_arguments_say()
    {
        Assert.Equal(("/src/a.cs", 40), (From("read_file", """{"Path":"/src/a.cs","StartLine":40}""").Call.Path, From("read_file", """{"Path":"/src/a.cs","StartLine":40}""").Call.FromLine));
        var edits = From("edit_file", """{"Path":"/src/a.cs","Edits":[{"Target":"a","Replacement":"b"},{"Target":"c","Replacement":"d"}]}""").Call;
        Assert.Equal(("a\nc", "b\nd"), (edits.OldText, edits.NewText));
        var agent = From("invoke_subagent", """{"TypeName":"self","Role":"Reader","Prompt":"Read it"}""").Call;
        Assert.Equal(("self", "Reader", "Read it"), (agent.SubagentType, agent.Description, agent.Prompt));
        Assert.True(From("write_file", """{"Path":"/brain/plan.md","Content":"x","ArtifactMetadata":{"RequestFeedback":true}}""").Call.IsAgentsOwnFile);
        Assert.False(From("write_file", """{"Path":"/src/a.cs","Content":"x"}""").Call.IsAgentsOwnFile);
    }

    [Fact]
    public void Its_steps_are_the_to_do_list_with_what_was_skipped_or_failed_said()
    {
        var todos = From("update_steps", """{"steps":[{"title":"A","status":"done"},{"title":"B","status":"in_progress"},{"title":"C","status":"pending"},{"title":"D","status":"skipped"},{"title":"E","status":"failed"}]}""").Input["todos"]!.AsArray();

        Assert.Equal([("A", "completed"), ("B", "in_progress"), ("C", "pending"), ("D (skipped)", "completed"), ("E (failed)", "completed")],
            todos.Select(t => (t!["content"]!.GetValue<string>(), t["status"]!.GetValue<string>())));
    }

    [Theory]
    [InlineData("call_mcp_tool", """{"ServerName":"github","ToolName":"get_issue","Arguments":{"n":1}}""")]
    [InlineData("mcp_github_get_issue", """{"n":1}""")]
    public void An_MCP_servers_tool_says_whose_it_is(string tool, string args)
    {
        var (name, call, input) = From(tool, args);

        Assert.Equal(("mcp__github__get_issue", ToolKind.Mcp, "github", "get_issue", 1), (name, call.Kind, call.McpServer, call.McpTool, input["n"]!.GetValue<int>()));
    }

    [Theory]
    [InlineData("find_things", "search", """{"Query":"x"}""", ToolKind.Search, "Search")]
    [InlineData("read_page", "fetch", """{"Url":"https://example.com"}""", ToolKind.WebFetch, "Fetch")]
    [InlineData("run_it", "execute", """{"CommandLine":"ls"}""", ToolKind.Command, "Shell")]
    [InlineData("new_tool", "other", "{}", ToolKind.Other, "new_tool")]
    public void One_Deventry_doesnt_know_goes_by_its_kind(string tool, string acpKind, string args, ToolKind kind, string name)
    {
        var (label, call, _) = From(tool, args, acpKind);

        Assert.Equal((name, kind), (label, call.Kind));
    }

    [Theory]
    [InlineData("/C:/src/a.cs", @"C:\src\a.cs")]
    [InlineData("C:/src/a.cs", @"C:\src\a.cs")]
    [InlineData("/src/a.cs", "/src/a.cs")]
    [InlineData("src/a.cs", "src/a.cs")]
    [InlineData("", null)]
    public void A_path_is_as_the_system_writes_it(string path, string? expected) => Assert.Equal(expected, AntigravityToolCalls.PathOf(path));

    [Theory]
    [InlineData(null, AntigravityModes.Ask)]
    [InlineData("default", AntigravityModes.Ask)]
    [InlineData("accept-edits", AntigravityModes.AcceptEdits)]
    [InlineData("acceptEdits", AntigravityModes.AcceptEdits)]
    [InlineData("bypassPermissions", AntigravityModes.AcceptEdits)]
    [InlineData("full-access", AntigravityModes.AcceptEdits)]
    [InlineData("read-only", AntigravityModes.Ask)]
    [InlineData("plan", AntigravityModes.Plan)]
    [InlineData("https://agentclientprotocol.com/protocol/session-modes#plan", AntigravityModes.Plan)]
    [InlineData("https://agentclientprotocol.com/protocol/session-modes#autopilot", AntigravityModes.AcceptEdits)]
    public void Another_agents_mode_becomes_its_nearest(string? mode, string expected) => Assert.Equal(expected, AntigravityModes.Normalize(mode));

    [Fact]
    public void What_a_loaded_session_offers_keeps_the_default_known_before()
    {
        ModelInfo Model(string id, bool isDefault = false) => new(id, null, id, null, false, []) { IsDefault = isDefault };

        Assert.Equal([("a", false), ("b", true)], AntigravityModels.Merge([Model("b", true)], [Model("a"), Model("b")]).Select(m => (m.Value, m.IsDefault)));
        Assert.Equal([("a", true), ("b", false)], AntigravityModels.Merge([Model("b", true)], [Model("a", true), Model("b")]).Select(m => (m.Value, m.IsDefault)));
    }

    [Fact]
    public void Two_subagents_are_told_apart_by_what_agy_keeps_of_them()
    {
        using var temp = new TempFolder("deventry-agy-subagents");
        const string Session = "5d0c1c0e-0b52-4a55-9a0b-3f1f7e0a9d11", Reader = "0c6b1a52-7a4e-4e0e-8d4f-111122223333", Writer = "1d7c2b63-8b5f-4f1f-9e5a-444455556666", Stranger = "2e8d3c74-9c6a-4a2a-8f6b-777788889999";
        var subagents = new AntigravitySubagents { Folder = AntigravitySubagents.FolderFor(temp.Path, Session) };
        temp.Write($"brain/{Session}/.system_generated/subagents/{Writer}.json", """{"subagentDescriptor":{"typeName":"self","role":"Writer"}}""");
        temp.Write($"brain/{Session}/.system_generated/subagents/{Reader}.json", """{"subagentDescriptor":{"typeName":"self","role":"Reader"}}""");
        foreach (var (id, role) in new[] { ("call-1", "Reader"), ("call-2", "Writer"), ("call-3", "Tester") })
        {
            var (name, call, input) = From("invoke_subagent", $$"""{"TypeName":"self","Role":"{{role}}"}""");
            subagents.Called(new ToolUseBlock(id, name, input, []) { Call = call });
        }

        Assert.Equal(Writer, subagents.AgentOf(new JsonObject { ["toolCallId"] = $"{Writer}:call-9" }));
        Assert.Null(subagents.AgentOf(new JsonObject { ["toolCallId"] = "call-9" }));
        Assert.Equal(("call-2", "call-1"), (subagents.ParentOf(Writer), subagents.ParentOf(Reader)));
        // The only one left, which nothing needs to describe; and the answer stays.
        Assert.Equal(("call-3", "call-2"), (subagents.ParentOf(Stranger), subagents.ParentOf(Writer)));
        Assert.Null(AntigravitySubagents.FolderFor(temp.Path, "../elsewhere"));
    }
}
