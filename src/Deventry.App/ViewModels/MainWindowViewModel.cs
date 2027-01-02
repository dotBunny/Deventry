using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Mascot;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Auth;
using Deventry.Core.Development;

namespace Deventry.App.ViewModels;

/// <summary>
/// Runs the startup checks, each agent found and signed in, and opens the tabs once one is ready, or shows the start
/// screen (DESIGN.md §2, §11).
/// </summary>
public sealed partial class MainWindowViewModel(AppServices services, string? initialFolder = null) : ViewModelBase, IAsyncDisposable, IRestartHost
{
    private ShellViewModel? _shell;

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; } = new BusyViewModel("Starting…");

    /// <summary>The start screen's agents stop following theirs once it's gone, and the header shows the tabs' agents.</summary>
    partial void OnCurrentPageChanged(ViewModelBase oldValue, ViewModelBase newValue)
    {
        (oldValue as StartViewModel)?.Dispose();
        OnHeaderUsageChanged();
    }

    /// <summary>The account menu, the sign-in banner and its dialog, and signing out (DESIGN.md §11).</summary>
    public AccountViewModel Account { get; } = new(services);

    /// <summary>
    /// The header's right end (DESIGN.md §6, "The header's agents"): the agents in use, with their status and usage, and
    /// each one's details. Null until the tabs are up.
    /// </summary>
    [ObservableProperty]
    public partial HeaderAgentsViewModel? HeaderAgents { get; private set; }

    /// <summary>
    /// The header's left side for the selected tab (DESIGN.md §6, "The header's agents"), its agent's to say
    /// (<see cref="Agents.IAgentUi.HeaderUsage"/>): the shared meters, an account's spend, or the agent's line.
    /// </summary>
    public ViewModelBase? HeaderUsage => CurrentPage is ShellViewModel ? AgentsService.Ui(_headerAgent).HeaderUsage(this, _shell?.SelectedTab) : null;

    /// <summary>The selected tab's agent's line at the header's left, for an agent with no limits to meter; null otherwise.</summary>
    public AgentHeaderViewModel? HeaderLine => HeaderUsage as AgentHeaderViewModel;

    public bool ShowsHeaderLine => HeaderLine is not null;

    // The agent whose part of the header shows: the selected tab's.
    private IAgentType _headerAgent = AgentsService.AllTypes[0];

    private void ShowHeaderAgent(IAgentType agent)
    {
        _headerAgent = agent;
        HeaderAgents?.ShowSelected(agent);
        OnHeaderUsageChanged();
    }

    private void OnHeaderUsageChanged()
    {
        OnPropertyChanged(nameof(HeaderUsage));
        OnPropertyChanged(nameof(HeaderLine));
        OnPropertyChanged(nameof(ShowsHeaderLine));
        OnPropertyChanged(nameof(HasUsage));
        OnPropertyChanged(nameof(ShowsSpend));
        OnPropertyChanged(nameof(ShowsTitle));
        OnPropertyChanged(nameof(ShowsUsageDetails));
    }

    /// <summary>
    /// Looks for every agent after the first, which the launch has found already, in the background, then asks each whether
    /// it's signed in, for the header's agents. <paramref name="located"/> has been looked for already.
    /// </summary>
    private static void LocateOtherAgents(AppServices services, IAgentRuntime? located = null)
    {
        foreach (var runtime in services.Agents.All.Skip(1))
        {
            _ = LocateAndCheckAsync(services, runtime, isLocated: ReferenceEquals(runtime, located));
        }
    }

    private static async Task LocateAndCheckAsync(AppServices services, IAgentRuntime runtime, bool isLocated)
    {
        try
        {
            if (!isLocated)
            {
                // The runtime takes what it found in a step posted to the UI thread: the sign-in is asked of that, after it.
                await AgentsService.LocateAsync(services, runtime);
            }
            await AgentsService.Ui(runtime.Type).CheckSignInAsync(services);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not found, or it couldn't say: the header leaves it out until it does.
        }
    }

    /// <summary>Claude's service status: the header's dot and the banner (DESIGN.md §18, "Service status").</summary>
    public ServiceStatusesViewModel ServiceStatus { get; } = new(services);

    /// <summary>The remote clients in the header's menu, and the dot on it when one needs the user (DESIGN.md §18, "Remote clients").</summary>
    public RemoteClientsMenuViewModel RemoteClients { get; } = new(services);

    /// <summary>The header's <b>Privacy mode</b>, in its menu and beside it while it's on (DESIGN.md §3, "Privacy mode").</summary>
    public PrivacyService Privacy { get; } = services.Privacy;

    /// <summary>Whether the computer is kept awake, which the header's cup says, and when, which its menu does (DESIGN.md §9, "Keeping the computer awake").</summary>
    public KeepAwakeService KeepAwake { get; } = services.KeepAwake;

    /// <summary>The header's cup, clicked: the computer may sleep, and isn't shut down or put to sleep once Claude is done.</summary>
    [RelayCommand]
    private void LetSleep()
    {
        if (WhenDone.CanCancel)
        {
            WhenDone.CancelCommand.Execute(null);
        }
        KeepAwake.Release();
    }

    /// <summary>The timed messages, for the header's clock and menu (DESIGN.md §18, "Timed messages").</summary>
    public TimedMessagesService TimedMessages { get; } = services.TimedMessages;

    /// <summary>The header menu's <b>When Claude is done</b>, and its banner (DESIGN.md §9, "When Claude is done").</summary>
    public WhenDoneService WhenDone { get; } = services.WhenDone;

    /// <summary>The signed-in email and plan, or null when signed out.</summary>
    public string? AccountText => Account.IsSignedIn ? Account.Summary : null;

    /// <summary>Why the usage header is missing, when usage tracking couldn't start.</summary>
    [ObservableProperty]
    public partial string? UsageNote { get; set; }

    /// <summary>The usage header (DESIGN.md §6), once signed in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsage), nameof(ShowsTitle), nameof(ShowsUsageDetails))]
    public partial UsageViewModel? Usage { get; set; }

    partial void OnUsageChanged(UsageViewModel? oldValue, UsageViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnUsageHeaderChanged;
        }
        if (newValue is not null)
        {
            newValue.PropertyChanged += OnUsageHeaderChanged;
        }
    }

    /// <summary>Plan usage arrived, or the detailed header was turned on or off: what the header shows follows.</summary>
    private void OnUsageHeaderChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UsageViewModel.HasData))
        {
            OnHeaderUsageChanged();
        }
        if (e.PropertyName is nameof(UsageViewModel.ShowDetails) or nameof(UsageViewModel.HasData))
        {
            OnPropertyChanged(nameof(ShowsUsageDetails));
        }
    }

    /// <summary>
    /// True once the selected tab's agent has said its usage, and its part of the header is the shared meters
    /// (<see cref="HeaderUsage"/>). An API-key account has no plan limits: the header shows its spend instead
    /// (<see cref="Spend"/>), or stays plain.
    /// </summary>
    public bool HasUsage => HeaderUsage is UsageViewModel { HasData: true };

    /// <summary>The header while the selected tab runs under an API key: its estimated spend (DESIGN.md §4, "Accounts").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsage), nameof(ShowsSpend), nameof(ShowsTitle), nameof(ShowsUsageDetails))]
    public partial AccountSpendViewModel? Spend { get; set; }

    public bool ShowsSpend => HeaderUsage is AccountSpendViewModel { IsShown: true };

    /// <summary>The detailed header's charts, which are the Default plan's: not while an API key's spend shows.</summary>
    public bool ShowsUsageDetails => HeaderUsage is UsageViewModel { ShowDetails: true };

    /// <summary>The header just says Deventry: no plan usage to show, no API key's spend, and no agent's line.</summary>
    public bool ShowsTitle => !HasUsage && !ShowsSpend && !ShowsHeaderLine;

    /// <summary>This is a demo (DESIGN.md §11, "Demo mode").</summary>
    public bool IsDemo => Services.Demo is not null;

    /// <summary>The demo's banner, with <b>Leave demo</b>: until dismissed, for as long as this demo runs.</summary>
    public bool ShowsDemoBanner => IsDemo && !_demoBannerDismissed;

    private bool _demoBannerDismissed;

    /// <summary><b>Leave demo</b>: closes it, as closing its window does, and its folder goes as it closes.</summary>
    [RelayCommand]
    private void LeaveDemo() => ExitRequested?.Invoke();

    [RelayCommand]
    private void DismissDemoBanner()
    {
        _demoBannerDismissed = true;
        OnPropertyChanged(nameof(ShowsDemoBanner));
    }

    /// <summary>
    /// Set by the window: it's too narrow for the session's meter beside everything else in the header, so the processes'
    /// totals make room, and the agents' lines fold to their dots, icons and tighter limits (DESIGN.md §6, "Header meters").
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeaderAgentsCompact))]
    public partial bool IsHeaderNarrow { get; set; }

    /// <summary>Set by the window: narrower still, so the agents are their dots and icons alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeaderAgentsCompact))]
    public partial bool IsHeaderNarrower { get; set; }

    /// <summary>The agents' lines folded to dots, icons and tighter limits: narrow, not narrower.</summary>
    public bool IsHeaderAgentsCompact => IsHeaderNarrow && !IsHeaderNarrower;

    partial void OnIsHeaderNarrowChanged(bool value) => FoldHeaderAgents();

    partial void OnIsHeaderNarrowerChanged(bool value) => FoldHeaderAgents();

    partial void OnHeaderAgentsChanged(HeaderAgentsViewModel? value) => FoldHeaderAgents();

    private void FoldHeaderAgents()
    {
        if (HeaderAgents is { } agents)
        {
            agents.IsCompact = IsHeaderAgentsCompact;
            agents.IsIconsOnly = IsHeaderNarrower;
        }
    }

    /// <summary>
    /// The header is the window's title bar, as in JetBrains Rider (DESIGN.md §3, "Window frame"), with Deventry's logo
    /// first: where the platform can (<see cref="IPlatformServices.CanMergeTitleBar"/>), unless Settings → Appearance → Use
    /// the system's title bar is on.
    /// </summary>
    public bool MergesTitleBar => services.Platform.CanMergeTitleBar && !services.Settings.Appearance.SystemTitleBar;

    /// <summary>Settings changed: Use the system's title bar applies at once.</summary>
    public void TitleBarSettingChanged() => OnPropertyChanged(nameof(MergesTitleBar));

    /// <summary>The header says Deventry when there's nothing else to show and no logo saying so.</summary>
    public bool ShowsHeaderTitle => ShowsTitle && !MergesTitleBar;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowsTitle) or nameof(MergesTitleBar))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsHeaderTitle)));
        }
    }

    /// <summary>Each agent's sidebar badge and the version and update rows on its Settings page (DESIGN.md §12).</summary>
    public IReadOnlyList<AgentUpdateViewModel> AgentUpdates { get; private set; } = [];

    /// <summary><paramref name="agent"/>'s updates as shown, once update checks start.</summary>
    public AgentUpdateViewModel? UpdatesFor(IAgentType agent) => AgentUpdates.FirstOrDefault(u => u.Agent.Kind == agent.Kind);

    /// <summary>The main UI, once an agent is ready.</summary>
    public ShellViewModel? Shell => _shell;

    /// <summary>For tests: <paramref name="shell"/> is the main UI, as after signing in, with the header's agents.</summary>
    internal void UseShell(ShellViewModel shell)
    {
        _shell = shell;
        CurrentPage = shell;
        OnPropertyChanged(nameof(Shell));
        StartHeaderAgents(shell);
    }

    /// <summary>The agents in use at the header's right, each with its status and usage (DESIGN.md §6, "The header's agents").</summary>
    private void StartHeaderAgents(ShellViewModel shell)
    {
        HeaderAgents?.Dispose();
        var agents = HeaderAgents = new HeaderAgentsViewModel(services, [.. AgentsService.AllUis.Select(ui => ui.CreateHeaderAgent(this))]);
        shell.TabStatusChanged += agents.RefreshAll;
        // The selected tab's agent: its part of the header, and its marked line (DESIGN.md §6, "The header's agents").
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.SelectedAgent) or nameof(ShellViewModel.SelectedAccount) && HeaderAgents == agents)
            {
                ShowHeaderAgent(shell.SelectedAgent);
            }
        };
        ShowHeaderAgent(shell.SelectedAgent);
    }

    public AppServices Services => services;

    public Task StartAsync()
    {
        services.Notifications.Activated += OnNotificationActivated;
        // Claude is done and the minute is up: Deventry closes as from its window, then shuts the computer down.
        services.WhenDone.CloseRequested += OnWhenDoneClose;
        // From launch, before Claude Code is found or signed in: an incident can be why those fail.
        services.ServiceStatus.Start();
        Account.CheckSignIn = CheckSignInAsync;
        services.ClaudeEnvironmentTokenChanged += Account.OnEnvironmentTokenChanged;
        // Signed out from the account menu or Settings: the tabs wait for the next sign-in (DESIGN.md §11), and the
        // utility session starts again when next needed, without the old account.
        Account.SignedOut += () =>
        {
            _shell?.OnSignedOut();
            _ = services.StopUtilitySessionAsync();
        };
        Account.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountViewModel.Status))
            {
                OnPropertyChanged(nameof(AccountText));
                OnHeaderUsageChanged();
            }
        };
        return CheckAgentsAsync();
    }

    /// <summary>
    /// Asks each agent where it stands (DESIGN.md §11, "The start screen"): the first in the list that's ready opens the
    /// tabs, and with none ready, the start screen shows them all. The first, Claude Code, is asked alone, so a launch that
    /// opens on it runs none of the others' programs before the window is up: they're looked for in the background. A
    /// <b>Default agent</b> (Settings → Tabs) that's been chosen and isn't the first is looked for before the tabs open,
    /// so a folder opened at launch already starts it. Whether it's signed in isn't waited for, as that can take half a
    /// minute; only without the first is it asked, as it then says whether there's an agent to open on.
    /// </summary>
    private async Task CheckAgentsAsync()
    {
        CurrentPage = new BusyViewModel("Looking for your agents…");
        var agents = AgentsService.AllUis.Select(ui => ui.CreateSetup(this)).ToList();
        await agents[0].CheckAsync();
        await RunLaunchUpdatesAsync();
        var defaultKind = AgentsService.Find(services.Settings.General.DefaultAgent).Kind;
        var chosen = agents.Skip(1).FirstOrDefault(a => a.Agent.Kind == defaultKind);
        var ready = agents[0].IsReady ? agents[0] : null;
        IAgentRuntime? unasked = null;
        if (ready is not null)
        {
            unasked = chosen is null ? null : services.Agents.For(chosen.Agent);
        }
        else if (chosen is not null)
        {
            await chosen.CheckAsync();
            ready = chosen.IsReady ? chosen : null;
        }
        if (ready is null)
        {
            await Task.WhenAll(agents.Skip(1).Where(a => a != chosen).Select(a => a.CheckAsync()));
            ready = agents.FirstOrDefault(a => a.IsReady);
            if (ready is null)
            {
                CurrentPage = new StartViewModel(services, agents, OpenAsync);
                return;
            }
            agents.ForEach(a => a.Dispose());
        }
        else
        {
            // Their panels first, which would each ask whether an agent found now is signed in.
            agents.ForEach(a => a.Dispose());
            await LocateDefaultAgentAsync(unasked);
            LocateOtherAgents(services, located: unasked);
        }
        await OpenAsync(ready);
    }

    /// <summary>Finds the chosen <b>Default agent</b>, which is all new tabs need to start with it (<see cref="AppServices.NewTabAgent"/>).</summary>
    private async Task LocateDefaultAgentAsync(IAgentRuntime? chosen)
    {
        try
        {
            if (chosen is not null)
            {
                await AgentsService.LocateAsync(services, chosen);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not found: new tabs start the agent Deventry opens on.
        }
    }

    /// <summary>Says what the launch is doing, while its card is all there is: an update before any agent starts.</summary>
    internal void ShowStarting(string text)
    {
        if (CurrentPage is BusyViewModel)
        {
            CurrentPage = new BusyViewModel(text);
        }
    }

    /// <summary>
    /// <b>Update on next launch</b> for the agents after the first, whose own panel runs it (DESIGN.md §12): each one waiting
    /// is found, updated and found again before any tab opens, so none of its tabs is running it.
    /// </summary>
    private async Task RunLaunchUpdatesAsync()
    {
        foreach (var runtime in services.Agents.All.Skip(1))
        {
            var updates = services.UpdatesFor(runtime.Type);
            if (!updates.IsUpdateScheduled)
            {
                continue;
            }
            try
            {
                await AgentsService.LocateAsync(services, runtime);
                if (await updates.RunLaunchUpdateAsync(() => ShowStarting($"Updating {runtime.Type.Name}…")))
                {
                    await AgentsService.LocateAsync(services, runtime);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not found, or it couldn't say: its panel and the header say so as they look for it.
            }
        }
    }

    /// <summary>
    /// What <c>claude auth status</c> said (DESIGN.md §11, "Detecting"): the account menu's sign-in, and where Claude Code
    /// keeps its transcripts and settings, for History and the tabs.
    /// </summary>
    internal void UseClaudeStatus(AuthStatus status)
    {
        Account.Status = status;
        if (status.LoggedIn)
        {
            Account.OnSignedIn(status);
        }
        services.ProjectsDirectory = status.ProjectsDirectory
            ?? (status.ConfigDirectory is { } config ? Path.Combine(config, "projects") : null);
        services.ClaudeConfigDirectory = status.ConfigDirectory
            ?? (status.ProjectsDirectory is { } projects ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(projects)) : null);
        // Claude Code's prefersReducedMotion is in its config folder, now known (DESIGN.md §3, "Accessibility").
        _ = services.ReadMotionPreferencesAsync();
    }

    /// <summary>
    /// Opens the tabs, with <paramref name="ready"/> ready: where a folder remembers no agent, a new tab starts it, so
    /// Deventry opened on Codex alone starts Codex tabs (DESIGN.md §11, "The start screen").
    /// </summary>
    private Task OpenAsync(AgentSetupViewModel ready)
    {
        if (_shell is not null)
        {
            return Task.CompletedTask;
        }
        services.OpenedOnAgent = ready.Agent;
        _shell = new ShellViewModel(services, ShowSignIn);
        _shell.TabStatusChanged += () => _tabsChanged?.Invoke();
        // The header follows the selected tab's account (DESIGN.md §4, "Accounts").
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedAccount))
            {
                Spend?.Show(_shell.SelectedAccount);
            }
            // And the selected tab's agent: its plan (DESIGN.md §18).
            if (e.PropertyName is nameof(ShellViewModel.SelectedAgent) or nameof(ShellViewModel.HasSeveralAgents))
            {
                Usage?.ShowAgent(_shell.SelectedAgent);
                Usage?.HasSeveralAgents = _shell.HasSeveralAgents;
            }
        };
        OnPropertyChanged(nameof(Shell));
        CurrentPage = _shell;
        var restored = _restore;
        _restore = null;
        if (restored is not null)
        {
            // Restarted into this build or release: the tabs the last one had (DESIGN.md §9, "Working on
            // Deventry"). The window deletes the snapshot once this build is up.
            _shell.Restore(null, restored);
        }
        else
        {
            _shell.Restore(initialFolder);
        }
        // Plan usage is asked for once Claude Code is signed in.
        StartUsage(poll: Account.IsSignedIn);
        StartHeaderAgents(_shell);
        // The tabs are up: a remote client Settings turns on can reach them (DESIGN.md §18, "Remote clients").
        services.RemoteClients.Start(_shell);
        StartUpdateChecks(_shell);
        StartRestarts(_shell);
        StartAppUpdates(_shell, restored?.Update);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Runs <c>claude auth status</c> again once the tabs are up (DESIGN.md §11, "Signing in"): after the sign-in dialog,
    /// or <b>I've already signed in</b>. Signed in, the tabs waiting on it start again; signed out, the dialog says so.
    /// </summary>
    private async Task CheckSignInAsync()
    {
        if (services.Auth is not { } auth || _shell is null)
        {
            return;
        }
        AuthStatus status;
        try
        {
            status = await auth.GetStatusAsync();
        }
        catch (Exception ex)
        {
            Account.SignIn?.ShowCheckFailed($"Couldn't check your sign-in: {ex.Message}");
            return;
        }
        UseClaudeStatus(status);
        if (!status.LoggedIn)
        {
            Account.SignIn?.ShowStillSignedOut();
            return;
        }
        CurrentPage = _shell;
        // Like the tabs, the utility session (plan usage) starts again, with the new sign-in, and plan usage is
        // asked for if Deventry opened without one.
        await services.StopUtilitySessionAsync();
        services.Usage?.Start();
        await _shell.OnSignedInAgainAsync();
    }

    /// <summary>Starts plan usage tracking and the header. A failure here never stops the tabs from working.</summary>
    /// <param name="poll">Ask for the plan's usage: not before Claude Code is signed in.</param>
    private void StartUsage(bool poll = true)
    {
        try
        {
            var tracker = services.StartUsageTracking(poll);
            var usage = new UsageViewModel(services, tracker)
            {
                // The detailed header's busiest tabs, by name (DESIGN.md §6, "Detailed header").
                TabName = id => _shell?.AllTabs.FirstOrDefault(t => t.Id == id)?.ShownName,
            };
            tracker.TurnRecorded += id => _shell?.OnTurnRecorded(id);
            // An API key's spend warnings (DESIGN.md §4, "Accounts").
            tracker.SpendRecorded += id => _ = services.Accounts.OnSpendRecordedAsync(id);
            // A turn running can pass a warning before it ends: checked at most once a minute an account as it goes.
            tracker.RunningSpendChanged += id => services.Accounts.OnRunningSpendChanged(id);
            // Other machines' turns under an account of the same name count toward its warnings (DESIGN.md §6).
            tracker.TurnsImported += names => _ = services.Accounts.OnTurnsImportedAsync(names);
            Usage = usage;
            Spend = new AccountSpendViewModel(services, tracker);
            Spend.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AccountSpendViewModel.IsShown))
                {
                    OnHeaderUsageChanged();
                }
            };
            Spend.Show(_shell?.SelectedAccount);
        }
        catch (Exception ex)
        {
            UsageNote = $"Usage unavailable ({ex.Message})";
        }
    }

    /// <summary>
    /// Checks for each agent's updates at launch and every few hours, and shows its badge in the sidebar (DESIGN.md §12).
    /// An agent found later starts checking then: its service follows its runtime.
    /// </summary>
    private void StartUpdateChecks(ShellViewModel shell)
    {
        var viewModels = new List<AgentUpdateViewModel>();
        foreach (var updates in services.AgentUpdates)
        {
            var agent = updates.Agent;
            var viewModel = new AgentUpdateViewModel(services, updates, () => shell.RunningVersions(agent));
            shell.RunningVersionsChanged += viewModel.Refresh;
            viewModels.Add(viewModel);
            updates.Start();
        }
        AgentUpdates = viewModels;
        shell.AgentUpdates = viewModels;
    }

    /// <summary>
    /// A tab reported that Claude Code needs a sign-in (DESIGN.md §11): a banner across all tabs, which stay open, and
    /// an OS notification if Deventry isn't in front. The account menu catches up with <c>claude auth status</c>.
    /// </summary>
    private void ShowSignIn()
    {
        if (!Account.NeedsSignIn)
        {
            Account.RequireSignIn();
            _ = Account.RefreshAsync();
        }
    }

    /// <summary>Asks the window to come to the front, for a clicked notification or a second launch.</summary>
    public event Action? BringToFrontRequested;

    /// <summary>
    /// Deventry was launched again, for example from the jump list or Open Recent (DESIGN.md §4, "Other ways in"):
    /// come to the front, and open a tab in the folder it names.
    /// </summary>
    public void OnLaunchedAgain(IReadOnlyList<string> args)
    {
        // A login entry starting Deventry when it's already running: nothing to do (DESIGN.md §9, "Starting at login").
        if (LaunchArguments.IsLogin(args))
        {
            return;
        }
        BringToFrontRequested?.Invoke();
        if (LaunchArguments.Folder(args) is { } folder && _shell is not null && CurrentPage == _shell)
        {
            _ = _shell.OpenFolderAsync(folder);
        }
    }

    /// <summary>
    /// A notification was clicked (DESIGN.md §10): bring Deventry to the front and go to the tab or screen it was
    /// about.
    /// </summary>
    internal void OnNotificationActivated(NotificationTarget target)
    {
        BringToFrontRequested?.Invoke();
        switch (target.Kind)
        {
            case NotificationKind.UsageAlert:
                Usage?.OpenPanelCommand.Execute(null);
                break;
            case NotificationKind.UpdateReady:
                // The agent's badge, by its kind (one notification for each agent).
                (AgentUpdates.FirstOrDefault(u => u.Agent.Kind == target.Key) ?? AgentUpdates.FirstOrDefault(u => u.HasBadge))?.RequestOpen();
                break;
            case NotificationKind.SignIn:
                // At launch the sign-in screen is already showing; later, the banner's dialog, ready to start.
                if (Account.NeedsSignIn)
                {
                    Account.ShowSignIn();
                }
                break;
            case NotificationKind.ProjectAction:
                // The log of the run that finished, in the main area (DESIGN.md §18, "Project tools").
                if (target.TabId is { } jobTab && CurrentPage == _shell && _shell?.SelectTab(jobTab) == true)
                {
                    _shell.SelectedTab?.ProjectTools.Runs.OpenNotifiedRun();
                }
                break;
            default:
                if (target.TabId is { } tabId && CurrentPage == _shell)
                {
                    _shell?.SelectTab(tabId);
                }
                break;
        }
    }

    // ---- Restarting into a new build (DESIGN.md §9, "Working on Deventry") -----------------------------------

    private DevelopmentBuild? _development;
    private Action? _stopListening;
    private Action? _resumeListening;
    private RestartSnapshot? _restore;
    private Action? _tabsChanged;

    /// <summary>Watches for new builds and restarts into them, when running from a source build.</summary>
    public RestartService? Restarts { get; private set; }

    /// <summary>Set by the window: where it is and how big, for the build this one restarts into.</summary>
    public Func<WindowPlacement?>? GetWindowPlacement { get; set; }

    /// <summary>Raised when the new build is up and this one should close.</summary>
    public event Action? ExitRequested;

    /// <summary>This is a source build: offer its new builds once the tabs are up.</summary>
    /// <param name="stopListening">Stops taking later launches, so the new build can.</param>
    /// <param name="resumeListening">Takes them again if the new build doesn't start.</param>
    public void UseDevelopmentBuild(DevelopmentBuild build, Action? stopListening = null, Action? resumeListening = null)
    {
        _development = build;
        services.IsSourceBuild = true;
        UseSingleInstance(stopListening, resumeListening);
    }

    /// <summary>How a restart hands later launches to the new build or version, and takes them back if it fails.</summary>
    public void UseSingleInstance(Action? stopListening, Action? resumeListening)
    {
        _stopListening = stopListening;
        _resumeListening = resumeListening;
    }

    // ---- Deventry's own updates (DESIGN.md §2, "Updating Deventry") --------------------------------------------

    /// <summary>Release checks, downloads and installs.</summary>
    public AppUpdateService? AppUpdates { get; private set; }

    /// <summary>The sidebar's update badge and Settings' Deventry updates section.</summary>
    [ObservableProperty]
    public partial AppUpdateViewModel? AppUpdate { get; private set; }

    private void StartAppUpdates(ShellViewModel shell, AppUpdateHandover? handover)
    {
        var updates = AppUpdates = new AppUpdateService(services, this, _development is not null, _stopListening, _resumeListening);
        AppUpdate = shell.AppUpdate = new AppUpdateViewModel(updates);
        services.SettingsChanged += (_, _) => updates.OnSettingsChanged();
        if (handover is not null)
        {
            updates.OnRestoredAfterUpdate(handover);
        }
        updates.Start();
    }

    /// <summary>The tabs to open instead of the saved ones: this build was restarted into from an earlier one.</summary>
    public void RestoreOnStart(RestartSnapshot snapshot) => _restore = snapshot;

    private void StartRestarts(ShellViewModel shell)
    {
        if (_development is not { } build)
        {
            return;
        }
        Restarts = new RestartService(services, build, this, _stopListening, _resumeListening);
        shell.NewBuild = new NewBuildViewModel(Restarts);
        _ = Task.Run(() => new BuildCopies(services.Paths.BuildCopiesDirectory).CleanUp(build.RunningDirectory));
        Restarts.Start();
        // New commits on the branch the checkout tracks, as an installed Deventry's releases (DESIGN.md §9, "New commits upstream").
        var updates = SourceUpdates = new SourceUpdateService(services, Restarts);
        SourceUpdate = shell.SourceUpdate = new SourceUpdateViewModel(updates, services.Time);
        services.SettingsChanged += (_, _) => updates.OnSettingsChanged();
        updates.Start();
    }

    /// <summary>A source build's checks of its checkout for new commits, and their pulls and builds.</summary>
    public SourceUpdateService? SourceUpdates { get; private set; }

    /// <summary>The sidebar's badge for new commits, and Settings' section for them, for a source build.</summary>
    public SourceUpdateViewModel? SourceUpdate { get; private set; }

    bool IRestartHost.AnyTabWorking => _shell?.AnyTabWorking == true;

    event Action? IRestartHost.TabsChanged
    {
        add => _tabsChanged += value;
        remove => _tabsChanged -= value;
    }

    RestartSnapshot IRestartHost.Capture()
    {
        var snapshot = _shell?.CaptureForRestart() ?? new RestartSnapshot();
        snapshot.Window = GetWindowPlacement?.Invoke();
        return snapshot;
    }

    async Task IRestartHost.CloseTabsAsync(string title, string wait)
    {
        // The card shows at once, over the tabs as they go: a restart always takes a while.
        Closing?.Dispose();
        var closing = Closing = NewClosing(title, wait: true);
        if (_shell is not null)
        {
            await _shell.CloseTabsForRestartAsync(closing);
        }
        closing.Waiting(wait);
    }

    void IRestartHost.Recover(RestartSnapshot snapshot)
    {
        if (_shell is not null)
        {
            _shell.Restore(null, snapshot);
            CurrentPage = _shell;
        }
        // The new copy didn't start: the card goes, and the tabs are back.
        Closing?.Dispose();
        Closing = null;
    }

    void IRestartHost.Exit()
    {
        // The wait is over: the new copy is up.
        Closing?.Advance();
        ExitRequested?.Invoke();
    }

    // ---- Closing (DESIGN.md §13, "What closing does, on screen") ------------------------------------------------

    /// <summary>The card over the window while Deventry closes or restarts, or null.</summary>
    [ObservableProperty]
    public partial ClosingViewModel? Closing { get; private set; }

    /// <summary>Closing starts: the card that says what it's doing, or a restart's, already up.</summary>
    public ClosingViewModel BeginClosing() =>
        Closing ??= NewClosing(services.WhenDone.ShutsDownOnClose ? "Closing Deventry to shut down…" : "Closing Deventry…", wait: false);

    private void OnWhenDoneClose() => ExitRequested?.Invoke();

    /// <summary>A card counting every step closing will take from here: the bots, each tab, a restart's wait, saving.</summary>
    private ClosingViewModel NewClosing(string title, bool wait)
    {
        var steps = (services.RemoteClients.ConnectedNames.Count > 0 ? 1 : 0) + (_shell?.AllTabs.Count() ?? 0) + (wait ? 1 : 0) + 1;
        // A screenshot run's pictures don't depend on the day: no hat, as on the composer.
        var joulene = services.Settings.Appearance.ShowJoulene
            ? new ClosingJoulene(services.ReduceMotion, UnfocusedWindows.IsOn ? null : MascotCalendar.HatAt(services.Time.GetLocalNow()), services.Mascot.PixelsPerCell)
            : null;
        return new ClosingViewModel(services.Time, services.Dispatcher, title, steps, joulene, wait ? TimeSpan.Zero : ClosingViewModel.ShowAfter);
    }

    public async ValueTask DisposeAsync()
    {
        HeaderAgents?.Dispose();
        var closing = Closing;
        // The remote clients say Deventry is closing, while the tabs are still there to name.
        var bots = services.RemoteClients.ConnectedNames;
        if (bots.Count > 0)
        {
            closing?.TellingBots(bots);
        }
        await services.RemoteClients.CloseAsync();
        if (bots.Count > 0)
        {
            closing?.Advance();
        }
        services.Notifications.Activated -= OnNotificationActivated;
        services.WhenDone.CloseRequested -= OnWhenDoneClose;
        services.ClaudeEnvironmentTokenChanged -= Account.OnEnvironmentTokenChanged;
        ServiceStatus.Dispose();
        RemoteClients.Dispose();
        Usage?.Dispose();
        Spend?.Dispose();
        foreach (var updates in AgentUpdates)
        {
            updates.Dispose();
        }
        _shell?.NewBuild?.Dispose();
        SourceUpdate?.Dispose();
        SourceUpdates?.Dispose();
        Restarts?.Dispose();
        AppUpdate?.Dispose();
        AppUpdates?.Dispose();
        if (_shell is not null)
        {
            await _shell.ShutDownAsync(closing);
        }
    }
}
