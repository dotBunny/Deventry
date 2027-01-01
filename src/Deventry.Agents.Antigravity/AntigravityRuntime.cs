using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Google Antigravity CLI on this machine (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"): found as Settings →
/// Agents → Google Antigravity names it or where it's installed, its sessions and its own sign-in once found, its folder,
/// and the account it last said it's signed in to.
/// </summary>
public sealed class AntigravityRuntime : IAgentRuntime, IAgentInstallation, IAgentSignIn
{
    private readonly AgentContext _context;

    public AntigravityRuntime(AgentContext context)
    {
        _context = context;
        Locator = new AntigravityLocator(context.Launcher, context.Time, context.Environment);
        Models = new AgentModelCatalog(AntigravityAgent.KindName, context, AntigravityModels.Merge);
        History = new AntigravityAgentHistory(() => Home);
        // A demo's Antigravity is Deventry standing in for it, at the path the demo gave (DESIGN.md §11, "Demo mode").
        Find = path => context.IsDemo && path is not null
            ? Task.FromResult(new AntigravityLocateResult(new AntigravityInstall(path, Version.Parse(StandInAntigravity.Version)), null, null, path))
            : Locator.LocateAsync(path);
        // No session of this Deventry's is running yet: the folders a Deventry that ended without closing its tabs left go now.
        AntigravitySessionFolder.DeleteAll(context.Paths.DataDirectory);
    }

    public IAgentType Type => AntigravityAgent.Instance;

    public bool IsReady => Sessions is not null;

    public event Action? Changed;

    IAgentSessionFactory? IAgentRuntime.Sessions => Sessions is { } sessions
        ? new AntigravitySessionStarter(sessions, _context.Paths.DataDirectory, () => Home, Variables)
        : null;

    public IAgentInstallation Installation => this;

    public IAgentModelCatalog Models { get; }

    public IAgentSignIn SignIn => this;

    /// <summary>Its conversations, in <see cref="Home"/>.</summary>
    public IAgentHistory History { get; }

    /// <summary>None: its sessions don't sync through the session library.</summary>
    public IAgentSessionStore? Store => null;

    public AgentInstall? Current => Install is { } install ? new AgentInstall(install.Path, install.Version) : null;

    public bool DidNotAnswer => Install is { } install && Found is { Problem: AntigravityInstallProblem.VersionUnreadable } found && found.FoundPath == install.Path;

    /// <summary>Finds <c>agy</c>.</summary>
    public AntigravityLocator Locator { get; }

    /// <summary>How <see cref="LocateAntigravityAsync"/> looks, given the path Settings names: <see cref="Locator"/>'s way, but a test's own.</summary>
    public Func<string?, Task<AntigravityLocateResult>> Find { get; set; }

    /// <summary>What looking for Antigravity last found, for Settings → Agents → Google Antigravity.</summary>
    public AntigravityLocateResult? Found { get; private set; }

    /// <summary>The Antigravity Deventry found, once it has looked and found one it can use.</summary>
    public AntigravityInstall? Install { get; private set; }

    /// <summary>Starts Antigravity tabs' sessions, once it's found; null until then.</summary>
    public IAntigravitySessionFactory? Sessions { get; private set; }

    /// <summary>Antigravity's own sign-in, once it's found.</summary>
    public AntigravityAuth? Auth { get; private set; }

    /// <summary>Its plan's limits, once it's found.</summary>
    private AntigravityUsage? Usage { get; set; }

    /// <summary>Antigravity CLI's own folder (<see cref="AntigravityLocator.DataFolderFor"/>), which History reads. Null reads none: tests.</summary>
    public string? Home { get; set; }

    /// <summary>The account it's signed in to, as it last said: the header's while an Antigravity tab is selected. Null until it has said, or signed out.</summary>
    public AccountInfo? Account { get; private set; }

    /// <summary>It's signed in, as far as it last said; null until it has.</summary>
    public bool? SignedIn { get; private set; }

    /// <summary>
    /// What every <c>agy</c> Deventry starts, for a tab or for its sign-in, has in its environment besides: in a demo, the
    /// variable that has Deventry stand in for Antigravity (DESIGN.md §11, "Demo mode").
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables => _context.IsDemo
        ? new Dictionary<string, string?> { [StandInAntigravity.Variable] = "1" }
        : new Dictionary<string, string?>();

    public Task LocateAsync(CancellationToken cancellationToken = default) => LocateAntigravityAsync();

    /// <summary>Looks for Antigravity, as Settings names it or where it's installed. Called at launch, and again from Settings.</summary>
    public async Task<AntigravityLocateResult> LocateAntigravityAsync()
    {
        var result = await Find(_context.Settings().Antigravity().Path).ConfigureAwait(false);
        _context.Post(() =>
        {
            Found = result;
            if (result is { IsUsable: true, Install: { } install })
            {
                UseInstall(install);
            }
            else if (Install is not null && !DidNotAnswer)
            {
                Install = null;
                Sessions = null;
                Auth = null;
                Usage = null;
                SignedIn = null;
                Account = null;
            }
            Changed?.Invoke();
        });
        return result;
    }

    /// <summary><c>agy --version</c>, Google's own list of releases or the package manager's, and the update (DESIGN.md §12).</summary>
    public IAgentUpdater UpdaterFor(string program) =>
        new AgentProgramUpdater(AntigravityUpdates.Program, program, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time,
            _context.Environment, AntigravityUpdates.Variables, _context.Releases);

    /// <summary>Uses the Antigravity at <paramref name="install"/>: its tabs can start, and it can sign in.</summary>
    public void UseInstall(AntigravityInstall install)
    {
        if (install.Path != Install?.Path)
        {
            SignedIn = null;
            Account = null;
        }
        Install = install;
        Sessions = new AntigravitySessionFactory(install.Path, _context.Launcher, _context.Time, _context.Loggers, _context.Environment);
        Auth = new AntigravityAuth(install.Path, _context.Launcher, _context.Time, _context.Environment, Variables);
        Usage = new AntigravityUsage(install.Path, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time, _context.Environment, Variables);
    }

    /// <summary>For tests: Antigravity tabs' sessions come from <paramref name="factory"/> instead of a real <c>agy</c>.</summary>
    public void UseSessionFactory(IAntigravitySessionFactory factory)
    {
        Sessions = factory;
        Changed?.Invoke();
    }

    /// <summary>Asks Antigravity whether it's signed in, for the header and Settings. Null when it isn't found or couldn't say.</summary>
    public async Task<AntigravityAccountStatus?> CheckSignInAsync(CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth)
        {
            return null;
        }
        AntigravityAccountStatus status;
        try
        {
            status = await auth.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (AntigravityCommand.IsRunFailure(ex))
        {
            return null;
        }
        _context.Post(() =>
        {
            if (ReferenceEquals(auth, Auth))
            {
                Report(status.SignedIn, status.Account);
            }
        });
        return status;
    }

    /// <summary>
    /// Asks Antigravity for its plan's limits (<see cref="AntigravityUsage"/>). Only when the user asks for them or a turn
    /// they sent has ended, never on a timer: Google asks that nothing polls them unattended. When it can't say them, the
    /// sign-in may be why, so that's asked about again. Null when Antigravity isn't found.
    /// </summary>
    public async Task<AntigravityLimits?> ReadLimitsAsync(CancellationToken cancellationToken = default)
    {
        if (Usage is not { } usage)
        {
            return null;
        }
        var limits = await usage.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (limits.Reading is null)
        {
            await CheckSignInAsync(cancellationToken).ConfigureAwait(false);
        }
        return limits;
    }

    /// <summary>A turn the user sent ended in one of its tabs: the header may read the limits again.</summary>
    public event Action? UserTurnEnded;

    /// <summary>Says that a turn the user sent ended (<see cref="UserTurnEnded"/>), on the UI thread.</summary>
    public void OnUserTurnEnded() => UserTurnEnded?.Invoke();

    /// <summary>Antigravity signed out: the header follows, on the UI thread.</summary>
    public void ReportSignedOut() => _context.Post(() => Report(false, null));

    private void Report(bool signedIn, AccountInfo? account)
    {
        if (signedIn != SignedIn || account != Account)
        {
            (SignedIn, Account) = (signedIn, account);
            Changed?.Invoke();
        }
    }
}

/// <summary>Antigravity's runtime among the agents'.</summary>
public static class AntigravityRuntimeExtensions
{
    /// <summary>Google Antigravity CLI on this machine.</summary>
    public static AntigravityRuntime Antigravity(this AgentRuntimes runtimes) => (AntigravityRuntime)runtimes.For(AntigravityAgent.Instance);
}
