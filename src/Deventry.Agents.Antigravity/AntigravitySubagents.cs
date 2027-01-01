using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Antigravity's subagents (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"). Their calls come on the tab's session
/// with the subagent's own conversation id before the call's (<c>&lt;id&gt;:call-6</c>), and nothing else of theirs does. The
/// call that starts one ends at once and doesn't say which it started, so a subagent is the one whose call hasn't got one
/// yet; of several, the one with its type and role, which <c>agy</c> keeps in a file for each.
/// </summary>
internal sealed class AntigravitySubagents : AcpSubagents
{
    /// <summary>A call that starts a subagent, which none has been placed under yet.</summary>
    private sealed record Launch(string CallId, string? Type, string? Role);

    private readonly List<Launch> _waiting = [];
    private readonly Dictionary<string, string?> _parents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    /// <summary>An earlier conversation's, whose calls have all ended: one that has can still be a subagent's.</summary>
    public bool IsReplay { get; init; }

    /// <summary>Where <c>agy</c> keeps a file for each of the session's subagents; null when unknown.</summary>
    public string? Folder { get; set; }

    public override string? AgentOf(JsonObject update) =>
        update.GetString("toolCallId") is { } id && id.LastIndexOf(':') is > 0 and var end ? id[..end] : null;

    /// <summary>The call that started a subagent, settled the first time something of its comes.</summary>
    public override string? ParentOf(string agentId)
    {
        if (_parents.TryGetValue(agentId, out var parent))
        {
            return parent;
        }
        var launch = _waiting.Count == 1 ? _waiting[0]
            : _waiting.Count > 1 && Describe(agentId) is var (type, role) ? _waiting.FirstOrDefault(w => w.Role == role && w.Type == type)
            : null;
        if (launch is not null)
        {
            _waiting.Remove(launch);
        }
        return _parents[agentId] = launch?.CallId;
    }

    public override void Called(ToolUseBlock block)
    {
        if (block.Call.Kind == ToolKind.Agent)
        {
            _waiting.Add(new Launch(block.Id, block.Call.SubagentType, block.Input.GetString("Role")));
            _running.Add(block.Id);
        }
    }

    /// <summary>A subagent works on once its call has its result, which only says it started.</summary>
    public override bool GoesOnAfter(string toolCallId) => _running.Contains(toolCallId);

    public override void Ended(string toolCallId)
    {
        _running.Remove(toolCallId);
        if (!IsReplay)
        {
            _waiting.RemoveAll(w => w.CallId == toolCallId);
        }
    }

    /// <summary>A session's <see cref="Folder"/>, in Antigravity's; null for an id that isn't one.</summary>
    public static string? FolderFor(string dataFolder, string sessionId) =>
        Guid.TryParse(sessionId, out _) ? Path.Combine(dataFolder, "brain", sessionId, ".system_generated", "subagents") : null;

    /// <summary>What <c>agy</c> keeps of a subagent: its type and its role. Undocumented, so null when it isn't as it was.</summary>
    private (string? Type, string? Role)? Describe(string agentId)
    {
        // It names a file here: nothing that isn't an id.
        if (Folder is not { } folder || !Guid.TryParse(agentId, out _))
        {
            return null;
        }
        try
        {
            using var reader = new StreamReader(SharedFile.OpenRead(Path.Combine(folder, agentId + ".json")));
            return JsonTree.ParseObject(reader.ReadToEnd())?.GetObject("subagentDescriptor") is { } described
                ? (described.GetString("typeName"), described.GetString("role"))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
