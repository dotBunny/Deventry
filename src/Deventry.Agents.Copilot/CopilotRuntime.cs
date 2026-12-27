using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>
/// GitHub Copilot CLI on this machine (DESIGN.md §18, "GitHub Copilot CLI, a third agent"): found as Settings → Agents →
/// GitHub Copilot names it or where it's installed, its sessions and its own sign-in once found, its folder, and the
/// account it last said it's signed in to.
/// </summary>
public sealed class CopilotRuntime : IAgentRuntime, IAgentInstallation, IAgentSignIn
{
    private readonly AgentContext _context;

    public CopilotRuntime(AgentContext context)
    {
        _context = context;
        Locator = new CopilotLocator(context.Launcher, context.Time, context.Environment);
        Models = new AgentModelCatalog(CopilotAgent.KindName, context, CopilotModels.Merge);
        History = new CopilotAgentHistory(() => Home);
        Skills = new CopilotSkills(context, () => Home);
        // A demo's Copilot is Deventry standing in for it, at the path the demo gave (DESIGN.md §11, "Demo mode").
        Find = path => context.IsDemo && path is not null
            ? Task.FromResult(new CopilotLocateResult(new CopilotInstall(path, Version.Parse(StandInCopilot.Version)), null, null, path))
            : Locator.LocateAsync(path);
        // No session of this Deventry's is running yet: the instructions' folders a Deventry that ended without closing
        // its tabs left go now.
        CopilotInstructions.DeleteAll(context.Paths.DataDirectory);
    }

    public IAgentType Type => CopilotAgent.Instance;

    public bool IsReady => Sessions is not null;

    public event Action? Changed;

    IAgentSessionFactory? IAgentRuntime.Sessions => Sessions is { } sessions
        ? new CopilotSessionStarter(sessions, () => _context.Settings().Copilot().Host, _context.Paths.DataDirectory, () => Home, Variables)
        : null;

    public IAgentInstallation Installation => this;

    public IAgentModelCatalog Models { get; }

    public IAgentSkills Skills { get; }

    public IAgentSignIn SignIn => this;

    /// <summary>Its sessions' folders, in <see cref="Home"/>.</summary>
    public IAgentHistory History { get; }

    /// <summary>None: its sessions don't sync through the session library (DESIGN.md §18, "Syncing Copilot's sessions").</summary>
    public IAgentSessionStore? Store => null;

    public AgentInstall? Current => Install is { } install ? new AgentInstall(install.Path, install.Version) : null;

    public bool DidNotAnswer => Install is { } install && Found is { Problem: CopilotInstallProblem.VersionUnreadable } found && found.FoundPath == install.Path;

    /// <summary>Finds <c>copilot</c>.</summary>
    public CopilotLocator Locator { get; }

    /// <summary>How <see cref="LocateCopilotAsync"/> looks, given the path Settings names: <see cref="Locator"/>'s way, but a test's own.</summary>
    public Func<string?, Task<CopilotLocateResult>> Find { get; set; }

    /// <summary>What looking for Copilot last found, for Settings → Agents → GitHub Copilot.</summary>
    public CopilotLocateResult? Found { get; private set; }

    /// <summary>The Copilot Deventry found, once it has looked and found one it can use.</summary>
    public CopilotInstall? Install { get; private set; }

    /// <summary>Starts Copilot tabs' sessions, once Copilot is found; null until then.</summary>
    public ICopilotSessionFactory? Sessions { get; private set; }

    /// <summary>Copilot's own sign-in, once Copilot is found.</summary>
    public CopilotAuth? Auth { get; private set; }

    /// <summary>Copilot's own folder, which History reads its sessions from: <see cref="CopilotLocator.HomeFor"/>. Null reads none: tests.</summary>
    public string? Home { get; set; }

    /// <summary>
    /// The account Copilot is signed in to, as it last said (<c>auth.getStatus</c>): the header's while a Copilot tab is
    /// selected (DESIGN.md §18, "The header follows the selected tab's agent"). Null until it has said, or signed out.
    /// </summary>
    public AccountInfo? Account { get; private set; }

