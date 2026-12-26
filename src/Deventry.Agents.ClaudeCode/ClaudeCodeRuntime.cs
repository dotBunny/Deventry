using Deventry.Core.Agents;
using Deventry.Core.History;
using Deventry.Core.Sessions;

namespace Deventry.Agents.ClaudeCode;

/// <summary>
/// Claude Code on this machine (DESIGN.md §11, §13): the <c>claude</c> Deventry found, its sessions and its sign-in once
/// found, and the account its sessions said. The start screen and Settings use the same installation and updater.
/// </summary>
public sealed class ClaudeCodeRuntime(AgentContext context) : IAgentRuntime, IAgentInstallation, IAgentSignIn
{
    public IAgentType Type => ClaudeCodeAgent.Instance;

    public bool IsReady => Sessions is not null;

    public event Action? Changed;

    IAgentSessionFactory? IAgentRuntime.Sessions => Sessions is { } sessions ? new ClaudeCodeSessionStarter(sessions) : null;

    public IAgentInstallation Installation => this;

    public IAgentModelCatalog Models { get; } = new AgentModelCatalog(AgentKinds.ClaudeCode, context);

    public IAgentSignIn SignIn => this;

    public IAgentSkills Skills => field ??= new ClaudeSkills(context, this);

    /// <summary>Its transcripts, through History's index once the App has one (<see cref="UseHistory"/>).</summary>
    public IAgentHistory History => _history;

    /// <summary>None: Claude Code resumes a transcript wherever it is, so the library's sessions stay in Deventry's working folder.</summary>
    public IAgentSessionStore? Store => null;

    private ClaudeCodeHistory _history = new(() => null);

    /// <summary>History reads Claude Code's transcripts through <paramref name="index"/>, which the App keeps.</summary>
    public void UseHistory(Func<HistoryIndex?> index) => _history = new ClaudeCodeHistory(index);

    public AgentInstall? Current => Install is { } install ? new AgentInstall(install.Path, install.Version) : null;

    /// <summary>The Claude Code Deventry uses, once found.</summary>
    public ClaudeInstall? Install { get; private set; }

    /// <summary>The last lookup, including why a program couldn't be used.</summary>
    public ClaudeLocateResult? Found { get; private set; }

    /// <summary>The App's environment overrides, including the stand-in in a demo.</summary>
    public Func<IReadOnlyDictionary<string, string?>>? Variables { get; set; }

    /// <summary><c>claude --version</c>, <c>claude doctor</c> and the install method's update (DESIGN.md §12).</summary>
    public IAgentUpdater UpdaterFor(string program) =>
        new ClaudeUpdater(program, context.Paths.UtilityDirectory, context.Launcher, context.Time, context.Environment?.Probe,
            Variables?.Invoke(), context.Environment, context.Releases);

    /// <summary>Starts Claude Code tabs' sessions, once found; null until then.</summary>
    public IClaudeSessionFactory? Sessions { get; private set; }

    /// <summary>Claude Code's documented <c>auth</c> commands, once found (DESIGN.md §11).</summary>
    public ClaudeAuth? Auth { get; private set; }

    /// <summary>The account Claude Code's sessions said they run under (<c>initialize</c>'s <c>account</c>); null until one has.</summary>
    public AccountInfo? Account { get; private set; }

    /// <summary>
    /// How <see cref="LocateAsync"/> looks for <c>claude</c>, given the path Settings names: the App's locator, which knows
    /// the Claude desktop app and the variables <c>claude</c> starts with.
    /// </summary>
    public Func<string?, Task<ClaudeLocateResult>> Locate { get; set; } =
        _ => Task.FromResult(new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "Claude Code wasn't found."));

    public async Task LocateAsync(CancellationToken cancellationToken = default)
    {
        var result = await Locate(context.Settings().ClaudeCode().Path).ConfigureAwait(false);
        context.Post(() => UseResult(result));
    }

    public bool DidNotAnswer => Install is { } install && Found is { Problem: ClaudeInstallProblem.VersionUnreadable } found && found.FoundPath == install.Path;

    /// <summary>
    /// Use only the program found this time, for new sessions, sign-in and updates: one that worked and only didn't answer
    /// this time (<see cref="DidNotAnswer"/>) still is. Running tabs keep their processes.
    /// </summary>
    public void UseResult(ClaudeLocateResult result)
    {
        Found = result;
        if (result is { IsUsable: true, Install: { } install })
        {
            if (Install?.Path != install.Path)
            {
                Sessions = new ClaudeSessionFactory(install.Path, context.Launcher, context.Time, context.Loggers, context.Diagnostics, context.Environment);
                Auth = new ClaudeAuth(install.Path, context.Launcher, context.Time, environment: Variables?.Invoke(), userEnvironment: context.Environment);
            }
            Install = install;
        }
        else if (!DidNotAnswer)
        {
            Install = null;
            Sessions = null;
            Auth = null;
        }
        Changed?.Invoke();
    }

    /// <summary>For tests: Claude Code tabs' sessions come from <paramref name="factory"/> instead of a real <c>claude</c>.</summary>
    public void UseSessionFactory(IClaudeSessionFactory factory)
    {
        Sessions = factory;
        Changed?.Invoke();
    }

    /// <summary>A Claude Code session said its account: kept, on the UI thread.</summary>
    public void ReportAccount(AccountInfo account) => context.Post(() =>
    {
        if (account != Account)
        {
            Account = account;
            Changed?.Invoke();
        }
    });
}

/// <summary>Claude Code's runtime among the agents'.</summary>
public static class ClaudeCodeRuntimeExtensions
{
    /// <summary>Claude Code on this machine.</summary>
    public static ClaudeCodeRuntime ClaudeCode(this AgentRuntimes runtimes) => (ClaudeCodeRuntime)runtimes.For(ClaudeCodeAgent.Instance);
}
