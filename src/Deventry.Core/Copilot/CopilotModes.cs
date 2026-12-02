using System.Text.Json.Nodes;

namespace Deventry.Core.Copilot;

/// <summary>Copilot CLI's session modes, advertised during ACP initialization.</summary>
public static class CopilotModes
{
    public const string Agent = "https://agentclientprotocol.com/protocol/session-modes#agent";

    public const string Auto = Agent;

    public const string Plan = "https://agentclientprotocol.com/protocol/session-modes#plan";

    public const string Autopilot = "https://agentclientprotocol.com/protocol/session-modes#autopilot";

    public static IReadOnlyList<string> All { get; } = [Agent, Plan, Autopilot];

    public static string Normalize(string? mode) => mode switch
    {
        Agent or "auto" or "interactive" => Agent,
        Plan => Plan,
        Autopilot => Autopilot,
        _ => Agent,
    };

    public static string Label(string? mode) => mode switch
    {
        Agent or "auto" or "interactive" or null => "Agent",
        Plan => "Plan",
        Autopilot => "Autopilot",
        _ => mode,
    };
}

/// <summary>How a Copilot ACP session starts.</summary>
public sealed record CopilotStartOptions
{
    public required string WorkingDirectory { get; init; }

    public string? Resume { get; init; }

    public string? Model { get; init; }

    public string? Mode { get; init; }

    public string? Effort { get; init; }

    public JsonArray? McpServers { get; init; }

    /// <summary>Copilot's home, whose <c>mcp-config.json</c> names the user's MCP servers; null to read only the project's.</summary>
    public string? CopilotHome { get; init; }

    public string ClientVersion { get; init; } = "0.0.0";
}
