using Deventry.Core.Agents;

namespace Deventry.Agents.Grok;

/// <summary>
/// Starts Grok's sessions from an <see cref="AgentLaunch"/> (DESIGN.md §13, "Agents as plugins"; §18, "xAI Grok Build, a
/// fifth agent"): a new session or <c>session/load</c> with the launch's words. Its gates, client tools, notes and folders
/// aren't carried out yet (DESIGN.md §18, "What's built"), so a Grok tab holds no call for Perforce and is no thread.
/// </summary>
/// <param name="variables">What each session's <c>grok</c> has in its environment besides (<see cref="GrokRuntime.Variables"/>).</param>
public sealed class GrokSessionStarter(IGrokSessionFactory factory, IReadOnlyDictionary<string, string?>? variables = null) : IAgentSessionFactory
{
    public async Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default)
    {
        if (launch.Fork)
        {
            throw new NotSupportedException("Grok Build can't carry a session on as a copy.");
        }
        var environment = new Dictionary<string, string?>(variables ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in launch.Environment)
        {
            environment[name] = value;
        }
        return await factory.StartAsync(new GrokLaunchOptions
        {
            Start = new GrokStartOptions
            {
                WorkingDirectory = launch.WorkingDirectory,
                Resume = launch.Resume,
                Model = launch.Model,
                Mode = GrokModes.Normalize(launch.Mode),
                Effort = launch.Effort,
                ClientVersion = launch.ClientVersion,
            },
            EnvironmentOverrides = environment,
            Subagents = launch.Subagents,
            ProtocolLogPath = launch.ProtocolLogPath,
            ExtraArguments = launch.ExtraArguments,
        }, cancellationToken).ConfigureAwait(false);
    }
}
