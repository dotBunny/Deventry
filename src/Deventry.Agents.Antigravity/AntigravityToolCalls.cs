using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Threads;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Antigravity's tool calls as Deventry's (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"). Each names its tool
/// (<c>name</c>) and has its arguments (<c>args</c>), which ACP leaves out; one Deventry doesn't know is read by its
/// <c>kind</c>, and shown by its title.
/// </summary>
internal static class AntigravityToolCalls
{
    // Antigravity's own names for its tools. Tracked in compat/antigravity-surface.yaml.
    public const string WriteTool = "write_file";
    public const string EditTool = "edit_file";
    public const string CommandTool = "run_command";
    public const string SubagentTool = "invoke_subagent";
    public const string QuestionTool = "ask_question";
    public const string StepsTool = "update_steps";

    /// <summary>The tools that start subagents, or make one to start: what's refused while they're turned off.</summary>
    public static IReadOnlyList<string> SubagentTools { get; } = [SubagentTool, "define_subagent", "swarm", "run_workflow"];

    // What the conversation calls them, as it does the other agents'.
    public const string ReadFile = "Read file";
    public const string WriteFile = "Write file";
    public const string EditFile = "Edit file";
    public const string Shell = "Shell";
    public const string ShellOutput = "Shell output";
    public const string WebSearch = "Web search";
    public const string Fetch = "Fetch";
    public const string Search = "Search";
    public const string Subagent = "Subagent";
    public const string Question = "Question";

    /// <summary>An ACP <c>ToolCall</c>, an update's or a permission request's, as Deventry's: its label, what it does, and its input.</summary>
    public static (string Name, ToolCall Call, JsonObject Input) From(JsonObject toolCall)
    {
        var tool = toolCall.GetString("name") ?? "";
        var args = toolCall.GetObject("args") ?? toolCall.GetObject("rawInput") ?? [];
        var path = PathOf(args.GetString("Path"));
        switch (tool)
        {
            case "read_file":
                return (ReadFile, new ToolCall(ToolKind.Read, ReadFile) { Path = path, FromLine = args.GetLong("StartLine") is > 1 and var line ? (int)line : null }, args);
            case WriteTool when args.GetBool("Append") == true:
                return (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, OldText = "", NewText = args.GetString("Content") ?? "", IsAgentsOwnFile = IsArtifact(args) }, args);
            case WriteTool:
                return (WriteFile, new ToolCall(ToolKind.Write, WriteFile) { Path = path, Content = args.GetString("Content") ?? "", IsAgentsOwnFile = IsArtifact(args) }, args);
            case EditTool:
                var (before, after) = TextsOf(args);
                return (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, OldText = before, NewText = after, IsAgentsOwnFile = IsArtifact(args) }, args);
            case CommandTool:
                return (Shell, new ToolCall(ToolKind.Command, Shell) { Command = args.GetString("CommandLine") ?? toolCall.GetString("title"), Description = args.GetString("toolSummary") }, args);
            case "manage_task":
                return (ShellOutput, new ToolCall(ToolKind.CommandOutput, ShellOutput) { Description = args.GetString("Action") }, args);
            case "search_web":
                return (WebSearch, new ToolCall(ToolKind.WebSearch, WebSearch) { Query = args.GetString("query") }, args);
            case StepsTool:
                return (AcpTodos.Tool, new ToolCall(ToolKind.Todo, AcpTodos.Tool), AcpTodos.Input(StepsOf(args)));
            case QuestionTool:
                return (Question, new ToolCall(ToolKind.Question, Question), QuestionInput(args));
            case SubagentTool:
                return (Subagent, new ToolCall(ToolKind.Agent, Subagent)
                {
                    SubagentType = args.GetString("TypeName"),
                    Description = args.GetString("Role") ?? args.GetString("TypeName"),
                    Prompt = args.GetString("Prompt"),
                }, args);
            case AntigravityTools.SendMessage:
                // A thread's message to a sub-thread, shown as Claude Code's SendMessage is (DESIGN.md §18, "Threads").
                return (SendMessageCall.ToolName, new ToolCall(ToolKind.Other, SendMessageCall.ToolName), args);
            case "call_mcp_tool" when args.GetString("ServerName") is { Length: > 0 } server && args.GetString("ToolName") is { Length: > 0 } serverTool:
                return Mcp(server, serverTool, args.GetObject("Arguments") ?? []);
            // One of a server whose tools are given to the model under their own names.
            case var _ when tool.StartsWith("mcp_", StringComparison.Ordinal) && tool.IndexOf('_', 4) is > 4 and var end && end < tool.Length - 1:
                return Mcp(tool[4..end], tool[(end + 1)..], args);
        }
        return ByKind(tool, toolCall, args, path);
    }

    /// <summary>A tool Deventry doesn't know, by what kind of call ACP says it is.</summary>
    private static (string Name, ToolCall Call, JsonObject Input) ByKind(string tool, JsonObject toolCall, JsonObject args, string? path)
    {
        path ??= PathOf(toolCall.GetArray("locations")?.OfType<JsonObject>().Select(l => l.GetString("path")).FirstOrDefault(p => p is not null));
        var diff = DiffOf(toolCall);
        var title = toolCall.GetString("title") is { Length: > 0 } said ? said : tool.Length > 0 ? tool : "Tool";
        return toolCall.GetString("kind") switch
        {
            "read" when path is not null => (ReadFile, new ToolCall(ToolKind.Read, ReadFile) { Path = path }, args),
            "edit" when diff is not null => (EditFile, new ToolCall(ToolKind.Edit, EditFile) { Path = path, OldText = diff.GetString("oldText") ?? "", NewText = diff.GetString("newText") ?? "" }, args),
            "search" => (Search, new ToolCall(ToolKind.Search, Search) { Pattern = args.GetString("Query") ?? args.GetString("query") ?? title, Where = path }, args),
            "fetch" when (args.GetString("Url") ?? args.GetString("url")) is { } url => (Fetch, new ToolCall(ToolKind.WebFetch, Fetch) { Url = url }, args),
            "execute" when args.GetString("CommandLine") is { } command => (Shell, new ToolCall(ToolKind.Command, Shell) { Command = command }, args),
            // Its own name says more than "Run swarm" does.
            _ => (tool.Length > 0 ? tool : title, new ToolCall(ToolKind.Other, tool.Length > 0 ? tool : title) { Path = path }, args),
        };
    }

    private static (string Name, ToolCall Call, JsonObject Input) Mcp(string server, string tool, JsonObject arguments)
    {
        var name = $"mcp__{server}__{tool}";
        return (name, new ToolCall(ToolKind.Mcp, name) { McpServer = server, McpTool = tool }, arguments);
    }

    /// <summary>An edit's text before and after: its one replacement, or its several, one after the other.</summary>
    private static (string Before, string After) TextsOf(JsonObject args)
    {
        if (args.GetArray("Edits") is not { Count: > 0 } several)
        {
            return (args.GetString("Target") ?? "", args.GetString("Replacement") ?? "");
        }
        var edits = several.OfType<JsonObject>().ToArray();
        return (string.Join("\n", edits.Select(e => e.GetString("Target"))), string.Join("\n", edits.Select(e => e.GetString("Replacement"))));
    }

    /// <summary>
    /// The plan's steps, for the pinned to-do list, which has no word for one that was skipped or failed: it's over, and its
    /// title says how.
    /// </summary>
    private static IEnumerable<(string? Title, string? Status)> StepsOf(JsonObject args) =>
        args.GetArray("steps")?.OfType<JsonObject>().Select(step => (step.GetString("title"), step.GetString("status")) switch
        {
            (var title, "done") => (title, "completed"),
            (var title, "skipped") => ($"{title} (skipped)", "completed"),
            (var title, "failed") => ($"{title} (failed)", "completed"),
            var other => other,
        }) ?? [];

    /// <summary>A question call's questions, as a question card and its tile read them.</summary>
    private static JsonObject QuestionInput(JsonObject args) => new()
    {
        ["questions"] = new JsonArray([.. (args.GetArray("questions")?.OfType<JsonObject>() ?? []).Select(q => (JsonNode)new JsonObject
        {
            ["question"] = q.GetString("question"),
            ["multiSelect"] = q.GetBool("is_multi_select") == true,
            ["options"] = new JsonArray([.. q.GetStringList("options").Select(o => (JsonNode)new JsonObject { ["label"] = o })]),
        })]),
    };

    /// <summary>A file Antigravity writes for the user in a folder of its own, such as a plan, rather than in the project.</summary>
    public static bool IsArtifact(JsonObject args) => args.GetObject("ArtifactMetadata") is not null;

    /// <summary>An artifact it wants the user's word on before it goes on: a plan.</summary>
    public static bool AsksForFeedback(JsonObject args) => args.GetObject("ArtifactMetadata")?.GetBool("RequestFeedback") == true;

    /// <summary>A call's diff: a finished edit's has the whole file, before and after.</summary>
    public static JsonObject? DiffOf(JsonObject toolCall) =>
        toolCall.GetArray("content")?.OfType<JsonObject>().FirstOrDefault(c => c.GetString("type") == "diff");

    /// <summary>
    /// A path as the system writes it: a finished call's starts with a slash before the drive on Windows
    /// (<c>/C:/src/a.cs</c>), and a model's may have either kind of slash there.
    /// </summary>
    public static string? PathOf(string? path)
    {
        if (path is not { Length: > 0 })
        {
            return null;
        }
        if (path.Length > 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':' && path[3] is '/' or '\\')
        {
            path = path[1..];
        }
        var hasDrive = path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
        return hasDrive ? path.Replace('/', '\\') : path;
    }
}
