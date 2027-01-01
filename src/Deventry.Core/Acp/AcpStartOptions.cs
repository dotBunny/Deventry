namespace Deventry.Core.Acp;

/// <summary>How an agent's session starts, in ACP's words; an agent adds its own.</summary>
public record AcpStartOptions
{
    public required string WorkingDirectory { get; init; }

    /// <summary>The session to load, by its id; null starts a new one.</summary>
    public string? Resume { get; init; }

    public string? Model { get; init; }

    /// <summary>One of the agent's modes, or another agent's, which becomes its nearest; null for the agent's default.</summary>
    public string? Mode { get; init; }

    public string? Effort { get; init; }

    public string ClientVersion { get; init; } = "0.0.0";
}
