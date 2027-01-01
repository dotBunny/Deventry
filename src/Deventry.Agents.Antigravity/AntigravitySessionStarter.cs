using Deventry.Core.Agents;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Deventry's executable, as a command <c>agy</c> can run (<see cref="AntigravityHooks.Command"/>): an Antigravity launch's
/// extension, without which its calls can't be held, nor Deventry's own tools be given to it (<see cref="AntigravityTools"/>).
/// </summary>
public sealed record AntigravityHookCommand(string Executable);

/// <summary>
/// Starts Antigravity's sessions from an <see cref="AgentLaunch"/> (DESIGN.md §13, "Agents as plugins"; §18, "Google
/// Antigravity CLI, a fourth agent"): <c>session/new</c>, <c>session/load</c> or <c>session/fork</c> with the launch's
/// words, and a folder of the session's own with Deventry's notes and its hook, which asks the launch's gates over a pipe
/// the session keeps, as it does one for the launch's client tools that are in use.
/// </summary>
/// <param name="dataDirectory">Deventry's data folder, where the sessions' folders go.</param>
/// <param name="home">Antigravity's own folder; null when unknown.</param>
/// <param name="variables">What each session's <c>agy</c> has in its environment besides (<see cref="AntigravityRuntime.Variables"/>).</param>
public sealed class AntigravitySessionStarter(
    IAntigravitySessionFactory factory,
    string dataDirectory,
    Func<string?> home,
    IReadOnlyDictionary<string, string?>? variables = null) : IAgentSessionFactory
{
    public async Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default)
    {
        if (launch is { Fork: true, ResumeAt: { } point } && !AntigravitySession.IsPoint(point))
        {
            throw new NotSupportedException("Google Antigravity can't go back to this point: nothing in its turn says where it is.");
        }
        var environment = new Dictionary<string, string?>(variables ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in launch.Environment)
        {
            environment[name] = value;
        }
        var owned = new List<IAsyncDisposable>();
        try
        {
            string? folder = null;
            IReadOnlyCollection<ToolGateKind> held = [];
            var executable = launch.Extension<AntigravityHookCommand>()?.Executable;
            if (executable is not null || launch.Instructions is { Length: > 0 })
            {
                var own = AntigravitySessionFolder.Create(dataDirectory);
                owned.Add(own);
                folder = own.Path;
                if (launch.Instructions is { Length: > 0 } notes)
                {
                    await own.WriteNotesAsync(notes, cancellationToken).ConfigureAwait(false);
                }
                if (executable is not null)
                {
                    var gates = launch.Gates;
                    var pipe = new AgentHookPipe(AntigravityAgent.KindName, (input, token) => AntigravityHooks.AnswerAsync(own.Path, gates, input, token));
                    owned.Insert(0, pipe);
                    environment[AntigravityHooks.PipeVariable] = pipe.Name;
                    await own.WriteHooksAsync(AntigravityHooks.Configuration(executable, gates).ToJsonString(), cancellationToken).ConfigureAwait(false);
                    held = [.. AntigravityHooks.Held.Where(kind => gates.Any(g => g.Kind == kind))];
                }
            }
            var tools = executable is null ? [] : launch.ClientTools.Where(tool => tool.IsInUse).ToArray();
            var isTaken = tools.Length > 0 && AntigravityTools.IsNameTaken(launch.WorkingDirectory, home());
            ClientToolServer? server = null;
            if (tools.Length > 0 && !isTaken)
            {
                server = AntigravityTools.ServerFor(tools, launch.ClientVersion);
                var pipe = new AgentPipe(AntigravityAgent.KindName, server.ServeAsync);
                owned.Insert(0, pipe);
                environment[AntigravityTools.PipeVariable] = pipe.Name;
            }
            var session = await factory.StartAsync(new AntigravityLaunchOptions
            {
                Start = new AntigravityStartOptions
                {
                    WorkingDirectory = launch.WorkingDirectory,
                    Resume = launch.Resume,
                    Fork = launch.Fork && launch.Resume is not null,
                    ForkAt = launch.Fork ? launch.ResumeAt : null,
                    Model = launch.Model,
                    Mode = AntigravityModes.Normalize(launch.Mode),
                    Effort = launch.Effort,
                    DataFolder = home(),
                    Gates = held,
                    ToolServer = server is null ? null : executable,
                    ClientVersion = launch.ClientVersion,
                },
                EnvironmentOverrides = environment,
                SessionFolder = folder,
                ProtocolLogPath = launch.ProtocolLogPath,
                ExtraArguments = launch.ExtraArguments,
            }, cancellationToken).ConfigureAwait(false);
            foreach (var resource in owned)
            {
                session.Own(resource);
            }
            session.ToolServer = server;
            session.IsToolServerNameTaken = isTaken;
            return session;
        }
        catch
        {
            foreach (var resource in owned)
            {
                await resource.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
    }
}
