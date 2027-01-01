using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Acp;

/// <summary>
/// Which subagent an ACP update is from, and the call that started it. ACP says neither, so an agent that has subagents
/// derives its own from how it marks their updates; this one is for an agent without any. Each is used by one thread at a
/// time: the session's, under its lock, or a replay's.
/// </summary>
public class AcpSubagents
{
    /// <summary>The subagent an update is from; null for the session's own agent.</summary>
    public virtual string? AgentOf(JsonObject update) => null;

    /// <summary>The call that started a subagent, which its work is grouped under; null when that can't be told.</summary>
    public virtual string? ParentOf(string agentId) => null;

    /// <summary>A subagent the turn waits for is working, whose context usage arrives as the session's.</summary>
    public virtual bool InForeground => false;

    /// <summary>A turn started.</summary>
    public virtual void TurnStarted()
    {
    }

    /// <summary>A call was made.</summary>
    public virtual void Called(ToolUseBlock block)
    {
    }

    /// <summary>The call's subagent works on once the call has its result, so the call is shown running until the turn ends.</summary>
    public virtual bool GoesOnAfter(string toolCallId) => false;

    /// <summary>A call has its result.</summary>
    public virtual void Ended(string toolCallId)
    {
    }

    /// <summary>The call's subagents stopped: their replies, whole.</summary>
    public virtual IReadOnlyList<AssistantMessage> Finished(string toolCallId, string? model) => [];

    /// <summary>A subagent's reply so far, kept to give its group whole.</summary>
    public virtual void Add(string agentId, string text, bool thinking)
    {
    }

    /// <summary>A subagent's reply so far, as its message, before it makes a call; null when it has none.</summary>
    public virtual AssistantMessage? Flush(string agentId, string? model) => null;
}
