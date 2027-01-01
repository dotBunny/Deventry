using System.Text.Json;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.App.Demo;
using Deventry.App.Editor;
using Deventry.Core;
using Deventry.Core.Accessibility;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Composer;
using Deventry.Core.Credentials;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Git;
using Deventry.Core.LoginItems;
using Deventry.Core.Media;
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
    /// Shuts the computer down or puts it to sleep once Claude is done (DESIGN.md §9, "When Claude is done"). Null can't:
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
        ProcessTrees = processTrees;
        _settingsStore = new JsonFileStore<AppSettings>(paths.SettingsFile, Loggers.CreateLogger("Settings"));
        _stateStore = new JsonFileStore<AppState>(paths.StateFile, Loggers.CreateLogger("State"));
        Settings = _settingsStore.Load();
        State = _stateStore.Load();
        // Every agent's own settings from the start, so they're saved whole (DESIGN.md §13, "Agents as plugins").
        foreach (var agent in AgentsService.AllTypes)
        {
            agent.SettingsIn(Settings.Agents);
        }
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
        UserEnvironment = new UserEnvironment(loginShell, () => Settings.Agents.UseLoginShellEnvironment, Loggers.CreateLogger("LoginShell"));
        ClaudeEnvironmentFor = async (overrides, cancellationToken) =>
            ClaudeEnvironment.From(await UserEnvironment.GetAsync(cancellationToken).ConfigureAwait(false), overrides);
        KeepAwake = new KeepAwakeService(this, sleepBlocker ?? new NoSleepBlocker());
        // Before the timed messages, which tell it their next time as they start.
        WhenDone = new WhenDoneService(this, computerPower ?? new NoComputerPower());
        RemoteControl = new RemoteControlService(this);
        var otherPrograms = projectToolPaths ?? ProjectToolPaths.ForCurrentUser();
        Locator = new ClaudeLocator(launcher, timeProvider, UserEnvironment, ClaudeVariables, new ClaudeDesktop(otherPrograms, ToolOSExtensions.Current));
        // Every agent on this machine, made alike from Deventry's own services (DESIGN.md §13, "Agents as plugins").
        var agentContext = new AgentContext
        {
            Launcher = launcher,
            Time = timeProvider,
            Loggers = Loggers,
            Paths = paths,
            Environment = UserEnvironment,
            Diagnostics = Diagnostics,
            Settings = () => Settings.Agents,
            State = () => State.Agents,
            SaveState = SaveState,
            Post = dispatcher.Post,
            IsDemo = Demo is not null,
            Releases = new AgentReleaseFeed(Http, UserAgent, timeProvider),
        };
        Agents = new AgentRuntimes(AgentsService.AllTypes, agentContext);
        SkillCatalogs = agentContext.SkillCatalogs;
        Privacy = new PrivacyService(this);
        Agents.ClaudeCode().Locate = path => Locator.LocateAsync(path);
        Agents.ClaudeCode().Variables = () => ClaudeVariables;
        // Settings → Git → Path to Git, read as each run starts (DESIGN.md §14).
        Git = new GitWorkingTree(launcher, timeProvider, environment: UserEnvironment, logger: Loggers.CreateLogger("Git")) { ConfiguredPath = () => Settings.Git.Path };
        MentionFolders = new MentionFolderReader(Git, timeProvider);
        // Settings → Attachments → Path to FFmpeg, read at each check (DESIGN.md §18, "Videos as frames").
        Ffmpeg = new FfmpegTools(launcher, timeProvider, UserEnvironment) { ConfiguredPath = () => Settings.Attachments.FfmpegPath };
        VideoFrames = new VideoFrameMaker(launcher, timeProvider, Ffmpeg, new ContactSheets(), Loggers.CreateLogger("VideoFrames"));
        Library = new LibraryService(this);
        Agents.ClaudeCode().UseHistory(() => Library.History);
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
        ServiceStatuses = [.. AgentsService.AllTypes.Select(agent =>
            new ServiceStatusService(this, agent.StatusPage, agent.Kind, isDefault: agent.Kind == AgentsService.Default.Kind))];
        LiveSessions = new LiveSessionsService(this, systemProcesses);
        EditorLogs = new EditorLogService(this);
        UpdaterFactory = (agent, program) => Agents.For(agent).UpdaterFor(program);
        InstallerFactory = () => new ClaudeInstaller(ToolOSExtensions.Current, Paths.UtilityDirectory, _launcher, Time, UserEnvironment.Probe,
            ClaudeVariables, UserEnvironment);
        // Each agent's updates, which follow its runtime as it's found (DESIGN.md §12).
        AgentUpdates = [.. Agents.All.Select(runtime => new AgentUpdateService(this, runtime))];
        SettingsChanged += (_, _) =>
        {
            // Turning Use my login shell's environment on reads it now, if this run hasn't yet.
            UserEnvironment.Start();
            UpdateMotion();
            Library.OnSettingsChanged();
            ScratchPads.OnSettingsChanged();
            Mascot.OnSettingsChanged();
            Games.OnSettingsChanged();
            foreach (var updates in AgentUpdates)
            {
                updates.OnSettingsChanged();
            }
            Notifications.OnSettingsChanged();
            KeepAwake.OnSettingsChanged();
            Privacy.OnSettingsChanged();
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
    /// The ticket providers (DESIGN.md §18, "Tickets"): GitHub's, Jira's and YouTrack's servers, their tokens, and a folder's
    /// ticket sources, for the groups' Tickets tabs.
    /// </summary>
    public TicketsService Tickets { get; }

    /// <summary>
    /// Keeping the computer from sleeping (DESIGN.md §9, "Keeping the computer awake"): Settings → General's <b>Keep
    /// this computer awake</b>, which the header's cup turns on and off, and tabs connected to the Claude app.
    /// </summary>
    public KeepAwakeService KeepAwake { get; }

    /// <summary>Privacy mode: what's hidden while the user shares their screen (DESIGN.md §3, "Privacy mode").</summary>
    public PrivacyService Privacy { get; }

    /// <summary>Shutting down or sleeping once Claude is done: the header cup's menu (DESIGN.md §9, "When Claude is done").</summary>
    public WhenDoneService WhenDone { get; }

    /// <summary>The timed messages, sent at their times while Deventry runs (DESIGN.md §18, "Timed messages").</summary>
    public TimedMessagesService TimedMessages { get; }

    /// <summary>The OS's trash, which a Files tab's explorer deletes to (DESIGN.md §18, "Project files", "Renaming and deleting").</summary>
    public ITrash Trash { get; }

    /// <summary>
    /// Claude's service status from status.claude.com (DESIGN.md §18, "Service status"): the header's dot and the banner.
    /// The window starts it at launch; tabs report API errors to it.
    /// </summary>
    public ServiceStatusService ServiceStatus => ServiceStatuses[0];

    /// <summary>Each agent's provider's service status, in the App's order of the agents: Claude's first (DESIGN.md §18).</summary>
    public IReadOnlyList<ServiceStatusService> ServiceStatuses { get; }

    /// <summary><paramref name="agent"/>'s provider's service status.</summary>
    public ServiceStatusService StatusOf(IAgentType agent) =>
        ServiceStatuses[Math.Max(0, AgentsService.AllTypes.ToList().FindIndex(a => a.Kind == agent.Kind))];

    /// <summary>The Claude Code sessions running on this machine, and the names they're reached by (DESIGN.md §13).</summary>
    public LiveSessionsService LiveSessions { get; }

    /// <summary>The logs the tabs' projects' editors write, read as they're written (DESIGN.md §18, "Editor logs").</summary>
    public EditorLogService EditorLogs { get; }

    /// <summary>Makes the updater for an agent's program (DESIGN.md §12); null for one Deventry doesn't update. Tests replace it.</summary>
    internal Func<IAgentType, string, IAgentUpdater?> UpdaterFactory { get; set; }

    public IAgentUpdater? CreateUpdater(IAgentType agent, string program) => UpdaterFactory(agent, program);

    /// <summary>Makes Claude Code's installer for the setup screen (DESIGN.md §12, "Installing Claude Code"). Tests replace it.</summary>
    internal Func<IClaudeInstaller> InstallerFactory { get; set; }

    public IClaudeInstaller CreateInstaller() => InstallerFactory();

    /// <summary>Each agent's update checks and <b>Update now</b>, in the App's order of the agents (DESIGN.md §12).</summary>
    public IReadOnlyList<AgentUpdateService> AgentUpdates { get; }

    /// <summary><paramref name="agent"/>'s updates.</summary>
    public AgentUpdateService UpdatesFor(IAgentType agent) => AgentUpdates.First(u => u.Agent.Kind == agent.Kind);

    /// <summary>Claude Code's updates, once it's found; null until then.</summary>
    public AgentUpdateService? ClaudeUpdates => UpdatesFor(AgentsService.Default) is { IsAvailable: true } updates ? updates : null;

    /// <summary>The version of <paramref name="agent"/> its new tabs start with; null until it's found.</summary>
    public Version? InstalledVersion(IAgentType agent) =>
        UpdatesFor(agent).InstalledVersion ?? Agents.For(agent).Installation.Current?.Version;

    /// <summary>The Claude Code version new tabs start with.</summary>
    public Version? InstalledClaudeVersion => InstalledVersion(AgentsService.Default);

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

    /// <summary>The user's ffmpeg: found, checked and installed for Settings → Attachments (DESIGN.md §18, "Videos as frames").</summary>
    public FfmpegTools Ffmpeg { get; internal set; }

    /// <summary>Makes a video dropped on the composer into frames (DESIGN.md §18, "Videos as frames").</summary>
    public VideoFrameMaker VideoFrames { get; internal set; }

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

    /// <summary>The Claude Code Deventry uses, once found (<see cref="ClaudeCodeRuntime"/>).</summary>
    public ClaudeInstall? Install => Agents.ClaudeCode().Install;

    /// <summary>Starts Claude Code tabs' sessions, once found.</summary>
    public IClaudeSessionFactory? Sessions => Agents.ClaudeCode().Sessions;

    /// <summary>Every agent on this machine, in the order the App lists them (DESIGN.md §13, "Agents as plugins").</summary>
    public AgentRuntimes Agents { get; }

    internal SkillCatalogReads SkillCatalogs { get; }

    // A native write can outlive the Settings window that confirmed it.
    private readonly HashSet<IAgentSkills> _changingSkills = [];
    internal event Action<IAgentSkills>? SkillProfileChanged;

    /// <summary>An agent's own skills or plugins changed: the next read is a new one, and its tabs have a change waiting.</summary>
    internal void OnSkillProfileChanged(IAgentSkills provider)
    {
        SkillCatalogs.Forget(provider);
        SkillProfileChanged?.Invoke(provider);
    }

    internal async Task<SkillOutcome> ChangeSkillsAsync(IAgentSkills provider, SkillQuery query, SkillAction action)
    {
        if (!_changingSkills.Add(provider))
        {
            throw new InvalidOperationException("Another change to this profile is still in progress.");
        }
        try
        {
            var outcome = await Task.Run(() => provider.ApplyAsync(query, action, CancellationToken.None));
            OnSkillProfileChanged(provider);
            return outcome;
        }
        finally
        {
            _changingSkills.Remove(provider);
        }
    }

    /// <summary>A check may refresh the CLI's copy of a marketplace, so it shares the guard and never overlaps a change.</summary>
    internal async Task<IReadOnlyDictionary<string, string?>> CheckSkillUpdatesAsync(IAgentSkills provider, SkillQuery query,
        IReadOnlyList<PluginEntry> plugins)
    {
        if (!_changingSkills.Add(provider))
        {
            throw new InvalidOperationException("Another change to this profile is still in progress.");
        }
        try
        {
            return await Task.Run(() => provider.LatestVersionsAsync(query, plugins, CancellationToken.None));
        }
        finally
        {
            _changingSkills.Remove(provider);
        }
    }

    /// <summary>
    /// The agent a new tab starts with where its folder remembers none (DESIGN.md §11, "The default agent"): Settings →
    /// Tabs' <b>Default agent</b> once one is chosen and can start, otherwise the one Deventry opened on. Read as each
    /// tab or picker needs it, so a change in Settings applies to the next.
    /// </summary>
    public IAgentType NewTabAgent
    {
        get
        {
            var chosen = AgentsService.Chosen(Settings.General.DefaultAgent);
            return chosen is not null && AgentsService.CanStart(this, chosen) ? chosen : OpenedOnAgent;
        }
    }

    /// <summary>
    /// The agent Deventry opened on (DESIGN.md §11, "The start screen"): the first that was ready, Claude Code unless it
    /// wasn't and another was.
    /// </summary>
    public IAgentType OpenedOnAgent { get; set; } = AgentsService.Default;

    /// <summary>The variable the Default account's token comes from (<c>CLAUDE_CODE_OAUTH_TOKEN</c>), or null.</summary>
    public string? ClaudeEnvironmentToken { get; private set; }

    public bool ClaudeSignInReported { get; private set; }

    public event Action? ClaudeEnvironmentTokenChanged;

    internal void UseClaudeAccount(AccountInfo account) => Dispatcher.Post(() =>
    {
        Agents.ClaudeCode().ReportAccount(account);
        var token = account.EnvironmentToken;
        var changed = token != ClaudeEnvironmentToken || !ClaudeSignInReported;
        ClaudeEnvironmentToken = token;
        ClaudeSignInReported = true;
        if (changed)
        {
            ClaudeEnvironmentTokenChanged?.Invoke();
        }
    });

    public ClaudeAuth? Auth => Agents.ClaudeCode().Auth;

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
    /// The agents may start in <paramref name="folder"/> without asking about what the folder's own configuration runs
    /// (DESIGN.md §7, "Folder trust"): the user trusted it or a folder it's in, or turned the question off. Something new
    /// in a folder trusted on the trust card still asks (<see cref="TrustedConfigurationOf"/>).
    /// </summary>
    public bool IsFolderTrusted(string folder) =>
        !Settings.Agents.AskBeforeUsingFolderSettings || FolderTrust.IsTrusted(State.TrustedFolders ?? [], folder);

    /// <summary>
    /// What the trust card listed when <paramref name="folder"/> was trusted there; null when it was trusted otherwise,
    /// before Deventry kept this or by a folder it's in, which trusts whatever is in it.
    /// </summary>
    public IReadOnlyCollection<string>? TrustedConfigurationOf(string folder) =>
        State.TrustedConfiguration?.GetValueOrDefault(FolderHistory.Normalize(folder));

    /// <summary>
    /// Remembers that the user trusts <paramref name="folder"/>, with what its configuration listed then, if anything
    /// (<see cref="TrustedConfigurationOf"/>).
    /// </summary>
    public void TrustFolder(string folder, IReadOnlyList<string>? listed = null)
    {
        var trusted = State.TrustedFolders ??= [];
        if (!FolderTrust.IsTrusted(trusted, folder))
        {
            trusted.Add(folder);
        }
        if (listed is { Count: > 0 })
        {
            (State.TrustedConfiguration ??= new(StringComparer.Ordinal))[FolderHistory.Normalize(folder)] = [.. listed];
        }
        SaveState();
    }

    /// <summary>Forgets <paramref name="folder"/>, from Settings' list: its tabs ask again.</summary>
    public void ForgetTrustedFolder(string folder)
    {
        State.TrustedFolders?.RemoveAll(f => string.Equals(f, folder, StringComparison.Ordinal));
        State.TrustedConfiguration?.Remove(FolderHistory.Normalize(folder));
        SaveState();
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

    public void UseInstall(ClaudeInstall install) => Agents.ClaudeCode().UseResult(new ClaudeLocateResult(install, null, null));

    /// <summary>What Claude Code has sent that Deventry doesn't know yet, for Settings → Advanced → Diagnostics (DESIGN.md §16).</summary>
    public ProtocolDiagnostics Diagnostics { get; } = new();

    /// <summary>A new protocol log for a session when Settings → Advanced turns logging on, otherwise null (DESIGN.md §13).</summary>
    public string? ProtocolLogPath(string label) =>
        Settings.Advanced.LogProtocol ? Path.Combine(Paths.ProtocolLogDirectory, ProtocolLog.FileName(Time.GetUtcNow(), label)) : null;

    /// <summary>
    /// Keeps the models a session of <paramref name="agent"/> offered (Claude Code's <c>initialize</c> reply, Codex's
    /// <c>model/list</c>), for the model and effort lists in Settings and Tab settings, and the rows of tabs that haven't
    /// started (DESIGN.md §14).
    /// </summary>
    public void RememberModels(IAgentType agent, IReadOnlyList<ModelInfo>? models) => Agents.For(agent).Models.Remember(models);

    /// <summary>The models <paramref name="agent"/> last offered on this machine (<see cref="RememberModels"/>).</summary>
    public IReadOnlyList<ModelInfo> KnownModels(IAgentType agent) => Agents.For(agent).Models.Known;

    /// <summary>For tests: sessions come from <paramref name="factory"/> instead of a real <c>claude</c>.</summary>
    internal void UseSessionFactory(IClaudeSessionFactory factory) => Agents.ClaudeCode().UseSessionFactory(factory);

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
        Privacy.Dispose();
        foreach (var status in ServiceStatuses)
        {
            status.Dispose();
        }
        LiveSessions.Dispose();
        EditorLogs.Dispose();
        // The servers Deventry started for Ollama and llama.cpp accounts: nothing else was using them.
        await LocalServers.DisposeAsync();
        foreach (var updates in AgentUpdates)
        {
            await updates.DisposeAsync();
        }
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
