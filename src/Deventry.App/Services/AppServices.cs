using System.Text.Json;
using Deventry.App.Demo;
using Deventry.Core;
using Deventry.Core.Accessibility;
using Deventry.Core.Agents;
using Deventry.Core.Auth;
using Deventry.Core.Claude;
using Deventry.Core.Codex;
using Deventry.Core.Copilot;
using Deventry.Core.Composer;
using Deventry.Core.Credentials;
using Deventry.Core.Demo;
using Deventry.App.Editor;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Git;
using Deventry.Core.History;
using Deventry.Core.Installation;
using Deventry.Core.LoginItems;
using Deventry.Core.Power;
using Deventry.Core.Processes;
using Deventry.Core.ProjectFiles;
using Deventry.Core.ProjectTools;
using Deventry.Core.ProjectTools.Unreal;
using Deventry.Core.Protocol;
using Deventry.Core.Remote;
using Deventry.Core.RemoteControl;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using Deventry.Core.Status;
using Deventry.Core.TimedMessages;
using Deventry.Core.Updates;
using Deventry.Platform.Notifications;
using Deventry.Platform.Processes;
using Deventry.Usage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.App.Services;

/// <summary>
/// The app's composition root. Holds the shared services, settings and state, and the services that exist once
/// Claude Code has been found.
/// </summary>
public sealed class AppServices : IAsyncDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    private readonly IProcessLauncher _launcher;
    private readonly JsonFileStore<AppSettings> _settingsStore;
    private readonly JsonFileStore<AppState> _stateStore;
    private readonly Lock _saveLock = new();
    private CancellationTokenSource? _pendingSettingsSave;
    private CancellationTokenSource? _pendingStateSave;
    private readonly SemaphoreSlim _utilityLock = new(1, 1);
    private UtilitySession? _utility;
    private readonly ISystemMotion _systemMotion;
    private bool _systemReducesMotion;
    private bool _claudeCodeReducesMotion;
    private int _readingMotion;
    /// <summary>Asked to read while a read was under way: it reads again once that ends, as it may know more now.</summary>
    private int _readMotionAgain;
    private DateTimeOffset? _motionReadAt;
    private (bool Codex, bool Copilot) _enabledOptionalAgents;

    /// <param name="processTrees">
    /// Tracks each <c>claude</c> process and everything it starts (DESIGN.md §4, "Process monitor"); the launcher must
    /// be the matching <see cref="Deventry.Platform.Processes.TrackingProcessLauncher"/>. Null in tests.
    /// </param>
    /// <param name="notifier">Shows OS notifications (DESIGN.md §10). Null shows none.</param>
    /// <param name="credentials">
    /// The OS credential store, for stored Perforce passwords (DESIGN.md §18) and accounts' API keys (§4, "Accounts"). Null
    /// has none.
    /// </param>
    /// <param name="appInstaller">Installs Deventry's own updates (DESIGN.md §2, "Updating Deventry"). Null can't.</param>
    /// <param name="httpHandler">
    /// Sends Deventry's own web requests: the update check and download, and Claude's service status. Tests pass a fake.
    /// </param>
    /// <param name="appVersion">This Deventry's version; by default, the one it was built with.</param>
    /// <param name="loginShell">
    /// Reads the login shell's environment for the user's processes (DESIGN.md §13, "Login shell environment"). Null
    /// never reads one: tests.
    /// </param>
    /// <param name="systemProcesses">Every running process by name, for project tools (DESIGN.md §18). Null can't tell.</param>
    /// <param name="unrealRegistry">Unreal's Windows registry entries. Null has none.</param>
    /// <param name="projectToolPaths">
    /// Where other programs keep their files, for project tools and the Claude desktop app; by default the current user's
    /// folders.
    /// </param>
    /// <param name="sleepBlocker">
    /// Keeps the computer awake, as Settings → General says, and while tabs are connected to the Claude app (DESIGN.md
    /// §9, "Keeping the computer awake"). Null keeps nothing awake: tests.
    /// </param>
    /// <param name="loginItems">The OS's login entry (DESIGN.md §9, "Starting at login"). Null has none: tests.</param>
    /// <param name="systemMotion">Whether the OS asks for less motion (DESIGN.md §3, "Accessibility"). Null never does: tests.</param>
    /// <param name="trash">
    /// The OS's trash, for deleting from a Files tab's explorer (DESIGN.md §18, "Project files", "Renaming and deleting").
    /// Null has none, so deleting asks to delete for good: tests.
    /// </param>
    /// <param name="userPresence">
    /// Whether the user is at the computer, for when the remote clients send messages (DESIGN.md §18, "Remote clients").
    /// Null can't tell: tests.
    /// </param>
    /// <param name="wakeTimer">
    /// Wakes the computer for the next timed message (DESIGN.md §18, "Timed messages"). Null can't: tests.
    /// </param>
    /// <param name="computerPower">
    /// Shuts the computer down or puts it to sleep once the agents are done (DESIGN.md §9, "When the agents are done"). Null can't:
    /// tests, and a demo.
    /// </param>
    /// <param name="demo">This Deventry is a demo (DESIGN.md §11, "Demo mode"); null for any other.</param>
    public AppServices(
        AppPaths paths,
        IProcessLauncher launcher,
        TimeProvider timeProvider,
        IPlatformServices platform,
        IUiDispatcher dispatcher,
        ILoggerFactory? loggerFactory = null,
        IProcessTreeTracker? processTrees = null,
        INotifier? notifier = null,
        ICredentialStore? credentials = null,
        IAppInstaller? appInstaller = null,
        HttpMessageHandler? httpHandler = null,
        AppVersion? appVersion = null,
        ILoginShell? loginShell = null,
        ISystemProcesses? systemProcesses = null,
        IUnrealEngineRegistry? unrealRegistry = null,
        ProjectToolPaths? projectToolPaths = null,
        ISleepBlocker? sleepBlocker = null,
        ILoginItems? loginItems = null,
        ISystemMotion? systemMotion = null,
        ITrash? trash = null,
        IUserPresence? userPresence = null,
        IWakeTimer? wakeTimer = null,
        IComputerPower? computerPower = null,
        DemoMode? demo = null)
    {
        Demo = demo;
        AppInstaller = appInstaller ?? new NoAppInstaller();
        AppVersion = appVersion ?? BuiltVersion();
        LoginItems = loginItems ?? new NoLoginItems("Deventry can't start at login here.");
        ThisCopy = new DeventryCopy(AppInstallKind.Other, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), AppVersion.ToString());
        BuildCommit = AppBuild.CommitOf(InformationalVersion());
