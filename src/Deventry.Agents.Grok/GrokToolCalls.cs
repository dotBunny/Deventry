using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Grok;

/// <summary>
/// Grok Build's tool calls as Deventry's (DESIGN.md §18, "xAI Grok Build, a fifth agent"). Its first <c>tool_call</c> names
/// the tool (<c>title</c> is its wire name) and carries its arguments as the model wrote them (<c>rawInput</c>), with
/// <c>_meta["x.ai/tool"]</c>, the tool's identity: its wire name, its kind, its namespace (<c>mcp</c> for a server's tool)
/// and a few of its arguments under canonical names. A later update gives the typed input and the title as words
/// ("Edit <c>path</c>"). So a call is read by its identity's kind first, then by its wire name, then by the keys of its input.
/// </summary>
internal static class GrokToolCalls
{
    /// <summary>The tool that starts a subagent. Tracked in compat/grok-surface.yaml.</summary>
    public const string SubagentTool = "task";

    /// <summary>What the conversation calls them, as it does the other agents'.</summary>
    public const string ReadFile = "Read file";
    public const string WriteFile = "Write file";
    public const string EditFile = "Edit file";
    public const string DeleteFile = "Delete file";
    public const string MoveFile = "Move file";
    public const string Shell = "Shell";
    public const string Search = "Search";
    public const string FindFiles = "Find files";
    public const string Fetch = "Fetch";
    public const string WebSearch = "Web search";
    public const string Subagent = "Subagent";
    public const string Skill = "Skill";

    /// <summary>The <c>_meta</c> key of a call's identity.</summary>
    public const string IdentityKey = "x.ai/tool";

    /// <summary>An ACP <c>ToolCall</c>, an update's or a permission request's, as Deventry's: its label, what it does, and its input.</summary>
    public static (string Name, ToolCall Call, JsonObject Input) From(JsonObject toolCall)
    {
        var identity = toolCall.GetObject("_meta")?.GetObject(IdentityKey);
        var canonical = identity?.GetObject("input") ?? [];
        var raw = toolCall.GetObject("rawInput") ?? [];
        var tool = identity?.GetString("name") ?? Unquote(toolCall.GetString("title")) ?? "";
        var kind = identity?.GetString("kind") ?? KindOf(tool) ?? toolCall.GetString("kind");
        var path = PathOf(canonical.GetString("path") ?? First(raw, "path", "target_file", "file_path")
            ?? toolCall.GetArray("locations")?.OfType<JsonObject>().Select(l => l.GetString("path")).FirstOrDefault(p => p is not null));
        var diff = DiffOf(toolCall);
        var input = raw.Count > 0 ? raw : canonical;

        if (identity?.GetString("namespace") == "mcp" || tool.StartsWith("mcp__", StringComparison.Ordinal))
        {
            return Mcp(tool, input, toolCall);
        }
        switch (kind)
        {
            case "read":
                return (ReadFile, new ToolCall(ToolKind.Read, ReadFile) { Path = path, FromLine = LineOf(canonical, raw) }, input);
            case "write":
                return (WriteFile, new ToolCall(ToolKind.Write, WriteFile) { Path = path ?? DiffPath(diff), Content = First(raw, "content", "contents", "file_text") ?? diff?.GetString("newText") ?? "" }, input);
            case "edit":
                return (EditFile, new ToolCall(ToolKind.Edit, EditFile)
                {
                    Path = path ?? DiffPath(diff),
                    OldText = First(raw, "old_string", "old_str") ?? diff?.GetString("oldText") ?? "",
                    NewText = First(raw, "new_string", "new_str") ?? diff?.GetString("newText") ?? "",
                }, input);
            case "delete":
                return (DeleteFile, new ToolCall(ToolKind.Delete, DeleteFile) { Path = path }, input);
            case "move":
                return (MoveFile, new ToolCall(ToolKind.Edit, MoveFile) { Path = path, MovedTo = PathOf(First(raw, "destination", "new_path", "to")) }, input);
            case "execute":
                return (Shell, new ToolCall(ToolKind.Command, Shell) { Command = canonical.GetString("command") ?? First(raw, "command", "cmd") ?? CommandOfTitle(toolCall.GetString("title")), Description = canonical.GetString("description") ?? First(raw, "description") }, input);
            case "search":
                return (Search, new ToolCall(ToolKind.Search, Search) { Pattern = canonical.GetString("pattern") ?? First(raw, "pattern", "query"), Where = path ?? PathOf(First(raw, "directory", "target_directory")) }, input);
            case "list_dir" or "list":
                return (FindFiles, new ToolCall(ToolKind.Find, FindFiles) { Where = PathOf(canonical.GetString("directory") ?? First(raw, "target_directory", "directory", "path")) ?? path }, input);
            case "web_fetch":
                return (Fetch, new ToolCall(ToolKind.WebFetch, Fetch) { Url = First(raw, "url") }, input);
            case "web_search":
                return (WebSearch, new ToolCall(ToolKind.WebSearch, WebSearch) { Query = First(raw, "query", "q") }, input);
            case "task":
                return (Subagent, new ToolCall(ToolKind.Agent, Subagent)
                {
                    SubagentType = First(raw, "subagent_type", "agent_type"),
                    Description = First(raw, "description", "name"),
                    Prompt = First(raw, "prompt"),
                }, input);
            case "skill":
                return (Skill, new ToolCall(ToolKind.Skill, Skill) { Skill = First(raw, "skill", "name", "command") }, input);
            case "plan" when raw.GetArray("todos") is { } todos:
                return (AcpTodos.Tool, new ToolCall(ToolKind.Todo, AcpTodos.Tool), AcpTodos.Input(TodosOf(todos)));
        }
        var title = toolCall.GetString("title") is { Length: > 0 } said ? said : tool.Length > 0 ? tool : "Tool";
        var label = tool.Length > 0 ? tool : title;
        return (label, new ToolCall(ToolKind.Other, label) { Path = path }, input);
    }

