using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.Core.Agents;

/// <summary>
/// What an agent's runtime is made with (<see cref="IAgentType.CreateRuntime"/>): Deventry's own services, which the App
/// gives every agent alike, so an agent starts processes, keeps time and stores what it learns the way the rest of
/// Deventry does (DESIGN.md §15).
/// </summary>
public sealed record AgentContext
{
    public required IProcessLauncher Launcher { get; init; }

    public required TimeProvider Time { get; init; }

    public required ILoggerFactory Loggers { get; init; }

    public required AppPaths Paths { get; init; }

    public SkillCatalogReads SkillCatalogs { get; } = new();

    /// <summary>The environment the agent's processes start from (DESIGN.md §13, "Login shell environment"); null: Deventry's own.</summary>
    public UserEnvironment? Environment { get; init; }

    /// <summary>What the agent sends that Deventry doesn't know yet, for Settings → Advanced → Diagnostics.</summary>
    public ProtocolDiagnostics? Diagnostics { get; init; }

    /// <summary>Deventry's settings for the agents, read each time: Settings changes them.</summary>
    public required Func<AgentsSettings> Settings { get; init; }

    /// <summary>What Deventry keeps between runs for the agents, such as the models each last offered.</summary>
    public required Func<AgentsState> State { get; init; }

    /// <summary>Saves <see cref="State"/>.</summary>
    public required Action SaveState { get; init; }

    /// <summary>Runs an action on the UI thread, where a runtime raises its events.</summary>
    public required Action<Action> Post { get; init; }

    /// <summary>This Deventry is a demo (DESIGN.md §11, "Demo mode"): an agent may stand in for itself.</summary>
    public bool IsDemo { get; init; }

    /// <summary>Where an agent learns which version is out (DESIGN.md §12, "Detecting an update"); null: it isn't asked.</summary>
    public AgentReleaseFeed? Releases
    {
        get => IsDemo ? null : field;
        init;
    }
}

/// <summary>
/// An agent on this machine (DESIGN.md §13, "Agents as plugins"): one per running Deventry, made by its type. Whether it's
/// found and can start its tabs, the models it offers, and who it's signed in as. Its events come on the UI thread.
/// </summary>
public interface IAgentRuntime
{
    IAgentType Type { get; }

    /// <summary>Its tabs can start now: it's found, and its sessions can be started.</summary>
    bool IsReady { get; }

    /// <summary>It was found or lost, or became ready, or its account changed (on the UI thread).</summary>
    event Action? Changed;

    /// <summary>Required, once it's found: starting its tabs' sessions; null until then.</summary>
    IAgentSessionFactory? Sessions { get; }

    /// <summary>Required: finding it.</summary>
    IAgentInstallation Installation { get; }

    /// <summary>Required: the models it last offered on this machine.</summary>
    IAgentModelCatalog Models { get; }

    /// <summary>Optional: the account it's signed in to, for the header and Settings.</summary>
    IAgentSignIn? SignIn { get; }

    /// <summary>Optional: its past sessions on this machine, for History.</summary>
    IAgentHistory? History { get; }

    /// <summary>
    /// Optional: the files its sessions are on this machine, for the session library, when it finds them by their id in a
    /// folder of its own; null for one that resumes a transcript wherever it is.
    /// </summary>
    IAgentSessionStore? Store { get; }

    /// <summary>Optional: the agent's own skill sources and plugin manager on this computer.</summary>
    IAgentSkills? Skills => null;

    /// <summary>
    /// Optional: checking for and installing the updates of its program at <paramref name="program"/> (DESIGN.md §12), the
    /// one found or one too old to use; null for an agent Deventry doesn't update.
    /// </summary>
    IAgentUpdater? UpdaterFor(string program) => null;
}

/// <summary>
/// The files an agent's sessions are on this machine, for the session library (DESIGN.md §9), when it finds them by their
/// id in a folder of its own, as Codex does: Deventry brings a session from the library into that folder, and makes a
/// conflict copy a session of its own there. An agent that resumes a transcript wherever it is (Claude Code's
/// <c>--resume &lt;path&gt;</c>) has none, and Deventry keeps its library sessions in a working folder of its own.
/// </summary>
public interface IAgentSessionStore
{
    /// <summary>This machine's file of the session, in the agent's folder; null when it has none.</summary>
    string? Find(string sessionId);

    /// <summary>Where a session brought from the library goes, for the agent to find it by its id.</summary>
    string PlaceFor(string sessionId, DateTimeOffset now);

    /// <summary>
    /// <paramref name="file"/>, a copy of a session that isn't the session (a conflict copy), as a session of its own with a
    /// new id in the agent's folder, so resuming it doesn't resume the session it was copied from. Returns its id and file.
    /// </summary>
    Task<(string SessionId, string File)> TakeInAsCopyAsync(string file, DateTimeOffset now, CancellationToken cancellationToken = default);
}

/// <summary>An agent's program, once found and usable: where it is and its version.</summary>
public sealed record AgentInstall(string Path, Version Version);

/// <summary>Finding an agent's program, as Settings names it or where it's installed.</summary>
public interface IAgentInstallation
{
    /// <summary>The program found, once it has looked and found one it can use; null until then.</summary>
    AgentInstall? Current { get; }

    /// <summary>
    /// The last look found <see cref="Current"/>'s program where it was, but it didn't say its version, as when it's
    /// scanned for viruses just after an update: it's used all the same, with the version it had.
    /// </summary>
    bool DidNotAnswer => false;

    /// <summary>Looks for it again, and uses what it finds. The runtime's <see cref="IAgentRuntime.Changed"/> says when it's done.</summary>
    Task LocateAsync(CancellationToken cancellationToken = default);
}

/// <summary>The account an agent is signed in to, as it last said.</summary>
public interface IAgentSignIn
{
    /// <summary>Null until it has said; its email, organization and plan once it has.</summary>
    AccountInfo? Account { get; }
}

/// <summary>
/// The models an agent last offered on this machine, for the model and effort lists in Settings and Tab settings and the
/// rows of tabs that haven't started (DESIGN.md §14).
/// </summary>
public interface IAgentModelCatalog
{
    IReadOnlyList<ModelInfo> Known { get; }

    /// <summary>The model a new session starts on when the agent says (Codex's <c>isDefault</c>); null when it doesn't.</summary>
    string? DefaultModel { get; }

    /// <summary>Keeps what a session offered, when it offered any.</summary>
    void Remember(IReadOnlyList<ModelInfo>? offered);
}
