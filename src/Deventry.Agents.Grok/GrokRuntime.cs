using Deventry.Core.Agents;
using Deventry.Core.ProjectTools;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.Agents.Grok;

/// <summary>
/// Grok Build on this machine (DESIGN.md §18, "xAI Grok Build, a fifth agent"): found as Settings → Agents → Grok Build
/// names it or where it's installed, its sessions and its own sign-in once found, its installer, and whether it's signed in
/// as it last said.
/// </summary>
public sealed class GrokRuntime : IAgentRuntime, IAgentInstallation, IAgentSignIn
{
    private readonly AgentContext _context;
    private int _loadingModels;

    public GrokRuntime(AgentContext context)
    {
        _context = context;
        Locator = new GrokLocator(context.Launcher, context.Time, context.Environment);
        Models = new AgentModelCatalog(GrokAgent.KindName, context, GrokModels.Merge);
        Find = path => Locator.LocateAsync(path);
        InstallerFactory = () => new GrokInstaller(ToolOSExtensions.Current, context.Paths.UtilityDirectory, context.Launcher, context.Time,
            context.Environment?.Probe, context.Environment);
    }

    public IAgentType Type => GrokAgent.Instance;

    public bool IsReady => Sessions is not null;

    public event Action? Changed;

    IAgentSessionFactory? IAgentRuntime.Sessions => Sessions is { } sessions ? new GrokSessionStarter(sessions, Variables) : null;

    public IAgentInstallation Installation => this;

    public IAgentModelCatalog Models { get; }

    public IAgentSignIn SignIn => this;

    /// <summary>None: Deventry doesn't read Grok's past sessions yet (DESIGN.md §18, "What's built").</summary>
    public IAgentHistory? History => null;

    /// <summary>None: its sessions don't sync through the session library.</summary>
    public IAgentSessionStore? Store => null;

    public AgentInstall? Current => Install is { } install ? new AgentInstall(install.Path, install.Version) : null;

    public bool DidNotAnswer => Install is { } install && Found is { Problem: GrokInstallProblem.VersionUnreadable } found && found.FoundPath == install.Path;

    /// <summary>Finds <c>grok</c>.</summary>
    public GrokLocator Locator { get; }

    /// <summary>How <see cref="LocateGrokAsync"/> looks, given the path Settings names: <see cref="Locator"/>'s way, but a test's own.</summary>
    public Func<string?, Task<GrokLocateResult>> Find { get; set; }

    /// <summary>What looking for Grok last found, for Settings → Agents → Grok Build.</summary>
    public GrokLocateResult? Found { get; private set; }

    /// <summary>The Grok Deventry found, once it has looked and found one it can use.</summary>
    public GrokInstall? Install { get; private set; }

    /// <summary>Starts Grok tabs' sessions, once it's found; null until then.</summary>
    public IGrokSessionFactory? Sessions { get; private set; }

    /// <summary>Grok's own sign-in, once it's found.</summary>
    public GrokAuth? Auth { get; private set; }

    /// <summary>The account it's signed in to, as it last said: how, since it doesn't say as whom. Null until it has said, or signed out.</summary>
    public AccountInfo? Account { get; private set; }

    /// <summary>It's signed in, as far as it last said; null until it has.</summary>
    public bool? SignedIn { get; private set; }

    /// <summary>What every <c>grok</c> Deventry starts, for a tab or for its sign-in, has in its environment besides: nothing.</summary>
    public IReadOnlyDictionary<string, string?> Variables => GrokUpdates.Variables;

    /// <summary>Grok's installer. Tests replace it: the real one would install Grok on the machine running them.</summary>
    public Func<IGrokInstaller> InstallerFactory { get; set; }

    public IGrokInstaller CreateInstaller() => InstallerFactory();

    public Task LocateAsync(CancellationToken cancellationToken = default) => LocateGrokAsync();

    /// <summary>Looks for Grok, as Settings names it or where it's installed. Called at launch, and again from Settings and the setup screen.</summary>
    public async Task<GrokLocateResult> LocateGrokAsync()
    {
        var result = await Find(_context.Settings().Grok().Path).ConfigureAwait(false);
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

    /// <summary><c>grok --version</c>, Grok's own feed of the newest version or the package manager's, and the update (DESIGN.md §12).</summary>
    public IAgentUpdater UpdaterFor(string program) =>
        new AgentProgramUpdater(GrokUpdates.Program, program, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time,
            _context.Environment, GrokUpdates.Variables, _context.Releases);

    /// <summary>Uses the Grok at <paramref name="install"/>: its tabs can start, and it can sign in.</summary>
    public void UseInstall(GrokInstall install)
    {
        if (install.Path != Install?.Path)
        {
            SignedIn = null;
            Account = null;
        }
        Install = install;
        Sessions = new GrokSessionFactory(install.Path, _context.Launcher, _context.Time, _context.Loggers, _context.Environment);
        Auth = new GrokAuth(install.Path, _context.Paths.UtilityDirectory, _context.Launcher, _context.Time, _context.Environment, Variables);
    }

    /// <summary>For tests: Grok tabs' sessions come from <paramref name="factory"/> instead of a real <c>grok</c>.</summary>
    public void UseSessionFactory(IGrokSessionFactory factory)
    {
        Sessions = factory;
        Changed?.Invoke();
    }

    /// <summary>Asks Grok whether it's signed in, for the header and Settings. Null when it isn't found or couldn't say.</summary>
    public async Task<GrokAccountStatus?> CheckSignInAsync(CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth)
        {
            return null;
        }
        GrokAccountStatus status;
        try
        {
            status = await auth.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (GrokCommand.IsRunFailure(ex) || ex is EndOfStreamException or System.Text.Json.JsonException)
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
        if (status.SignedIn)
        {
            // Not waited for: Grok can take a while to fetch its catalog, and the sign-in is already known.
            _ = LoadModelsAsync();
        }
        return status;
    }

    /// <summary>
    /// Asks Grok for its models and what each takes for reasoning (<see cref="GrokAuth.GetModelsAsync"/>), and remembers them
    /// for Settings and the composer, which would otherwise have none until a tab had started a session. Nothing changes when it
    /// can't say: a tab's own session lists them too.
    /// </summary>
    public async Task LoadModelsAsync(CancellationToken cancellationToken = default)
    {
        if (Auth is not { } auth || Interlocked.Exchange(ref _loadingModels, 1) == 1)
        {
            return;
        }
        try
        {
            IReadOnlyList<ModelInfo> models;
            try
            {
                models = await auth.GetModelsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (GrokCommand.IsRunFailure(ex) || ex is System.Text.Json.JsonException)
            {
                _context.Loggers.CreateLogger<GrokRuntime>().LogInformation(ex, "Grok Build didn't list its models.");
                return;
            }
            _context.Post(() =>
            {
                if (models.Count > 0 && ReferenceEquals(auth, Auth))
                {
                    Models.Remember(models);
                    // Settings lists them as the new tabs' models.
                    Changed?.Invoke();
                }
            });
        }
        finally
        {
            Interlocked.Exchange(ref _loadingModels, 0);
        }
    }

    /// <summary>Grok signed out: the header follows, on the UI thread.</summary>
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

/// <summary>Grok's runtime among the agents'.</summary>
public static class GrokRuntimeExtensions
{
    /// <summary>Grok Build on this machine.</summary>
    public static GrokRuntime Grok(this AgentRuntimes runtimes) => (GrokRuntime)runtimes.For(GrokAgent.Instance);
}
