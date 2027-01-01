using System.Globalization;
using System.Text.Json.Nodes;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Deventry's own hook for an Antigravity tab's calls (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"):
/// <c>agy</c> runs it before a call and waits, so the tab's gates are asked as Claude Code's hooks ask them. It's a command,
/// Deventry's own executable in hook mode, which passes what <c>agy</c> gave it to the tab over a pipe the tab's environment
/// names (<see cref="AgentHookPipe"/>), and prints the tab's answer. <c>agy</c> runs a call whose hook failed or said
/// nothing, so a hook that can't reach its tab refuses.
/// </summary>
public static class AntigravityHooks
{
    /// <summary>The argument that starts Deventry in hook mode, with the seconds it waits for the tab after it.</summary>
    public const string Option = "--antigravity-hook";

    /// <summary>The variable in an Antigravity tab's environment that names the pipe to the tab.</summary>
    public const string PipeVariable = "DEVENTRY_ANTIGRAVITY_HOOK_PIPE";

    /// <summary>How long <c>agy</c> waits for the hook, for a gate that doesn't say.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Before <c>agy</c>'s time is up, the helper gives up on the tab and refuses.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(3);

    /// <summary>What the agent reads when the tab didn't answer.</summary>
    public const string NoAnswer = "Deventry didn't answer in time, so this call wasn't allowed to run. Try it again.";

    /// <summary>What the agent reads when it tries to change Deventry's own files for the session.</summary>
    public const string OwnFolder = "This folder is Deventry's own for this session: its files can't be changed.";

    /// <summary>Deventry at <paramref name="executable"/> in hook mode, waiting <paramref name="timeout"/> less the margin.</summary>
    /// <exception cref="ArgumentException">The path can't go in a command as it is.</exception>
    public static string Command(string executable, TimeSpan timeout) => ApiKeyHelper.IsSafePath(executable)
        ? string.Create(CultureInfo.InvariantCulture, $"\"{executable}\" {Option} {(int)(timeout - Margin).TotalSeconds}")
        : throw new ArgumentException($"Deventry's path can't go in a command as it is: {executable}", nameof(executable));

    /// <summary>Deventry was started as the hook: how long it waits for the tab. Null when it wasn't.</summary>
    public static TimeSpan? WaitIn(IReadOnlyList<string> args) =>
        args is [Option, var seconds] && int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var wait) && wait > 0
            ? TimeSpan.FromSeconds(wait)
            : null;

    /// <summary>
    /// The helper's side: passes the hook's input to the tab, and returns the tab's answer. With no tab to ask, or none
    /// answering in time, it refuses the call.
    /// </summary>
    public static async Task<string> RelayAsync(string input, string? pipeName, TimeSpan wait, TimeProvider time, CancellationToken cancellationToken = default) =>
        await AgentHookRelay.AskAsync(input, pipeName, wait, time, cancellationToken).ConfigureAwait(false) ?? Deny(NoAnswer).ToJsonString();

    private static JsonObject Deny(string reason) => new() { ["decision"] = "deny", ["reason"] = reason };

    /// <summary>
    /// The session's <c>hooks.json</c>: the hook for edits, which also keeps the agent out of Deventry's own folder, and for
    /// whatever else <paramref name="gates"/> hold.
    /// </summary>
    public static JsonObject Configuration(string executable, IReadOnlyList<ToolGate> gates)
    {
        var groups = new JsonArray();
        foreach (var kind in Held.Where(kind => kind == ToolGateKind.FileChange || gates.Any(g => g.Kind == kind)))
        {
            var timeout = TimeoutOf(kind, gates);
            groups.Add(new JsonObject
            {
                // A regular expression on the tool's name.
                ["matcher"] = $"^({string.Join('|', ToolsOf(kind))})$",
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = Command(executable, timeout),
                    ["timeout"] = (int)timeout.TotalSeconds,
                }),
            });
        }
        return new JsonObject { ["deventry"] = new JsonObject { ["PreToolUse"] = groups } };
    }

    /// <summary>The kinds of call the hook can hold.</summary>
    public static IReadOnlyList<ToolGateKind> Held { get; } = [ToolGateKind.FileChange, ToolGateKind.Command, ToolGateKind.Subagent];

    private static IReadOnlyList<string> ToolsOf(ToolGateKind kind) => kind switch
    {
        ToolGateKind.FileChange => [AntigravityToolCalls.WriteTool, AntigravityToolCalls.EditTool],
        ToolGateKind.Command => [AntigravityToolCalls.CommandTool],
        ToolGateKind.Subagent => AntigravityToolCalls.SubagentTools,
        _ => [],
    };

    private static TimeSpan TimeoutOf(ToolGateKind kind, IReadOnlyList<ToolGate> gates) =>
        gates.Where(g => g.Kind == kind).Select(g => g.Timeout ?? DefaultTimeout).Append(DefaultTimeout).Max();

    /// <summary>
    /// The tab's side: what it says about the call <c>agy</c> is about to run. Each gate for its kind is asked in turn, and
    /// one that refuses is the answer.
    /// </summary>
    /// <param name="ownFolder">Deventry's folder for the session.</param>
    /// <param name="input">What <c>agy</c> gave the hook.</param>
    internal static async Task<JsonObject> AnswerAsync(string ownFolder, IReadOnlyList<ToolGate> gates, JsonObject input, CancellationToken cancellationToken)
    {
        var toolCall = input.GetObject("toolCall") ?? [];
        var tool = toolCall.GetString("name") ?? "";
        var args = toolCall.GetObject("args");
        // A matcher of agy's could take more than it says.
        if (Held.Where(k => ToolsOf(k).Contains(tool, StringComparer.Ordinal)).Select(k => (ToolGateKind?)k).FirstOrDefault() is not { } kind)
        {
            return [];
        }
        var path = kind == ToolGateKind.FileChange ? FullPath(args?.GetString("Path"), input.GetString("cwd")) : null;
        if (path is not null)
        {
            if (IsIn(path, ownFolder))
            {
                return Deny(OwnFolder);
            }
            // Its own plans and notes are nobody's to check out.
            if (FullPath(input.GetString("artifactDirectoryPath"), null) is { } artifacts && IsIn(path, artifacts))
            {
                return [];
            }
        }
        var conversation = input.GetString("conversationId");
        var fromSubagent = input.GetString("rootConversationId") is { } root && root != conversation;
        // As ACP names the call.
        var callId = toolCall.GetString("id") is { } id ? fromSubagent ? $"{conversation}:{id}" : id : null;
        var budget = TimeoutOf(kind, gates) - Margin;
        foreach (var gate in gates.Where(g => g.Kind == kind))
        {
            var call = new PendingToolCall(tool, args, callId, path is null ? [] : [path],
                kind == ToolGateKind.Command ? args?.GetString("CommandLine") : null, budget, fromSubagent, input);
            var decision = await gate.Decide(call, cancellationToken).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                return Deny(decision.Reason is { Length: > 0 } reason ? reason : "Deventry refused this call.");
            }
        }
        return [];
    }

    private static string? FullPath(string? path, string? folder)
    {
        if (AntigravityToolCalls.PathOf(path) is not { } native || native.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }
        return Path.IsPathFullyQualified(native) ? Path.GetFullPath(native)
            : AntigravityToolCalls.PathOf(folder) is { } from && Path.IsPathFullyQualified(from) ? Path.GetFullPath(native, from)
            : null;
    }

    private static bool IsIn(string path, string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var comparison = ChangedFiles.PlatformPathComparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.Equals(root, comparison) || path.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }
}
