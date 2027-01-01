using System.Text.Json.Nodes;

namespace Deventry.Core.Acp;

/// <summary>An agent's steps as the pinned to-do list's: a <c>TodoWrite</c> call's input, as Claude Code's is.</summary>
public static class AcpTodos
{
    /// <summary>The name the list's calls go by.</summary>
    public const string Tool = "TodoWrite";

    public static JsonObject Input(IEnumerable<(string? Title, string? Status)> steps) => new()
    {
        ["todos"] = new JsonArray([.. steps.Select(step => (JsonNode)new JsonObject
        {
            ["content"] = step.Title,
            ["activeForm"] = step.Title,
            ["status"] = step.Status switch
            {
                "in_progress" => "in_progress",
                "completed" => "completed",
                _ => "pending",
            },
        })]),
    };
}
