using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Core.Agents;

/// <summary>How a turn ended, whichever its agent (<see cref="ResultMessage.Outcome"/>).</summary>
public enum TurnOutcome
{
    /// <summary>It finished: its reply is the agent's last word.</summary>
    Completed,

    /// <summary>The user stopped it.</summary>
    Stopped,

    /// <summary>It failed: the agent says why.</summary>
    Failed,
}

/// <summary>
/// The session events an agent's session publishes (<see cref="IAgentSession.Events"/>), made the way the conversation,
/// Changed files and the token breakdown read them (DESIGN.md §13, "Agents as plugins"). The events are Claude Code's
/// messages, which every agent's session speaks: these make them from an agent's own words, so a session that isn't Claude
/// Code's doesn't write Claude Code's JSON itself.
/// </summary>
/// <remarks>
/// A session publishes, at the least: <see cref="StateChanged"/> as it starts, works and idles; for each turn
/// <see cref="TurnStarted"/>, the reply as <see cref="TextDelta"/>s and an <see cref="AssistantMessageReceived"/>, each tool
/// call as an <see cref="AssistantMessageReceived"/> and its result as a <see cref="ToolResultsReceived"/>, and last a
/// <see cref="TurnCompleted"/>; and <see cref="SessionExited"/> once its process has gone. Thinking, permission requests,
/// questions and the rest are as the agent has them.
/// </remarks>
public static class AgentEvents
{
    /// <summary>A turn's end: how it ended, its reply or why it failed, what its calls used, and how long it took, which its card shows.</summary>
    public static TurnCompleted TurnEnded(TurnOutcome outcome, string? reply, string? error, string? sessionId, ModelUsageTotals usage, JsonObject? raw = null,
        TimeSpan? duration = null)
    {
        raw ??= [];
        if (duration is { } took)
        {
            raw["duration_ms"] = Math.Round(took.TotalMilliseconds);
        }
        return new(outcome switch
        {
            TurnOutcome.Stopped => new ResultMessage("error_during_execution", true, null, ResultMessage.Stopped, sessionId, null, null, null, raw),
            TurnOutcome.Failed => new ResultMessage("error_during_execution", true, error, "error", sessionId, null, null, null, raw),
            _ => new ResultMessage("success", false, reply, null, sessionId, null, null, null, raw),
        }, usage);
    }

    /// <summary>The agent's reply, or a subagent's under <paramref name="parent"/>, its call to start it.</summary>
    /// <param name="uuid">The id a copy can go on from after it (<see cref="AgentLaunch.ResumeAt"/>), for an agent that gives one.</param>
    public static AssistantMessageReceived Reply(string text, string? model, string? parent = null, string? uuid = null) =>
        new(new AssistantMessage(null, model, [new TextBlock(text, new JsonObject { ["type"] = "text", ["text"] = text })], parent, null,
            uuid is null ? new JsonObject { ["type"] = "assistant" } : new JsonObject { ["type"] = "assistant", ["uuid"] = uuid }));

    /// <summary>A tool call: its id, the name the agent gives it, its input, and what Deventry reads of it.</summary>
    public static AssistantMessageReceived ToolUse(string id, string name, ToolCall call, JsonObject input, string? model, string? parent = null) =>
        new(new AssistantMessage(id, model,
            [new ToolUseBlock(id, name, input, new JsonObject { ["type"] = "tool_use", ["id"] = id, ["name"] = name, ["input"] = input.DeepClone() }) { Call = call }],
            parent, null, new JsonObject { ["type"] = "assistant" }));

    /// <summary>A tool call's result, by the call's id: its text, and whether it failed.</summary>
    public static ToolResultsReceived ToolResult(string id, string text, bool failed, string? parent = null) =>
        new(new UserMessage([new ToolResultBlock(id, text, failed, new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = text, ["is_error"] = failed })],
            null, parent, new JsonObject { ["type"] = "user" }));
}