#pragma warning disable RS0030 // This is AppServices.Http: the one client, whose handler tests replace.
        Http = new HttpClient(httpHandler ?? new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
#pragma warning restore RS0030
        Paths = paths;
        _launcher = launcher;
        Time = timeProvider;
        Platform = platform;
        Dispatcher = dispatcher;
        Loggers = loggerFactory ?? NullLoggerFactory.Instance;
        CopilotHistory = new CopilotHistory(Loggers.CreateLogger("CopilotHistory"));
        ProcessTrees = processTrees;
        _settingsStore = new JsonFileStore<AppSettings>(paths.SettingsFile, Loggers.CreateLogger("Settings"));
        _stateStore = new JsonFileStore<AppState>(paths.StateFile, Loggers.CreateLogger("State"));
        Settings = _settingsStore.Load();
        _enabledOptionalAgents = (Settings.Agents.Codex, Settings.Agents.Copilot);
        State = _stateStore.Load();
        if (State.MachineId is not { Length: > 0 })
        {
            State.MachineId = Guid.NewGuid().ToString("N");
            SaveState();
        }
        MachineId = State.MachineId;
        _systemMotion = systemMotion ?? new NoSystemMotion();
        Trash = trash ?? new NoTrash();
        ReduceMotion = Motion.Reduce(Settings.Appearance.Motion, false, false);
        // The first launch that knows about folder trust trusts the folders already used here (DESIGN.md §7).
        State.TrustFoldersAlreadyUsed();
        UserEnvironment = new UserEnvironment(loginShell, () => Settings.ClaudeCode.UseLoginShellEnvironment, Loggers.CreateLogger("LoginShell"));
        ClaudeEnvironmentFor = async (overrides, cancellationToken) =>
            ClaudeEnvironment.From(await UserEnvironment.GetAsync(cancellationToken).ConfigureAwait(false), overrides);
        KeepAwake = new KeepAwakeService(this, sleepBlocker ?? new NoSleepBlocker());
        // Before the timed messages, which tell it their next time as they start.
        WhenDone = new WhenDoneService(this, computerPower ?? new NoComputerPower());
        RemoteControl = new RemoteControlService(this);
        var otherPrograms = projectToolPaths ?? ProjectToolPaths.ForCurrentUser();
        Locator = new ClaudeLocator(launcher, timeProvider, UserEnvironment, ClaudeVariables, new ClaudeDesktop(otherPrograms, ToolOSExtensions.Current));
        CodexLocator = new CodexLocator(launcher, timeProvider, UserEnvironment);
        // A demo's Codex is Deventry standing in, which says its version only with the stand-in's variable.
        FindCodex = path => Demo is not null && path is not null
            ? Task.FromResult(new CodexLocateResult(new CodexInstall(path, Version.Parse(StandInCodex.Version)), null, null))
            : CodexLocator.LocateAsync(path);
        CodexInstallerFactory = () => new CodexInstaller(ToolOSExtensions.Current, Paths.UtilityDirectory, _launcher, Time, UserEnvironment.Probe, UserEnvironment);
        CopilotLocator = new CopilotLocator(launcher, timeProvider, UserEnvironment);
        CopilotUpdates = new CopilotUpdateService(this);
        FindCopilot = path => CopilotLocator.LocateAsync(path);
        // Settings → Git → Path to git, read as each run starts (DESIGN.md §14).
        Git = new GitWorkingTree(launcher, timeProvider, environment: UserEnvironment, logger: Loggers.CreateLogger("Git")) { ConfiguredPath = () => Settings.Git.Path };
        MentionFolders = new MentionFolderReader(Git, timeProvider);
        Library = new LibraryService(this);
        ScratchPads = new ScratchPadService(this);
        Drafts = new DraftService(this);
        Worktrees = new WorktreeCleanupService(this);
        Mascot = new MascotService(this);
        Games = new GameService(this);
        ProtocolLog.DeleteOld(paths.ProtocolLogDirectory, timeProvider.GetUtcNow());
        BeforeContentStore.DeleteOld(paths.BeforeContentDirectory, timeProvider.GetUtcNow());
        EditorBackups = new EditorBackups(paths.EditorBackupsDirectory, timeProvider);
        Notifications =new NotificationService(this, notifier ?? NullNotifier.Instance);
        Tips = new ShortcutTips(Settings);
        Perforce = new PerforceService(this, credentials ?? new UnavailableCredentialStore());
        Accounts = new AccountsService(this, credentials ?? new UnavailableCredentialStore());
        LocalServers = new LocalServersService(this);
        RemoteClients = new RemoteClientsService(this, credentials ?? new UnavailableCredentialStore(), userPresence ?? new NoUserPresence());
        Tickets = new TicketsService(this, credentials ?? new UnavailableCredentialStore());
        TimedMessages = new TimedMessagesService(this, wakeTimer ?? new NoWakeTimer());
        ProjectTools = new ProjectToolsService(this, systemProcesses, unrealRegistry ?? NoUnrealEngineRegistry.Instance, otherPrograms);
        ServiceStatuses = [.. StatusPage.All.Select(page => new ServiceStatusService(this, page))];
        ServiceStatus = StatusFor(AgentKinds.ClaudeCode);
        CopilotUsage = new CopilotUsageService(this);
        LiveSessions = new LiveSessionsService(this, systemProcesses);
        EditorLogs = new EditorLogService(this);
        UpdaterFactory = path => new ClaudeUpdater(path, Paths.UtilityDirectory, _launcher, Time, UserEnvironment.Probe,
            environmentOverrides: ClaudeVariables, userEnvironment: UserEnvironment);
        InstallerFactory = () => new ClaudeInstaller(ToolOSExtensions.Current, Paths.UtilityDirectory, _launcher, Time, UserEnvironment.Probe,
            ClaudeVariables, UserEnvironment);
        SettingsChanged += (_, _) =>
        {
            var enabled = (Settings.Agents.Codex, Settings.Agents.Copilot);
            var previous = _enabledOptionalAgents;
            _enabledOptionalAgents = enabled;
            if (enabled.Codex && !previous.Codex)
            {
                _ = LocateCodexAsync();
            }
            if (enabled.Copilot && !previous.Copilot)
            {
                _ = LocateCopilotAsync();
            }
            // Turning Use my login shell's environment on reads it now, if this run hasn't yet.
            UserEnvironment.Start();
            UpdateMotion();
            Library.OnSettingsChanged();
            ScratchPads.OnSettingsChanged();
            Mascot.OnSettingsChanged();
            Games.OnSettingsChanged();
            ClaudeUpdates?.OnSettingsChanged();
            CopilotUpdates.OnSettingsChanged();
            Notifications.OnSettingsChanged();
            KeepAwake.OnSettingsChanged();
            RemoteClients.OnSettingsChanged();
            foreach (var status in ServiceStatuses)
            {
                status.OnSettingsChanged();
            }
            Tips.Refresh();
        };
    }

    /// <summary>Tooltips naming the current keyboard shortcuts (DESIGN.md §14, "Keyboard").</summary>
    public ShortcutTips Tips { get; }

    /// <summary>The Project Files tabs' unsaved edits, kept on disk (DESIGN.md §18, "Project files").</summary>
    public EditorBackups EditorBackups { get; }

    /// <summary>
    /// Makes an open file's document. AvaloniaEdit's, which only the UI thread may touch; view model tests, which have no
    /// UI thread, put in a plain one.
    /// </summary>
    internal Func<string, IEditorDocument> EditorDocuments { get; set; } = text => new TextEditorDocument(text);

    /// <summary>Watches the explorer's folders and the open files' (DESIGN.md §18, "Project files"); tests put in a fake.</summary>
    internal IFolderWatcher FolderWatcher { get; set; } = new FolderWatcher();

    /// <summary>
    /// Deventry's animations stop (DESIGN.md §3, "Accessibility"): Settings → Appearance → Motion says so, or follows
    /// the OS or Claude Code's <c>prefersReducedMotion</c>, which ask for it.
    /// </summary>
    public bool ReduceMotion { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="ReduceMotion"/> changes.</summary>
    public event EventHandler? MotionChanged;

    /// <summary>How long a read of the OS's motion setting holds when the window comes back to the front.</summary>
    internal static readonly TimeSpan MotionRecheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Reads, in the background, whether the OS and Claude Code's user settings ask for less motion. The app reads them
    /// at launch, once Claude Code's config folder is known, and when the window comes back to the front
    /// (<paramref name="onlyIfStale"/>: unless they were read in the last minute), in case the OS's setting changed.
    /// </summary>
    public async Task ReadMotionPreferencesAsync(bool onlyIfStale = false)
    {
        if (onlyIfStale && _motionReadAt is { } readAt && Time.GetUtcNow() - readAt < MotionRecheckInterval)
        {
            return;
        }
        if (Interlocked.Exchange(ref _readingMotion, 1) == 1)
        {
            Volatile.Write(ref _readMotionAgain, 1);
            return;
        }
        try
        {
            var configDirectory = ClaudeConfigDirectory;
            var claudeCodeReading = Task.Run(() => Motion.ClaudeCodePrefersReduced(configDirectory));
            // On the calling thread: macOS's NSWorkspace is asked from the UI thread; Linux's gsettings runs on its own.
            var system = await _systemMotion.PrefersReducedMotionAsync().ConfigureAwait(false);
            var claudeCode = await claudeCodeReading.ConfigureAwait(false);
            Dispatcher.Post(() =>
            {
                _motionReadAt = Time.GetUtcNow();
                _systemReducesMotion = system;
                _claudeCodeReducesMotion = claudeCode;
                UpdateMotion();
            });
        }
        finally
        {
            Volatile.Write(ref _readingMotion, 0);
        }
        // Claude Code's config folder may have become known meanwhile.
        if (Interlocked.Exchange(ref _readMotionAgain, 0) == 1)
        {
            await ReadMotionPreferencesAsync().ConfigureAwait(false);
        }
    }

    private void UpdateMotion()
    {
        var reduce = Motion.Reduce(Settings.Appearance.Motion, _systemReducesMotion, _claudeCodeReducesMotion);
        if (reduce != ReduceMotion)
        {
            ReduceMotion = reduce;
            MotionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>This Deventry's version, as its releases are tagged.</summary>
    public AppVersion AppVersion { get; }

    /// <summary>Installs a downloaded release over this Deventry, when the way it was installed allows (DESIGN.md §2).</summary>
    public IAppInstaller AppInstaller { get; }

    /// <summary>
    /// For Deventry's own requests: GitHub's releases, and Claude's public status page. Everything else Claude-related
    /// goes through Claude Code.
    /// </summary>
    public HttpClient Http { get; }

    /// <summary>What Deventry's web requests call themselves.</summary>
    public string UserAgent => $"Deventry/{AppVersion}";

    /// <summary>The commit this Deventry was built from, shortened, or null when the build didn't record one.</summary>
    internal string? BuildCommit { get; set; }

    /// <summary>The configuration this Deventry was built in (Debug, Release), as the .NET SDK records it.</summary>
    internal string? BuildConfiguration { get; set; } = typeof(AppServices).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute), false)
        .OfType<System.Reflection.AssemblyConfigurationAttribute>()
        .FirstOrDefault()?.Configuration is { Length: > 0 } configuration ? configuration : null;

    /// <summary>
    /// Runs from a source build (DESIGN.md §9, "Working on Deventry"), set at launch: its version is the checkout's,
    /// so the commit tells it from the release.
    /// </summary>
    public bool IsSourceBuild { get; set; }

    /// <summary>This copy of Deventry, for the foot of the Settings sidebar and bug reports (DESIGN.md §14, "Version").</summary>
    public AppBuild Build => new(AppVersion, IsSourceBuild ? AppInstallKind.SourceBuild : AppInstaller.Kind, BuildCommit) { Configuration = BuildConfiguration };

    /// <summary>The OS's login entry (DESIGN.md §9, "Starting at login").</summary>
    public ILoginItems LoginItems { get; }

    /// <summary>This copy of Deventry, which the login entry may start. Set at launch: a source build by its build output.</summary>
    public DeventryCopy ThisCopy
    {
        get;
        set
        {
            field = value;
            _startAtLogin = null;
        }
    }

    private StartAtLogin? _startAtLogin;

    /// <summary>Settings → General's <b>Start Deventry when I log in</b>, and tidying the entry up at launch.</summary>
    public StartAtLogin StartAtLogin =>
        _startAtLogin ??= new StartAtLogin(LoginItems, ThisCopy, State.LoginItem, SaveState, Loggers.CreateLogger("LoginItems"));

    /// <summary>The version the running app was built with (<c>-p:Version=…</c> in packaging/), without build metadata.</summary>
    internal static AppVersion BuiltVersion() =>
        AppVersion.TryParse(InformationalVersion())
        ?? AppVersion.TryParse(typeof(AppServices).Assembly.GetName().Version?.ToString(3))
        ?? new AppVersion(0, 0, 0);

    /// <summary>Such as <c>0.1.0+842169b…</c>: the version, and the commit the .NET SDK records from the checkout.</summary>
    private static string? InformationalVersion() =>
        typeof(AppServices).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;

    /// <summary>OS notifications and the Dock/taskbar badge (DESIGN.md §10).</summary>
    public NotificationService Notifications { get; }

    /// <summary>Perforce ticket handling and changelists, shared by the tabs (DESIGN.md §18).</summary>
    public PerforceService Perforce { get; }

    /// <summary>The accounts tabs run under besides the Default one, and their API keys (DESIGN.md §4, "Accounts").</summary>
    public AccountsService Accounts { get; }

    /// <summary>The servers Ollama and llama.cpp accounts' models run on, and the ones Deventry started (DESIGN.md §18).</summary>
    public LocalServersService LocalServers { get; }

    /// <summary>Project tools: detecting a tab's project and running its actions (DESIGN.md §18).</summary>
    public ProjectToolsService ProjectTools { get; }

    /// <summary>
    /// Remote Control, the Claude app's connection to the tabs (DESIGN.md §18): whether the account can use it, the
    /// presence file every <c>claude</c> is told about, and which tabs are connected.
    /// </summary>
    public RemoteControlService RemoteControl { get; }

    /// <summary>
    /// The remote clients (DESIGN.md §18, "Remote clients"): the desk they reach the tabs through, and the bots,
    /// Telegram's and Discord's, started once the tabs are up.
    /// </summary>
    public RemoteClientsService RemoteClients { get; }

    /// <summary>
    /// The ticket providers (DESIGN.md §18, "Tickets"): GitHub's and YouTrack's servers, their tokens, and a folder's
    /// ticket sources, for the groups' Tickets tabs.
    /// </summary>
    public TicketsService Tickets { get; }

    /// <summary>
    /// Keeping the computer from sleeping (DESIGN.md §9, "Keeping the computer awake"): Settings → General's <b>Keep
    /// this computer awake</b>, which the header's cup turns on and off, and tabs connected to the Claude app.
    /// </summary>
    public KeepAwakeService KeepAwake { get; }

    /// <summary>Shutting down or sleeping once the agents are done: the header cup's menu (DESIGN.md §9, "When the agents are done").</summary>
    public WhenDoneService WhenDone { get; }

    /// <summary>The timed messages, sent at their times while Deventry runs (DESIGN.md §18, "Timed messages").</summary>
    public TimedMessagesService TimedMessages { get; }

    /// <summary>The OS's trash, which a Files tab's explorer deletes to (DESIGN.md §18, "Project files", "Renaming and deleting").</summary>
    public ITrash Trash { get; }

    /// <summary>
    /// Claude's service status from status.claude.com (DESIGN.md §18, "Service status"), the first of
    /// <see cref="ServiceStatuses"/>.
    /// </summary>
    public ServiceStatusService ServiceStatus { get; }

    /// <summary>
    /// Each agent's service status from its status page, in the order of <see cref="StatusPage.All"/>: the header's
    /// Status button and the banner. The window starts them at launch; tabs report API errors to their agent's.
    /// </summary>
    public IReadOnlyList<ServiceStatusService> ServiceStatuses { get; }

    /// <summary>The service status of an agent (<see cref="AgentKinds"/>); Claude Code's for one Deventry doesn't know.</summary>
    public ServiceStatusService StatusFor(string? agentKind) => ServiceStatuses.FirstOrDefault(s => s.Page.AgentKind == agentKind) ?? ServiceStatuses[0];

    /// <summary>The Claude Code sessions running on this machine, and the names they're reached by (DESIGN.md §13).</summary>
    public LiveSessionsService LiveSessions { get; }

    /// <summary>The logs the tabs' projects' editors write, read as they're written (DESIGN.md §18, "Editor logs").</summary>
    public EditorLogService EditorLogs { get; }

    /// <summary>Makes the updater for a <c>claude</c> path (DESIGN.md §12). Tests replace it.</summary>
    internal Func<string, IClaudeUpdater> UpdaterFactory { get; set; }

    public IClaudeUpdater CreateUpdater(string claudePath) => UpdaterFactory(claudePath);

    /// <summary>Makes Claude Code's installer for the setup screen (DESIGN.md §12, "Installing Claude Code"). Tests replace it.</summary>
    internal Func<IClaudeInstaller> InstallerFactory { get; set; }

    public IClaudeInstaller CreateInstaller() => InstallerFactory();

    /// <summary>Claude Code update checks and <b>Update now</b>, once Claude Code has been found.</summary>
    public ClaudeUpdateService? ClaudeUpdates { get; private set; }

    /// <summary>The Claude Code version new tabs start with.</summary>
    public Version? InstalledClaudeVersion => ClaudeUpdates?.InstalledVersion ?? Install?.Version;

    /// <summary>Runs git for "working tree vs HEAD" and the library's uncommitted-changes check (DESIGN.md §8, §9).</summary>
    public GitWorkingTree Git { get; }

    /// <summary>The process trees of the tabs' <c>claude</c> processes. Null when unavailable (tests, other OSes).</summary>
    public IProcessTreeTracker? ProcessTrees { get; }

    /// <summary>The session library, leases and settings sync (DESIGN.md §9, §14).</summary>
    public LibraryService Library { get; }

    /// <summary>The projects' scratch pads (DESIGN.md §18, "Scratch pad").</summary>
    public ScratchPadService ScratchPads { get; }

    /// <summary>Each tab's unsent message, and the stash (DESIGN.md §5, "Drafts and the stash").</summary>
    public DraftService Drafts { get; }

    /// <summary>Removing worktree tabs' worktrees on their own, as Settings → General says (DESIGN.md §4, "Cleaning up worktrees").</summary>
    public WorktreeCleanupService Worktrees { get; }

    /// <summary>Joulene on the composer, shared by the tabs (DESIGN.md §5).</summary>
    public MascotService Mascot { get; }

    /// <summary>The game open against Joulene, shared by the tabs (DESIGN.md §18, "Games with Joulene").</summary>
    public GameService Games { get; }

    public AppPaths Paths { get; }

    public TimeProvider Time { get; }

    /// <summary>Starts processes (DESIGN.md §15): <c>claude</c>, git, diff tools.</summary>
    public IProcessLauncher Launcher => _launcher;

    /// <summary>This Deventry is a demo, on a folder of its own, with a stand-in for Claude Code (DESIGN.md §11, "Demo mode"); null for any other.</summary>
    public DemoMode? Demo { get; }

    /// <summary>
    /// What every <c>claude</c> Deventry starts has in its environment: where the presence file is (DESIGN.md §18,
    /// "Remote Control"), and in a demo the variable that has Deventry stand in for Claude Code (DESIGN.md §11, "Demo
    /// mode"), which only <c>claude</c> gets.
    /// </summary>
    public IReadOnlyDictionary<string, string?> ClaudeVariables => Demo is null
        ? RemoteControl.ClaudeVariables
        : new Dictionary<string, string?>(RemoteControl.ClaudeVariables) { [StandInClaude.Variable] = "1" };

    /// <summary>
    /// What every <c>codex</c> Deventry starts, and runs to look for it and its sign-in, has in its environment: in a
    /// demo, the variable that has Deventry stand in for Codex (DESIGN.md §11, "Demo mode"), which only <c>codex</c> gets.
    /// </summary>
    public IReadOnlyDictionary<string, string?> CodexVariables => Demo is null
        ? new Dictionary<string, string?>()
        : new Dictionary<string, string?> { [StandInCodex.Variable] = "1" };

    /// <summary>Where <b>Try the demo</b> writes its demos: the temporary folder; a test's own in tests.</summary>
    public string DemoFolderRoot { get; set; } = Path.GetTempPath();

    /// <summary>
    /// <b>Try the demo</b> (DESIGN.md §11, "Demo mode"): a demo written into a folder of its own and a second Deventry
    /// started on it, this one left as it was. Returns the demo's folder.
    /// </summary>
    public Task<string> StartDemoAsync() =>
        DemoLaunch.StartAsync(this, Environment.ProcessPath ?? throw new InvalidOperationException("Deventry doesn't know where it is."), DemoFolderRoot);

    /// <summary>
    /// The environment of the user's processes, <c>claude</c>, git, <c>p4</c> and diff tools, with the login shell's
    /// merged in when it's used (DESIGN.md §13, "Login shell environment"). The app starts reading it at launch.
    /// </summary>
    public UserEnvironment UserEnvironment { get; }

    /// <summary>
    /// The environment a tab's <c>claude</c> starts with, as the session factory builds it: the user environment,
    /// cleaned, with the tab's own variables on top (DESIGN.md §13). Read for what Claude Code's configuration says
    /// there, such as how long its prompt cache lasts (DESIGN.md §6, "Prompt cache"). Tests replace it, so the machine
    /// running them doesn't decide.
    /// </summary>
    internal Func<IReadOnlyDictionary<string, string?>, CancellationToken, Task<IReadOnlyDictionary<string, string>>> ClaudeEnvironmentFor { get; set; }

    public IPlatformServices Platform { get; }

    public IUiDispatcher Dispatcher { get; }

    public ILoggerFactory Loggers { get; }

    public ClaudeLocator Locator { get; }

    /// <summary>Finds <c>codex</c> (DESIGN.md §18, "Codex, a second agent").</summary>
    public CodexLocator CodexLocator { get; }

    /// <summary>Deventry's settings (DESIGN.md §14). Change them on the UI thread, then call <see cref="SaveSettings"/>.</summary>
    public AppSettings Settings { get; }

    /// <summary>Saved tabs, recent and favorite folders. Change on the UI thread, then call <see cref="SaveState"/>.</summary>
    public AppState State { get; }

    /// <summary>
    /// This machine's id in the session library, made up once and kept in the state: its shared usage's file (DESIGN.md
    /// §6, "Sharing across machines") and its leases, so a lease an earlier run here left is known for one (§9, "One
    /// machine at a time").
    /// </summary>
    public string MachineId { get; }

    /// <summary>Raised on the UI thread after settings change.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>
    /// Raised on the UI thread after usage history was cleared. The argument says whether each tab's saved token totals
    /// should be reset too (DESIGN.md §6, "Clear usage history").
    /// </summary>
    public event EventHandler<bool>? UsageHistoryCleared;

    /// <summary>Deletes stored usage samples and per-turn records, and optionally the tabs' token totals.</summary>
    public async Task ClearUsageHistoryAsync(bool alsoResetTabTotals)
    {
        if (UsageHistory is { } history)
        {
            await Task.Run(history.Clear);
        }
        UsageHistoryCleared?.Invoke(this, alsoResetTabTotals);
    }

    /// <summary>
    /// <b>Clear on every machine</b> (DESIGN.md §6, "Clear usage history"): clears this machine's usage history as
    /// <see cref="ClearUsageHistoryAsync"/> does, then the usage shared in the session library, leaving a note the other
    /// machines that share clear theirs by. Returns false when the library couldn't be reached; this machine's is cleared
    /// either way.
    /// </summary>
    public async Task<bool> ClearUsageHistoryEverywhereAsync(bool alsoResetTabTotals)
    {
        var shared = true;
        if (UsageHistory is { } history)
        {
            var at = await Task.Run(history.Clear);
            shared = Usage is null || await Usage.ClearEverywhereAsync(at, alsoResetTabTotals);
        }
        UsageHistoryCleared?.Invoke(this, alsoResetTabTotals);
        return shared;
    }

    /// <summary>Another machine cleared usage history on every machine, and the tracker cleared this one's (on the UI thread).</summary>
    internal void NotifyUsageHistoryCleared(bool alsoResetTabTotals) => UsageHistoryCleared?.Invoke(this, alsoResetTabTotals);

    public ClaudeInstall? Install { get; private set; }

    public IClaudeSessionFactory? Sessions { get; private set; }

    /// <summary>The Codex Deventry found, once it has looked and found one it can use.</summary>
    public CodexInstall? CodexInstall { get; private set; }

    /// <summary>Starts Codex tabs' sessions, once Codex is found; null until then (DESIGN.md §18, "Codex, a second agent").</summary>
    public ICodexSessionFactory? CodexSessions { get; private set; }

    /// <summary>Codex was found, or looked for again (on the UI thread).</summary>
    public event Action? CodexChanged;

    /// <summary>What looking for Codex last found, for Settings → Agents → Codex.</summary>
    public CodexLocateResult? CodexFound { get; private set; }

    public CopilotInstall? CopilotInstall { get; private set; }

    public ICopilotSessionFactory? CopilotSessions { get; private set; }

    public event Action? CopilotChanged;

    public CopilotLocateResult? CopilotFound { get; private set; }

    public CopilotLocator CopilotLocator { get; }

    public CopilotUpdateService CopilotUpdates { get; }

    public Func<string?, Task<CopilotLocateResult>> FindCopilot { get; set; }

    private int _copilotLookup;

    public async Task<CopilotLocateResult> LocateCopilotAsync()
    {
        if (!Settings.Agents.Copilot)
        {
            return new(null, CopilotInstallProblem.NotFound, "GitHub Copilot is disabled in Settings.");
        }
        var lookup = Interlocked.Increment(ref _copilotLookup);
        var result = await FindCopilot(Settings.Copilot.CopilotPath).ConfigureAwait(false);
        Dispatcher.Post(() =>
        {
            if (lookup != Volatile.Read(ref _copilotLookup) || !Settings.Agents.Copilot)
            {
                return;
            }
            CopilotFound = result;
            if (result is { IsUsable: true, Install: { } install })
            {
                UseCopilotInstall(install);
                CheckCopilotAccount(CopilotAuth!, lookup);
            }
            else
            {
                CopilotInstall = null;
                CopilotAuth = null;
                CopilotSessions = null;
                CopilotUpdates.SetInstall(null);
                UseCopilotAccount(null);
            }
            CopilotChanged?.Invoke();
        });
        return result;
    }

    public void UseCopilotInstall(CopilotInstall install)
    {
        CopilotInstall = install;
        CopilotSessions = new CopilotSessionFactory(install.Path, _launcher, Time, Loggers, UserEnvironment);
        CopilotAuth = new CopilotAuth(install.Path, _launcher, Time, UserEnvironment);
        CopilotUpdates.SetInstall(install);
        CopilotUpdates.Start();
    }

    public string? CopilotHome { get; set; }

    internal CopilotHistory CopilotHistory { get; }

    public CopilotAuth? CopilotAuth { get; private set; }

    public CopilotUsageService CopilotUsage { get; }

    /// <summary>
    /// The account Copilot is signed in to, as Copilot last said it (<c>auth.getStatus</c>): from the check once it's found,
    /// Settings, the setup screen, or a Copilot tab that started. The header's while a Copilot tab is selected (DESIGN.md
    /// §18, "The header follows the selected tab's agent"). Null until one has said, and once Copilot isn't found.
    /// </summary>
    public CopilotAccountStatus? CopilotAccount { get; private set; }

    /// <summary><see cref="CopilotAccount"/> changed (on the UI thread).</summary>
    public event Action? CopilotAccountChanged;

    /// <summary>Deventry is asking Copilot which account it's signed in to, for the header, since it was found.</summary>
    public bool IsCheckingCopilotAccount { get; private set; }

    // How many times Copilot has said its account, on the UI thread: a check at launch drops its answer once anything else has.
    private int _copilotAccountSaid;

    /// <summary>Copilot said its account, or isn't found (null): the header follows, on the UI thread.</summary>
    internal void UseCopilotAccount(CopilotAccountStatus? account) => Dispatcher.Post(() => SetCopilotAccount(account));

    private void SetCopilotAccount(CopilotAccountStatus? account)
    {
        ++_copilotAccountSaid;
        // Who it's signed in as, not the record: its models are a list, which a record compares by reference.
        if ((account?.SignedIn, account?.Login, account?.Host, account?.AuthType)
            != (CopilotAccount?.SignedIn, CopilotAccount?.Login, CopilotAccount?.Host, CopilotAccount?.AuthType))
        {
            CopilotAccount = account;
            CopilotAccountChanged?.Invoke();
        }
    }

    /// <summary>
    /// Once Copilot is found, asks it in the background which account it's signed in to (<c>auth.getStatus</c>, without
    /// its models), so the header names it from launch rather than once Settings opens or a Copilot tab starts (DESIGN.md
    /// §18, "GitHub Copilot CLI, through ACP"). Only while the header doesn't know yet; what Settings or a tab says
    /// meanwhile wins, and so does a newer lookup. On the UI thread.
    /// </summary>
    private void CheckCopilotAccount(CopilotAuth auth, int lookup)
    {
        var host = CopilotAccountTypes.Host(Settings.Copilot);
        if (CopilotAccount is not null || IsCheckingCopilotAccount
            || Settings.Copilot.AccountType == CopilotAccountTypes.Enterprise && host is null)
        {
            return;
        }
        var said = _copilotAccountSaid;
        IsCheckingCopilotAccount = true;
        CopilotAccountChanged?.Invoke();
        _ = Task.Run(async () =>
        {
            CopilotAccountStatus? status = null;
            try
            {
                status = await auth.GetAccountAsync(Paths.DataDirectory, includeModels: false, host).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException or JsonException)
            {
                Loggers.CreateLogger("Copilot").LogInformation(ex, "Couldn't check which account Copilot is signed in to.");
            }
            finally
            {
                Dispatcher.Post(() =>
                {
                    IsCheckingCopilotAccount = false;
                    if (status is not null && said == _copilotAccountSaid && lookup == Volatile.Read(ref _copilotLookup) && Settings.Agents.Copilot)
                    {
                        SetCopilotAccount(status);
                    }
                    CopilotAccountChanged?.Invoke();
                });
            }
        });
    }

    /// <summary>
    /// Looks for Codex, as Settings → Agents → Codex names it or where it's installed. Found and usable, Codex tabs can
    /// start. Called at launch, and again from Settings and the setup screen.
    /// </summary>
    public async Task<CodexLocateResult> LocateCodexAsync()
    {
        if (!Settings.Agents.Codex)
        {
            return new(null, CodexInstallProblem.NotFound, "Codex is disabled in Settings.");
        }
        var result = await FindCodex(Settings.Codex.CodexPath).ConfigureAwait(false);
        Dispatcher.Post(() =>
        {
            if (!Settings.Agents.Codex)
            {
                return;
            }
            CodexFound = result;
            if (result is { IsUsable: true, Install: { } install })
            {
                UseCodexInstall(install);
            }
            CodexChanged?.Invoke();
        });
        return result;
    }

    /// <summary>How <see cref="LocateCodexAsync"/> looks, given the path Settings names: <see cref="CodexLocator"/>'s way, but a test's own.</summary>
    internal Func<string?, Task<CodexLocateResult>> FindCodex { get; set; }

    public void UseCodexInstall(CodexInstall install)
    {
        CodexInstall = install;
        CodexSessions = new CodexSessionFactory(install.Path, _launcher, Time, Loggers, Diagnostics, UserEnvironment);
        CodexAuth = new CodexAuth(install.Path, _launcher, Time, UserEnvironment, CodexVariables);
    }

    /// <summary>
    /// Codex's own folder, which History reads its sessions from (DESIGN.md §18, "Codex, a second agent"): the app gives
    /// it <see cref="CodexLocator.HomeFor"/>. Null reads none: tests.
    /// </summary>
    public string? CodexHome { get; set; }

    /// <summary>Codex's own sign-in, once Codex is found (DESIGN.md §18, "Installing and signing in").</summary>
    public CodexAuth? CodexAuth { get; private set; }

    /// <summary>
    /// The account Codex is signed in to, as the last Codex session that started said it (<c>account/read</c>): the header's
    /// while a Codex tab is selected (DESIGN.md §18, "The header follows the selected tab's agent"). Null until one has, and
    /// once Codex signs out.
    /// </summary>
    public AccountInfo? CodexAccount { get; private set; }

    /// <summary><see cref="CodexAccount"/> changed (on the UI thread).</summary>
    public event Action? CodexAccountChanged;

    /// <summary>A Codex session said its account, or Codex signed out (null): the header follows, on the UI thread.</summary>
    internal void UseCodexAccount(AccountInfo? account) => Dispatcher.Post(() =>
    {
        if (account != CodexAccount)
        {
            CodexAccount = account;
            CodexAccountChanged?.Invoke();
        }
    });

    /// <summary>The variable the Default account's token comes from (<c>CLAUDE_CODE_OAUTH_TOKEN</c>), or null.</summary>
    public string? ClaudeEnvironmentToken { get; private set; }

    public bool ClaudeSignInReported { get; private set; }

    public event Action? ClaudeEnvironmentTokenChanged;

    internal void UseClaudeAccount(AccountInfo account) => Dispatcher.Post(() =>
    {
        var token = account.EnvironmentToken;
        var changed = token != ClaudeEnvironmentToken || !ClaudeSignInReported;
        ClaudeEnvironmentToken = token;
        ClaudeSignInReported = true;
        if (changed)
        {
            ClaudeEnvironmentTokenChanged?.Invoke();
        }
    });

    /// <summary>Codex's installer. Tests replace it: the real one would install Codex on the machine running them.</summary>
    internal Func<ICodexInstaller> CodexInstallerFactory { get; set; }

    public ICodexInstaller CreateCodexInstaller() => CodexInstallerFactory();

    /// <summary>For tests: Codex tabs' sessions come from <paramref name="factory"/> instead of a real <c>codex</c>.</summary>
    internal void UseCodexSessionFactory(ICodexSessionFactory factory) => CodexSessions = factory;

    internal void UseCopilotSessionFactory(ICopilotSessionFactory factory)
    {
        CopilotSessions = factory;
        CopilotChanged?.Invoke();
    }

    public ClaudeAuth? Auth { get; private set; }

    /// <summary>Where Claude Code keeps transcripts, from <c>claude auth status</c> (DESIGN.md §11).</summary>
    public string? ProjectsDirectory { get; set; }

    /// <summary>Claude Code's config folder, from <c>claude auth status</c>: where its user settings are.</summary>
    public string? ClaudeConfigDirectory { get; set; }

    /// <summary>Where an organization's <c>managed-settings.json</c> for Claude Code is. Null reads none: tests.</summary>
    public string? ClaudeManagedSettingsDirectory { get; set; } = StartingPermissionMode.ManagedDirectory;

    /// <summary>
    /// What Claude Code's settings say about the permission mode a session in <paramref name="folder"/> starts in
    /// (DESIGN.md §7, "Starting mode"); null reads only the user's and managed settings. Reads files.
    /// </summary>
    public StartingPermissionMode ReadStartingPermissionMode(string? folder) =>
        StartingPermissionMode.Read(ClaudeSettingsFilesFor(folder));

    /// <summary>
    /// Claude Code's settings files for a session in <paramref name="folder"/>, the one that wins first; null reads only
    /// the user's and managed settings.
    /// </summary>
    public IReadOnlyList<ClaudeSettingsFile> ClaudeSettingsFilesFor(string? folder) =>
        StartingPermissionMode.SettingsFiles(ClaudeManagedSettingsDirectory, ClaudeConfigDirectory, folder);

    /// <summary>
    /// Claude Code may start in <paramref name="folder"/> without asking about what the folder's own configuration runs
    /// (DESIGN.md §7, "Folder trust"): the user trusted it or a folder it's in, or turned the question off.
    /// </summary>
    public bool IsFolderTrusted(string folder) =>
        !Settings.ClaudeCode.AskBeforeUsingFolderSettings || FolderTrust.IsTrusted(State.TrustedFolders ?? [], folder);

    /// <summary>Remembers that the user trusts <paramref name="folder"/>.</summary>
    public void TrustFolder(string folder)
    {
        var trusted = State.TrustedFolders ??= [];
        if (!FolderTrust.IsTrusted(trusted, folder))
        {
            trusted.Add(folder);
            SaveState();
        }
    }

    private readonly Dictionary<string, WeakReference<ProjectFileIndex>> _fileIndexes = new(StringComparer.Ordinal);

    /// <summary>
    /// The <c>@</c> file index for <paramref name="folder"/>, one for all the tabs in it (DESIGN.md §5, "Composer"). Held
    /// weakly here: the tabs keep it, and it goes once they've all closed. Called on the UI thread.
    /// </summary>
    public ProjectFileIndex FileIndexFor(string folder)
    {
        var key = FolderHistory.Normalize(folder);
        if (_fileIndexes.TryGetValue(key, out var weak) && weak.TryGetTarget(out var index))
        {
            return index;
        }
        foreach (var gone in _fileIndexes.Where(e => !e.Value.TryGetTarget(out _)).Select(e => e.Key).ToArray())
        {
            _fileIndexes.Remove(gone);
        }
        index = new ProjectFileIndex(folder, Git, Time);
        _fileIndexes[key] = new WeakReference<ProjectFileIndex>(index);
        return index;
    }

    /// <summary>Reads the folders a path typed after <c>@</c> names (DESIGN.md §5, "Autocomplete").</summary>
    public MentionFolderReader MentionFolders { get; }

    /// <summary>The user's home folder, for <c>@~/</c>. Tests give it a folder of their own.</summary>
    public string HomeFolder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>For the working line's verbs (DESIGN.md §5). Tests give it a seed.</summary>
    public Random Random { get; set; } = Random.Shared;

    /// <summary>The local usage history (DESIGN.md §6), once usage tracking has started.</summary>
    public UsageStore? UsageHistory { get; private set; }

    /// <summary>App-wide plan usage, once signed in. Null in tests that don't need it.</summary>
    public UsageTracker? Usage { get; private set; }

    /// <summary>Opens the usage history and starts polling plan usage. Called once, after sign-in.</summary>
    /// <param name="poll">Ask for the plan's usage now; without, <see cref="UsageTracker.Start"/> does, once Claude Code is signed in.</param>
    public UsageTracker StartUsageTracking(bool poll = true)
    {
        if (Usage is null)
        {
            UsageHistory = new UsageStore(Paths.UsageDatabase, Time);
            Usage = new UsageTracker(this, UsageHistory);
            if (poll)
            {
                Usage.Start();
            }
        }
        return Usage;
    }

    public void UseInstall(ClaudeInstall install)
    {
        Install = install;
        Sessions = new ClaudeSessionFactory(install.Path, _launcher, Time, Loggers, Diagnostics, UserEnvironment);
        Auth = new ClaudeAuth(install.Path, _launcher, Time, environment: ClaudeVariables, userEnvironment: UserEnvironment);
        ClaudeUpdates = new ClaudeUpdateService(this, CreateUpdater(install.Path), install.Version);
    }

    /// <summary>What Claude Code has sent that Deventry doesn't know yet, for Settings → Advanced → Diagnostics (DESIGN.md §16).</summary>
    public ProtocolDiagnostics Diagnostics { get; } = new();

    /// <summary>A new protocol log for a session when Settings → Advanced turns logging on, otherwise null (DESIGN.md §13).</summary>
    public string? ProtocolLogPath(string label) =>
        Settings.Advanced.LogProtocol ? Path.Combine(Paths.ProtocolLogDirectory, ProtocolLog.FileName(Time.GetUtcNow(), label)) : null;

    /// <summary>
    /// Keeps the models a session of <paramref name="agent"/> offered (Claude Code's <c>initialize</c> reply, Codex's
    /// <c>model/list</c>, Copilot's new or loaded session), for the model and effort lists in Settings and Tab settings,
    /// and the rows of tabs that haven't started (DESIGN.md §14). Claude Code's own "default" entry isn't a model to pick.
    /// </summary>
    public void RememberModels(IAgentType agent, IReadOnlyList<ModelInfo>? models)
    {
        var offered = models?.Where(m => m.Value != "default").ToList() ?? [];
        // A resumed Copilot session reports its own model, not the one a new session starts on: keep the one known.
        if (!offered.Any(m => m.IsDefault) && KnownDefaultModel(agent) is { } known)
        {
            offered = [.. offered.Select(m => m.Value == known ? m with { IsDefault = true } : m)];
        }
        if (agent.Kind == AgentKinds.Copilot)
        {
            // ACP only says the levels of the model a session is on: keep the others' from Copilot's catalog.
            offered = [.. WithKnownEfforts(agent, offered)];
        }
        if (offered.Count > 0 && !offered.SequenceEqual(KnownModels(agent), ModelInfoComparer.Instance))
        {
            if (agent.Kind == AgentKinds.Codex)
            {
                State.KnownCodexModels = offered;
            }
            else if (agent.Kind == AgentKinds.Copilot)
            {
                State.KnownCopilotModels = offered;
            }
            else
            {
                State.KnownModels = offered;
            }
            SaveState();
        }
    }

    /// <summary>The models <paramref name="agent"/> last offered on this machine (<see cref="RememberModels"/>).</summary>
    public IReadOnlyList<ModelInfo> KnownModels(IAgentType agent) =>
        agent.Kind switch
        {
            AgentKinds.Codex => State.KnownCodexModels,
            AgentKinds.Copilot => State.KnownCopilotModels,
            _ => State.KnownModels,
        };

    /// <summary>
    /// The model <paramref name="agent"/> last said it starts a new session on, when it says (Codex and Copilot); null
    /// when it never has.
    /// </summary>
    public string? KnownDefaultModel(IAgentType agent) => KnownModels(agent).FirstOrDefault(m => m.IsDefault)?.Value;

    /// <summary>
    /// <paramref name="models"/>, with the effort levels, default effort and description <paramref name="agent"/> last
    /// gave each one that has none: a Copilot session only says those of the model it's on.
    /// </summary>
    public IReadOnlyList<ModelInfo> WithKnownEfforts(IAgentType agent, IReadOnlyList<ModelInfo> models)
    {
        var known = KnownModels(agent);
        if (known.Count == 0)
        {
            return models;
        }
        return [.. models.Select(model => known.FirstOrDefault(k => k.Value == model.Value) is { } other ? WithDetails(model, other) : model)];
    }

    // The model as offered, with what it doesn't say taken from what's known of it.
    private static ModelInfo WithDetails(ModelInfo model, ModelInfo known) => model with
    {
        SupportsEffort = model.SupportedEffortLevels.Count > 0 ? model.SupportsEffort : known.SupportsEffort,
        SupportedEffortLevels = model.SupportedEffortLevels.Count > 0 ? model.SupportedEffortLevels : known.SupportedEffortLevels,
        DefaultEffort = model.DefaultEffort ?? known.DefaultEffort,
        Description = model.Description ?? known.Description,
        UsageDetails = model.UsageDetails ?? known.UsageDetails,
    };

    private Task? _copilotCatalog;

    /// <summary>
    /// Once a run, asks Copilot for its catalog, in the background: the effort levels of the models a session isn't on,
    /// and the Auto routing tiers, for a Copilot tab's menus (DESIGN.md §18, "GitHub Copilot CLI, through ACP"). Every
    /// caller gets the same task, which ends once what it found is kept, on the UI thread.
    /// </summary>
    public Task LearnCopilotCatalogAsync(string workingDirectory, string? host)
    {
        if (CopilotAuth is not { } auth)
        {
            return Task.CompletedTask;
        }
        var learned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _copilotCatalog, learned.Task, null) is { } started)
        {
            return started;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var status = await auth.GetAccountAsync(workingDirectory, includeModels: true, host).ConfigureAwait(false);
                UseCopilotAccount(status);
                Dispatcher.Post(() =>
                {
                    RememberCopilotCatalog(status);
                    learned.TrySetResult();
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException or JsonException)
            {
                Loggers.CreateLogger("Copilot").LogInformation(ex, "Couldn't read Copilot's model catalog.");
                learned.TrySetResult();
            }
        });
        return learned.Task;
    }

    /// <summary>
    /// Keeps what Copilot's catalog says of the models it offers and its Auto routing tiers (<c>models.list</c>), from
    /// Settings or <see cref="LearnCopilotCatalogAsync"/>.
    /// </summary>
    public void RememberCopilotCatalog(CopilotAccountStatus status)
    {
        if (!status.SignedIn)
        {
            return;
        }
        var changed = false;
        if (status.Models.Count > 0)
        {
            var known = State.KnownCopilotModels;
            List<ModelInfo> models = known.Count == 0 ? [.. status.Models]
                : [.. known.Select(model => status.Models.FirstOrDefault(m => m.Value == model.Value) is { } listed
                    ? model with
                    {
                        SupportsEffort = listed.SupportedEffortLevels.Count > 0 ? listed.SupportsEffort : model.SupportsEffort,
                        SupportedEffortLevels = listed.SupportedEffortLevels.Count > 0 ? listed.SupportedEffortLevels : model.SupportedEffortLevels,
                        DefaultEffort = listed.DefaultEffort ?? model.DefaultEffort,
                        Description = listed.Description ?? model.Description,
                        UsageDetails = listed.UsageDetails ?? model.UsageDetails,
                    }
                    : model)];
            if (!models.SequenceEqual(known, ModelInfoComparer.Instance))
            {
                State.KnownCopilotModels = models;
                changed = true;
            }
        }
        if (status.AutoTiers.Count > 0 && !status.AutoTiers.SequenceEqual(State.KnownCopilotTiers))
        {
            State.KnownCopilotTiers = [.. status.AutoTiers];
            changed = true;
        }
        if ((status.Preferences?.Tier ?? status.DefaultTier) is { Length: > 0 } tier && tier != State.KnownCopilotDefaultTier)
        {
            State.KnownCopilotDefaultTier = tier;
            changed = true;
        }
        if (changed)
        {
            SaveState();
            CopilotCatalogChanged?.Invoke();
        }
    }

    /// <summary>What Copilot's catalog says of its models or Auto's tiers changed (on the UI thread).</summary>
    public event Action? CopilotCatalogChanged;

    /// <summary>For tests: sessions come from <paramref name="factory"/> instead of a real <c>claude</c>.</summary>
    internal void UseSessionFactory(IClaudeSessionFactory factory) => Sessions = factory;

    /// <summary>For tests: the tabs record their turns with <paramref name="tracker"/>, which only polls once started.</summary>
    internal void UseUsageTracker(UsageTracker tracker)
    {
        UsageHistory = tracker.Store;
        Usage = tracker;
    }

    /// <summary>Saves settings shortly, so a burst of changes (typing in a field) writes once.</summary>
    /// <summary>
    /// Settings → Project tools, as one string to compare: whether they changed since a tab last looked. Worked out
    /// once per change for every tab, rather than by each.
    /// </summary>
    public string ProjectToolsSettingsKey => _projectToolsSettingsKey ??= JsonSerializer.Serialize(Settings.ProjectTools, JsonFileStore<AppSettings>.Options);

    private string? _projectToolsSettingsKey;

    public void SaveSettings()
    {
        _projectToolsSettingsKey = null;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        if (!SuspendSaving)
        {
            Debounce(ref _pendingSettingsSave, () => JsonFileStore<AppSettings>.Serialize(Settings), _settingsStore);
        }
    }

    public void SaveState()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
        if (!SuspendSaving)
        {
            Debounce(ref _pendingStateSave, () => JsonFileStore<AppState>.Serialize(State), _stateStore);
        }
    }

    /// <summary>
    /// Set while Deventry hands over to a new build of itself (DESIGN.md §9, "Working on Deventry"): the new build
    /// owns the settings and state files then, so nothing is written from here, even at shutdown. Setting it drops
    /// saves still waiting; <see cref="FlushAsync"/> first.
    /// </summary>
    public bool SuspendSaving
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                _pendingSettingsSave?.Cancel();
                _pendingStateSave?.Cancel();
            }
        }
    }

    /// <summary>Raised on the UI thread when the state changes, for example the recent folders.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Writes anything still pending, for shutdown.</summary>
    public async Task FlushAsync()
    {
        if (SuspendSaving)
        {
            return;
        }
        _pendingSettingsSave?.Cancel();
        _pendingStateSave?.Cancel();
        await _settingsStore.SaveAsync(Settings);
        await _stateStore.SaveAsync(State);
        await ScratchPads.FlushAsync();
        await Drafts.FlushAsync();
    }

    /// <summary>
    /// The hidden utility session, started on first use and restarted if it has exited. Safe to call from any thread:
    /// the usage poller calls it from a timer.
    /// </summary>
    public async Task<UtilitySession> GetUtilitySessionAsync(CancellationToken cancellationToken = default)
    {
        await _utilityLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_utility is { Completion.IsCompleted: false })
            {
                return _utility;
            }
            if (_utility is not null)
            {
                await _utility.DisposeAsync().ConfigureAwait(false);
            }
            var factory = Sessions ?? throw new InvalidOperationException("Claude Code hasn't been found yet.");
            _utility = await UtilitySession.StartAsync(factory, Paths.UtilityDirectory, cancellationToken, ProtocolLogPath("utility"), ClaudeVariables).ConfigureAwait(false);
            return _utility;
        }
        finally
        {
            _utilityLock.Release();
        }
    }

    /// <summary>
    /// Stops the hidden utility session, for an update that can't replace a running <c>claude</c> (WinGet). It starts
    /// again the next time it's needed.
    /// </summary>
    public async Task StopUtilitySessionAsync()
    {
        await _utilityLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_utility is not null)
            {
                await _utility.DisposeAsync().ConfigureAwait(false);
                _utility = null;
            }
        }
        finally
        {
            _utilityLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Worktrees.Dispose();
        Games.Dispose();
        Mascot.Dispose();
        ScratchPads.Dispose();
        Library.Dispose();
        await RemoteClients.DisposeAsync();
        Notifications.Dispose();
        RemoteControl.Dispose();
        TimedMessages.Dispose();
        WhenDone.Dispose();
        KeepAwake.Dispose();
        foreach (var status in ServiceStatuses)
        {
            status.Dispose();
        }
        LiveSessions.Dispose();
        EditorLogs.Dispose();
        // The servers Deventry started for Ollama and llama.cpp accounts: nothing else was using them.
        await LocalServers.DisposeAsync();
        if (ClaudeUpdates is not null)
        {
            await ClaudeUpdates.DisposeAsync();
            ClaudeUpdates = null;
        }
        await CopilotUpdates.DisposeAsync();
        await CopilotUsage.DisposeAsync();
        if (Usage is not null)
        {
            await Usage.DisposeAsync();
            Usage = null;
        }
        UsageHistory?.Dispose();
        UsageHistory = null;
        if (_utility is not null)
        {
            await _utility.DisposeAsync();
            _utility = null;
        }
        Http.Dispose();
    }

    /// <summary>
    /// Waits briefly, then serializes on the UI thread (which owns the objects) and writes the file in the background.
    /// </summary>
    private void Debounce<T>(ref CancellationTokenSource? pending, Func<string> serialize, JsonFileStore<T> store) where T : class, new()
    {
        CancellationTokenSource cts;
        lock (_saveLock)
        {
            pending?.Cancel();
            cts = new CancellationTokenSource();
            pending = cts;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(SaveDelay, Time, cts.Token);
                Dispatcher.Post(() =>
                {
                    if (cts.IsCancellationRequested)
                    {
                        return;
                    }
                    var json = serialize();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await store.WriteAsync(json);
                        }
                        catch (IOException ex)
                        {
                            Loggers.CreateLogger("Save").LogWarning(ex, "Couldn't save {Path}.", store.Path);
                        }
                    });
                });
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer save.
            }
        });
    }
}

/// <summary>Compares models by what Settings and the tabs' rows show of them: the id, name, effort levels and defaults.</summary>
internal sealed class ModelInfoComparer : IEqualityComparer<ModelInfo>
{
    public static readonly ModelInfoComparer Instance = new();

    public bool Equals(ModelInfo? x, ModelInfo? y) =>
        ReferenceEquals(x, y) || x is not null && y is not null && x.Value == y.Value && x.DisplayName == y.DisplayName
            && x.SupportsEffort == y.SupportsEffort && x.SupportedEffortLevels.SequenceEqual(y.SupportedEffortLevels)
            && x.IsDefault == y.IsDefault && x.DefaultEffort == y.DefaultEffort
            && x.Description == y.Description && x.UsageDetails == y.UsageDetails;

    public int GetHashCode(ModelInfo obj) => HashCode.Combine(obj.Value, obj.DisplayName);
}
