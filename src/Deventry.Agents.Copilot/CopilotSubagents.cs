using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>
/// Which subagent a Copilot update is from, and the call that started it (DESIGN.md §18, "GitHub Copilot CLI, through
/// ACP"). Copilot sends a subagent's updates in its parent's session, tagged with the subagent's id in
/// <c>_meta["github.com/copilot"].agentId</c>, and its <c>subagent.started</c> event names the <c>task</c> call that
/// started it.
/// </summary>
internal sealed class CopilotSubagents : AcpSubagents
{
    private readonly Dictionary<string, string> _parents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _foreground = new(StringComparer.Ordinal);
    private readonly List<string> _open = [];
    private readonly Dictionary<string, (StringBuilder Thinking, StringBuilder Text)> _pending = new(StringComparer.Ordinal);

    /// <summary>The subagent an update is from, or null for the session's own agent.</summary>
    public override string? AgentOf(JsonObject update) =>
        update.GetObject("_meta")?.GetObject("github.com/copilot")?.GetString("agentId");

    /// <summary>Whether a subagent the turn waits for is working. Its context usage arrives as the session's.</summary>
    public override bool InForeground => _foreground.Count > 0;

    /// <summary>Copilot started a subagent for a call (<c>subagent.started</c>).</summary>
    public void Started(string agentId, string toolCallId, bool background)
    {
        _parents[agentId] = toolCallId;
        if (!background)
        {
            _foreground.Add(agentId);
        }
    }

    /// <summary>The call's subagents stopped (<c>subagent.completed</c> or <c>failed</c>): their replies, whole.</summary>
    public override IReadOnlyList<AssistantMessage> Finished(string toolCallId, string? model)
    {
        var replies = new List<AssistantMessage>();
        foreach (var agentId in _parents.Where(p => p.Value == toolCallId).Select(p => p.Key).ToArray())
        {
            _foreground.Remove(agentId);
            if (Flush(agentId, model) is { } reply)
            {
                replies.Add(reply);
            }
        }
        return replies;
    }

    /// <summary>A turn started: no subagent of the last one is still working.</summary>
    public override void TurnStarted() => _foreground.Clear();

    /// <summary>A call was made. A subagent's call stays open until its result.</summary>
    public override void Called(ToolUseBlock block)
    {
        if (block.Call.Kind == ToolKind.Agent)
        {
            _open.Add(block.Id);
        }
    }

    /// <summary>A call has its result.</summary>
    public override void Ended(string toolCallId) => _open.Remove(toolCallId);

    /// <summary>
    /// The call that started a subagent: the one Copilot named, or, when it didn't (a replay has no
    /// <c>subagent.started</c>), the one subagent call open. Null when that can't be told.
    /// </summary>
    public override string? ParentOf(string agentId) =>
        _parents.TryGetValue(agentId, out var parent) ? parent : _open.Count == 1 ? _open[0] : null;

    /// <summary>A subagent's reply so far, kept to give its group whole when it makes a call or stops.</summary>
    public override void Add(string agentId, string text, bool thinking)
    {
        if (!_pending.TryGetValue(agentId, out var pending))
        {
            pending = (new StringBuilder(), new StringBuilder());
            _pending[agentId] = pending;
        }
        (thinking ? pending.Thinking : pending.Text).Append(text);
    }

    /// <summary>A subagent's reply so far, as its message, or null when it has none.</summary>
    public override AssistantMessage? Flush(string agentId, string? model)
    {
        if (!_pending.Remove(agentId, out var pending) || ParentOf(agentId) is not { } parent)
        {
            return null;
        }
        var content = new List<ContentBlock>();
        if (pending.Thinking.Length > 0)
        {
            content.Add(new ThinkingBlock(pending.Thinking.ToString(), new JsonObject { ["type"] = "thinking" }));
        }
        if (pending.Text.Length > 0)
        {
            var text = pending.Text.ToString();
            content.Add(new TextBlock(text, new JsonObject { ["type"] = "text", ["text"] = text }));
        }
        return content.Count == 0 ? null : new AssistantMessage(null, model, content, parent, null, new JsonObject { ["type"] = "assistant" });
    }
}
