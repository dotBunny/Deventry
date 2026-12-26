using Deventry.Core.Agents;
using Deventry.Core.ProjectTools;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex on this machine (DESIGN.md §18, "Codex, a second agent"): found as Settings → Agents → Codex names it or where
/// it's installed, its sessions and its own sign-in once found, its folder, and the account its last session said.
/// </summary>
public sealed class CodexRuntime : IAgentRuntime, IAgentInstallation, IAgentSignIn
{
    private readonly AgentContext _context;

    public CodexRuntime(AgentContext context)
    {
        _context = context;
        Locator = new CodexLocator(context.Launcher, context.Time, context.Environment);
        Models = new AgentModelCatalog(CodexAgent.KindName, context);
        Skills = new CodexSkills(context, () => Home, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        // Its accounts are kept in Codex's own state from the start, which the model catalog reads too.
        _ = State;
        History = new CodexAgentHistory(() => [.. (Home is { } home ? [home] : Array.Empty<string>()), .. AccountHomes]);
        Store = new CodexSessionStore(() => Home);
        // A demo's Codex is Deventry standing in for it, at the path the demo gave (DESIGN.md §11, "Demo mode").
        Find = path => context.IsDemo && path is not null
            ? Task.FromResult(new CodexLocateResult(new CodexInstall(path, Version.Parse(StandInCodex.Version)), null, null))
            : Locator.LocateAsync(path);
        InstallerFactory = () => new CodexInstaller(ToolOSExtensions.Current, context.Paths.UtilityDirectory, context.Launcher, context.Time,
            context.Environment?.Probe, context.Environment);
    }

    public IAgentType Type => CodexAgent.Instance;

    public bool IsReady => Sessions is not null;

    public event Action? Changed;

    IAgentSessionFactory? IAgentRuntime.Sessions => Sessions is { } sessions ? new CodexSessionStarter(sessions, Variables) : null;

    public IAgentInstallation Installation => this;

    public IAgentModelCatalog Models { get; }

    public IAgentSkills Skills { get; }

    public IAgentSignIn SignIn => this;

    /// <summary>Its session files, in <see cref="Home"/>.</summary>
    public IAgentHistory History { get; }

    /// <summary>Its session files in <see cref="Home"/>, which it finds by their id: the session library brings them there.</summary>
    public IAgentSessionStore Store { get; }

    IAgentSessionStore? IAgentRuntime.Store => Store;

    public AgentInstall? Current => Install is { } install ? new AgentInstall(install.Path, install.Version) : null;

    public bool DidNotAnswer => Install is { } install && Found is { Problem: CodexInstallProblem.VersionUnreadable } found && found.FoundPath == install.Path;

    /// <summary>Finds <c>codex</c>.</summary>
    public CodexLocator Locator { get; }

    /// <summary>How <see cref="LocateCodexAsync"/> looks, given the path Settings names: <see cref="Locator"/>'s way, but a test's own.</summary>
    public Func<string?, Task<CodexLocateResult>> Find { get; set; }

    /// <summary>What looking for Codex last found, for Settings → Agents → Codex.</summary>
    public CodexLocateResult? Found { get; private set; }

    /// <summary>The Codex Deventry found, once it has looked and found one it can use.</summary>
    public CodexInstall? Install { get; private set; }

    /// <summary>Starts Codex tabs' sessions, once Codex is found; null until then.</summary>
    public ICodexSessionFactory? Sessions { get; private set; }

    /// <summary>Codex's own sign-in, once Codex is found (DESIGN.md §18, "Installing and signing in").</summary>
    public CodexAuth? Auth { get; private set; }

    /// <summary>Codex's own folder, which History reads its sessions from: <see cref="CodexLocator.HomeFor"/>. Null reads none: tests.</summary>
    public string? Home { get; set; }

    /// <summary>What Deventry keeps for Codex: its models, and its accounts besides Default (<see cref="CodexState"/>).</summary>
    public CodexState State => _context.State().Get<CodexState>(CodexAgent.KindName);

    /// <summary>Each account's Codex home (<see cref="CodexHomes"/>), whose sessions History lists too.</summary>
    public IReadOnlyList<string> AccountHomes => [.. State.Accounts.Select(a => CodexHomes.HomeOf(_context.Paths, a.Id))];

    /// <summary>The account whose home <paramref name="transcript"/> is in; null for Codex's own folder, or none.</summary>
    public CodexAccount? AccountOf(string transcript) =>
        State.Accounts.FirstOrDefault(a => transcript.StartsWith(CodexHomes.HomeOf(_context.Paths, a.Id) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The account Codex is signed in to, as the last Codex session that started said it (<c>account/read</c>): the
    /// header's while a Codex tab is selected (DESIGN.md §18, "The header follows the selected tab's agent").
    /// </summary>
    public AccountInfo? Account { get; private set; }

    /// <summary>
    /// What every <c>codex</c> Deventry starts, and runs to look for it and its sign-in, has in its environment: in a demo,
    /// the variable that has Deventry stand in for Codex (DESIGN.md §11, "Demo mode").
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables => _context.IsDemo
        ? new Dictionary<string, string?> { [StandInCodex.Variable] = "1" }
        : new Dictionary<string, string?>();

    /// <summary>Codex's installer. Tests replace it: the real one would install Codex on the machine running them.</summary>
    public Func<ICodexInstaller> InstallerFactory { get; set; }

    public ICodexInstaller CreateInstaller() => InstallerFactory();

    public Task LocateAsync(CancellationToken cancellationToken = default) => LocateCodexAsync();

    /// <summary>
    /// Looks for Codex, as Settings → Agents → Codex names it or where it's installed. Found and usable, Codex tabs can
    /// start. One that worked and only didn't answer this time (<see cref="DidNotAnswer"/>) still is. Called at launch, and
    /// again from Settings and the setup screen.
    /// </summary>
    public async Task<CodexLocateResult> LocateCodexAsync()
    {
        var result = await Find(_context.Settings().Codex().Path).ConfigureAwait(false);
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
            }
            Changed?.Invoke();
        });
        return result;
    }