    /// <summary>
    /// What every <c>copilot</c> Deventry starts, for a tab or for its sign-in, has in its environment: in a demo, the
    /// variable that has Deventry stand in for Copilot (DESIGN.md §11, "Demo mode").
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables => _context.IsDemo
        ? new Dictionary<string, string?> { [StandInCopilot.Variable] = "1" }
        : new Dictionary<string, string?>();

    /// <summary>Copilot is signed in, as far as it last said; null until it has.</summary>
    public bool? SignedIn { get; private set; }

    public Task LocateAsync(CancellationToken cancellationToken = default) => LocateCopilotAsync();

    /// <summary>
    /// Looks for Copilot, as Settings names it or where it's installed, and once it's found, asks who it's signed in as.
    /// Called at launch, and again from Settings.
    /// </summary>
    public async Task<CopilotLocateResult> LocateCopilotAsync()
    {
        var result = await Find(_context.Settings().Copilot().Path).ConfigureAwait(false);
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
                SignedIn = null;
                Account = null;
            }
            Changed?.Invoke();
        });
        return result;
    }

    /// <summary><c>copilot --version</c>, the package manager's or npm's newest, and the update (DESIGN.md §12).</summary>
    public IAgentUpdater UpdaterFor(string program) =>
        new AgentProgramUpdater(CopilotUpdates.Program, program, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time,
            _context.Environment, CopilotUpdates.Variables, _context.Releases);

    /// <summary>Uses the Copilot at <paramref name="install"/>: its tabs can start, and it can sign in.</summary>
    public void UseInstall(CopilotInstall install)
    {
        if (install.Path != Install?.Path)
        {
            SignedIn = null;
            Account = null;
        }
        Install = install;
        Sessions = new CopilotSessionFactory(install.Path, _context.Launcher, _context.Time, _context.Loggers, _context.Environment,
            (query, token) => _context.SkillCatalogs.ReadAsync(Skills, query with { Version = install.Version }, token));
        Auth = new CopilotAuth(install.Path, _context.Launcher, _context.Time, () => _context.Settings().Copilot().Host, _context.Environment, Variables);
    }

    /// <summary>For tests: Copilot tabs' sessions come from <paramref name="factory"/> instead of a real <c>copilot</c>.</summary>
    public void UseSessionFactory(ICopilotSessionFactory factory)
    {
        Sessions = factory;
        Changed?.Invoke();
    }

    /// <summary>
    /// Asks Copilot who it's signed in as, in <paramref name="workingDirectory"/>, and keeps the models the account offers:
    /// for the header and Settings. Null when Copilot isn't found or couldn't say.
    /// </summary>
    public async Task<CopilotAccountStatus?> CheckSignInAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth)
        {
            return null;
        }
        CopilotAccountStatus status;
        try
        {
            status = await auth.GetAccountAsync(workingDirectory, includeModels: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException or System.Text.Json.JsonException
            or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
        _context.Post(() =>
        {
            if (!ReferenceEquals(auth, Auth))
            {
                return;
            }
            if (status.Models.Count > 0)
            {
                Models.Remember(status.Models);
                // Settings lists them as the new tabs' models.
                Changed?.Invoke();
            }
            Report(status.SignedIn, status.Account);
        });
        return status;
    }

    /// <summary>
    /// Asks Copilot for its account's quota (<see cref="CopilotAuth.GetQuotaAsync"/>): the premium requests used this
    /// month, for the header's meter. Null when Copilot isn't found or couldn't say.
    /// </summary>
    public async Task<System.Text.Json.Nodes.JsonObject?> CheckQuotaAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth || SignedIn != true)
        {
            return null;
        }
        try
        {
            return await auth.GetQuotaAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException or System.Text.Json.JsonException
            or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Copilot signed out: the header follows, on the UI thread.</summary>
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

/// <summary>Copilot's runtime among the agents'.</summary>
public static class CopilotRuntimeExtensions
{
    /// <summary>GitHub Copilot CLI on this machine.</summary>
    public static CopilotRuntime Copilot(this AgentRuntimes runtimes) => (CopilotRuntime)runtimes.For(CopilotAgent.Instance);
}