    /// <summary>The kind of a tool by its wire name, for a call whose identity hasn't come yet.</summary>
    public static string? KindOf(string tool) => tool switch
    {
        "read_file" or "read" => "read",
        "write" or "write_file" => "write",
        "search_replace" or "edit" or "hashline_edit" or "apply_patch" => "edit",
        "delete_file" => "delete",
        "run_terminal_command" or "run_terminal_cmd" or "bash" => "execute",
        "grep" or "glob" or "grep_files" => "search",
        "list_dir" => "list_dir",
        "web_search" => "web_search",
        "web_fetch" => "web_fetch",
        "task" or "Task" or "spawn_subagent" => "task",
        "todo_write" or "todowrite" => "plan",
        "skill" => "skill",
        _ => null,
    };

    /// <summary>A server's tool, named as Claude Code's are (<c>mcp__&lt;server&gt;__&lt;tool&gt;</c>).</summary>
    private static (string Name, ToolCall Call, JsonObject Input) Mcp(string tool, JsonObject input, JsonObject toolCall)
    {
        var parts = tool.StartsWith("mcp__", StringComparison.Ordinal) ? tool[5..].Split("__", 2) : [];
        var (server, name) = parts.Length == 2 ? (parts[0], parts[1]) : ("", tool.Length > 0 ? tool : toolCall.GetString("title") ?? "tool");
        var full = parts.Length == 2 ? tool : $"mcp__{name}";
        return (full, new ToolCall(ToolKind.Mcp, full) { McpServer = server, McpTool = name }, input);
    }

    private static IEnumerable<(string? Title, string? Status)> TodosOf(JsonArray todos) =>
        todos.OfType<JsonObject>().Select(todo => (todo.GetString("content") ?? todo.GetString("title") ?? todo.GetString("description"), todo.GetString("status")));

    private static string? First(JsonObject input, params string[] keys) =>
        keys.Select(key => input.GetString(key)).FirstOrDefault(value => value is { Length: > 0 });

    /// <summary>A read's first line when it doesn't start at the top.</summary>
    private static int? LineOf(JsonObject canonical, JsonObject raw) =>
        (canonical.GetLong("offset") ?? raw.GetLong("offset")) is > 1 and var line ? (int)line : null;

    /// <summary>A call's diff: a finished edit's has the whole change, before and after.</summary>
    public static JsonObject? DiffOf(JsonObject toolCall) =>
        toolCall.GetArray("content")?.OfType<JsonObject>().FirstOrDefault(c => c.GetString("type") == "diff");

    private static string? DiffPath(JsonObject? diff) => PathOf(diff?.GetString("path"));

    /// <summary>The wire name as the first update gives it, which has no spaces: "Edit <c>path</c>" is a later title's.</summary>
    private static string? Unquote(string? title) => title is { Length: > 0 } && !title.Any(char.IsWhiteSpace) ? title : null;

    /// <summary>An execute call's command when only its title says it: <c>Execute `ls`</c>.</summary>
    private static string? CommandOfTitle(string? title) =>
        title is { Length: > 0 } && title.IndexOf('`') is >= 0 and var start && title.LastIndexOf('`') is var end && end > start ? title[(start + 1)..end] : null;

    /// <summary>A path as the system writes it: a model's may have either kind of slash on Windows.</summary>
    public static string? PathOf(string? path)
    {
        if (path is not { Length: > 0 })
        {
            return null;
        }
        var hasDrive = path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
        return hasDrive ? path.Replace('/', '\\') : path;
    }
}
