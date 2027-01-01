using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.Agents.Copilot;

/// <summary>How a Copilot session starts, in ACP's words.</summary>
public sealed record CopilotStartOptions : AcpStartOptions
{
    /// <summary>Copilot's home, whose <c>mcp-config.json</c> names the user's MCP servers; null to read only the project's.</summary>
    public string? CopilotHome { get; init; }

    public SkillPreferences Skills { get; init; } = new();

    internal Func<CancellationToken, Task<SkillCatalog>>? ReadSkillCatalog { get; init; }
}

/// <summary>Copilot CLI wants the user to sign in before it starts a session.</summary>
public sealed class CopilotSignInRequiredException(Exception inner)
    : AgentSignInRequiredException("GitHub Copilot CLI needs you to sign in.", inner);

/// <summary>
/// One tab's GitHub Copilot CLI (DESIGN.md §18, "GitHub Copilot CLI, a third agent"), over its ACP endpoint
/// (<see cref="AcpSession"/>). Its own are its tools, which ACP doesn't name (<see cref="CopilotToolCalls"/> reads them), its
/// subagents, its skills, and Auto (Fusion), whose effort is a tier it's started with.
/// Adapted from GitHub Copilot CLI support by Nick Helish (pull request #152).
/// </summary>
public sealed class CopilotSession(IClaudeTransport transport, TimeProvider timeProvider, ILogger<CopilotSession>? logger = null)
    : AcpSession(CopilotAgent.Instance, transport, timeProvider, logger, new CopilotSubagents()), IHasSkills
{
    private string? _fusionTier;
    private Func<CancellationToken, Task<SkillCatalog>>? _readSkillCatalog;
    // The MCP servers' names, which an MCP tool's call is titled with: set before the session starts, read by the read loop.
    private volatile IReadOnlyList<string> _mcpServers = [];

    public event Action? SkillsChanged;

    public override string? Effort => CopilotModels.IsFusion(Model) ? _fusionTier : base.Effort;

    protected override string Program => "GitHub Copilot CLI";

    protected override IReadOnlyList<string> EffortOptions { get; } = ["reasoning_effort", "effort"];

    private CopilotSubagents CopilotSubagents => (CopilotSubagents)Subagents;

    /// <summary>
    /// Initializes ACP, then starts a new session or loads <see cref="AcpStartOptions.Resume"/>, and sets the model,
    /// effort and mode Copilot didn't start on.
    /// </summary>
    public async Task StartAsync(CopilotStartOptions options, CancellationToken cancellationToken = default)
    {
        if (CopilotModels.IsFusion(options.Model))
        {
            _fusionTier = options.Effort;
        }
        lock (ConfigLock)
        {
            _readSkillCatalog = options.ReadSkillCatalog ?? (token => Task.FromResult(
                CopilotSkillFiles.Read(options.WorkingDirectory, options.Skills, options.CopilotHome, token)));
        }
        await StartSessionAsync(options, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SkillCatalog> ReadSkillsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Func<CancellationToken, Task<SkillCatalog>> read;
        lock (ConfigLock)
        {
            if (!CommandsReported || _readSkillCatalog is null)
            {
                return new([], Notice: "Not reported yet. Copilot hasn't sent this session's commands.", Reported: false);
            }
            if (Initialization!.Commands.Count == 0)
            {
                return new([], Notice: "Copilot lists only skills you can invoke as commands.");
            }
            read = _readSkillCatalog;
        }
        var catalog = await Task.Run(() => read(cancellationToken), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<SlashCommandInfo> commands;
        lock (ConfigLock)
        {
            commands = Initialization!.Commands;
        }
        return CopilotSkills.Reported(commands, catalog);
    }

    public override Task SetEffortAsync(string? level, CancellationToken cancellationToken = default) =>
        CopilotModels.IsFusion(Model)
            ? throw new NotSupportedException($"Changing {CopilotModels.AutoName}'s tier requires restarting GitHub Copilot CLI.")
            : base.SetEffortAsync(level, cancellationToken);

    protected override AgentSignInRequiredException SignInRequired(Exception inner) => new CopilotSignInRequiredException(inner);

    protected override JsonObject ClientCapabilities()
    {
        var capabilities = base.ClientCapabilities();
        capabilities["_meta"] = new JsonObject
        {
            ["github.com/copilot"] = new JsonObject
            {
                ["events"] = new JsonArray("assistant.turn_start", "subagent.started", "subagent.completed", "subagent.failed"),
            },
        };
        return capabilities;
    }

    protected override async Task InitializedAsync(JsonObject initialized, AcpStartOptions options, CancellationToken cancellationToken)
    {
        await NotifyAsync("initialized", cancellationToken).ConfigureAwait(false);
        _mcpServers = CopilotMcpServers.Names(options.WorkingDirectory, ((CopilotStartOptions)options).CopilotHome);
    }

    protected override IReadOnlyList<ModelInfo> ModelsFrom(JsonObject started, string? defaultModel) =>
        CopilotModels.FromSession(started.GetObject("models"), defaultModel);

    protected override bool TakesEffort(string? model) => !CopilotModels.IsFusion(model);

    protected override bool IsEffortLevel(string? level) => CopilotModels.IsReasoningLevel(level);

    protected override AcpSubagents NewSubagents() => new CopilotSubagents();

    protected override (string Name, ToolCall Call, JsonObject Input) Classify(JsonObject toolCall)
    {
        var (name, call) = CopilotToolCalls.From(toolCall, _mcpServers);
        return (name, call, toolCall.GetObject("rawInput") ?? []);
    }

    protected override void CommandsChanged() => SkillsChanged?.Invoke();

    /// <summary>Copilot's own events, which say when a subagent starts and stops, and for which call.</summary>
    protected override bool HandleNotification(string method, JsonObject parameters)
    {
        if (method != "github.com/copilot/sessionEvent")
        {
            return false;
        }
        if (parameters.GetString("sessionId") != SessionId)
        {
            return true;
        }
        var data = parameters.GetObject("data");
        switch (parameters.GetString("type"))
        {
            case "subagent.started":
                if (parameters.GetString("agentId") is { } agentId && data?.GetString("toolCallId") is { } parentCall)
                {
                    CopilotSubagents.Started(agentId, parentCall, background: data.GetString("executionMode") == "background");
                }
                break;
            case "subagent.completed" or "subagent.failed":
                if (data?.GetString("toolCallId") is { } finishedCall)
                {
                    foreach (var reply in CopilotSubagents.Finished(finishedCall, Model))
                    {
                        Publish(new AssistantMessageReceived(reply));
                    }
                }
                break;
            // A subagent's own turns aren't the session's. The prompt started the session's already.
            case "assistant.turn_start" when parameters.GetString("agentId") is null:
                CopilotSubagents.TurnStarted();
                break;
        }
        return true;
    }
}
