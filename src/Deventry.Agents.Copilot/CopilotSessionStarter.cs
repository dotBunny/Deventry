using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.Agents.Copilot;

/// <summary>
/// Starts Copilot's sessions from an <see cref="AgentLaunch"/> (DESIGN.md §13, "Agents as plugins"; §18, "GitHub Copilot
/// CLI, a third agent"): <c>session/new</c> or <c>session/load</c> with the launch's words, Deventry's notes as custom
/// instructions in a folder of the session's own, and its subagents' tools taken away when they mayn't be used. Copilot
/// has no gates and no client tools, and can't carry a session on as a copy.
/// </summary>
/// <param name="host">The GitHub host Settings names, read as each session starts.</param>
/// <param name="dataDirectory">Deventry's data folder, where the instructions' folders go.</param>
/// <param name="home">Copilot's own folder, whose MCP servers it names; null for none.</param>
/// <param name="variables">What each session's <c>copilot</c> has in its environment besides (<see cref="CopilotRuntime.Variables"/>).</param>
public sealed class CopilotSessionStarter(
    ICopilotSessionFactory factory,
    Func<string?> host,
    string dataDirectory,
    Func<string?> home,
    IReadOnlyDictionary<string, string?>? variables = null) : IAgentSessionFactory
{
    public async Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default)
    {
        if (launch.Fork)
        {
            throw new NotSupportedException("GitHub Copilot CLI can't carry a session on as a copy.");
        }
        // A session Copilot keeps no folder for any more is gone: the tab says so rather than Copilot failing to load it.
        if (launch.Resume is { } resume && home() is { } folder && Path.Combine(folder, "session-state") is var sessions
            && Directory.Exists(sessions) && !Directory.Exists(Path.Combine(sessions, resume)))
        {
            throw new AgentSessionMissingException(resume, "GitHub Copilot no longer has this session.");
        }
        var environment = new Dictionary<string, string?>(variables ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        CopilotHost.Apply(environment, host());
        foreach (var (name, value) in launch.Environment)
        {
            environment[name] = value;
        }
        var instructions = launch.Instructions is { Length: > 0 } notes
            ? await CopilotInstructions.WriteAsync(dataDirectory, notes, cancellationToken).ConfigureAwait(false)
            : null;
        var options = new CopilotLaunchOptions
        {
            Start = new CopilotStartOptions
            {
                WorkingDirectory = launch.WorkingDirectory,
                Resume = launch.Resume,
                Model = launch.Model,
                Mode = CopilotModes.Normalize(launch.Mode),
                Effort = launch.Effort,
                CopilotHome = home(),
                Skills = launch.Skills,
                ClientVersion = launch.ClientVersion,
            },
            EnvironmentOverrides = environment,
            InstructionsFolder = instructions?.Folder,
            // No hook can refuse its subagents' tools: they're taken away instead (DESIGN.md §18, "Subagents").
            NoSubagents = launch.Subagents == SubagentUse.DontAllow,
            ProtocolLogPath = launch.ProtocolLogPath,
            ExtraArguments = launch.ExtraArguments,
        };
        try
        {
            var session = await factory.StartAsync(options, cancellationToken).ConfigureAwait(false);
            if (instructions is not null)
            {
                session.Own(instructions);
            }
            return session;
        }
        catch
        {
            if (instructions is not null)
            {
                await instructions.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
    }
}
