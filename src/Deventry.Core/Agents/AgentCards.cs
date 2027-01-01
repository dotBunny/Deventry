using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Core.Agents;

/// <summary>
/// The question and plan cards of an agent that isn't Claude Code, which the conversation draws as Claude Code's (DESIGN.md
/// §18, "Modes"): made from the agent's own words, and what the user's answer to one says.
/// </summary>
public static class AgentCards
{
    /// <summary>The name a question card goes by, as Claude Code's clarifying questions do.</summary>
    public const string QuestionTool = "AskUserQuestion";

    /// <summary>The name a plan card goes by, as Claude Code's plan to approve does.</summary>
    public const string PlanTool = "ExitPlanMode";

    /// <summary>What a plan the user approved is carried out with, for an agent whose turn ends with the plan.</summary>
    public const string ImplementPlan = "Implement the plan.";

    /// <param name="questions">Each with its <c>question</c>, its <c>options</c> (<c>label</c>, <c>description</c>) and whether it takes several (<c>multiSelect</c>).</param>
    internal static PermissionRequest Question(string requestId, string? callId, IEnumerable<JsonObject> questions) =>
        new(requestId, QuestionTool, callId, new JsonObject { ["questions"] = new JsonArray([.. questions]) }, new ToolCall(ToolKind.Question, "Question"), null);

    internal static PermissionRequest Plan(string requestId, string? callId, string plan) =>
        new(requestId, PlanTool, callId, new JsonObject { ["plan"] = plan }, new ToolCall(ToolKind.Plan, "Plan"), null);

    /// <summary>The mode an answer asks to go on in, one of Claude Code's as a card names them; null for none.</summary>
    internal static string? ModeAskedFor(AllowDecision allow) =>
        allow.UpdatedPermissions?.OfType<JsonObject>().FirstOrDefault(p => p.GetString("type") == "setMode")?.GetString("mode");

    /// <summary>What the user said sending a card back (its "…and said: …"); null for nothing.</summary>
    internal static string? FeedbackOf(DenyDecision deny)
    {
        const string Said = "and said: ";
        var at = deny.Message.IndexOf(Said, StringComparison.Ordinal);
        return at < 0 || deny.Message[(at + Said.Length)..] is not { Length: > 0 } feedback ? null : feedback;
    }
}
