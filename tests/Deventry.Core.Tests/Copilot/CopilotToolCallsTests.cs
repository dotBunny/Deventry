using System.Text.Json.Nodes;
using Deventry.Core.Copilot;
using Deventry.Core.Sessions;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotToolCallsTests
{
    /// <summary>Copilot CLI 1.0.117's own <c>tool_call</c> updates and permission requests, as ACP sends them.</summary>
    [Theory]
    [InlineData("""{"title":"Creating C:\\Demo\\notes.md","kind":"edit","rawInput":{"path":"C:\\Demo\\notes.md","file_text":"hi"}}""", ToolKind.Write, "Create file")]
    [InlineData("""{"title":"Editing C:\\Demo\\notes.md","kind":"edit","rawInput":{"path":"C:\\Demo\\notes.md","old_str":"hi","new_str":"hello"}}""", ToolKind.Edit, "Edit file")]
    [InlineData("""{"title":"Edit file","rawInput":{"fileName":"C:\\Demo\\notes.md","diff":"--- a\n+++ b\n@@ -1 +1 @@\n-hi\n+hello\n"}}""", ToolKind.Edit, "Edit file")]
    [InlineData("""{"title":"Viewing C:\\Demo\\notes.md","kind":"read","rawInput":{"path":"C:\\Demo\\notes.md","view_range":[5,9]}}""", ToolKind.Read, "Read file")]
    [InlineData("""{"title":"git status","kind":"execute","rawInput":{"command":"git status","description":"Check the tree"}}""", ToolKind.Command, "Shell")]
    [InlineData("""{"title":"Reading shell output","rawInput":{"shellId":"7"}}""", ToolKind.CommandOutput, "Shell output")]
    [InlineData("""{"title":"Searching for 'TODO'","kind":"read","rawInput":{"pattern":"TODO","paths":["C:\\Demo"]}}""", ToolKind.Search, "Search")]
    [InlineData("""{"title":"Finding files matching *.cs","kind":"read","rawInput":{"pattern":"*.cs","paths":["C:\\Demo"]}}""", ToolKind.Find, "Find files")]
    [InlineData("""{"title":"Fetching","kind":"fetch","rawInput":{"url":"https://example.com"}}""", ToolKind.WebFetch, "Fetch")]
    [InlineData("""{"title":"Exploring","kind":"other","rawInput":{"description":"Look around","prompt":"Find the tests","agent_type":"explore","name":"scout"}}""", ToolKind.Agent, "Subagent")]
    [InlineData("""{"title":"spike-echo","kind":"other","rawInput":{"text":"hello"}}""", ToolKind.Mcp, "mcp__spike__echo")]
    [InlineData("""{"title":"Something new","kind":"other","rawInput":{}}""", ToolKind.Other, "Something new")]
    public void A_call_is_read_by_its_input(string json, ToolKind kind, string name)
    {
        var (label, call) = CopilotToolCalls.From(JsonNode.Parse(json)!.AsObject());

        Assert.Equal((kind, name), (call.Kind, label));
        Assert.Equal(name, call.Name);
    }

    [Fact]
    public void A_permissions_diff_keeps_its_hunks_and_a_view_its_first_line()
    {
        var edit = CopilotToolCalls.From(JsonNode.Parse("""{"rawInput":{"fileName":"C:\\Demo\\notes.md","diff":"--- a\n+++ b\n@@ -1 +1 @@\n-hi\n+hello\n"}}""")!.AsObject()).Call;
        var view = CopilotToolCalls.From(JsonNode.Parse("""{"kind":"read","rawInput":{"path":"C:\\Demo\\notes.md","view_range":[5,9]}}""")!.AsObject()).Call;

        Assert.Equal((@"C:\Demo\notes.md", "@@ -1 +1 @@\n-hi\n+hello\n"), (edit.Path, edit.Hunks));
        Assert.Equal(5, view.FromLine);
        Assert.Null(CopilotToolCalls.HunksOf("no hunks here"));
    }

    /// <summary>An MCP tool's title is <c>&lt;server&gt;-&lt;tool&gt;</c>, and its input can look like one of Copilot's own tools'.</summary>
    [Fact]
    public void An_mcp_tools_call_is_split_at_its_servers_name()
    {
        var navigate = CopilotToolCalls.From(JsonNode.Parse("""{"title":"chrome-devtools-navigate_page","kind":"other","rawInput":{"url":"https://example.com"}}""")!.AsObject(), ["chrome-devtools"]).Call;
        var github = CopilotToolCalls.From(JsonNode.Parse("""{"title":"github-mcp-server-get_file_contents","kind":"other","rawInput":{"path":"README.md"}}""")!.AsObject()).Call;

        Assert.Equal((ToolKind.Mcp, "chrome-devtools", "navigate_page"), (navigate.Kind, navigate.McpServer, navigate.McpTool));
        Assert.Equal(("mcp__github-mcp-server__get_file_contents", "github-mcp-server"), (github.Name, github.McpServer));
    }
}
