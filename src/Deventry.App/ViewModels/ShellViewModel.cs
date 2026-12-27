using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Services;
using Deventry.App.Themes;
using Deventry.Core.Accessibility;
using Deventry.Core.Agents;
using Deventry.Core.Composer;
using Deventry.Core.Development;
using Deventry.Core.Git;
using Deventry.Core.Protocol;
using Deventry.Core.Settings;
using Deventry.Platform.Processes;

using Deventry.App.ViewModels.ToolWindows;

namespace Deventry.App.ViewModels;

/// <summary>
/// The main UI once Claude Code is ready: the sidebar of tabs grouped by folder, the selected tab, the new-tab picker
/// and dialogs (DESIGN.md §3, §4). Opening a session from History is <see cref="SessionOpener"/>'s, the sidebar's width
/// is <see cref="Layout"/>'s, the tool windows are <see cref="ToolWindows"/>, and a group's color is chosen by
/// <see cref="GroupColors"/>.
/// </summary>
public sealed partial class ShellViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly AppServices _services;
    private readonly Action _onAuthenticationRequired;
    private readonly SessionOpener _opener;

    public ShellViewModel(AppServices services, Action onAuthenticationRequired)
    {
        _services = services;
        _onAuthenticationRequired = onAuthenticationRequired;
        _opener = new SessionOpener(services, this);
        Layout = new ShellLayout(services.State, services.SaveState);
        // The pinned groups' band follows the groups as they come, go and move (DESIGN.md §4, "Pinning a group").
        Groups.CollectionChanged += (_, _) => MarkPinnedBand();
        // Whatever opens or closes a tab, the card to start a session follows (a Files tab brought back alone, say).
        OpenTabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasTabs));
        ToolWindows = new ToolDockViewModel(services.State, services.SaveState);
        WatchToolWindows();
        // Panes fold away as the window narrows, and come back as it widens (DESIGN.md §18, "Split panes").
        Layout.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellLayout.MaxPanes) && _panes.Count > 1)
            {
                UpdatePanes();
            }
        };
        _services.Notifications.ShownTabIds = () => [.. Panes.Select(t => t.Id)];
        // The worktrees open tabs work in are never cleaned up (DESIGN.md §4, "Cleaning up worktrees").
        _services.Worktrees.OpenTabs = () => [.. AllTabs.Select(t => t.State)];
        _services.Worktrees.ChangedWorktrees = () => [.. AllTabs.SelectMany(t => t.ChangedFiles.ChangedWorkTrees)];
        // Nor is an account an open tab runs under removed (DESIGN.md §4, "Accounts").
        _services.Accounts.OpenTabs = () => [.. AllTabs.Select(t => t.State)];
        WatchGames();
        IsCompact = services.Settings.Appearance.Density == Density.Compact;
        IsRoundedStyle = AppColors.HasRoundedShapes(services.Settings.Appearance.Style);
        IsFullWidth = services.Settings.Appearance.FullWidthConversation;
        IsQuietSteps = services.Settings.Appearance.QuietSteps;
        IsIndentYou = services.Settings.Appearance.IndentYourMessages;
        IsIndentSteps = services.Settings.Appearance.IndentClaudesSteps;
        _services.SettingsChanged += (_, _) =>
        {
            OnClaudeProjectsSettingChanged();
            IsCompact = _services.Settings.Appearance.Density == Density.Compact;
            IsRoundedStyle = AppColors.HasRoundedShapes(_services.Settings.Appearance.Style);
            IsFullWidth = _services.Settings.Appearance.FullWidthConversation;
            IsQuietSteps = _services.Settings.Appearance.QuietSteps;
            IsIndentYou = _services.Settings.Appearance.IndentYourMessages;
            IsIndentSteps = _services.Settings.Appearance.IndentClaudesSteps;
            foreach (var tab in AllTabs)
            {
                tab.OnSettingsChanged();
            }
            foreach (var group in Groups)
            {
                group.FolderTools?.OnSettingsChanged();
            }
            // Settings → Project tools → All tools → Show editor logs (DESIGN.md §18, "Editor logs").
            FollowEditorLogs();
        };
        // Settings → Tabs → Show them again: the past sessions removed from the sidebar come back (DESIGN.md §4, "Claude Code's projects").
        _services.StateChanged += (_, _) => OnRemovedPastSessionsChanged();
        // An account added, renamed or removed, or a folder's changed: the groups' and tabs' tags and menus follow.
        _services.Accounts.Changed += OnAccountsChanged;
        // Another agent's own accounts (DESIGN.md §18, "Agents side by side", step 8).
        foreach (var ui in AgentsService.AllUis)
        {
            ui.WatchAccounts(_services, OnAccountsChanged);
        }
        // An agent found: a group's menu offers a tab of it (DESIGN.md §18, "A tab's agent").
        foreach (var runtime in _services.Agents.All)
        {
            runtime.Changed += OnAgentsAvailableChanged;
        }
        _services.Library.LeaseLost += (sessionId, machine) =>
        {
            foreach (var tab in AllTabs.Where(t => t.State.SessionId == sessionId))
            {
                _ = tab.OnTakenOverAsync(machine);
            }
        };
        foreach (var updates in _services.AgentUpdates)
        {
            updates.Changed += () =>
            {
                foreach (var tab in AllTabs.Where(t => t.Agent.Kind == updates.Agent.Kind))
                {
                    tab.OnAgentVersionsChanged();
                }
            };
        }
        // Signing in with another account can make Remote Control available, or not (DESIGN.md §18).
        _services.RemoteControl.AvailabilityChanged += () =>
        {
            foreach (var tab in AllTabs)
            {
                tab.RemoteControl.OnAvailabilityChanged();
            }
        };
        _services.UsageHistoryCleared += (_, resetTabTotals) =>
        {
            if (resetTabTotals)
            {
                foreach (var tab in AllTabs)
                {
                    tab.Context.ResetTokenTotals();
                }
            }
        };
        // Idle tabs unload, once Settings → General says to (DESIGN.md §9, "Unloading idle tabs").
        IdleUnloadTicker.Run(true);
    }

    public ObservableCollection<TabGroupViewModel> Groups { get; } = [];

    public IEnumerable<TabViewModel> AllTabs => Groups.SelectMany(g => g.Tabs);

    /// <summary>
    /// Every open tab, the Project Files tabs among them (DESIGN.md §18, "Project files"). Each gets its own view, kept
    /// alive while hidden, so switching tabs keeps scroll position and half-typed messages.
    /// </summary>
    public ObservableCollection<IShellTab> OpenTabs { get; } = [];

    /// <summary>
    /// A session tab or a Project Files tab is open. One of Claude Code's projects with nothing open in it doesn't
    /// count (DESIGN.md §4, "Claude Code's projects").
    /// </summary>
    public bool HasTabs => OpenTabs.Count > 0;

    /// <summary>Settings → Keyboard, for the window's shortcuts.</summary>
    public KeyboardSettings Keyboard => _services.Settings.Keyboard;

    /// <summary>Quick suffixes, some of which have their own shortcuts (DESIGN.md §5).</summary>
    public IReadOnlyList<QuickSuffix> QuickSuffixes => _services.Settings.QuickSuffixes;

    public ShortcutTips Tips => _services.Tips;

    /// <summary>
    /// Each agent's update badge at the foot of the sidebar (DESIGN.md §12), in the App's order of the agents; empty until
    /// update checks start.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<AgentUpdateViewModel> AgentUpdates { get; set; } = [];

    /// <summary><paramref name="agent"/>'s update badge, once update checks start.</summary>
    public AgentUpdateViewModel? UpdatesFor(IAgentType agent) => AgentUpdates.FirstOrDefault(u => u.Agent.Kind == agent.Kind);

    /// <summary>The version of <paramref name="agent"/> each of its running tabs uses (DESIGN.md §12).</summary>
    public IReadOnlyCollection<Version> RunningVersions(IAgentType agent) =>
        AllTabs.Where(t => t.Agent.Kind == agent.Kind).Select(t => t.RunningVersion).OfType<Version>().ToArray();

    /// <summary>Raised when a tab starts or stops its process, or learns its agent's version.</summary>
    public event Action? RunningVersionsChanged;

    internal void OnRunningVersionsChanged() => RunningVersionsChanged?.Invoke();

    /// <summary>
    /// A tab's status changed, or it started or stopped waiting for a usage limit to reset: the Dock/taskbar badge
    /// counts tabs needing input, and the icon shows when tabs wait or work (DESIGN.md §10), the system's bar filling up
    /// to the reset that comes first.
    /// </summary>
    internal void OnTabStatusChanged()
    {
        _services.Notifications.SetTabActivity(AllTabs.Count(t => t.NeedsInput),
            AllTabs.Where(t => t.IsWaitingForLimitReset).Select(t => t.LimitWait).OfType<Core.Sessions.LimitWait>().MinBy(w => w.ResetsAt),
            AllTabs.Count(t => t.Status == TabStatus.Working));
        OnTabWorkChanged();
        // A closed tab's processes leave the header's total.
        OnTabProcessesSampled();
        // Joulene on the composer points out the other tabs waiting on the user (DESIGN.md §5).
        SelectedTab?.TellMascot();
        UpdateGameCall();
        TabStatusChanged?.Invoke();
    }

    /// <summary>
    /// What Claude has on across the tabs, which <b>Keep this computer awake</b> can keep the computer awake for
    /// (DESIGN.md §9, "Keeping the computer awake"): turns running, not waiting on the user, tasks and agents running in
    /// the background, and tasks waiting for a usage limit to reset to carry on by themselves.
    /// </summary>
    internal void OnTabWorkChanged()
    {
        var work = new ClaudeWork(
            AllTabs.Count(t => t.Status == TabStatus.Working),
            AllTabs.Sum(t => t.RunningTaskCount),
            AllTabs.Count(t => t.IsWaitingForLimitReset && t.WillContinueAfterLimit));
        RefreshWho();
        _services.KeepAwake.SetWork(work);
        // And what holds off shutting down or sleeping once Claude is done (DESIGN.md §9, "When Claude is done").
        _services.WhenDone.SetWork(new WorkLeft(work, AllTabs.Count(t => t.NeedsInput), AllTabs.Count(t => t.ProjectTools.Runs.IsJobRunning)));
        // A timed message's tab holds sleep off through its first turn (DESIGN.md §18, "Timed messages").
        _services.TimedMessages.OnTabWork(AllTabs);
    }

    /// <summary>
    /// Whose work it is, as the cup's tip and menu say it: the tabs' agents (DESIGN.md §18, "Words"). Again as tabs come
    /// and go, not only as their work changes, so restored tabs that haven't worked yet count.
    /// </summary>
    private void RefreshWho()
    {
        var who = WorkingAgents.Of(AllTabs.Select(t => t.Agent));
        _services.KeepAwake.Who = who;
        _services.WhenDone.Who = who;
    }

    // ---- Every tab's processes, in the header (DESIGN.md §4, "Process monitor") -------------------------------------

    /// <summary>
    /// The CPU and memory of every tab's processes, <c>claude</c> included, such as <c>42% CPU · 1.1 GB</c>. Null while
    /// no tab has the process monitor on and a sample.
    /// </summary>
    [ObservableProperty]
    public partial string? ProcessTotalsText { get; private set; }

    /// <summary>Each tab's part of the total.</summary>
    [ObservableProperty]
    public partial string? ProcessTotalsTip { get; private set; }

    /// <summary>A tab sampled its processes, or stopped sampling: adds up the latest samples again.</summary>
    internal void OnTabProcessesSampled()
    {
        var all = AllTabs.ToArray();
        var sampled = all.Where(t => t.ProcessMonitor.LatestSummary is not null).ToArray();
        if (sampled.Length == 0)
        {
            ProcessTotalsText = null;
            ProcessTotalsTip = null;
            return;
        }
        ProcessTotalsText = ProcessSummary.Sum(sampled.Select(t => t.ProcessMonitor.LatestSummary!)).UsageText;
        var others = all.Length - sampled.Length;
        ProcessTotalsTip = string.Join("\n",
        [
            "Processes of every tab, its agent included",
            .. sampled.Select(t => $"{t.DisplayName}: {t.ProcessMonitor.LatestSummary}"),
            .. others == 0 ? Array.Empty<string>()
                : [$"Not counted: {(others == 1 ? "1 tab" : $"{others} tabs")} not started, or with the process monitor off"],
        ]);
    }

    /// <summary>Raised when a tab's status changes, for restarting into a new build once no tab is working.</summary>
    public event Action? TabStatusChanged;

    /// <summary>
    /// Selects a tab by id, for a clicked notification, opening its group and, for a sub-thread, its thread when they're
    /// collapsed. False when it has closed since.
    /// </summary>
    public bool SelectTab(string tabId)
    {
        if (AllTabs.FirstOrDefault(t => t.Id == tabId) is not { } tab)
        {
            return false;
        }
        if (Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { IsCollapsed: true } group)
        {
            ToggleGroupCollapsed(group);
        }
        tab.ThreadHead?.ExpandRows();
        SelectedTab = tab;
        return true;
    }

    /// <summary>
    /// The tab the keyboard, the header and the panes follow: a session's, or a folder group's Project Files tab
    /// (DESIGN.md §18, "Project files").
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTab), nameof(SelectedFiles), nameof(SelectedRun), nameof(SelectedEditorLog), nameof(SelectedLog), nameof(SelectedAccount), nameof(SelectedAgent), nameof(ProjectTab))]
    public partial IShellTab? Selected { get; set; }

    /// <summary>The focused tab when it's a session's; null while nothing, or a Project Files tab, has the focus.</summary>
    public TabViewModel? SelectedTab
    {
        get => Selected as TabViewModel;
        set => Selected = value;
    }

    /// <summary>The focused tab when it's a Project Files tab.</summary>
    public ProjectFilesViewModel? SelectedFiles => Selected as ProjectFilesViewModel;

    /// <summary>
    /// The tab whose project Settings' project pages show: the focused session's, with a run's or an editor's log focused
    /// its tab's, or with a Project Files tab focused, its group's first session's.
    /// </summary>
    public TabViewModel? ProjectTab => SelectedTab ?? (SelectedLog is { } log ? TabOf(log) : null) ?? SelectedFiles?.Group.Tabs.FirstOrDefault();

    partial void OnSelectedChanged(IShellTab? oldValue, IShellTab? newValue)
    {
        // On screen first, so a tab takes the focus already showing (DESIGN.md §18, "Split panes").
        PlaceSelected(oldValue, newValue);
        UpdatePanes();
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }
        if (newValue is not null)
        {
            newValue.IsSelected = true;
            if (newValue is TabViewModel && _services.Notifications.IsAppActive)
            {
                // Looked at now: its notifications are no longer news (DESIGN.md §10).
                _services.Notifications.ClearTab(newValue.Id);
            }
        }
        _services.State.SelectedTabId = SavedId(newValue);
        _services.SaveState();
        UpdateGameCall();
        // The project's icon on the group's row follows the tab worked in (DESIGN.md §18, "Project tools").
        if ((SelectedTab ?? (SelectedLog is { } log ? TabOf(log) : null)) is { } used)
        {
            GroupOf(used)?.Used(used);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPickerOpen))]
    public partial NewTabPickerViewModel? Picker { get; set; }

    public bool IsPickerOpen => Picker is not null;

    /// <summary><b>Clone a repository…</b>, open over the window (DESIGN.md §4, "Opening a tab").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCloneOpen))]
    public partial CloneRepositoryViewModel? Clone { get; set; }

    public bool IsCloneOpen => Clone is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConfirmation))]
    public partial ConfirmationViewModel? Confirmation { get; set; }

    public bool HasConfirmation => Confirmation is not null;

    /// <summary><b>Continue in Codex</b>'s window, open over the window (DESIGN.md §18, "Agents side by side").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHandover))]
    public partial HandoverViewModel? Handover { get; private set; }

    public bool HasHandover => Handover is not null;

    internal void ShowHandover(HandoverViewModel? handover) => Handover = handover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabSettings))]
    public partial TabSettingsViewModel? TabSettings { get; set; }

    public bool HasTabSettings => TabSettings is not null;

    /// <summary>Set by the view: opens the Settings window where <see cref="SettingsOpening"/> says, and returns when it closes.</summary>
    public Func<SettingsOpening, Task>? ShowSettingsWindow { get; set; }

    /// <summary>Set by the view: opens About Deventry over the main window, and returns when it closes.</summary>
    public Func<Task>? ShowAboutWindow { get; set; }

    /// <summary>
    /// Brings back saved tabs (DESIGN.md §9, "Restore on launch"): pinned tabs always, the others only when
    /// <see cref="SessionSettings.RestoreUnpinnedTabs"/> is on. Restored tabs start their process when selected.
    /// </summary>
    /// <param name="snapshot">
    /// After a restart into a new build (DESIGN.md §9, "Working on Deventry"): every tab the build had open, with what
    /// was typed in each, and the tabs that were running start again straight away.
    /// </param>
    public void Restore(string? initialFolder, RestartSnapshot? snapshot = null)
    {
        var state = _services.State;
        var restoreUnpinned = _services.Settings.Sessions.RestoreUnpinnedTabs;
        state.Tabs = snapshot?.Tabs ?? state.Tabs.Where(t => t.IsPinned || restoreUnpinned).ToList();
        foreach (var tabState in state.Tabs)
        {
            AddTab(new TabViewModel(_services, this, tabState, isRestored: true));
        }
        // Each sub-thread joins its thread again (DESIGN.md §18, "Threads").
        LinkThreads();
        foreach (var tab in AllTabs)
        {
            if (snapshot?.Drafts.GetValueOrDefault(tab.Id) is { } draft)
            {
                tab.RestoreDraft(draft);
            }
            else
            {
                // What was typed when Deventry last quit (DESIGN.md §5, "Drafts and the stash").
                tab.RestoreSavedDraft();
            }
            // A deleted clone, say: shown straight away, not only once the tab is selected (DESIGN.md §9, "Missing folder").
            if (!Directory.Exists(tab.Folder))
            {
                tab.MarkFolderMissing();
            }
            // Before anything starts it, the panes showing a tab connected to the Claude app or the running tabs starting
            // below: the start reads this.
            if (snapshot?.InterruptedTabIds.Contains(tab.Id) == true)
            {
                tab.CarryOnInterruptedTurn();
            }
        }
        // The Project Files tabs come back every time, as pinned tabs do (DESIGN.md §18, "Project files").
        RestoreProjectFiles();
        // And the Tickets tabs (DESIGN.md §18, "Tickets").
        RestoreTickets();
        RestoreGroupOrder();
        // Claude Code's projects, or the offer to show them (DESIGN.md §4, "Claude Code's projects").
        StartClaudeProjects();
        RestorePanes(snapshot is null ? state.PaneTabIds : snapshot.PaneTabIds);
        var selectedId = snapshot?.SelectedTabId ?? state.SelectedTabId;
        Selected = OpenTabs.FirstOrDefault(t => t.Id == selectedId) ?? AllTabs.FirstOrDefault()
            ?? (IShellTab?)Groups.Select(g => g.Files).FirstOrDefault(f => f is not null) ?? Groups.Select(g => g.Tickets).FirstOrDefault(t => t is not null);
        UpdatePanes();
        SaveTabs();
        foreach (var tab in AllTabs.Where(t => snapshot?.RunningTabIds.Contains(t.Id) == true))
        {
            _ = tab.EnsureStartedAsync();
        }
        // Library retention, now and once a day (DESIGN.md §9, "Keeping sessions"). It keeps the sessions of open tabs that
        // sync; a tab that doesn't sync has no part in the library.
        _services.Library.OpenSessions = () => AllTabs.Where(t => t.State.SyncToLibrary).Select(t => t.State.SessionId).OfType<string>().ToHashSet();
        _services.Library.StartPruning();
        // The drafts of tabs that weren't restored won't be needed.
        _ = _services.Drafts.KeepOnlyAsync(state.Tabs.Select(t => t.Id).ToHashSet(StringComparer.Ordinal));
        // Worktrees no tab needs any more go, as Settings → General says (DESIGN.md §4, "Cleaning up worktrees").
        _services.Worktrees.Start();
        // Timed messages are sent from now on, while Deventry runs (DESIGN.md §18, "Timed messages").
        _services.TimedMessages.Start(this);
        // Settings changed on other machines (DESIGN.md §14, "Settings sync").
        _ = _services.Library.SyncSettingsAsync();
        if (initialFolder is not null)
        {
            _ = OpenFolderAsync(initialFolder);
        }
        else if (!HasTabs)
        {
            NewTab();
        }
    }

    // ---- Opening tabs -----------------------------------------------------------------------------------

    [RelayCommand]
    private void NewTab() => Picker = new NewTabPickerViewModel(_services, this);

    public void ClosePicker() => Picker = null;

    /// <summary><b>Clone a repository…</b>: from the picker or the command palette (DESIGN.md §4, "Opening a tab").</summary>
    [RelayCommand]
    private void OpenClone()
    {
        Picker = null;
        Clone = new CloneRepositoryViewModel(_services, this);
    }

    /// <summary><b>New project…</b>: the same dialog, starting on an empty project (DESIGN.md §4, "Opening a tab").</summary>
    [RelayCommand]
    private void OpenNewProject()
    {
        Picker = null;
        Clone = new CloneRepositoryViewModel(_services, this, empty: true);
    }

    /// <summary>Closes the clone dialog; while a clone runs, it stays until git finishes.</summary>
    public void CloseClone()
    {
        if (Clone is not { IsCloning: true })
        {
            Clone = null;
        }
    }

    /// <summary>
    /// Opens a new tab in <paramref name="folder"/> and selects it, which starts its session. Every way to a new tab
    /// comes here (the picker, a group's <c>+</c>, <c>--folder</c>, Open Recent, the jump list, a dropped folder), so
    /// each starts syncing or not as Settings → Sessions says (DESIGN.md §9, "Session library"), and connected to the
    /// Claude app or not as Settings → Agents → Claude Code says (DESIGN.md §18, "Remote Control").
    /// </summary>
    /// <param name="opened">Runs on the new tab before it's selected and started, such as making it a sub-thread.</param>
    /// <param name="overrides">The tab's own model, effort and mode, set before it's made, which reads them.</param>
    /// <param name="agent">
    /// The agent the tab runs (DESIGN.md §18, "A tab's agent"), which the folder remembers for its next new tab; null for
    /// the one the folder's last new tab used.
    /// </param>
    /// <param name="select">
    /// Select the new tab, as opening one does; false leaves the tab the user is in selected, as a timed message's does
    /// (DESIGN.md §18, "Timed messages"), unless none is.
    /// </param>
    /// <param name="remember">
    /// <paramref name="agent"/> becomes the folder's usual, as a choice the user made does; false for a tab Deventry opens
    /// on its own, such as a timed message's.
    /// </param>
    public Task OpenFolderAsync(string folder, Action<TabViewModel>? opened = null, TabOverrides? overrides = null, bool select = true, Core.Agents.IAgentType? agent = null,
        bool remember = true)
    {
        if (!Directory.Exists(folder))
        {
            return Task.CompletedTask;
        }
        var normalized = FolderHistory.Normalize(folder);
        FolderHistory.Touch(_services.State, normalized, _services.Time.GetUtcNow(), _services.Settings.NewTabs.RecentFolderLimit);
        if (agent is not null && remember)
        {
            AgentsService.Remember(_services.State, normalized, agent);
            // The folder's new tabs start another agent now, which may not make worktrees, and its rows' icons follow.
            if (Groups.FirstOrDefault(g => FolderHistory.SamePath(g.Folder, normalized)) is { } group)
            {
                RefreshWorktreeOffer(group);
            }
            RefreshAgentIcons();
        }
        agent ??= AgentsService.ForFolder(_services.State, normalized, _services.NewTabAgent);
        // The model the new tab picker last chose for the folder and agent, over Settings' (DESIGN.md §4, "Opening a tab").
        if (overrides?.Model is null && AgentsService.ModelForFolder(_services.State, normalized, agent) is { } model)
        {
            overrides ??= new();
            overrides.Model = model;
        }
        var state = new TabState
        {
            Folder = normalized,
            Agent = AgentsService.StateKind(agent),
            SyncToLibrary = _services.Settings.Sessions.SyncNewTabs,
            // The Claude app reaches only Claude Code's sessions (DESIGN.md §18, "Remote Control").
            RemoteControl = agent.Features.HasFlag(Core.Agents.AgentFeatures.RemoteControl) && _services.Settings.Agents.ClaudeCode().ConnectNewTabsToClaudeApp,
            Overrides = overrides ?? new(),
        };
        var tab = new TabViewModel(_services, this, state, isRestored: false);
        AddTab(tab);
        opened?.Invoke(tab);
        if (select || Selected is null)
        {
            SelectedTab = tab;
        }
        SaveTabs();
        return tab.EnsureStartedAsync();
    }

    [RelayCommand]
    private Task NewTabInGroupAsync(TabGroupViewModel? group) =>
        group is null ? Task.CompletedTask : OpenFolderAsync(group.Folder);

    /// <summary><b>New Claude Code tab</b> in a group's menu: its next tabs start Claude Code too (DESIGN.md §18, "A tab's agent").</summary>
    [RelayCommand]
    private Task NewClaudeCodeTabInGroupAsync(TabGroupViewModel? group) =>
        group is null ? Task.CompletedTask : OpenFolderAsync(group.Folder, agent: AgentsService.Default);

    /// <summary><b>New Codex tab</b> in a group's menu: its next tabs start Codex too, until another agent's.</summary>
    [RelayCommand]
    private Task NewCodexTabInGroupAsync(TabGroupViewModel? group) =>
        group is null ? Task.CompletedTask : OpenFolderAsync(group.Folder, agent: Deventry.Agents.Codex.CodexAgent.Instance);

    /// <summary><b>New GitHub Copilot tab</b> in a group's menu: its next tabs start Copilot too, until another agent's.</summary>
    [RelayCommand]
    private Task NewCopilotTabInGroupAsync(TabGroupViewModel? group) =>
        group is null ? Task.CompletedTask : OpenFolderAsync(group.Folder, agent: Deventry.Agents.Copilot.CopilotAgent.Instance);

    /// <summary>
    /// <b>Continue in Codex</b> (or Claude Code) at a usage limit (DESIGN.md §18, "Continuing in the other agent"): a tab of
    /// <paramref name="agent"/> in <paramref name="from"/>'s folder, beside it, named <paramref name="name"/>, with
    /// <paramref name="handover"/> as its draft for the user to send.
    /// </summary>
    internal Task ContinueInAgentAsync(TabViewModel from, Core.Agents.IAgentType agent, string name, string handover) =>
        OpenFolderAsync(from.Folder, tab =>
        {
            tab.State.UserName = name;
            tab.ComposerText = handover;
        }, agent: agent);

    /// <summary>Codex was found, so a group's menu can offer a Codex tab (DESIGN.md §18, "Codex, a second agent").</summary>
    public bool IsCodexAvailable => AgentsService.CanStart(_services, Deventry.Agents.Codex.CodexAgent.Instance);

    /// <summary>GitHub Copilot CLI was found, so a group's menu can offer a Copilot tab (DESIGN.md §18, "GitHub Copilot CLI, a third agent").</summary>
    public bool IsCopilotAvailable => AgentsService.CanStart(_services, Deventry.Agents.Copilot.CopilotAgent.Instance);

    /// <summary>Another agent than Claude Code was found: a group's menu offers each agent's tab, Claude Code's among them.</summary>
    public bool IsOtherAgentAvailable => AgentsService.AllTypes.Skip(1).Any(agent => AgentsService.CanStart(_services, agent));

    /// <summary>
    /// A group's menu offers a Claude Code tab beside the other agents': Claude Code was found too. Deventry can open
    /// without it, on another agent (DESIGN.md §11, "The start screen").
    /// </summary>
    public bool IsDefaultAgentOffered => IsOtherAgentAvailable && AgentsService.CanStart(_services, AgentsService.Default);

    private void OnAgentsAvailableChanged()
    {
        OnPropertyChanged(nameof(IsCodexAvailable));
        OnPropertyChanged(nameof(IsCopilotAvailable));
        OnPropertyChanged(nameof(IsOtherAgentAvailable));
        OnPropertyChanged(nameof(IsDefaultAgentOffered));
        foreach (var group in Groups)
        {
            RefreshWorktreeOffer(group);
        }
        RefreshAgentIcons();
    }

    /// <summary>
    /// A tab's folder moved (<b>Choose folder…</b> for a missing folder, DESIGN.md §9): the tab joins that folder's
    /// group, and the folder becomes a recent one.
    /// </summary>
    internal void MoveTabToFolder(TabViewModel tab, string folder)
    {
        var normalized = FolderHistory.Normalize(folder);
        var selected = SelectedTab;
        if (Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { } old)
        {
            old.Tabs.Remove(tab);
            if (old.IsEmpty)
            {
                Groups.Remove(old);
            }
        }
        OpenTabs.Remove(tab);
        tab.State.Folder = normalized;
        // Still a worktree only if the new folder is one Claude Code made (DESIGN.md §4, "Worktree tabs").
        tab.State.WorktreeOf = GitWorktrees.MainCheckoutOf(normalized);
        tab.State.NewWorktree = null;
        AddTab(tab);
        UpdateGroupLabels();
        SelectedTab = selected;
        FolderHistory.Touch(_services.State, normalized, _services.Time.GetUtcNow(), _services.Settings.NewTabs.RecentFolderLimit);
        SaveTabs();
    }

    private void AddTab(TabViewModel tab)
    {
        // A tab in a worktree is in its main checkout's group (DESIGN.md §4, "Worktree tabs").
        var group = GroupFor(tab.GroupFolder);
        // Pinned tabs sit at the start of their group.
        var index = tab.IsPinned ? group.Tabs.Count(t => t.IsPinned) : group.Tabs.Count;
        group.Tabs.Insert(index, tab);
        OpenTabs.Add(tab);
        RefreshAgentIcons();
        // Its session leaves the group's past sessions (DESIGN.md §4, "Claude Code's projects").
        ApplyClaudeProjects();
        OnTicketTabsChanged();
        // Files remote clients sent the project's tabs, older than Settings keeps, go (DESIGN.md §18, "Attachments from a client").
        if (_services.Settings.RemoteClients.KeepAttachments.ToTimeSpan() is { } keep)
        {
            var folder = tab.Folder;
            var now = _services.Time.GetUtcNow();
            _ = Task.Run(() => ProjectAttachments.Prune(folder, keep, now));
        }
    }

    /// <summary>Tabs of more than one agent are open: the Usage window lists each agent (DESIGN.md §18, "Its icon").</summary>
    public bool HasSeveralAgents { get; private set; }

    /// <summary>
    /// The agents' icons on the sidebar's rows (DESIGN.md §18, "Agents side by side", D): a group's label shows its
    /// folder's usual agent while more than one agent is set up, and a tab's row its own agent only when it isn't its
    /// group's usual. With one agent, rows look as they always have. Again as tabs come and go, a folder's usual changes
    /// and an agent is set up or lost.
    /// </summary>
    private void RefreshAgentIcons()
    {
        var several = AllTabs.Select(t => t.Agent.Kind).Distinct().Skip(1).Any();
        var labels = ReadyAgents().Count > 1;
        foreach (var group in Groups)
        {
            group.UsualAgent = labels ? UsualAgentFor(group.Folder) : null;
        }
        foreach (var tab in AllTabs)
        {
            tab.ShowsAgentIcon = tab.Agent.Kind != UsualAgentFor(tab.GroupFolder).Kind;
        }
        // Which agents' accounts a group's menu has follows its tabs and its usual agent.
        foreach (var group in Groups)
        {
            RefreshGroupAccount(group);
        }
        RefreshWho();
        if (several != HasSeveralAgents)
        {
            HasSeveralAgents = several;
            OnPropertyChanged(nameof(HasSeveralAgents));
        }
    }

    /// <summary>The group of <paramref name="folder"/>, made with its remembered color and name when it isn't open.</summary>
    private TabGroupViewModel GroupFor(string folder)
    {
        if (Groups.FirstOrDefault(g => FolderHistory.SamePath(g.Folder, folder)) is { } existing)
        {
            return existing;
        }
        var state = _services.State;
        var color = GroupColors.ForNewGroup(state, folder, Groups.Select(g => g.Color).ToArray());
        var group = new TabGroupViewModel(folder, color, state.CollapsedGroups.Any(c => FolderHistory.SamePath(c, folder)))
        {
            Name = GroupNames.Saved(state, folder),
        };
        group.IsPinned = state.PinnedGroups.Any(p => FolderHistory.SamePath(p, folder));
        group.MakeFolderTools = MakeFolderTools;
        SetUpGroupAccount(group);
        Groups.Add(group);
        UpdateTicketSources(group);
        // A pinned group goes up among the pinned ones, and the others keep their place.
        OrderGroups();
        UpdateGroupLabels();
        return group;
    }

    /// <summary>
    /// A group's project tools while it has no session tab open (DESIGN.md §18, "Project tools"): its folder's project
    /// and files, found as a tab's are, whose jobs wait for a tab.
    /// </summary>
    private ProjectToolsViewModel MakeFolderTools(TabGroupViewModel group)
    {
        var tools = new ProjectToolsViewModel(_services, new FolderProjectToolsHost(this, group));
        _ = tools.RefreshAsync();
        return tools;
    }

    /// <summary>A group with neither a session tab nor its Project Files tab leaves the sidebar.</summary>
    private void RemoveGroupIfEmpty(TabGroupViewModel? group)
    {
        if (group is { IsEmpty: true })
        {
            Groups.Remove(group);
            UpdateGroupLabels();
        }
        RefreshAgentIcons();
        // A closed tab's session is a past session again (DESIGN.md §4, "Claude Code's projects").
        ApplyClaudeProjects();
    }

    // ---- History (DESIGN.md §9) -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryOpen))]
    public partial HistoryViewModel? History { get; set; }

    public bool IsHistoryOpen => History is not null;

    /// <summary>Ctrl/Cmd+Shift+H, or "Open from History…" in the new-tab picker.</summary>
    [RelayCommand]
    private void OpenHistory()
    {
        Picker = null;
        History = new HistoryViewModel(_services, this);
    }

    /// <summary><b>History for this folder</b>, in a group's menu: History listing only that project's sessions.</summary>
    [RelayCommand]
    private void OpenHistoryForGroup(TabGroupViewModel? group)
    {
        if (group is null)
        {
            return;
        }
        Picker = null;
        History = new HistoryViewModel(_services, this, group.Folder);
    }

    public void CloseHistory() => History = null;

    /// <summary>Resumes a past session in a new tab, with its earlier conversation loaded (<see cref="SessionOpener"/>).</summary>
    public Task OpenFromHistoryAsync(HistoryEntry entry) => _opener.OpenAsync(entry);

    /// <summary>
    /// <b>Duplicate tab</b> (DESIGN.md §5, "Rewind and branch"): a new tab in its group carrying its session on as a copy,
    /// or a new session in the same folder when it hasn't one yet.
    /// </summary>
    [RelayCommand]
    private Task DuplicateTabAsync(TabViewModel? tab) =>
        tab is not { OffersCopies: true } ? Task.CompletedTask : OpenCopyAsync(tab.CopyState(CopyPoint.Whole), text: null, images: []);

    /// <summary>Opens a tab copying another (<see cref="TabViewModel.CopyState"/>), with a message in its composer.</summary>
    internal Task OpenCopyAsync(TabState state, string? text, IReadOnlyList<MessageImage> images)
    {
        var tab = new TabViewModel(_services, this, state, isRestored: state.SessionId is not null);
        AddTab(tab);
        SelectedTab = tab;
        SaveTabs();
        if (text is not null)
        {
            tab.PutInComposer(text, images);
        }
        return tab.EnsureStartedAsync();
    }

    // ---- Closing tabs -----------------------------------------------------------------------------------

    /// <summary>Several tabs can be closing at once: each waits up to a few seconds for its claude to finish.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CloseTabAsync(TabViewModel? tab)
    {
        if (tab is null)
        {
            return;
        }
        var reasons = new List<string>();
        if (tab.IsPinned)
        {
            reasons.Add("This tab is pinned; closing it also unpins it.");
        }
        if (tab.IsWorking && _services.Settings.General.ConfirmCloseWorkingTab)
        {
            reasons.Add($"{tab.AgentShortName} is still working in it and will be stopped.");
        }
        // Processes the tab started, such as dev servers, are stopped with it unless the user keeps them (DESIGN.md §4).
        // Its MCP servers aren't among them: they're Claude Code's, which stops them as it exits. Listing them scans every
        // process (ps on macOS): not on the UI thread.
        var mcpServers = await tab.McpServers.LaunchesAsync();
        var running = await Task.Run(() => tab.ProcessMonitor.RunningChildProcesses(mcpServers));
        if (running.Count > 0)
        {
            var names = string.Join(", ", running.Take(5).Select(p => $"{p.Name} ({p.Pid})")) + (running.Count > 5 ? $" and {running.Count - 5} more" : "");
            reasons.Add($"It started {(running.Count == 1 ? "a process that is" : $"{running.Count} processes that are")} still running: {names}.");
            Confirmation = new ConfirmationViewModel($"Close \"{tab.DisplayName}\"?", string.Join(" ", reasons),
                running.Count == 1 ? "Close and stop it" : "Close and stop them", () => CloseAndTidyAsync(tab), () => Confirmation = null,
                "Close, leave running", () => CloseAndTidyAsync(tab, killProcesses: false));
            return;
        }
        if (reasons.Count == 0)
        {
            await CloseAndTidyAsync(tab);
            return;
        }
        Confirmation = new ConfirmationViewModel($"Close \"{tab.DisplayName}\"?", string.Join(" ", reasons), "Close", () => CloseAndTidyAsync(tab), () => Confirmation = null);
    }

    /// <summary>Closes the tab, then offers to remove the worktree it worked in, if no other tab does (DESIGN.md §4).</summary>
    private async Task CloseAndTidyAsync(TabViewModel tab, bool killProcesses = true)
    {
        await RemoveTabAsync(tab, killProcesses);
        // What the user chose to leave running may still be working in the tab's worktree.
        if (killProcesses)
        {
            await OfferToRemoveWorktreesAsync([tab.State]);
        }
    }

    /// <summary>Closes several tabs side by side, then offers to remove the worktrees they leave unused.</summary>
    private async Task CloseAllAndTidyAsync(IReadOnlyList<TabViewModel> tabs)
    {
        await Task.WhenAll(tabs.Select(tab => RemoveTabAsync(tab)));
        await OfferToRemoveWorktreesAsync([.. tabs.Select(t => t.State)]);
    }

    /// <summary>A tab's turn reached the usage history: that tab's "this session window" tokens follow.</summary>
    internal void OnTurnRecorded(string tabId)
    {
        if (AllTabs.FirstOrDefault(t => t.Id == tabId) is { } tab)
        {
            tab.Context.RefreshTokenWindow();
            tab.Tokens.OnTurnRecorded();
        }
    }

    /// <summary>A plain confirmation over the whole window.</summary>
    internal void Confirm(string title, string message, string confirmText, Func<Task> onConfirm) =>
        Confirmation = new ConfirmationViewModel(title, message, confirmText, onConfirm, () => Confirmation = null);

    /// <summary>A confirmation with a second choice besides the main one.</summary>
    internal void Confirm(string title, string message, string confirmText, Func<Task> onConfirm, string secondaryText, Func<Task> onSecondary) =>
        Confirmation = new ConfirmationViewModel(title, message, confirmText, onConfirm, () => Confirmation = null, secondaryText, onSecondary);

    /// <summary>A notice over the whole window, with OK alone.</summary>
    public void Notify(string title, string message) =>
        Confirmation = new ConfirmationViewModel(title, message, "OK", () => Task.CompletedTask, () => Confirmation = null, cancelText: null);

    /// <summary>
    /// Closes them together: each tab leaves the sidebar at once, then they wait for their claude processes side by
    /// side rather than one after another (a few seconds each for a working tab).
    /// </summary>
    [RelayCommand]
    private Task CloseOtherTabsAsync(TabViewModel? keep) =>
        CloseAllAndTidyAsync([.. AllTabs.Where(t => t != keep && !t.IsPinned)]);

    /// <summary><b>Close group</b>: its tabs but the pinned ones, and its Project Files tab, asking about unsaved files first.</summary>
    [RelayCommand]
    private async Task CloseGroupAsync(TabGroupViewModel? group)
    {
        if (group?.Files is { } files && !await CloseProjectFilesAsync(files))
        {
            return;
        }
        if (group?.Tickets is { } tickets)
        {
            CloseTickets(tickets);
        }
        await CloseAllAndTidyAsync(group?.Tabs.Where(t => !t.IsPinned).ToArray() ?? []);
    }

    /// <summary>
    /// <c>Ctrl/Cmd+W</c>, and the macOS menu's <b>Close Tab</b>: the selected tab, or with a Project Files tab focused, its
    /// file showing, and the tab itself once none is open (DESIGN.md §18, "Project files", "Keyboard"). On a run's log, a
    /// finished run closes, and a running one goes back to its tab (DESIGN.md §18, "Project tools"); an editor's log
    /// closes, as its × does (DESIGN.md §18, "Editor logs").
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CloseSelectedTabAsync()
    {
        if (SelectedFiles is { } files)
        {
            return files.CloseShowingOrTabAsync();
        }
        if (SelectedTickets is { } tickets)
        {
            CloseTickets(tickets);
            return Task.CompletedTask;
        }
        if (SelectedRun is { } run)
        {
            CloseSelectedRun(run);
            return Task.CompletedTask;
        }
        if (SelectedEditorLog is { } log)
        {
            log.CloseCommand.Execute(null);
            return Task.CompletedTask;
        }
        return CloseTabAsync(SelectedTab);
    }

    private async Task RemoveTabAsync(TabViewModel tab, bool killProcesses = true)
    {
        LeaveThreadsOnClose(tab);
        var ordered = AllTabs.ToList();
        var index = ordered.IndexOf(tab);
        var group = Groups.FirstOrDefault(g => g.Tabs.Contains(tab));
        // Its runs' logs go with it (DESIGN.md §18, "Project tools"), and its editor logs (DESIGN.md §18, "Editor logs").
        IShellTab[] going = [tab, .. tab.ProjectTools.Runs.Items, .. tab.ProjectTools.Logs];
        var hadFocus = Selected is { } focused && going.Contains(focused);
        group?.Tabs.Remove(tab);
        foreach (var gone in going)
        {
            OpenTabs.Remove(gone);
        }
        RemoveGroupIfEmpty(group);
        CloseEditorLogsOf(tab);
        FollowEditorLogs();
        // A pane closes with its tab; the one beside it takes the focus if it had it (DESIGN.md §18, "Split panes").
        var at = _panes.IndexOf(hadFocus ? Selected! : tab);
        var pane = at < 0 ? -1 : at - _panes.Take(at).Count(going.Contains);
        var closedPanes = _panes.RemoveAll(going.Contains);
        if (hadFocus)
        {
            var remaining = AllTabs.ToList();
            Selected = _panes.Count > 0 ? _panes[Math.Min(pane, _panes.Count - 1)]
                : remaining.Count > 0 ? remaining[Math.Clamp(index, 0, remaining.Count - 1)]
                : (IShellTab?)group?.Files ?? (IShellTab?)group?.Tickets ?? Groups.Select(g => g.Files).FirstOrDefault(f => f is not null);
        }
        else if (closedPanes > 0)
        {
            UpdatePanes();
        }
        OnTicketTabsChanged();
        SaveTabs();
        OnTabStatusChanged();
        _services.RemoteClients.OnTabClosed(tab);
        // Its worktree's inactivity counts from now (DESIGN.md §4, "Cleaning up worktrees").
        _services.Worktrees.MarkUsed(tab.State);
        await tab.CloseAsync(killProcesses);
        // Closed, not quit: its draft goes with it (DESIGN.md §5, "Drafts and the stash").
        await _services.Drafts.SaveAsync(tab.Id, null);
    }

    // ---- Selection and groups -------------------------------------------------------------------------------

    [RelayCommand]
    private void Select(TabViewModel? tab)
    {
        if (tab is not null)
        {
            SelectedTab = tab;
            // Its own row shows its conversation, not a subagent's work (DESIGN.md §5, "Subagents").
            tab.ShowOwnConversation();
        }
    }

    [RelayCommand]
    private void SelectNext() => SelectOffset(1);

    [RelayCommand]
    private void SelectPrevious() => SelectOffset(-1);

    /// <summary>Ctrl/Cmd+1…9. Tabs in collapsed groups are still counted.</summary>
    public void SelectNumber(int number)
    {
        var tabs = AllTabs.ToList();
        if (number >= 1 && number <= tabs.Count)
        {
            SelectedTab = tabs[number - 1];
        }
    }

    /// <summary>
    /// Ctrl+Tab and Ctrl+Shift+Tab: the session tabs, going round. Project Files tabs and logs are skipped, so their
    /// numbers never move (DESIGN.md §18, "Project files"); from a Files tab, the next tab is its group's first, and from a
    /// run's or an editor's log, the one after its tab, whose row it's under.
    /// </summary>
    private void SelectOffset(int offset)
    {
        var tabs = AllTabs.ToList();
        if (tabs.Count == 0)
        {
            return;
        }
        if (SelectedTab is null)
        {
            var first = (SelectedFiles?.Group ?? SelectedTickets?.Group)?.Tabs.FirstOrDefault() is { } groupFirst ? tabs.IndexOf(groupFirst)
                : SelectedLog is { } log && TabOf(log) is { } owner ? tabs.IndexOf(owner) + 1
                : 0;
            SelectedTab = tabs[(offset > 0 ? first : first - 1 + tabs.Count) % tabs.Count];
            return;
        }
        var index = tabs.IndexOf(SelectedTab);
        SelectedTab = tabs[(index + offset + tabs.Count) % tabs.Count];
    }

    /// <summary>
    /// <b>Pin to the top</b> in a group's menu (DESIGN.md §4, "Pinning a group"): the group moves up among the pinned ones,
    /// and <b>Unpin from the top</b> lets it go back down. Remembered for the folder.
    /// </summary>
    [RelayCommand]
    private void TogglePinGroup(TabGroupViewModel? group)
    {
        if (group is null)
        {
            return;
        }
        group.IsPinned = !group.IsPinned;
        var pinned = _services.State.PinnedGroups;
        pinned.RemoveAll(p => FolderHistory.SamePath(p, group.Folder));
        if (group.IsPinned)
        {
            pinned.Add(group.Folder);
        }
        OrderGroups();
        // Already in its place, so nothing moved: the band changes all the same.
        MarkPinnedBand();
        SaveTabs();
    }

    /// <summary>
    /// The pinned groups, which <see cref="OrderGroups"/> keeps first, are a band of their own at the top of the sidebar,
    /// with a divider under it while other groups follow (DESIGN.md §4, "Pinning a group").
    /// </summary>
    private void MarkPinnedBand()
    {
        var pinned = Groups.Count(g => g.IsPinned);
        for (var i = 0; i < Groups.Count; i++)
        {
            var group = Groups[i];
            group.IsLastPinned = group.IsPinned && i == pinned - 1;
            group.HasDividerAbove = pinned > 0 && i == pinned;
        }
    }

    /// <summary>
    /// Pinned groups first, in the order they were in; then the groups with something open, as they were; then Claude
    /// Code's projects with nothing open, the most recently used first (DESIGN.md §4).
    /// </summary>
    private void OrderGroups()
    {
        var ordered = Groups.Where(g => g.IsPinned)
            .Concat(Groups.Where(g => !g.IsPinned && !g.IsProjectOnly))
            .Concat(Groups.Where(g => !g.IsPinned && g.IsProjectOnly).OrderByDescending(g => g.LastSessionActivity))
            .ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var from = Groups.IndexOf(ordered[i]);
            if (from != i)
            {
                Groups.Move(from, i);
            }
        }
    }

    [RelayCommand]
    private void ToggleGroupCollapsed(TabGroupViewModel? group)
    {
        if (group is null)
        {
            return;
        }
        group.IsCollapsed = !group.IsCollapsed;
        var collapsed = _services.State.CollapsedGroups;
        collapsed.RemoveAll(c => FolderHistory.SamePath(c, group.Folder));
        if (group.IsCollapsed)
        {
            collapsed.Add(group.Folder);
        }
        _services.SaveState();
    }

    /// <summary>
    /// A tab read its folder's project files, which name the group's color (DESIGN.md §4, "Grouped by folder"): the group
    /// takes it, when the tab is in the group's own folder rather than a worktree of it, and it's remembered on this
    /// computer as a picked one is.
    /// </summary>
    internal void UseProjectColor(TabViewModel tab, string hex)
    {
        if (Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { } group && FolderHistory.SamePath(tab.Folder, group.Folder))
        {
            UseProjectColor(group, hex);
        }
    }

    /// <summary>The group's folder's project files name its color, read with no tab open: the group takes it.</summary>
    internal void UseProjectColor(TabGroupViewModel group, string hex)
    {
        if (TabGroupViewModel.TryParseHex(hex, out var color) && group.Color != color)
        {
            SetGroupColor(group, color);
        }
    }

    public void SetGroupColor(TabGroupViewModel group, Color color)
    {
        group.Color = color;
        foreach (var tab in OpenTabs.Where(t => FolderHistory.SamePath(t.GroupFolder, group.Folder)))
        {
            tab.PaneColor = color;
        }
        GroupColors.Remember(_services.State, group.Folder, color);
        _services.SaveState();
    }

    /// <summary>
    /// <b>Rename…</b> in a group's menu opens this beside the label (DESIGN.md §4, "Grouped by folder"). The name it saves
    /// is remembered for the folder.
    /// </summary>
    public GroupNameEditorViewModel RenameGroup(TabGroupViewModel group) => new(group, name => SetGroupName(group, name));

    [RelayCommand]
    private void ResetGroupName(TabGroupViewModel? group)
    {
        if (group is not null)
        {
            SetGroupName(group, null);
        }
    }

    private void SetGroupName(TabGroupViewModel group, string? name)
    {
        group.Name = name;
        GroupNames.Remember(_services.State, group.Folder, name);
        UpdateGroupLabels();
        _services.SaveState();
    }

    [RelayCommand]
    private void MoveTabUp(TabViewModel? tab) => MoveTab(tab, -1);

    [RelayCommand]
    private void MoveTabDown(TabViewModel? tab) => MoveTab(tab, 1);

    /// <summary>
    /// Moves a tab within its group, keeping pinned tabs first. A thread moves with its sub-threads, past the next tab
    /// or thread, and a sub-thread moves among its thread's (DESIGN.md §18, "Threads").
    /// </summary>
    private void MoveTab(TabViewModel? tab, int offset)
    {
        var group = Groups.FirstOrDefault(g => tab is not null && g.Tabs.Contains(tab));
        if (group is null || tab is null)
        {
            return;
        }
        if (tab.ThreadHead is { } head)
        {
            var siblings = group.Tabs.Where(t => t.ThreadHead == head).ToList();
            var next = siblings.IndexOf(tab) + offset;
            if (next < 0 || next >= siblings.Count)
            {
                return;
            }
            group.Tabs.Move(group.Tabs.IndexOf(tab), group.Tabs.IndexOf(siblings[next]));
            SaveTabs();
            return;
        }
        var blocks = Blocks(group);
        var from = blocks.FindIndex(b => b[0] == tab);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= blocks.Count || blocks[to][0].IsPinned != tab.IsPinned)
        {
            return;
        }
        (blocks[from], blocks[to]) = (blocks[to], blocks[from]);
        Reorder(group, [.. blocks.SelectMany(b => b)]);
        SaveTabs();
    }

    /// <summary>
    /// Dragging a tab (DESIGN.md §4): moves it to <paramref name="index"/> within its own group. Pinned tabs stay ahead
    /// of the others, so a tab only moves among tabs with the same pinned state. Returns whether it moved.
    /// </summary>
    public bool MoveTabTo(TabViewModel tab, int index)
    {
        if (Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is not { } group)
        {
            return false;
        }
        var pinned = group.Tabs.Count(t => t.IsPinned);
        var (first, last) = tab.IsPinned ? (0, pinned - 1) : (pinned, group.Tabs.Count - 1);
        var from = group.Tabs.IndexOf(tab);
        var to = Math.Clamp(index, first, last);
        if (to == from)
        {
            return false;
        }
        group.Tabs.Move(from, to);
        KeepSubThreadsUnderThreads(group);
        SaveTabs();
        return true;
    }

    /// <summary>Dragging a group label (DESIGN.md §4): moves the whole group. Returns whether it moved.</summary>
    public bool MoveGroupTo(TabGroupViewModel group, int index)
    {
        var from = Groups.IndexOf(group);
        // A pinned group stays among the pinned ones, and the others below them.
        var pinned = Groups.Count(g => g.IsPinned);
        var (first, last) = group.IsPinned ? (0, pinned - 1) : (pinned, Groups.Count - 1);
        var to = Math.Clamp(index, first, Math.Max(first, last));
        if (from < 0 || to == from)
        {
            return false;
        }
        Groups.Move(from, to);
        SaveTabs();
        return true;
    }

    /// <summary>Called when a tab is pinned or unpinned: pinned tabs move to the start of their group.</summary>
    internal void OnPinChanged(TabViewModel tab)
    {
        if (Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { } group)
        {
            group.Tabs.Remove(tab);
            var index = tab.IsPinned ? group.Tabs.Count(t => t.IsPinned) : group.Tabs.Count(t => t.IsPinned);
            group.Tabs.Insert(index, tab);
            KeepSubThreadsUnderThreads(group);
            if (SelectedTab != tab)
            {
                SelectedTab = tab;
            }
        }
        SaveTabs();
    }

    // ---- Restarting into a new build (DESIGN.md §9, "Working on Deventry") -------------------------------------

    /// <summary>The sidebar's entry for a new build of Deventry, when running from a source build.</summary>
    [ObservableProperty]
    public partial NewBuildViewModel? NewBuild { get; set; }

    /// <summary>The sidebar's entry for new commits on the branch a source build's checkout tracks (DESIGN.md §9, "New commits upstream").</summary>
    [ObservableProperty]
    public partial SourceUpdateViewModel? SourceUpdate { get; set; }

    /// <summary>The sidebar's entry for a new release of Deventry (DESIGN.md §2, "Updating Deventry").</summary>
    [ObservableProperty]
    public partial AppUpdateViewModel? AppUpdate { get; set; }

    /// <summary>One of the badges shows, so the sidebar's foot does, under its line (DESIGN.md §4, "Sidebar").</summary>
    public bool HasFootBadge =>
        AgentUpdates.Any(u => u.HasBadge) || NewBuild?.HasBadge == true || SourceUpdate?.HasBadge == true || AppUpdate?.HasBadge == true;

    partial void OnAgentUpdatesChanged(IReadOnlyList<AgentUpdateViewModel> oldValue, IReadOnlyList<AgentUpdateViewModel> newValue)
    {
        // Null before the first is set.
        foreach (var updates in (IReadOnlyList<AgentUpdateViewModel>?)oldValue ?? [])
        {
            updates.PropertyChanged -= OnBadgeChanged;
        }
        foreach (var updates in newValue)
        {
            updates.PropertyChanged += OnBadgeChanged;
        }
        OnPropertyChanged(nameof(HasFootBadge));
    }

    partial void OnNewBuildChanged(NewBuildViewModel? oldValue, NewBuildViewModel? newValue) => WatchBadge(oldValue, newValue);

    partial void OnSourceUpdateChanged(SourceUpdateViewModel? oldValue, SourceUpdateViewModel? newValue) => WatchBadge(oldValue, newValue);

    partial void OnAppUpdateChanged(AppUpdateViewModel? oldValue, AppUpdateViewModel? newValue) => WatchBadge(oldValue, newValue);

    private void WatchBadge(INotifyPropertyChanged? oldValue, INotifyPropertyChanged? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnBadgeChanged;
        }
        if (newValue is not null)
        {
            newValue.PropertyChanged += OnBadgeChanged;
        }
        OnPropertyChanged(nameof(HasFootBadge));
    }

    /// <summary>A badge's <c>HasBadge</c> changed, or everything about it did (an empty name).</summary>
    private void OnBadgeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(AppUpdateViewModel.HasBadge))
        {
            OnPropertyChanged(nameof(HasFootBadge));
        }
    }

    /// <summary>
    /// The latest announcement, in a live region screen readers read out (DESIGN.md §3, "Accessibility"): a prompt that
    /// waits, a turn that finished, an error.
    /// </summary>
    [ObservableProperty]
    public partial string Announcement { get; private set; } = "";

    /// <summary>Has screen readers say <paramref name="text"/>, even when it's the same as the last time.</summary>
    public void Announce(string text) =>
        // A live region is read when it changes: the same words again need a change no one hears.
        Announcement = Announcement == text ? text + "\u200B" : text;

    /// <summary>Ctrl/Cmd + (DESIGN.md §3, "Accessibility"): the main window's content one step bigger.</summary>
    [RelayCommand]
    private void ZoomIn() => SetZoom(Zoom.In(_services.Settings.Appearance.Zoom));

    [RelayCommand]
    private void ZoomOut() => SetZoom(Zoom.Out(_services.Settings.Appearance.Zoom));

    [RelayCommand]
    private void ResetZoom() => SetZoom(Zoom.Default);

    private void SetZoom(int percent)
    {
        if (percent == _services.Settings.Appearance.Zoom)
        {
            return;
        }
        _services.Settings.Appearance.Zoom = percent;
        _services.SaveSettings();
        Announce($"Zoom {percent}%");
    }

    /// <summary>Whether a tab is starting, in a turn, or waiting on the user.</summary>
    public bool AnyTabWorking => AllTabs.Any(t => t.IsWorking || t.Status == TabStatus.Starting);

    /// <summary>Every open tab, what's typed in each, and which are running, for the build this one restarts into.</summary>
    public RestartSnapshot CaptureForRestart() => new()
    {
        Tabs = AllTabs.Select(t => t.State).ToList(),
        SelectedTabId = SavedId(Selected),
        PaneTabIds = _panes.Count > 1 ? [.. _panes.Select(t => t.Id)] : null,
        Drafts = AllTabs.Where(t => t.Draft is not null).ToDictionary(t => t.Id, t => t.Draft!),
        RunningTabIds = AllTabs.Where(t => t.IsProcessRunning).Select(t => t.Id).ToList(),
        InterruptedTabIds = AllTabs.Where(t => t.IsInTurn).Select(t => t.Id).ToList(),
    };

    /// <summary>
    /// Stops every tab for a restart, as closing Deventry does, but keeps them in the saved state: the new build
    /// brings them back, or this one does if the new build doesn't start.
    /// </summary>
    public async Task CloseTabsForRestartAsync(ClosingViewModel? closing = null)
    {
        var tabs = AllTabs.ToArray();
        var files = Groups.Select(g => g.Files).OfType<ProjectFilesViewModel>().ToArray();
        var tickets = Groups.Select(g => g.Tickets).OfType<TicketsViewModel>().ToArray();
        var selected = _services.State.SelectedTabId;
        var panes = _services.State.PaneTabIds;
        _services.EditorLogs.Follow([], []);
        // The Project Files tabs' state, and their unsaved edits, for the new build (DESIGN.md §18, "Project files").
        SaveTabs();
        _panes.Clear();
        Selected = null;
        _services.State.SelectedTabId = selected;
        _services.State.PaneTabIds = panes;
        Groups.Clear();
        OpenTabs.Clear();
        await Task.WhenAll(files.Select(f => f.DisposeAsync().AsTask()));
        await Task.WhenAll(tickets.Select(t => t.DisposeAsync().AsTask()));
        // A turn is left as it is, not interrupted, so Claude Code can carry it on after the restart.
        await StopTabsAsync(tabs, t => t.CloseAsync(killProcesses: true, interruptTurn: false), closing);
        OnTabStatusChanged();
    }

    /// <summary>
    /// Settings → Appearance → Density is Compact (DESIGN.md §14): the view takes the <c>compact</c> class, whose styles
    /// tighten the conversation, the sidebar's rows and the composer.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCompact { get; private set; }

    /// <summary>
    /// Settings → Appearance → Style is Claude or Codex (DESIGN.md §3, "Visual style"): the view takes the <c>rounded</c>
    /// class, whose styles give the conversation the apps' shapes: rounder cards and code blocks, a big rounded composer
    /// lifted off the page. The colors and the replies' font are app-wide resources.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRoundedStyle { get; private set; }

    /// <summary>
    /// Settings → Appearance → Full-width conversation (DESIGN.md §14): the view takes the <c>fullwidth</c> class, whose
    /// styles let the conversation, the composer and the strips over them fill the tab rather than stop at 900 pixels.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFullWidth { get; private set; }

    /// <summary>
    /// Settings → Conversation → Quieter in-between steps (DESIGN.md §18, "Conversation cards"): the view takes the
    /// <c>quietsteps</c> class, whose styles draw the cards of steps on the way without their tint and outline.
    /// </summary>
    [ObservableProperty]
    public partial bool IsQuietSteps { get; private set; }

    /// <summary>
    /// Settings → Conversation → Indent your messages (DESIGN.md §18, "Conversation cards"): the view takes the
    /// <c>indentyou</c> class, whose style starts your messages' cards far in from the left.
    /// </summary>
    [ObservableProperty]
    public partial bool IsIndentYou { get; private set; }

    /// <summary>
    /// Settings → Conversation → Indent Claude's steps (DESIGN.md §18, "Conversation cards"): the view takes the
    /// <c>indentsteps</c> class, whose style starts Claude's thinking, tool calls and subagents a little in.
    /// </summary>
    [ObservableProperty]
    public partial bool IsIndentSteps { get; private set; }

    // ---- Sidebar (DESIGN.md §3, §4, "Sidebar") ----------------------------------------------------------------

    /// <summary>The sidebar's width, and whether it shows only its rail.</summary>
    public ShellLayout Layout { get; }

    // ---- Settings -------------------------------------------------------------------------------------------

    /// <summary>Opens Settings where it was last left, or brings it to the front if it's open.</summary>
    [RelayCommand]
    private Task OpenSettingsAsync() => ShowSettingsAsync(null);

    // ---- The header's menu (DESIGN.md §3): Settings, the user guide, then Help's others ----------------------------

    /// <summary>The user guide, in the browser (DESIGN.md §2, "User Guide").</summary>
    [RelayCommand]
    private Task OpenGuideAsync() => HelpLinks.OpenGuideAsync(_services);

    /// <summary>dotBunny's Discord, in the browser, for questions.</summary>
    [RelayCommand]
    private Task OpenDiscordAsync() => HelpLinks.OpenDiscordAsync(_services);

    /// <summary>A new issue on Deventry's GitHub, with the versions filled in.</summary>
    [RelayCommand]
    private Task ReportIssueAsync() => HelpLinks.ReportIssueAsync(_services);

    /// <summary>About Deventry, a window of its own (DESIGN.md §14, "About").</summary>
    [RelayCommand]
    private Task OpenAboutAsync() => ShowAboutWindow?.Invoke() ?? Task.CompletedTask;

    /// <summary>
    /// Opens Settings at a category, and brings the setting or section with <paramref name="key"/> into view: the quick
    /// suffixes from the suffix menu's <b>Edit suffixes…</b>, say.
    /// </summary>
    internal Task OpenSettingsAtAsync(string category, string? key = null) => ShowSettingsAsync(category, key);

    /// <summary>A feature's own "…settings" entry (DESIGN.md §14): Settings at the category and setting it names.</summary>
    [RelayCommand]
    private Task OpenSettingAsync(string? where)
    {
        if (where is null)
        {
            return Task.CompletedTask;
        }
        var parts = where.Split('#', 2);
        return OpenSettingsAtAsync(parts[0], parts.Length > 1 ? parts[1] : null);
    }

    /// <summary>
    /// <b>What each agent can do</b>, from a tab's menu or Tab settings (DESIGN.md §18, "Agents side by side"): its table in
    /// Settings → Agents → All agents.
    /// </summary>
    [RelayCommand]
    private Task ShowAgentFeaturesAsync() => OpenSettingsAtAsync(SettingsCategory.AllAgents, ViewModels.Settings.AllAgentsPage.FeaturesKey);

    private Task ShowSettingsAsync(string? category, string? key = null) =>
        ShowSettingsWindow is { } show ? show(new SettingsOpening(category, key)) : Task.CompletedTask;

    [RelayCommand]
    private void OpenTabSettings(TabViewModel? tab)
    {
        if (tab is not null)
        {
            TabSettings = new TabSettingsViewModel(_services, tab, () => TabSettings = null, this);
        }
    }

    // ---- Project tools (DESIGN.md §18) ------------------------------------------------------------------------

    /// <summary>A folder's project files changed: every tab in that folder reads them again.</summary>
    internal void OnProjectActionsChanged(string folder)
    {
        foreach (var tab in AllTabs.Where(t => FolderHistory.SamePath(t.Folder, folder)))
        {
            tab.ProjectTools.ReloadCustomActions();
        }
        foreach (var group in Groups.Where(g => FolderHistory.SamePath(g.Folder, folder)))
        {
            group.FolderTools?.ReloadCustomActions();
        }
    }

    // ---- Sign-in ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Claude Code needs a sign-in (DESIGN.md §11): tabs hold the messages sent meanwhile, and deliver them once
    /// signed in again.
    /// </summary>
    public bool NeedsSignIn { get; private set; }

    /// <summary>A tab found Claude Code signed out.</summary>
    internal void OnAuthenticationRequired()
    {
        NeedsSignIn = true;
        _onAuthenticationRequired();
    }

    /// <summary>
    /// Signed out from the account menu or Settings. The next sign-in may be a different account, so every tab that's
    /// running restarts on its session then.
    /// </summary>
    public void OnSignedOut()
    {
        NeedsSignIn = true;
        foreach (var tab in AllTabs)
        {
            tab.OnSignedOut();
        }
    }

    /// <summary>Signed in again: tabs that failed restart with <c>--resume</c>, and held messages go out.</summary>
    public async Task OnSignedInAgainAsync()
    {
        NeedsSignIn = false;
        await Task.WhenAll(AllTabs.ToArray().Select(t => t.OnSignedInAgainAsync()));
    }

    // ---- Persistence ------------------------------------------------------------------------------------------

    private void SaveTabs()
    {
        var state = _services.State;
        state.Tabs = AllTabs.Select(t => t.State).ToList();
        // A group with only its Project Files tab has no tab above to place it by (DESIGN.md §18, "Project files").
        // One of Claude Code's projects with nothing open is placed by its sessions, not saved (DESIGN.md §4, "Claude Code's projects").
        state.GroupOrder = Groups.Where(g => !g.IsProjectOnly).Select(g => g.Folder).ToList();
        state.ProjectFiles = Groups.Select(g => g.Files).OfType<ProjectFilesViewModel>().Select(f => f.CaptureState()).ToList();
        state.Tickets = Groups.Select(g => g.Tickets).OfType<TicketsViewModel>().Select(t => t.CaptureState()).ToList();
        _services.SaveState();
    }

    /// <summary>
    /// Gives groups with the same folder name a distinguishing parent, such as <c>work/api</c>. A group the user named
    /// shows its name, so it leaves the other its folder's name alone.
    /// </summary>
    private void UpdateGroupLabels()
    {
        foreach (var group in Groups)
        {
            var clash = Groups.Any(g => g != group && !g.HasName && string.Equals(g.FolderName, group.FolderName, StringComparison.OrdinalIgnoreCase));
            var parent = Path.GetFileName(Path.GetDirectoryName(group.Folder) ?? "");
            group.FolderLabel = clash && parent.Length > 0 ? $"{parent}/{group.FolderName}" : group.FolderName;
        }
    }

    public ValueTask DisposeAsync() => ShutDownAsync(null);

    /// <summary>Closing Deventry: every tab stops, at once, each telling <paramref name="closing"/> as it's done.</summary>
    public async ValueTask ShutDownAsync(ClosingViewModel? closing)
    {
        SaveTabs();
        _services.EditorLogs.Follow([], []);
        FindInFiles?.Dispose();
        _attentionWait?.Dispose();
        FindResults.Dispose();
        ToolWindows.Dispose();
        IdleUnloadTicker.Stop();
        await Task.WhenAll(Groups.Select(g => g.Files).OfType<ProjectFilesViewModel>().ToArray().Select(f => f.DisposeAsync().AsTask()));
        await Task.WhenAll(Groups.Select(g => g.Tickets).OfType<TicketsViewModel>().ToArray().Select(t => t.DisposeAsync().AsTask()));
        await StopTabsAsync(AllTabs.ToArray(), t => t.DisposeAsync(), closing);
    }

    /// <summary>Stops <paramref name="tabs"/> all at once, the closing card counting each as it's done (DESIGN.md §13).</summary>
    private static async Task StopTabsAsync(TabViewModel[] tabs, Func<TabViewModel, ValueTask> stop, ClosingViewModel? closing)
    {
        if (tabs.Length > 0)
        {
            closing?.StoppingTabs([.. tabs.Select(t => t.DisplayName)], WorkingAgents.Of(tabs.Select(t => t.Agent)).Name);
        }
        await Task.WhenAll(tabs.Select(async t =>
        {
            try
            {
                await stop(t);
            }
            finally
            {
                closing?.TabStopped();
            }
        }));
    }
}