    /// <summary><c>codex --version</c>, npm's or Homebrew's newest, and the install method's update (DESIGN.md §12).</summary>
    public IAgentUpdater UpdaterFor(string program) =>
        new AgentProgramUpdater(CodexUpdates.Program, program, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time,
            _context.Environment, new Dictionary<string, string?>(Variables.Concat(CodexUpdates.Variables)), _context.Releases);

    /// <summary>Uses the Codex at <paramref name="install"/>: its tabs can start, and it can sign in.</summary>
    public void UseInstall(CodexInstall install)
    {
        Install = install;
        Sessions = new CodexSessionFactory(install.Path, _context.Launcher, _context.Time, _context.Loggers, _context.Diagnostics, _context.Environment);
        Auth = new CodexAuth(install.Path, _context.Launcher, _context.Time, _context.Environment, Variables);
    }

    /// <summary>For tests: Codex tabs' sessions come from <paramref name="factory"/> instead of a real <c>codex</c>.</summary>
    public void UseSessionFactory(ICodexSessionFactory factory)
    {
        Sessions = factory;
        Changed?.Invoke();
    }

    /// <summary>Codex is signed in, as <c>codex login status</c> or a session last said; null until one has.</summary>
    public bool? SignedIn { get; private set; }

    /// <summary>
    /// Asks Codex whether it's signed in (<c>codex login status</c>), for the header's agents (DESIGN.md §6, "The header's
    /// agents"); nothing while Codex isn't found. A check that can't run leaves what was known.
    /// </summary>
    public async Task CheckSignInAsync(CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth)
        {
            return;
        }
        try
        {
            var status = await auth.GetStatusAsync(cancellationToken).ConfigureAwait(false);
            ReportSignedIn(status.SignedIn);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    /// <summary>What Codex said about its sign-in, from its setup or <see cref="CheckSignInAsync"/>: kept, on the UI thread.</summary>
    public void ReportSignedIn(bool signedIn) => _context.Post(() =>
    {
        if (signedIn != SignedIn)
        {
            SignedIn = signedIn;
            Changed?.Invoke();
        }
    });

    /// <summary>A Codex session said its account, or Codex signed out (null): the header follows, on the UI thread.</summary>
    public void ReportAccount(AccountInfo? account) => _context.Post(() =>
    {
        if (account != Account || (account is not null && SignedIn != true))
        {
            Account = account;
            // A session that says its account is signed in.
            SignedIn = account is not null ? true : SignedIn;
            Changed?.Invoke();
        }
    });
}

/// <summary>Codex's runtime among the agents'.</summary>
public static class CodexRuntimeExtensions
{
    /// <summary>Codex on this machine.</summary>
    public static CodexRuntime Codex(this AgentRuntimes runtimes) => (CodexRuntime)runtimes.For(CodexAgent.Instance);
}
