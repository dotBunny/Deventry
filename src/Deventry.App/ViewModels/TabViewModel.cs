using System.Collections.ObjectModel;
using System.Globalization;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Claude;
using Deventry.Core.Composer;
using Deventry.Core.Development;
using Deventry.Core.Git;
using Deventry.Core.Library;
using Deventry.Core.ProjectTools;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using Deventry.Core.Status;
using Deventry.Core.Threads;
using Deventry.Core.Transcripts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveMarkdown.Avalonia;
using Microsoft.Extensions.Logging;

namespace Deventry.App.ViewModels;

public enum TabStatus
{
    /// <summary>Restored, but its process hasn't started yet (DESIGN.md §9, "Starting fast").</summary>
    NotStarted,
    Starting,
    Idle,
    Working,
    /// <summary>A permission prompt is waiting.</summary>
    NeedsInput,
    /// <summary>Finished a turn while in the background.</summary>
    Unread,
    Error,
    Exited,
}

/// <summary>A quick suffix picked for the next message (DESIGN.md §5, "Quick suffixes").</summary>
public sealed partial class SuffixChip(QuickSuffix suffix, bool isKept) : ObservableObject
{
    public QuickSuffix Suffix { get; } = suffix;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(KeepMenuText))]
    public partial bool IsKept { get; set; } = isKept;

    public string Label => IsKept ? $"{Suffix.Label} (kept)" : Suffix.Label;

    public string KeepMenuText => IsKept ? "Stop keeping on this tab" : "Keep on this tab";
}

/// <summary>An entry of the quick suffix menu (DESIGN.md §5).</summary>
/// <param name="Number">1–9 for the first nine, which those keys pick while the menu is open.</param>
/// <param name="Shortcut">The suffix's own shortcut, as it reads on this OS.</param>
/// <param name="IsOn">The suffix is on the message, as a chip: the menu shows a check mark, and picking it takes it off.</param>
public sealed record SuffixMenuItem(QuickSuffix Suffix, int? Number, string? Shortcut, bool IsOn);

/// <summary>
/// An effort level of the composer's menu, or one of Copilot's Auto routing tiers: the agent's value, how the menu writes
/// it, and what it does, shown as the item's tip.
/// </summary>
public sealed record EffortChoice(string Value, string? Description = null, string? Name = null)
{
    public string Label => Name ?? Formats.Capitalize(Value);
}

/// <summary>A model of the composer's menu, and the name it has there.</summary>
public sealed record ModelMenuItem(ModelInfo Model, string Name);

/// <summary>One row of the tab info card (DESIGN.md §4).</summary>
/// <param name="CanCopy">The tab info's card has <b>Copy</b> for it: an ID or name to paste elsewhere.</param>
/// <param name="OpensBreakdown">The Tokens row: <b>Breakdown ›</b> beside it opens the tab's token breakdown (DESIGN.md §18).</param>
public sealed record InfoRow(string Label, string Value, bool CanCopy = false, bool OpensBreakdown = false);

/// <summary>A row of the token breakdown popover.</summary>
/// <summary>
/// One tab: one Claude Code session in a working folder (DESIGN.md §4). Starts its process lazily, with its first
/// message (DESIGN.md §9, "Starting fast").
/// </summary>
public sealed partial class TabViewModel : ViewModelBase, IShellTab, IAsyncDisposable
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private readonly ConversationBuilder _conversation;
    private readonly CheckInMonitor _checkIns;
    private IAgentSession? _session;
    private Task? _pump;
    private Task? _starting;
    /// <summary>Cancelled when the tab closes: a start under way stops there, and no new one begins.</summary>
    private readonly CancellationTokenSource _closing = new();
    private bool _restoredTranscript;
    /// <summary>
    /// The earlier conversation being read for a restored tab that's shown before it starts, with what it resumes from;
    /// the start takes it rather than reading it again (DESIGN.md §9, "Starting fast").
    /// </summary>
    private Task<string?>? _transcriptRead;
    private bool _restartAfterSignIn;
    /// <summary>
    /// What's waiting on the user: permission prompts by request id, and the Perforce password prompt. A set, so a
    /// prompt that's resolved twice (answered here as the Claude app answers it, say) is only counted off once.
    /// </summary>
    private readonly HashSet<object> _waitingOnUser = [];
    private string? _firstPrompt;
    private bool _titleRequested;

    public TabViewModel(AppServices services, ShellViewModel shell, TabState state, bool isRestored)
    {
        _services = services;
        _shell = shell;
        State = state;
        if (IsCopilot && state.Overrides.Effort is { } effort && !Core.Copilot.CopilotModelCatalog.IsReasoningLevel(effort))
        {
            state.Overrides.Effort = null;
        }
        // A new tab runs under its group's account (DESIGN.md §4, "Accounts").
        if (!isRestored && state.AccountId is null)
        {
            state.AccountId = services.Accounts.ForFolder(GroupFolder);
        }
        TodoList.Time = services.Time;
        ProcessMonitor = new ProcessMonitorViewModel(services, this);
        ChangedFiles = new ChangedFilesViewModel(services, this);
        McpServers = new McpServersViewModel(() => _session as IHasMcpServers, url => _services.Platform.OpenUrlAsync(url));
        ReplyImages = new ReplyImages(new ReplyImageLoader(services.Http, services.Time), () => Folder);
        ProjectTools = new ProjectToolsViewModel(services, this);
        WatchRunsUnder();
        RemoteControl = new RemoteControlViewModel(services, this);
        Perforce = new PerforceViewModel(services, this);
        Context = new ContextViewModel(services, this);
        Context.PropertyChanged += OnContextChanged;
        WatchForMascot();
        Agents = new AgentMap(services.Time, ModelDisplayName) { OpensInSidebar = services.Settings.Appearance.ShowSubagents == SubagentDisplay.InSidebar };
        Agents.Changed += OnAgentsChanged;
        Tasks = new RunningTasks(services.Time, Agents);
        Tasks.Changed += OnTasksChanged;
        Find = new ConversationSearch(Items);
        Find.CurrentChanged += OnFindCurrentChanged;
        SetUpMedia();
        _conversation = new ConversationBuilder(Items, TodoList, ModelDisplayName)
        {
            ExpandThinking = state.ExpandThinking ?? services.Settings.Appearance.ExpandThinking,
            CollapseToolCalls = state.CollapseToolCalls ?? services.Settings.Appearance.CollapseToolCalls,
            CollapseModifiedFiles = state.CollapseModifiedFiles ?? services.Settings.Appearance.CollapseModifiedFiles,
            FoldChains = state.Overrides.FoldChains ?? services.Settings.Appearance.FoldChains,
            ShowUnsupportedMessages = services.Settings.Advanced.LogProtocol,
            ShowAllHookRuns = services.Settings.ClaudeCode.ShowAllHookRuns,
            ThinkingDone = TellRemoteThinking,
            OpenUrl = services.Platform.OpenUrlAsync,
            OpenUrlAnyway = services.Platform.OpenUrlAnywayAsync,
            Agents = Agents,
            Tasks = Tasks,
            Media = Media,
            Time = services.Time,
        };
        // A prompt the phone answered is withdrawn by Claude Code (DESIGN.md §18, "Remote Control").
        _conversation.WithdrawnOutcome = RemoteControl.WithdrawnPromptOutcome;
        // The cards name the tab's agent, and offer its modes (DESIGN.md §18, "Codex, a second agent").
        _conversation.AgentName = AgentShortName;
        _conversation.AgentFullName = Agent.Name;
        TodoList.AgentName = AgentShortName;
        Media.NameAgent(AgentShortName);
        _conversation.OffersAcceptingEdits = !IsCodex;
        // Only the first message can be gone back to when the agent can't copy a session (DESIGN.md §5, "Rewind and branch").
        _conversation.CopiesSessions = CopiesSessions;
        // In Plan mode Claude's Write or Edit to a Markdown file is the plan's draft (DESIGN.md §5, "Tasks").
        _conversation.IsInPlanMode = () => PermissionMode == "plan";
        TodoList.PropertyChanged += OnTodoListChanged;
        _checkIns = new CheckInMonitor(services.Time, () => CheckInSettings, SendCheckInFromTimer, stuck => _services.Dispatcher.Post(() => IsPossiblyStuck = stuck),
            countdown => _services.Dispatcher.Post(() => CheckInCountdown = countdown));
        _autoContinue = CreateAutoContinue();
        Status = TabStatus.NotStarted;
        ShowStartingModel();
        ShowStartingMode();
        _ = ReadStartingModeAsync();
        _restoredTranscript = !isRestored;
        // The suffix menu checks the suffixes on the message.
        Chips.CollectionChanged += (_, _) => OnPropertyChanged(nameof(SuffixMenu));
        foreach (var id in state.KeptSuffixes)
        {
            if (services.Settings.QuickSuffixes.FirstOrDefault(s => s.Id == id) is { } kept)
            {
                Chips.Add(new SuffixChip(kept, isKept: true));
            }
        }
        // The draft is written as it changes, so it outlives quitting (DESIGN.md §5, "Drafts and the stash").
        Chips.CollectionChanged += (_, _) => DraftChanged();
        Attachments.CollectionChanged += (_, _) => DraftChanged();
        PastedTexts.CollectionChanged += (_, _) => DraftChanged();
        services.Drafts.StashChanged += OnStashChanged;
        services.LiveSessions.Changed += OnLiveSessionsChanged;
        Context.RefreshTokens();
        RestoreLimitWait();
        // Project tools (DESIGN.md §18): the project and the folder's own actions and links, as soon as they're read.
        _ = ProjectTools.RefreshAsync();
        RefreshBranch();
    }

    /// <summary>What's saved for this tab.</summary>
    public TabState State { get; }

    public string Id => State.Id;

    public string Folder => State.Folder;

    public string FolderName => Formats.FolderName(Folder);

    public BatchedCollection<ConversationItem> Items { get; } = [];

    public TodoList TodoList { get; } = new();

    /// <summary>Asks the view to scroll to a conversation item, for example the card that started a process.</summary>
    public event Action<ConversationItem>? ScrollToRequested;

    /// <summary>
    /// Asks the view to scroll to <paramref name="item"/>, wherever it is in the conversation; a tab not on screen yet
    /// scrolls there once its view comes.
    /// </summary>
    public void ScrollTo(ConversationItem item)
    {
        // A step folded into its chain's line opens the chain's list, and the line is where to go.
        if (_conversation.Runs.Reveal(Items.TopLevelOf(item)) is { } line)
        {
            item = line;
        }
        // A card in a subagent's work, with its work under the tab in the sidebar: that's where it shows.
        ShowListHolding(item);
        if (ScrollToRequested is { } scroll)
        {
            scroll(item);
            return;
        }
        _pendingScroll = item;
    }

    private ConversationItem? _pendingScroll;

    /// <summary>What a view coming to the tab scrolls to first: an item asked for while it had none, such as a change a Files tab's peek went to.</summary>
    internal ConversationItem? TakePendingScroll()
    {
        var item = _pendingScroll;
        _pendingScroll = null;
        return item;
    }

    /// <summary>
    /// The conversation's top-level item that holds <paramref name="item"/>: itself, the Tool calls card it's a tile in,
    /// or the subagent group it's inside, however deep. Null when it isn't in the conversation. The view brings that into
    /// view first, since the conversation is virtualized and only items in view have controls.
    /// </summary>
    public ConversationItem? TopLevelItemOf(ConversationItem item) => ShownItems.TopLevelOf(item);

    /// <summary>The processes the tab started (DESIGN.md §4, "Process monitor").</summary>
    public ProcessMonitorViewModel ProcessMonitor { get; }

    /// <summary>The session's MCP servers, for the MCP tool window (DESIGN.md §4, "MCP servers").</summary>
    public McpServersViewModel McpServers { get; }

    /// <summary>The session has MCP servers, as its last <c>system/init</c> listed: the MCP tool window has a tab.</summary>
    [ObservableProperty]
    public partial bool HasMcpServers { get; private set; }

    /// <summary>The files Claude changed in this session, and their diffs (DESIGN.md §8).</summary>
    public ChangedFilesViewModel ChangedFiles { get; }

    /// <summary>The folder's project, its actions and links, and the runs of its jobs (DESIGN.md §18, "Project tools").</summary>
    public ProjectToolsViewModel ProjectTools { get; }

    /// <summary>The tab's connection to the Claude app (DESIGN.md §18, "Remote Control").</summary>
    public RemoteControlViewModel RemoteControl { get; }

    /// <summary>Perforce ticket handling and the changelist in the tab title (DESIGN.md §18).</summary>
    public PerforceViewModel Perforce { get; }

    // ---- Name (DESIGN.md §4, "Naming") -------------------------------------------------------------------

    /// <summary>The user's name, else the name Claude Code gave the session, else the folder name.</summary>
    public string DisplayName => State.UserName ?? State.AutoName ?? FolderName;

    public bool HasUserName => State.UserName is not null;

    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial string RenameText { get; set; } = "";

    [RelayCommand]
    private void StartRename()
    {
        RenameText = DisplayName;
        IsRenaming = true;
    }

    [RelayCommand]
    private async Task CommitRenameAsync()
    {
        if (!IsRenaming)
        {
            return;
        }
        IsRenaming = false;
        var name = RenameText.Trim();
        State.UserName = name.Length == 0 || name == State.AutoName ? null : name;
        if (IsCopilot && State.UserName is not null)
        {
            _copilotRenameExplicitlyRequested = true;
        }
        NameChanged();
        await _claudeNameSync;
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    [RelayCommand]
    private void ResetName()
    {
        State.UserName = null;
        NameChanged();
    }

    private void NameChanged()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(HasUserName));
        Remote.OnTabChanged(this);
        _services.SaveState();
        // The usage history keeps the tab's last name, for its rows once it's closed (DESIGN.md §6).
        _services.Usage?.OnTabRenamed(Id, DisplayName);
        // Other sessions message it by the tab's name (DESIGN.md §13, "Session naming").
        SyncClaudeName();
    }

    // ---- Pinning (DESIGN.md §4) ---------------------------------------------------------------------------

    public bool IsPinned => State.IsPinned;

    public string PinMenuText => IsPinned ? "Unpin tab" : "Pin tab";

    /// <summary>What pinning does, for the menu item's tip. True whichever way Also restore unpinned tabs is set.</summary>
    public static string PinMenuTip =>
        "A pinned tab comes back every time Deventry starts, sits at the start of its group, and stays open on Close group and Close other tabs. "
        + "Unpinned tabs come back only while Settings → General → Also restore unpinned tabs when Deventry starts is on.";

    [RelayCommand]
    private void TogglePin()
    {
        State.IsPinned = !State.IsPinned;
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(PinMenuText));
        OnPropertyChanged(nameof(CloseMissingText));
        _shell.OnPinChanged(this);
    }

    // ---- Status (DESIGN.md §4, "Status icon") ------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionModeName), nameof(IsBypassMode))]
    [NotifyPropertyChangedFor(nameof(StatusGlyph), nameof(StatusTip), nameof(InfoRows), nameof(IsWorking), nameof(NeedsInput), nameof(IsBusyStatus), nameof(IsAlertStatus), nameof(ShowsWorkBar), nameof(ShowsWaitBlink), nameof(ShowsDoneBar), nameof(ShowsStatusGlyph), nameof(ShowsErrorBar), nameof(ShowsStartingShimmer), nameof(IsErrorStatus), nameof(IsUnread), nameof(RowDetail), nameof(ShowTaskBadge), nameof(CanSyncNow), nameof(SyncNowTip))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(SendCommand), nameof(RestartCommand), nameof(CompactCommand), nameof(SyncNowCommand))]
    public partial TabStatus Status { get; set; }

    public bool IsWorking => Status is TabStatus.Working or TabStatus.NeedsInput;

    /// <summary>Claude Code is in a turn: working, or waiting on the user within it.</summary>
    public bool IsInTurn => _session?.State == SessionState.Working;

    /// <summary>The next start carries on the turn Deventry's restart cut off (DESIGN.md §9, "Working on Deventry").</summary>
    private bool _carryOnInterruptedTurn;

    /// <summary>
    /// Starts the next session with <c>CLAUDE_CODE_RESUME_INTERRUPTED_TURN</c>, so Claude Code carries on the turn the
    /// restart cut off, if the transcript ends in it and is no older than a restart's snapshot can be.
    /// </summary>
    internal void CarryOnInterruptedTurn() => _carryOnInterruptedTurn = true;

    public bool NeedsInput => Status == TabStatus.NeedsInput;

    public bool IsBusyStatus => Status is TabStatus.Working or TabStatus.Starting;

    public bool IsAlertStatus => Status == TabStatus.NeedsInput;

    public bool IsErrorStatus => Status == TabStatus.Error;

    public bool IsUnread => Status == TabStatus.Unread;

    public string StatusGlyph => Status switch
    {
        TabStatus.NotStarted or TabStatus.Exited => "○",
        TabStatus.Starting or TabStatus.Working => "●",
        TabStatus.NeedsInput => "!",
        TabStatus.Unread => "•",
        TabStatus.Error => "✕",
        _ => "",
    };

    public string StatusTip => Status switch
    {
        TabStatus.NotStarted => "Not started yet",
        TabStatus.Starting => "Starting…",
        TabStatus.Working => IsPossiblyStuck ? "Possibly stuck: no reply to two check-ins" : "Working",
        TabStatus.NeedsInput => "Needs your input",
        TabStatus.Unread => "Finished while in the background",
        TabStatus.Error => IsFolderMissing ? "Its folder no longer exists"
            : IsWaitingForSignIn ? "Waiting for you to sign in"
            : ErrorMessage ?? "Claude Code stopped with an error",
        TabStatus.Exited => "Not running",
        _ => "Idle",
    };

    /// <summary>
    /// The tab info card (DESIGN.md §4): the one place features add per-tab details, instead of the tab name.
    /// </summary>
    public IReadOnlyList<InfoRow> InfoRows
    {
        get
        {
            var rows = new List<InfoRow> { new("Folder", Folder) };
            if (GitInfo.TryGetBranch(Folder) is { } branch)
            {
                rows.Add(new InfoRow("Branch", branch));
            }
            if (TicketRow is { } ticket)
            {
                rows.Add(ticket);
            }
            AddWorktreeRows(rows);
            AddAccountInfoRows(rows);
            rows.Add(new InfoRow("Model", $"{ModelName ?? "Default"} · {EffortName}"));
            if (ShownPermissionMode is not null)
            {
                rows.Add(new InfoRow("Mode", PermissionModeName));
            }
            if (State.SessionStartedAt is { } started)
            {
                rows.Add(new InfoRow("Started", started.ToLocalTime().ToString("g")));
            }
            // What claude --resume takes, and what other sessions message it by (DESIGN.md §13, "Session naming").
            if (State.SessionId is { } sessionId)
            {
                rows.Add(new InfoRow("Session", sessionId, CanCopy: true));
            }
            if (ReachedAs is { } reachedAs)
            {
                rows.Add(new InfoRow("Reached as", reachedAs, CanCopy: true));
            }
            // What a sync client keeps of it, as of the last copy (DESIGN.md §9, "Writing").
            if (SyncSize is { } syncSize)
            {
                rows.Add(new InfoRow("Sync size", $"{syncSize} in the session library"));
            }
            rows.Add(new InfoRow("Tokens", Tokens.InfoText, OpensBreakdown: true));
            if (RunningVersion is { } running)
            {
                // DESIGN.md §12: open tabs keep the version they started with.
                rows.Add(_services.InstalledClaudeVersion is { } installed && installed > running
                    ? new InfoRow("Claude Code", $"Running {running}; {installed} is installed. New tabs use {installed}.")
                    : new InfoRow("Claude Code", running.ToString()));
            }
            if (Context.Detail is { } context)
            {
                rows.Add(new InfoRow("Context", $"{Context.Text} ({context})"));
            }
            if (Agents.Summary is { } agents)
            {
                rows.Add(new InfoRow("Agents", agents));
            }
            if (Tasks.Summary is { } tasks)
            {
                rows.Add(new InfoRow("Running tasks", tasks));
            }
            if (TodoList.InfoText is { } todo)
            {
                rows.Add(new InfoRow("Tasks", todo));
            }
            ProjectTools.AddInfoRows(rows);
            Perforce.AddInfoRows(rows);
            RemoteControl.AddInfoRows(rows);
            AddLimitWaitRows(rows);
            rows.Add(new InfoRow("Status", StatusTip));
            return rows;
        }
    }

    /// <summary>The Claude Code version this tab's process runs, while it runs (DESIGN.md §12).</summary>
    public Version? RunningVersion { get; private set; }

    private void SetRunningVersion(Version? version)
    {
        if (version != RunningVersion)
        {
            RunningVersion = version;
            OnPropertyChanged(nameof(InfoRows));
            _shell.OnRunningVersionsChanged();
        }
    }

    /// <summary>The installed Claude Code version changed: the info card may need its "is installed" note.</summary>
    public void OnClaudeVersionsChanged() => OnPropertyChanged(nameof(InfoRows));

    /// <summary>
    /// The tab the keyboard, the header and Joulene on the composer follow: the focused pane's, with tabs side by side
    /// (DESIGN.md §18, "Split panes"). On its own, it's also the one on screen.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>
    /// Later for a tab focused more recently: its project's Files tab opens files in Perforce in the changelist of the
    /// one focused last (DESIGN.md §18, "Which changelist").
    /// </summary>
    internal long FocusOrder { get; private set; }

    private static long _focusCount;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
        {
            FocusOrder = Interlocked.Increment(ref _focusCount);
        }
        if (!IsInSplit)
        {
            IsShown = value;
        }
        SubagentRowsShowingChanged();
        if (value)
        {
            TellMascot();
        }
    }

    /// <summary>
    /// On screen, in a pane (DESIGN.md §18, "Split panes"): its earlier conversation is read, its working line runs and
    /// what it shows stays fresh, and it isn't unread. The selected tab, or each of the tabs side by side.
    /// </summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    partial void OnIsShownChanged(bool value)
    {
        Working.SetShown(value);
        // Only a tab on screen counts its prompt cache down; it catches up here (DESIGN.md §6, "Prompt cache").
        RefreshPromptCache();
        ChangedFiles.OnShownChanged(value);
        if (value)
        {
            if (Status == TabStatus.Unread)
            {
                Status = TabStatus.Idle;
            }
            if (State.Unseen)
            {
                State.Unseen = false;
                _services.SaveState();
                OnPropertyChanged(nameof(ShowsDoneBar));
            }
            RefreshMessageTimes();
            // Its conversation, but not its claude: that starts with the first message (DESIGN.md §9, "Starting fast").
            // A tab connected to the Claude app starts, so the app can reach it again (DESIGN.md §18, "Remote Control").
            if (State.RemoteControl)
            {
                _ = EnsureStartedAsync();
            }
            else
            {
                ReadEarlierConversation();
            }
            // Its deventry.json may have changed while another tab was showing (DESIGN.md §18).
            _ = ProjectTools.RefreshFileAsync();
            RefreshBranch();
        }
    }

    /// <summary>
    /// Its row is being dragged in the sidebar (DESIGN.md §4, "Sidebar"): marked as a selected row is, until it's dropped
    /// and selected, or opened in a pane.
    /// </summary>
    [ObservableProperty]
    public partial bool IsDragged { get; set; }

    /// <summary>It shares the window with other tabs, side by side: its pane has a header line (DESIGN.md §18, "Split panes").</summary>
    [ObservableProperty]
    public partial bool IsInSplit { get; set; }

    /// <summary>Its place among the panes, from the left; -1 when it isn't in one.</summary>
    [ObservableProperty]
    public partial int PaneIndex { get; set; } = -1;

    /// <summary>Its group's color, for its pane's header with tabs side by side (DESIGN.md §18, "Split panes"); the shell keeps it.</summary>
    [ObservableProperty]
    public partial Avalonia.Media.Color? PaneColor { get; set; }

    /// <summary>A click or the focus in its pane: the keyboard and the header follow this tab now.</summary>
    public void FocusPane()
    {
        if (IsShown && !IsSelected)
        {
            _shell.SelectedTab = this;
        }
    }

    /// <summary><b>Close pane</b> on its pane's header: the tab stays open, out of sight.</summary>
    [RelayCommand]
    private void ClosePane() => _shell.ClosePaneCommand.Execute(this);

    /// <summary>Two check-ins in a row got no reply (DESIGN.md §5, "Check-ins on long turns"); shown on the tab's row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowDetail), nameof(StatusTip), nameof(InfoRows))]
    public partial bool IsPossiblyStuck { get; set; }

    // ---- Model, effort and mode (DESIGN.md §5, "Model & effort") ------------------------------------------

    /// <summary>Before the tab starts, the models its agent last offered on this machine.</summary>
    public IReadOnlyList<ModelInfo> Models => Account is { Local: { } local } && _session?.Initialization?.Models is { } offered
        // Every alias leads to the account's model on a local server: it's offered once (DESIGN.md §18).
        ? [.. offered.Where(m => m.Value == local.Model).DefaultIfEmpty(offered.FirstOrDefault(m => m.ResolvedModel == local.Model && m.Value != "default")).OfType<ModelInfo>().Take(1)]
        : _session?.Initialization?.Models.Where(m => m.Value != "default").ToArray() is { } models
        // A Copilot session only says the effort levels of the model it's on: the others' are its catalog's.
        ? IsCopilot ? _services.WithKnownEfforts(Agent, models) : models
        : _services.KnownModels(Agent);

    /// <summary>
    /// The composer's model menu: <see cref="Models"/>, with the one Copilot starts a new session on named
    /// <c>Default - …</c>, as Claude Code's own default entry is its first.
    /// </summary>
    public IReadOnlyList<ModelMenuItem> ModelMenu
    {
        get
        {
            var models = Models;
            var defaultModel = IsCopilot
                ? models.FirstOrDefault(m => m.IsDefault)?.Value ?? _services.KnownDefaultModel(Agent)
                : null;
            return [.. models.Select(m => new ModelMenuItem(m, m.Value == defaultModel ? $"Default - {m.DisplayName}" : m.DisplayName))];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelBadge), nameof(InfoRows), nameof(EffortLevels), nameof(EffortDefaultLabel), nameof(EffortDefaultTip), nameof(IsRouting), nameof(EffortName), nameof(PermissionModeChoices), nameof(IsAutoModeAvailable), nameof(RowDetail))]
    public partial string? ModelName { get; set; }

    /// <summary>The model id Claude Code reports (for example <c>claude-opus-5-5[1m]</c>).</summary>
    private string? _modelId;

    /// <summary>
    /// The effort level in use. Null means the model's default; Claude Code doesn't report it. Copilot reports the level
    /// its session is at, its default included, and none on Auto.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffortName), nameof(ModelBadge), nameof(InfoRows), nameof(RowDetail))]
    public partial string? Effort { get; set; }

    /// <summary>The composer's effort menu button: the level, or the tier Copilot's Auto routes by.</summary>
    public string EffortName => IsRouting ? $"Routing: {RoutingName}"
        : (Effort is null ? "Default effort" : Formats.Capitalize(Effort)) + (IsUltracode ? " · Ultracode" : "");

    public string ModelBadge => IsOnLocalModel ? ShortModel(ModelName)
        : $"{BadgeModel} · {(IsRouting ? RoutingName : Effort is null ? "Default" : Formats.Capitalize(Effort))}";

    // Copilot's models are named by maker and family ("Claude Sonnet 5.5", "GPT-6.2 Sol"): the first word alone says neither.
    private string BadgeModel => IsCopilot ? ModelName ?? "Default" : ShortModel(ModelName);

    /// <summary>
    /// Until its agent starts, the row and the info card show the model and effort it will start with, named from what
    /// the agent last offered on this machine. Codex says its own default model and the effort it starts each at.
    /// </summary>
    private void ShowStartingModel()
    {
        var known = _services.KnownModels(Agent);
        var model = State.Overrides.Model ?? DefaultModelSetting;
        if (IsCodex || IsCopilot)
        {
            var defaultLabel = IsCodex ? "Codex's default" : "Copilot CLI's default";
            var info = model is null
                ? known.FirstOrDefault(m => m.IsDefault)
                : known.FirstOrDefault(m => m.Value == model || m.ResolvedModel == model);
            ModelName = info?.DisplayName ?? model ?? defaultLabel;
            Effort = State.Overrides.Effort ?? info?.DefaultEffort;
            return;
        }
        Effort = State.Overrides.Effort ?? DefaultEffortSetting;
        ModelName = model is null ? "Default" : known.FirstOrDefault(m => m.Value == model)?.DisplayName ?? model;
    }

    /// <summary>The model Settings starts a new tab of the tab's agent with; null for the agent's own default.</summary>
    public string? DefaultModelSetting => IsCodex ? _services.Settings.Codex.DefaultModel
        : IsCopilot ? _services.Settings.Copilot.DefaultModel
        : _services.Settings.NewTabs.DefaultModel;

    /// <summary>The effort Settings starts a new tab of the tab's agent at; null for the model's. Codex has no setting for it.</summary>
    public string? DefaultEffortSetting => IsCodex || IsCopilot ? null : _services.Settings.NewTabs.DefaultEffort;

    /// <summary>
    /// The second line of the tab's row in the sidebar (DESIGN.md §4): the model and effort, or what needs attention
    /// when the tab is waiting on the user or has failed, or when it continues after a usage limit resets, or the task
    /// it's working on (DESIGN.md §5, "Tasks").
    /// </summary>
    public string RowDetail => Status is TabStatus.NeedsInput or TabStatus.Error ? StatusTip
        : Status == TabStatus.Working && IsPossiblyStuck ? "Possibly stuck"
        : WorkingTaskText ?? LimitWaitRowDetail ?? ThreadRowDetail ?? ModelBadge;

    /// <summary>What went wrong when the tab is in the Error status, shown on its row and info card (DESIGN.md §4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusTip), nameof(RowDetail), nameof(InfoRows))]
    public partial string? ErrorMessage { get; private set; }

    /// <summary>
    /// The session ended mid-turn, with no result to say what the turn spent (DESIGN.md §4, "Accounts"): its calls, priced
    /// as the turn running was, are recorded as its, and counted in the tab's tokens.
    /// </summary>
    private void RecordCutShortTurn()
    {
        if (Tokens.CutShort() is not { } turn || turn.Usage.IsEmpty)
        {
            return;
        }
        State.Tokens.Add(turn.Usage);
        _services.Usage?.OnTurnCutShort(Id, DisplayName, turn.Usage, turn.Log, State.SessionId, Folder, Account?.Id, Account?.Name, State.Tokens.Turns, Agent.Kind);
    }

    /// <summary>The last line the agent wrote to standard error, or the exit code when it wrote nothing.</summary>
    /// <param name="agent">The agent's name, as "Claude Code".</param>
    internal static string ExitErrorMessage(TransportExit exit, string agent)
    {
        var lastLine = exit.StandardErrorTail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return lastLine ?? $"{agent} stopped unexpectedly (exit code {exit.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"})";
    }

    public IReadOnlyList<EffortChoice> EffortLevels => IsOnLocalModel ? [] : [.. (CurrentModelInfo?.SupportedEffortLevels ?? []).Select(level => new EffortChoice(level, EffortDescription(level)))];

    /// <summary>The effort menu's first item, which goes back to the model's own level: named when the agent says it.</summary>
    public string EffortDefaultLabel => CurrentModelInfo?.DefaultEffort is { } level ? $"Default - {Formats.Capitalize(level)}" : "Default";

    public string EffortDefaultTip => CurrentModelInfo?.DefaultEffort is { } level && EffortDescription(level) is { } description
        ? $"The model's own level. {description}"
        : "The model's own level.";

    // What a level does, in the menu's tip: Copilot says it for its levels, and these are the others'.
    private static readonly IReadOnlyDictionary<string, string> EffortDescriptions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["minimal"] = "The least reasoning; the fastest replies.",
        ["low"] = "Little reasoning before replying; fast.",
        ["medium"] = "A balance of reasoning and speed.",
        ["high"] = "More thorough reasoning; slower replies.",
        ["xhigh"] = "Extensive reasoning, for the hardest problems.",
        ["max"] = "The most reasoning; the slowest and most thorough.",
    };

    private string? EffortDescription(string level) =>
        (_session as Core.Copilot.CopilotSession)?.EffortDescriptions.GetValueOrDefault(level) ?? EffortDescriptions.GetValueOrDefault(level);

    private ModelInfo? CurrentModelInfo => FindModel(_modelId) ?? _session?.Initialization?.Models.FirstOrDefault(m => m.Value == "default");

    /// <summary>The session's permission mode, as Claude Code reports it (it changes it too, for example after a plan).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoRows), nameof(PermissionModeName), nameof(IsBypassMode))]
    public partial string? PermissionMode { get; set; }

    /// <summary>
    /// The mode the tab starts in (DESIGN.md §7, "Starting mode"): chosen in Tab settings or Settings → Claude Code, else what
    /// Claude Code's settings files give. Shown until its claude reports one, as its model and effort are.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoRows), nameof(PermissionModeName), nameof(IsBypassMode))]
    public partial string? ExpectedPermissionMode { get; private set; }

    /// <summary>
    /// The mode the picker, the info card and Bypass's warning go by: the one the tab starts in until its claude runs, and
    /// while an unloaded tab waits for its next message; then the one Claude Code reports.
    /// </summary>
    private string? ShownPermissionMode => Status is TabStatus.NotStarted or TabStatus.Starting || PermissionMode is null
        ? ExpectedPermissionMode
        : PermissionMode;

    public string PermissionModeName => PermissionModeInfo.Label(ShownPermissionMode);

    /// <summary>Bypass mode gives the tab a warning style (DESIGN.md §7), before it starts in it too.</summary>
    public bool IsBypassMode => ShownPermissionMode == PermissionModeInfo.Bypass || IsCodex && ShownPermissionMode == Core.Codex.CodexModes.FullAccess;

    /// <summary>The modes to pick from: Auto only while the model supports it and no settings file turns it off.</summary>
    public IReadOnlyList<PermissionModeChoice> PermissionModeChoices =>
        IsCodex ? PermissionModeInfo.CodexChoices
        : IsCopilot ? PermissionModeInfo.CopilotChoices.Where(choice => _session is not Core.Copilot.CopilotSession copilot || copilot.AvailableModes.Contains(choice.Value, StringComparer.Ordinal)).ToArray()
        : IsAutoModeAvailable ? PermissionModeInfo.Choices : PermissionModeInfo.Choices.Where(c => !c.IsAuto).ToArray();

    /// <summary>What Claude Code's settings files say about the mode this tab starts in, read as it starts (DESIGN.md §7).</summary>
    private StartingPermissionMode? _startingMode;

    /// <summary>
    /// Auto mode can be used: the model supports it and no settings file turns it off. The mode picker and a plan's
    /// <b>Approve, auto mode</b> offer it only then (DESIGN.md §7).
    /// </summary>
    public bool IsAutoModeAvailable => IsCopilot
        ? _session is Core.Copilot.CopilotSession copilot && copilot.AvailableModes.Contains(Core.Copilot.CopilotModes.Agent, StringComparer.Ordinal)
        : _startingMode?.AutoModeDisabled != true && CurrentModelInfo?.SupportsAutoMode != false;

    /// <summary>
    /// The mode this tab starts in when neither its settings nor Deventry's choose one, once Claude Code's settings files
    /// have been read: as the tab is made, and again as it starts.
    /// </summary>
    internal string? ClaudeCodeStartingMode => _startingMode is { } starting
        ? starting.Expected == PermissionModeInfo.Auto && !IsAutoModeAvailable ? PermissionModeInfo.Manual : starting.Expected
        : null;

    /// <summary>Until its claude reports a mode, the tab shows the one it starts in.</summary>
    private void ShowStartingMode() =>
        ExpectedPermissionMode = IsCodex ? Core.Codex.CodexModes.Normalize(State.Overrides.PermissionMode ?? _services.Settings.Codex.DefaultMode)
            : IsCopilot ? Core.Copilot.CopilotModes.Normalize(State.Overrides.PermissionMode ?? _services.Settings.Copilot.DefaultMode)
            : State.Overrides.PermissionMode ?? _services.Settings.NewTabs.DefaultPermissionMode ?? ClaudeCodeStartingMode;

    /// <summary>
    /// Reads what Claude Code's settings files say about the starting mode, off the UI thread, for the mode the tab shows
    /// before it starts. A start reads them again, and that reading wins.
    /// </summary>
    private async Task ReadStartingModeAsync()
    {
        var settingsFolder = State.WithoutProjectSettings ? null : Folder;
        StartingPermissionMode starting;
        try
        {
            starting = await Task.Run(() => _services.ReadStartingPermissionMode(settingsFolder)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        _services.Dispatcher.Post(() =>
        {
            _startingMode ??= starting;
            ShowStartingMode();
        });
    }

    /// <summary>Bypass asks first (DESIGN.md §7).</summary>
    public InlineConfirmation BypassConfirmation => field ??= new(() => SetModeAsync(PermissionModeInfo.Bypass));

    /// <summary>
    /// Switches this session's permission mode (DESIGN.md §7). Session-only: the mode a tab starts in is set in Tab
    /// settings, and Claude Code changes the mode itself too, for example after a plan is approved.
    /// </summary>
    [RelayCommand]
    private async Task ChooseModeAsync(PermissionModeChoice? choice)
    {
        if (choice is null || choice.Value == ShownPermissionMode)
        {
            return;
        }
        if (choice.IsBypass)
        {
            BypassConfirmation.Ask();
            return;
        }
        await SetModeAsync(choice.Value);
    }

    private async Task SetModeAsync(string mode)
    {
        await EnsureStartedAsync();
        if (_session is null)
        {
            return;
        }
        try
        {
            PermissionMode = await _session.SetPermissionModeAsync(mode);
        }
        catch (Exception ex)
        {
            var hint = mode == PermissionModeInfo.Bypass
                ? " Claude Code only allows this in a session that started in Bypass permissions mode; set that in Tab settings, then restart the tab."
                : "";
            _conversation.AddNote($"Couldn't switch to {PermissionModeInfo.Label(mode)} mode: {ex.Message}.{hint}", NoteKind.Error);
        }
    }

    /// <summary>
    /// Switches to the mode the tab starts in when nothing chose one. The user didn't ask for it, so if Claude Code
    /// refuses, the tab stays in the mode it reports, as a new session with the flag would.
    /// </summary>
    private async Task SwitchModeQuietlyAsync(IAgentSession session, string mode)
    {
        try
        {
            PermissionMode = await session.SetPermissionModeAsync(mode);
        }
        catch (Exception)
        {
            // Such as "auto mode unavailable for this model".
        }
    }

    // ---- Prompts from the keyboard (DESIGN.md §7: Ctrl/Cmd+Enter allows, Ctrl/Cmd+Backspace denies) ----------

    /// <summary>The oldest prompt still waiting for an answer.</summary>
    public PromptItem? WaitingPrompt => Items.OfType<PromptItem>().FirstOrDefault(p => p.IsPending);

    /// <summary>The oldest MCP server's request for input still waiting, when no prompt is (DESIGN.md §7).</summary>
    private McpInputItem? WaitingInput => Items.OfType<McpInputItem>().FirstOrDefault(i => i.IsPending);

    /// <summary>A prompt or an MCP server's request waits: the keyboard's allow and deny shortcuts answer it.</summary>
    public bool HasKeyboardAnswer => WaitingPrompt is not null || WaitingInput is not null;

    public bool AcceptWaitingPrompt()
    {
        if (WaitingPrompt is { } prompt)
        {
            return prompt.TryAcceptFromKeyboard();
        }
        // A form sends what's filled in; a link has to be opened first, so there's nothing to accept yet.
        if (WaitingInput is { IsForm: true } input)
        {
            input.SendCommand.Execute(null);
            return true;
        }
        return false;
    }

    public bool DeclineWaitingPrompt()
    {
        if (WaitingPrompt is { } prompt)
        {
            return prompt.TryDeclineFromKeyboard();
        }
        if (WaitingInput is { } input)
        {
            input.DeclineCommand.Execute(null);
            return true;
        }
        return false;
    }

    /// <summary>A model change asks first (DESIGN.md §5: switching drops the prompt cache).</summary>
    public InlineConfirmation<ModelInfo> ModelSwitch => field ??= new(SwitchModelAsync);

    /// <summary>What the model switch's confirmation says.</summary>
    [ObservableProperty]
    public partial string ModelSwitchMessage { get; private set; } = "";

    [RelayCommand]
    private void ChooseModel(ModelInfo? model)
    {
        // Before the tab starts, the model it starts in is the current one.
        if (model is null || model == CurrentModelInfo || _session is null && model.Value == (State.Overrides.Model ?? DefaultModelSetting))
        {
            return;
        }
        if (_session is null && !IsPromptCacheWarm)
        {
            // No cached context to lose: the tab hasn't started, and its conversation isn't in the cache.
            _ = SwitchModelAsync(model);
            return;
        }
        var message = $"Switching to {model.DisplayName} resets this tab's cached context. The new model has to re-read the whole conversation, so your next message will use more of your limits.";
        // Copilot keeps the level the tab chose when the new model has it; a model without levels has nothing to say.
        var chosenEffort = IsCopilot ? State.Overrides.Effort : Effort;
        if (chosenEffort is { } effort && (!IsCopilot || model.SupportedEffortLevels.Count > 0) && !model.SupportedEffortLevels.Contains(effort))
        {
            message += $" {model.DisplayName} doesn't support {effort} effort, so effort goes back to the model's default.";
        }
        ModelSwitchMessage = message;
        ModelSwitch.Ask(model);
    }

    private async Task SwitchModelAsync(ModelInfo model)
    {
        if (_session is null && _starting is null)
        {
            ChooseStartingModel(model);
            return;
        }
        // A start under way: the switch follows it.
        await EnsureStartedAsync();
        if (_session is null)
        {
            return;
        }
        try
        {
            await _session.SetModelAsync(model.Value);
            State.Overrides.Model = model.Value;
            _modelId = model.ResolvedModel ?? model.Value;
            ModelName = model.DisplayName;
            ForgetPromptCache();
            if (_session is Core.Copilot.CopilotSession copilot)
            {
                // Copilot keeps the level when the new model has it, and goes to the model's own otherwise.
                Effort = copilot.Effort;
                if (State.Overrides.Effort is { } chosen && chosen != copilot.Effort)
                {
                    State.Overrides.Effort = null;
                }
                OnCopilotCatalogChanged();
            }
            else if (Effort is { } effort && !model.SupportedEffortLevels.Contains(effort))
            {
                await _session.SetEffortAsync(null);
                Effort = null;
                State.Overrides.Effort = null;
            }
            OnPropertyChanged(nameof(HasOverrides));
            _services.SaveState();
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't switch model: {ex.Message}", NoteKind.Error);
        }
    }

    /// <summary>
    /// A tab that isn't running starts in the model chosen, with its next message, rather than starting for it (DESIGN.md
    /// §5, "Model &amp; effort").
    /// </summary>
    private void ChooseStartingModel(ModelInfo model)
    {
        State.Overrides.Model = model.Value;
        if (State.Overrides.Effort is { } effort && !model.SupportedEffortLevels.Contains(effort))
        {
            State.Overrides.Effort = null;
        }
        ShowStartingModel();
        ForgetPromptCache();
        OnPropertyChanged(nameof(HasOverrides));
        _services.SaveState();
    }

    [RelayCommand]
    private async Task ChooseEffortAsync(string? level)
    {
        if (_session is null || level == Effort)
        {
            return;
        }
        try
        {
            await _session.SetEffortAsync(level);
            // Copilot says the level it went to: the model's own, for Default.
            Effort = _session is Core.Copilot.CopilotSession copilot ? copilot.Effort : level;
            State.Overrides.Effort = level;
            OnPropertyChanged(nameof(HasOverrides));
            _services.SaveState();
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't change effort: {ex.Message}", NoteKind.Error);
        }
    }

    // ---- Context and tokens (DESIGN.md §4, §6): in ContextViewModel ------------------------------------------------

    /// <summary>The context indicator and ring, what fills the context window, and the token counts.</summary>
    public ContextViewModel Context { get; }

    /// <summary>The composer bar's context tip: the detail the info card writes in parentheses, as a sentence.</summary>
    public string? ContextTip => Context.Detail is { } detail ? Formats.Capitalize(detail) : null;

    private void OnContextChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ContextViewModel.Detail))
        {
            OnPropertyChanged(nameof(ContextTip));
        }
    }

    /// <summary>Summarizes the conversation to free context, like <c>/compact</c> in the terminal (DESIGN.md §6).</summary>
    [RelayCommand(CanExecute = nameof(CanCompact))]
    private async Task CompactAsync()
    {
        _conversation.AddNote("Compacting the conversation…");
        var stamp = NewStamp(fromUser: true);
        _conversation.SentWithoutCard(stamp.Uuid);
        await SendRawAsync("/compact", stamp: stamp);
    }

    private bool CanCompact() => Status is TabStatus.Idle or TabStatus.Unread;

    // ---- Composer and quick suffixes (DESIGN.md §5) -------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string ComposerText { get; set; } = "";

    public ObservableCollection<SuffixChip> Chips { get; } = [];

    public IReadOnlyList<QuickSuffix> AvailableSuffixes => _services.Settings.QuickSuffixes;

    /// <summary>
    /// The suffix menu: numbered 1–9 for picking from the keyboard, with each suffix's own shortcut and a check mark on
    /// those already on the message (DESIGN.md §5).
    /// </summary>
    public IReadOnlyList<SuffixMenuItem> SuffixMenu => AvailableSuffixes
        .Select((suffix, index) => new SuffixMenuItem(suffix, index < 9 ? index + 1 : null,
            KeyChord.TryParse(suffix.Shortcut, out var chord) ? chord.Display(Shortcuts.IsMac) : null,
            Chips.Any(c => c.Suffix.Id == suffix.Id)))
        .ToArray();

    /// <summary>Picks the <paramref name="number"/>th suffix (1–9) in the menu, as a click on it does.</summary>
    public bool PickSuffix(int number)
    {
        if (number < 1 || number > Math.Min(9, AvailableSuffixes.Count))
        {
            return false;
        }
        ToggleSuffix(AvailableSuffixes[number - 1]);
        return true;
    }

    /// <summary>A suffix picked in the menu: added as a chip, or taken off when it's already on, kept or not.</summary>
    [RelayCommand]
    private void ToggleSuffix(QuickSuffix? suffix)
    {
        if (suffix is not null && Chips.FirstOrDefault(c => c.Suffix.Id == suffix.Id) is { } chip)
        {
            RemoveChip(chip);
        }
        else
        {
            AddSuffix(suffix);
        }
    }

    /// <summary><b>Edit suffixes…</b> in the suffix menu opens Settings → Keyboard, at the quick suffixes.</summary>
    [RelayCommand]
    private Task EditSuffixesAsync() => _shell.OpenSettingsAtAsync(SettingsCategory.Keyboard, "quickSuffixes");

    /// <summary>
    /// A feature's own "…settings" entry in the tab (DESIGN.md §14): Settings at the page and setting it names, as
    /// "Files and diffs#diffTool".
    /// </summary>
    [RelayCommand]
    private Task OpenSettingAsync(string? where) => _shell.OpenSettingCommand.ExecuteAsync(where);

    /// <summary>Settings → Keyboard, for the tab's own shortcuts (Stop, the suffix menu, answering prompts).</summary>
    public KeyboardSettings Keyboard => _services.Settings.Keyboard;

    public ShortcutTips Tips => _services.Tips;

    [RelayCommand]
    private void AddSuffix(QuickSuffix? suffix)
    {
        if (suffix is not null && Chips.All(c => c.Suffix.Id != suffix.Id))
        {
            Chips.Add(new SuffixChip(suffix, isKept: false));
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void RemoveChip(SuffixChip? chip)
    {
        if (chip is not null && Chips.Remove(chip))
        {
            if (chip.IsKept)
            {
                SaveKeptSuffixes();
            }
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void ToggleKeep(SuffixChip? chip)
    {
        if (chip is not null)
        {
            chip.IsKept = !chip.IsKept;
            SaveKeptSuffixes();
        }
    }

    /// <summary>The conversation's scroll bar marks your messages, as Settings → Conversation says (DESIGN.md §18, "Conversation cards").</summary>
    public bool MarksYourMessages => _services.Settings.Appearance.MarkYourMessages;

    /// <summary>The conversation's scroll bar marks Claude's answers, as Settings → Conversation says.</summary>
    public bool MarksClaudesAnswers => _services.Settings.Appearance.MarkClaudesAnswers;

    /// <summary>Settings changed, for example the quick suffix list was edited.</summary>
    /// <summary>Whether the row's lead column has anything in it changed, with Tab activity or the mark.</summary>
    private void RowLeadChanged()
    {
        OnPropertyChanged(nameof(HasRowLead));
        OnPropertyChanged(nameof(RowLeadWidth));
        OnPropertyChanged(nameof(RowLeadSpacing));
        OnPropertyChanged(nameof(NameLineColumn));
        OnPropertyChanged(nameof(NameLineSpan));
    }

    public void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(AvailableSuffixes));
        OnPropertyChanged(nameof(SuffixMenu));
        OnPropertyChanged(nameof(ShowsWorkBar));
        OnPropertyChanged(nameof(ShowsWaitBlink));
        OnPropertyChanged(nameof(ShowsDoneBar));
        OnPropertyChanged(nameof(ShowsStatusGlyph));
        OnPropertyChanged(nameof(ShowsErrorBar));
        OnPropertyChanged(nameof(ShowsStartingShimmer));
        OnPropertyChanged(nameof(UsesBars));
        foreach (var row in SubagentRows)
        {
            row.ActivityChanged();
        }
        RowLeadChanged();
        _conversation.ExpandThinking = State.ExpandThinking ?? _services.Settings.Appearance.ExpandThinking;
        _conversation.CollapseToolCalls = State.CollapseToolCalls ?? _services.Settings.Appearance.CollapseToolCalls;
        _conversation.CollapseModifiedFiles = State.CollapseModifiedFiles ?? _services.Settings.Appearance.CollapseModifiedFiles;
        OnFoldChainsChanged();
        _conversation.ShowAllHookRuns = _services.Settings.ClaudeCode.ShowAllHookRuns;
        _conversation.ShowUnsupportedMessages = _services.Settings.Advanced.LogProtocol;
        Context.OnSettingsChanged();
        ProcessMonitor.UpdateSampler();
        _autoContinue.SettingsChanged();
        OnUsageCreditsChoiceChanged();
        Perforce.OnSettingsChanged();
        ProjectTools.OnSettingsChanged();
        OnPropertyChanged(nameof(MarksYourMessages));
        OnPropertyChanged(nameof(MarksClaudesAnswers));
        // Settings → Claude Code's Permission mode is the one a tab without its own starts in.
        ShowStartingMode();
        OnGamesSettingsChanged();
        OnSubagentDisplayChanged();
        OnBranchChanged();
        RefreshPromptCache();
        OnPropertyChanged(nameof(ShowTaskProgressBadge));
        OnPropertyChanged(nameof(ShowsAgentsBadge));
        OnRowTasksChanged();
        OnPropertyChanged(nameof(RowDetail));
        // Naming sessions after their tabs turned on: a running one takes its name now (DESIGN.md §13).
        SyncClaudeName();
        if (!_services.Settings.ClaudeCode.PromptSuggestions)
        {
            // Turned off: none shows, though a running session makes them until it restarts (DESIGN.md §5).
            PromptSuggestion = null;
        }
        // Send with may have changed what the placeholder says.
        OnPropertyChanged(nameof(ComposerPlaceholder));
        _ = OnCopilotSubagentsChangedAsync();
    }

    /// <summary>
    /// The thinking row's menu (DESIGN.md §5): collapses every thinking row in the tab, and new ones start collapsed,
    /// whatever Settings → Appearance says.
    /// </summary>
    [RelayCommand]
    private void CollapseAllThinking() => SetAllThinking(false);

    /// <summary>The thinking row's menu: expands every thinking row in the tab, and new ones start expanded.</summary>
    [RelayCommand]
    private void ExpandAllThinking() => SetAllThinking(true);

    /// <summary>
    /// A Tool calls card's menu (DESIGN.md §18, "Conversation cards"): collapses every Tool calls card in the tab to its
    /// header line, and new ones start collapsed, whatever Settings → Conversation says.
    /// </summary>
    [RelayCommand]
    private void CollapseAllToolCalls() => SetAllToolCalls(true);

    /// <summary>A Tool calls card's menu: expands every Tool calls card in the tab, and new ones start expanded.</summary>
    [RelayCommand]
    private void ExpandAllToolCalls() => SetAllToolCalls(false);

    private void SetAllToolCalls(bool collapsed)
    {
        _conversation.CollapseAllToolCalls(collapsed);
        State.CollapseToolCalls = collapsed;
        _services.SaveState();
    }

    /// <summary>
    /// A Modified files card's menu (DESIGN.md §18, "Conversation cards"): collapses every Modified files card in the tab to
    /// its header line, and new ones start collapsed, whatever Settings → Conversation says.
    /// </summary>
    [RelayCommand]
    private void CollapseAllModifiedFiles() => SetAllModifiedFiles(true);

    /// <summary>A Modified files card's menu: expands every Modified files card in the tab, and new ones start expanded.</summary>
    [RelayCommand]
    private void ExpandAllModifiedFiles() => SetAllModifiedFiles(false);

    private void SetAllModifiedFiles(bool collapsed)
    {
        _conversation.CollapseAllModifiedFiles(collapsed);
        State.CollapseModifiedFiles = collapsed;
        _services.SaveState();
    }

    /// <summary>
    /// The tab folds each chain of steps (DESIGN.md §18, "Conversation cards"): its own choice, else Settings →
    /// Conversation → Fold each chain of steps.
    /// </summary>
    public bool FoldsChains => State.Overrides.FoldChains ?? _services.Settings.Appearance.FoldChains;

    /// <summary>
    /// The message box's <b>Steps</b> is in its bar only while Settings → Conversation folds chains, so it isn't in the way
    /// of anyone who hasn't turned folding on. A tab that folds its own way has <b>Steps</b> in its menu.
    /// </summary>
    public bool ShowsStepsButton => _services.Settings.Appearance.FoldChains;

    /// <summary>The message box's bar: "Steps: folded" or "Steps: all".</summary>
    public string StepsButtonText => FoldsChains ? "Steps: folded" : "Steps: all";

    /// <summary>The tab menu's <b>Steps</b>: the first choice, which follows Settings, says what Settings says.</summary>
    public string StepsDefaultText => _services.Settings.Appearance.FoldChains ? "Default (folded)" : "Default (all)";

    /// <summary>The tab menu's <b>Steps</b>: which of its three choices is ticked.</summary>
    public bool StepsByDefault => State.Overrides.FoldChains is null;

    public bool StepsFolded => State.Overrides.FoldChains == true;

    public bool StepsAll => State.Overrides.FoldChains == false;

    /// <summary>
    /// The message box's <b>Steps</b>: folds this tab's chains of steps, or shows every step, kept only while it differs
    /// from Settings → Conversation.
    /// </summary>
    [RelayCommand]
    private void ToggleFoldChains() => SetFoldChains(!FoldsChains);

    /// <summary>A chain's line menu: every step in this tab shows again.</summary>
    [RelayCommand]
    private void ShowEveryStep() => SetFoldChains(false);

    /// <summary>The tab menu's <b>Steps</b> → <b>Default</b>: the tab folds as Settings → Conversation says.</summary>
    [RelayCommand]
    private void UseDefaultSteps() => ChooseFoldChains(null);

    /// <summary>The tab menu's <b>Steps</b> → <b>Folded</b>, whatever Settings → Conversation says.</summary>
    [RelayCommand]
    private void FoldSteps() => ChooseFoldChains(true);

    /// <summary>The tab menu's <b>Steps</b> → <b>All</b>, whatever Settings → Conversation says.</summary>
    [RelayCommand]
    private void ShowAllSteps() => ChooseFoldChains(false);

    /// <summary>A switch between the two: the tab's own choice, kept only while it differs from Settings.</summary>
    private void SetFoldChains(bool fold) => ChooseFoldChains(fold == _services.Settings.Appearance.FoldChains ? null : fold);

    private void ChooseFoldChains(bool? fold)
    {
        State.Overrides.FoldChains = fold;
        _services.SaveState();
        OnPropertyChanged(nameof(HasOverrides));
        OnFoldChainsChanged();
    }

    /// <summary>The tab's choice or Settings changed: every run in the conversation folds, or opens again, to match.</summary>
    private void OnFoldChainsChanged()
    {
        if (_conversation.FoldChains != FoldsChains)
        {
            _conversation.ApplyFoldChains(FoldsChains);
        }
        OnPropertyChanged(nameof(FoldsChains));
        OnPropertyChanged(nameof(ShowsStepsButton));
        OnPropertyChanged(nameof(StepsButtonText));
        OnPropertyChanged(nameof(StepsDefaultText));
        OnPropertyChanged(nameof(StepsByDefault));
        OnPropertyChanged(nameof(StepsFolded));
        OnPropertyChanged(nameof(StepsAll));
    }

    private void SetAllThinking(bool expanded)
    {
        _conversation.ExpandAllThinking(expanded);
        State.ExpandThinking = expanded;
        _services.SaveState();
    }

    // ---- Restarting into a new build (DESIGN.md §9, "Working on Deventry") -------------------------------

    /// <summary>
    /// The message typed but not sent, with its one-off quick suffixes, attached images and large pastes, or null when
    /// there's none (DESIGN.md §5, "Drafts and the stash").
    /// </summary>
    public TabDraft? Draft => ComposerText.Length == 0 && Chips.All(c => c.IsKept) && Attachments.Count == 0 && PastedTexts.Count == 0
        ? null
        : new TabDraft(ComposerText, Chips.Where(c => !c.IsKept).Select(c => c.Suffix.Id).ToList(), Attachments.Count > 0 ? DraftImages() : null,
            PastedTexts.Count > 0 ? [.. PastedTexts.Select(p => p.Text)] : null);

    /// <summary>Puts back a draft: from the last time Deventry ran, or the build that restarted into this one.</summary>
    public void RestoreDraft(TabDraft draft)
    {
        ComposerText = draft.Text;
        foreach (var id in draft.SuffixIds)
        {
            AddSuffix(_services.Settings.QuickSuffixes.FirstOrDefault(s => s.Id == id));
        }
        RestoreDraftImages(draft.Images);
        foreach (var paste in draft.PastedTexts ?? [])
        {
            PastedTexts.Add(new PastedTextAttachment(paste));
        }
    }

    /// <summary>Whether this tab's Claude Code is running.</summary>
    public bool IsProcessRunning => _session is not null;

    private void SaveKeptSuffixes()
    {
        State.KeptSuffixes = Chips.Where(c => c.IsKept).Select(c => c.Suffix.Id).ToList();
        _services.SaveState();
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (ComposerText.Trim().Length == 0 && Chips.Count == 0 && Attachments.Count == 0 && PastedTexts.Count == 0
            // Another machine's turns may have reached the library since Claude Code started here (DESIGN.md §9).
            || await CheckLibraryBeforeSendingAsync())
        {
            return;
        }
        // A local account's model that can't see, or its server stopped answering (DESIGN.md §18): the message stays in the composer.
        if (ImagesRefusal(Attachments.Count) is { } refusal)
        {
            _conversation.AddNote(refusal, NoteKind.Warning);
            return;
        }
        if (await CheckLocalServerBeforeSendingAsync())
        {
            return;
        }
        var typed = ComposerText.Trim();
        var suffixes = Chips.Select(c => c.Suffix.Text).ToArray();
        var suffixText = suffixes.Length > 0 ? string.Join("\n", suffixes) : null;

        ComposerText = "";
        foreach (var chip in Chips.Where(c => !c.IsKept).ToArray())
        {
            Chips.Remove(chip);
        }
        var images = TakeAttachments();
        // Large pastes go after what was typed (DESIGN.md §5, "Attachments").
        var pastes = TakePastedTexts();
        await SendTypedAsync(PastedText.Join(typed, pastes), typed, suffixText, images, pastes, via: null);
    }

    /// <summary>
    /// Sends what the user wrote, the composer's or a remote client's (<paramref name="via"/>, DESIGN.md §18, "Remote
    /// clients"): its card, the notes Claude should have after it, and held, queued or sent as the tab stands.
    /// </summary>
    /// <param name="typed">What was typed, before any large pastes went after it.</param>
    /// <param name="label">Over its card, for one the user didn't type here just now, such as a timed message (DESIGN.md §18, "Timed messages").</param>
    private async Task SendTypedAsync(string text, string typed, string? suffixText, IReadOnlyList<MessageImage> images, IReadOnlyList<string> pastes, string? via,
        string? label = null)
    {
        TellMascot(mascot => mascot.MessageSent());
        _autoContinue.UserSent();
        var stamp = NewStamp(fromUser: true);
        // What a thread's Claude should know about its sub-threads goes after the message, not after a command
        // (DESIGN.md §18, "Threads").
        var threadNote = OutgoingMessages.IsSlashCommand(text) ? null : TakeThreadNote();
        // So does what it should know about subagents, after the tab's setting for them changed (DESIGN.md §5, "Subagents").
        var subagentNote = OutgoingMessages.IsSlashCommand(text) ? null : TakeSubagentNote();
        // A mention of another session or agent reaches Claude as its name, and a session's ID as it is, with how to
        // message it (DESIGN.md §5, "Autocomplete"); the card keeps what was typed.
        var mentions = OutgoingMessages.IsSlashCommand(text) ? null : ResolveMentions(text);
        var mentionNote = mentions is null ? null : SessionMentions.Note(mentions.Mentioned, mentions.ById);
        var card = _conversation.AddUserMessage(text, suffixText, images: images, threadNote: threadNote, mentionNote: mentionNote,
            mentioned: mentions?.Mentioned.Select(m => m.Name).ToArray(), subagentNote: subagentNote is { } told ? (told.Note, told.Line) : null, via: via, label: label);
        card.SubagentsToldBefore = subagentNote?.Before;
        foreach (var note in new[] { threadNote, subagentNote?.Note, mentionNote })
        {
            suffixText = note is null ? suffixText : suffixText is null ? note : $"{suffixText}\n\n{note}";
        }
        card.SentId = stamp.Uuid;
        card.TypedText = pastes.Count > 0 ? typed : null;
        card.PastedTexts = pastes;
        _recall.Add(typed);
        _firstPrompt ??= text.Length > 0 ? text : suffixText;
        var sent = mentions?.Text ?? text;
        // Usage credits pay, and the tab doesn't use them: it goes when the limit resets (DESIGN.md §6).
        if (HoldForCredits(card, new PendingMessage(sent, images, suffixText, stamp)))
        {
            return;
        }
        if (HoldsWhileWorking)
        {
            // Held until the turn ends, as Settings → General says (DESIGN.md §5, "Queued messages").
            Hold(card, new PendingMessage(sent, images, suffixText, stamp));
            return;
        }
        // Sent while Claude works, it waits its turn (DESIGN.md §5, "Queued messages").
        card.IsQueued = IsWorking;
        await SendRawAsync(sent, images, suffixText, stamp);
        _ = RequestTitleAsync();
    }

    private bool CanSend() => !IsReadOnly && (Status is not (TabStatus.Starting or TabStatus.Error) || IsWaitingForSignIn)
        && (ComposerText.Trim().Length > 0 || Chips.Count > 0 || Attachments.Count > 0 || PastedTexts.Count > 0);

    /// <summary>A new id for a message, and whether the user typed or chose it (DESIGN.md §13, "Wire format").</summary>
    private static MessageStamp NewStamp(bool fromUser) => new(Guid.NewGuid().ToString(), fromUser);

    /// <param name="suffix">Quick suffixes, which Claude Code gets after the message, or beside a slash command (DESIGN.md §5).</param>
    /// <param name="stamp">The message's id, and whether the user typed it. Without one it's Deventry's own, with no card.</param>
    private async Task SendRawAsync(string message, IReadOnlyList<MessageImage>? images = null, string? suffix = null, MessageStamp? stamp = null)
    {
        if (stamp is null)
        {
            stamp = NewStamp(fromUser: false);
            _conversation.SentWithoutCard(stamp.Uuid);
        }
        var pending = new PendingMessage(message, images ?? [], suffix, stamp);
        // Held while Claude Code needs a sign-in, and sent once it's done (DESIGN.md §11).
        if (HoldForSignIn(pending))
        {
            return;
        }
        try
        {
            await EnsureStartedAsync();
            if (_session is null)
            {
                if (IsAskingTrust || IsAskingOtherAccount || IsReviewingCopilotConfiguration || IsAskingCopilotAccount)
                {
                    // It waits for a folder, configuration or account decision before a session can start.
                    _heldForTrust.Add(pending);
                    return;
                }
                // It couldn't start because Claude Code needs a sign-in: the message waits for it.
                HoldForSignIn(pending);
                return;
            }
            _awaitingReply.Add(pending);
            _sentSinceStart = true;
            await _session.SendUserMessageAsync(message, pending.Images, suffix, stamp);
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't send the message: {ex.Message}", NoteKind.Error);
        }
    }

    [RelayCommand(CanExecute = nameof(IsWorking))]
    private async Task StopAsync()
    {
        if (_session is null)
        {
            return;
        }
        RemoteControl.OnStoppedHere();
        try
        {
            // What was waiting its turn is cancelled with it, and comes back to the composer (DESIGN.md §5): what Claude
            // Code was holding, and what Deventry was.
            var held = TakeAllHeld();
            var receipt = await _session.InterruptAsync(cancelQueued: true);
            TakeBack([.. held, .. receipt.Cancelled]);
            // A thread waiting on this tab hears it was stopped (DESIGN.md §18, "Threads").
            OnThreadWorkEnded(SubThreadOutcome.Stopped);
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't stop Claude: {ex.Message}", NoteKind.Error);
        }
    }

    /// <summary>
    /// <b>Cancel</b> on a message that waits its turn: Claude Code takes it back, and its text and images return to the
    /// composer. One Claude Code has already taken stays as it is.
    /// </summary>
    [RelayCommand]
    private async Task CancelQueuedMessageAsync(UserMessageItem? message)
    {
        if (message is { IsHeld: true } held && TakeBackHeld(held))
        {
            OnThreadWorkEnded(SubThreadOutcome.Stopped);
            return;
        }
        if (message is not { IsQueued: true, SentId: { } id } || _session is null)
        {
            return;
        }
        if (await _session.CancelQueuedMessageAsync(id))
        {
            TakeBack([id]);
        }
        else if (message.IsQueued)
        {
            _conversation.AddNote("Couldn't take that message back: Claude Code has it already, or can't cancel one message on its own.", NoteKind.Warning);
        }
    }

    /// <summary>
    /// Messages Claude Code cancelled before they ran: their cards go, and what the user wrote goes back to the
    /// composer, ahead of anything typed since. Deventry's own (a check-in) just go. Ids Deventry didn't send are
    /// ignored.
    /// </summary>
    private void TakeBack(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }
        var cards = Items.OfType<UserMessageItem>().Where(m => m.SentId is { } id && ids.Contains(id)).ToList();
        var texts = new List<string>();
        foreach (var card in cards)
        {
            _conversation.Remove(card);
            _awaitingReply.RemoveAll(p => p.Stamp?.Uuid == card.SentId);
            if (card.HasThreadNote)
            {
                ThreadNoteTakenBack();
            }
            if (card.SubagentsToldBefore is { } before)
            {
                SubagentNoteTakenBack(before);
            }
            if (card.IsCheckIn || card.IsAutoContinue || card.IsFromThread)
            {
                continue;
            }
            // Its large pastes go back as attachments, not into the box (DESIGN.md §5, "Attachments").
            var typed = card.TypedText is { } typedText ? (card.HasSuffix ? $"{typedText}\n\n{card.SuffixText}" : typedText) : card.CopyText;
            if (typed.Trim() is { Length: > 0 } text)
            {
                texts.Add(text);
            }
            foreach (var paste in card.PastedTexts)
            {
                PastedTexts.Add(new PastedTextAttachment(paste));
            }
            foreach (var image in card.Images)
            {
                AddImage(image.Data, "Attached image");
            }
        }
        if (texts.Count > 0)
        {
            ComposerText = string.Join("\n\n", ComposerText.Trim() is { Length: > 0 } typed ? [.. texts, typed] : texts);
        }
        if (cards.Count > 0)
        {
            _conversation.AddNote(cards.Count == 1 ? "Took back a message that was waiting its turn." : $"Took back {cards.Count} messages that were waiting their turn.");
        }
    }

    /// <summary>
    /// Opens a link clicked in a reply, a plan or a card. LiveMarkdown's renderers pass the click's
    /// <see cref="LinkClickedEventArgs"/>, the cards the address. Only https, http and mailto links open in the browser, as
    /// the project's links do (DESIGN.md §18, "Links"): a reply can't run a program through an app's own link. A link in
    /// Markdown to a file, or inline code that names one, opens the file, but never runs it (DESIGN.md §18, "Files named
    /// in Claude's replies"). A web link to an image shows it in the image window, as Settings → Files and diffs → Open images in
    /// says (DESIGN.md §18, "Opening images"). Clicks don't wait for each other: a file being looked for, an image
    /// loading, or the menu of several, leaves every other link working.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task OpenLinkAsync(object? link)
    {
        if ((link is LinkClickedEventArgs clicked ? clicked.HRef?.OriginalString : link?.ToString()) is not { Length: > 0 } url)
        {
            return Task.CompletedTask;
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && ProjectLinks.AllowedSchemes.Contains(uri.Scheme))
        {
            return _shell.OpenWebLinkAsync(uri, ReplyImages);
        }
        return link is LinkClickedEventArgs markdown && ReplyFileReference.FromLink(url) is { } file
            ? OpenFileReferenceAsync(file, markdown.Source)
            : Task.CompletedTask;
    }

    /// <summary>The images in the tab's replies: which load at once, which the user let load (DESIGN.md §18, "Images in Claude's replies").</summary>
    public ReplyImages ReplyImages { get; }

    /// <summary>
    /// A click on an image under a tool's card, or in a reply: full size in a window of its own (DESIGN.md §18, "Images
    /// from Claude's tools"), whatever Settings → Files and diffs → Open images in says, since many aren't files.
    /// </summary>
    [RelayCommand]
    private void OpenImage(ToolImage? image)
    {
        if (image is not null)
        {
            _shell.ShowImage(image);
        }
    }

    /// <summary>A tool call to show in a window of its own, which follows it (DESIGN.md §18, "Conversation cards").</summary>
    public event Action<ToolUseItem>? ToolWindowRequested;

    /// <summary><b>Open in a window</b>, on an open tile's detail.</summary>
    [RelayCommand]
    private void OpenToolWindow(ToolUseItem? tool)
    {
        if (tool is not null)
        {
            ToolWindowRequested?.Invoke(tool);
        }
    }

    /// <summary>The window's side of a tool call: its running time by the tab's clock, and Open diff as the tile's.</summary>
    public ToolCallWindowViewModel ToolWindowFor(ToolUseItem tool, bool dark) =>
        new(tool, _services.Time, _services.Dispatcher, dark, call => ChangedFiles.OpenToolDiffCommand.Execute(call));

    // ---- Copy and times (DESIGN.md §5, "Copy and times") ---------------------------------------------------

    /// <summary>How long a Copy button says "Copied", here and in Settings.</summary>
    public static readonly TimeSpan CopiedFor = CopiedMarks.For;

    /// <summary>What says "Copied" now.</summary>
    private CopiedMarks? _copied;

    /// <summary><b>Copy message</b> on a user message or a reply: its text, as Markdown for a reply.</summary>
    [RelayCommand]
    private async Task CopyMessageAsync(MessageItem? message)
    {
        if (message is null)
        {
            return;
        }
        await _services.Platform.SetClipboardTextAsync(message.CopyText);
        Copied.Show(message, copied => message.IsCopied = copied);
    }

    /// <summary>
    /// <b>Copy</b> on a code block in a reply: the code as the block shows it, without the Markdown fences.
    /// <paramref name="showCopied"/> switches the block's button to "Copied" and back.
    /// </summary>
    public async Task CopyCodeAsync(string code, object block, Action<bool> showCopied)
    {
        await _services.Platform.SetClipboardTextAsync(code.TrimEnd('\r', '\n'));
        Copied.Show(block, showCopied);
    }

    private CopiedMarks Copied => _copied ??= new CopiedMarks(_services.Time, _services.Dispatcher);

    /// <summary>A message's short time says "today" only on the day it was sent; looking at the tab again catches up.</summary>
    private void RefreshMessageTimes()
    {
        foreach (var item in Items.Descendants())
        {
            switch (item)
            {
                case MessageItem message:
                    message.RefreshTime();
                    break;
                case ToolGroupItem group:
                    group.RefreshTime();
                    break;
                case SubagentItem agent:
                    agent.RefreshTime();
                    break;
                case TurnSummaryItem turn:
                    turn.RefreshTime();
                    break;
            }
        }
    }

    // ---- Check-ins (DESIGN.md §5, "Check-ins on long turns") ----------------------------------------------

    private CheckInSettings CheckInSettings => State.Overrides.CheckIns ?? _services.Settings.CheckIns;

    private void SendCheckInFromTimer(string message) => _services.Dispatcher.Post(() =>
    {
        if (_session is null || !IsWorking)
        {
            return;
        }
        var stamp = NewStamp(fromUser: false);
        var card = _conversation.AddUserMessage(message, isCheckIn: true);
        card.SentId = stamp.Uuid;
        card.IsQueued = true;
        _ = SendRawAsync(message, stamp: stamp);
        NotifyCheckIn();
    });

    /// <summary>The check-in bar's countdown ticks every second.</summary>
    private UiTicker CheckInTicker => field ??= new(_services.Time, _services.Dispatcher, TimeSpan.FromSeconds(1), () => OnPropertyChanged(nameof(CheckInCountdownText)));

    /// <summary>A check-in counting down to being sent, shown in a bar over the composer; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckInCountdown), nameof(CheckInCountdownText))]
    public partial CheckInCountdown? CheckInCountdown { get; private set; }

    public bool HasCheckInCountdown => CheckInCountdown is not null;

    /// <summary>What the bar says, counting down each second.</summary>
    public string? CheckInCountdownText => CheckInCountdown is { } countdown
        ? $"Checking in with Claude in {Math.Max(0, (int)Math.Ceiling((countdown.SendsAt - _services.Time.GetUtcNow()).TotalSeconds))}s."
        : null;

    partial void OnCheckInCountdownChanged(CheckInCountdown? value) => CheckInTicker.Run(value is not null);

    /// <summary><b>Send now</b> on the bar: the check-in goes without waiting out the countdown.</summary>
    [RelayCommand]
    private void SendCheckInNow() => _checkIns.SendNow();

    /// <summary>✕ on the bar: this check-in isn't sent, and the next one waits a whole interval again.</summary>
    [RelayCommand]
    private void SkipCheckIn() => _checkIns.Skip();

    // ---- Lifecycle -----------------------------------------------------------------------------------------

    public bool CanRestart => Status is TabStatus.Exited or TabStatus.Error && !IsFolderMissing && !IsSessionMissing && !IsReadOnly;

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync()
    {
        // By hand it tries again even while waiting for a sign-in, say after signing in from a terminal (DESIGN.md §11).
        _restartAfterSignIn = false;
        return EnsureStartedAsync();
    }

    /// <summary>
    /// Reads a restored tab's earlier conversation without starting its process, so it can be read and scrolled; its
    /// claude starts with the first message (DESIGN.md §9, "Starting fast").
    /// </summary>
    internal void ReadEarlierConversation()
    {
        if (_restoredTranscript || _session is not null || _starting is not null || _closing.IsCancellationRequested)
        {
            return;
        }
        if (IsCodex || IsCopilot)
        {
            // These agents replay their own conversations on resume.
            _ = EnsureStartedAsync();
            return;
        }
        _restoredTranscript = true;
        _transcriptRead = ReadAsync();

        async Task<string?> ReadAsync()
        {
            var resume = await RestoreTranscriptAsync();
            ChangedFiles.ChangesRead();
            if (IsSessionMissing && _session is null && _starting is null)
            {
                // As a start would say it (StartAsync).
                ErrorMessage = "Its earlier conversation is gone";
                Status = TabStatus.Error;
            }
            return resume;
        }
    }

    /// <summary>Starts the process if it isn't running: restored tabs start with their first message.</summary>
    public async Task EnsureStartedAsync()
    {
        if (!AgentsService.IsEnabled(_services.Settings, Agent.Kind))
        {
            return;
        }
        if (_unloading is { } unloading)
        {
            // A message as the tab unloads: its claude stops first, or stays (DESIGN.md §9, "Unloading idle tabs"). One
            // started while the old one stops would have its process tree ended with the old one's.
            await unloading;
        }
        // A read-only tab's session carries on elsewhere, so it never starts here again: shown again, say, after its start
        // found that (DESIGN.md §9, "One machine at a time").
        if (_closing.IsCancellationRequested || _session is not null || IsReadOnly || IsSessionMissing || Status == TabStatus.Error && (!Directory.Exists(Folder) || WaitsForSignIn))
        {
            return;
        }
        // Callers arriving while a start is under way share it.
        var starting = _starting ??= StartAsync();
        try
        {
            await starting;
        }
        finally
        {
            if (ReferenceEquals(_starting, starting))
            {
                _starting = null;
            }
        }
    }

    private async Task StartAsync()
    {
        if (IsCodex)
        {
            await StartCodexAsync();
            return;
        }
        if (IsCopilot)
        {
            await StartCopilotAsync();
            return;
        }
        if (_services.Sessions is not { } sessions)
        {
            return;
        }
        // This start takes the extra folders and the account as they are now.
        _restartForExtraFolders = false;
        _restartForAccount = false;
        if (!Directory.Exists(Folder))
        {
            MarkFolderMissing();
            return;
        }

        ErrorMessage = null;
        Status = TabStatus.Starting;
        var resume = State.SessionId;
        var justRead = false;
        if (_transcriptRead is { } read)
        {
            // Read as the tab was shown, before it started.
            resume = await read;
            _transcriptRead = null;
            justRead = true;
        }
        // Started again (after an exit, say): another machine may have carried the session on since its conversation was
        // read here, and then it's read again, from the library (DESIGN.md §9, "One machine at a time").
        else if (_restoredTranscript && await CompareWithLibraryAsync() is { Standing: LibraryStanding.Ahead or LibraryStanding.Diverged } since)
        {
            if (since.Standing == LibraryStanding.Diverged)
            {
                await KeepApartAsync(since.Machine);
                return;
            }
            _conversation.Clear();
            ChangedFiles.Reset();
            _restoredTranscript = false;
            _transcriptRead = null;
        }
        if (!_restoredTranscript)
        {
            _restoredTranscript = true;
            resume = await RestoreTranscriptAsync();
            ChangedFiles.ChangesRead();
            justRead = true;
        }
        if (justRead)
        {
            if (IsReadOnly)
            {
                // The session went on here and on another machine: this machine's turns are kept apart.
                return;
            }
            if (IsSessionMissing)
            {
                ErrorMessage = "Its earlier conversation is gone";
                Status = TabStatus.Error;
                return;
            }
        }
        // A library session resumes from its local working copy, which Claude Code keeps writing to (DESIGN.md §9).
        if (resume is not null && State.TranscriptPath is { } localCopy && File.Exists(localCopy))
        {
            resume = localCopy;
        }
        // Claude Code runs a folder's own configuration without asking in a session like this one: Deventry asks first.
        if (_closing.IsCancellationRequested || resume is not null && AskOtherAccount(State.SessionId) || await AskTrustAsync())
        {
            return;
        }
        var fork = State.ForkOnNextStart && resume is not null;
        // Only a tab that syncs takes part in leases (DESIGN.md §9, "One machine at a time").
        if (resume is not null && !fork && State.SyncToLibrary && !await ClaimLeaseAsync())
        {
            return;
        }
        var restoredUsage = ReadRestoredUsageAsync(resume);

        var settings = _services.Settings;
        try
        {
            // With no mode chosen, a tab starts in auto mode as a terminal session would, where Claude Code's settings
            // allow; claude -p alone starts in Manual. A resumed session is switched once it has started instead, so it
            // can come back in plan mode (DESIGN.md §7, "Starting mode").
            var chosenMode = State.Overrides.PermissionMode ?? settings.NewTabs.DefaultPermissionMode;
            var folder = Folder;
            var settingsFolder = State.WithoutProjectSettings ? null : folder;
            var starting = _startingMode = await Task.Run(() => _services.ReadStartingPermissionMode(settingsFolder));
            ShowStartingMode();
            var environment = new Dictionary<string, string?>(_services.ClaudeVariables);
            if (_carryOnInterruptedTurn && resume is not null)
            {
                // Only after Deventry's own restart, and only once: Claude Code re-runs the turn without the user.
                environment["CLAUDE_CODE_RESUME_INTERRUPTED_TURN"] = "1";
                environment["CLAUDE_CODE_RESUME_INTERRUPTED_TURN_MAX_AGE_MS"] = ((long)RestartSnapshot.MaxAge.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
            }
            _carryOnInterruptedTurn = false;
            if (settings.ClaudeCode.KeepFileCheckpoints)
            {
                // Copies of files before Claude changes them, so a prompt's changes can be put back (DESIGN.md §5).
                environment["CLAUDE_CODE_ENABLE_SDK_FILE_CHECKPOINTING"] = "true";
            }
            if (settings.ClaudeCode.GiveClaudeTaskList)
            {
                // The task-tracking tools on every model: Claude Code gives them only older ones (DESIGN.md §5, "Tasks").
                environment["CLAUDE_CODE_ENABLE_TODO_TOOLS"] = "1";
            }
            // An account's settings choose its provider, or none, over Claude Code's own settings and the environment, and
            // its key comes from Deventry's key helper, or for some providers' keys in the environment (DESIGN.md §4,
            // "Accounts").
            // An Ollama or llama.cpp account's server answers, started if the account says to, with its model loaded
            // (DESIGN.md §18, "Ollama and llama.cpp accounts").
            await PrepareLocalServerAsync(_closing.Token);
            var accountLaunch = await _services.Accounts.LaunchForAsync(Account);
            foreach (var (name, value) in accountLaunch?.Environment ?? new Dictionary<string, string?>())
            {
                environment[name] = value;
            }
            if (accountLaunch?.KeyVariable is { } keyVariable)
            {
                await NoteKeyTakenOverAsync(keyVariable, settingsFolder);
            }
            var resumeAt = resume is null ? null : State.ResumeAt;
            if (State.NewWorktree is not null)
            {
                await NoteWhetherWorktreeExistsAsync();
            }
            var withPerforce = await Perforce.WithPerforceAsync(await ProjectTools.WithNoteAsync(new ClaudeLaunchOptions
            {
                WorkingDirectory = Folder,
                Resume = resume,
                // What other sessions message it by: Claude Code doesn't keep it when a session resumes (DESIGN.md §13).
                Name = NameForClaudeCode,
                ForkSession = fork,
                ResumeSessionAt = resumeAt,
                ResumeDropsTurn = resumeAt is null ? null : State.ResumeDropsTurn,
                // Each prompt comes back with its id, the point to rewind or branch from; hook runs come as messages.
                ReplayUserMessages = true,
                IncludeHookEvents = true,
                // MCP servers' requests for input are cards in the conversation, including ones as the servers connect.
                ShowsElicitations = true,
                // So the first turn of a resumed or forked session counts only what it spends (DESIGN.md §6).
                RestoredUsage = await restoredUsage,
                // Chosen when asked about the folder's own configuration (DESIGN.md §7, "Folder trust").
                SettingSources = State.WithoutProjectSettings ? "user" : null,
                Settings = accountLaunch?.Settings,
                // Claude's models mean nothing to a local server: no fallback to one.
                FallbackModel = IsOnLocalModel ? null : settings.ClaudeCode.FallbackModel,
                AgentProgressSummaries = settings.ClaudeCode.SubagentProgressSummaries,
                // The next prompt Claude Code predicts, which the empty composer shows (DESIGN.md §5, "Prompt suggestions").
                PromptSuggestions = settings.ClaudeCode.PromptSuggestions,
                // A worktree tab's first start makes its worktree, or opens it again (DESIGN.md §4, "Worktree tabs").
                Worktree = State.NewWorktree,
                AddDirectories = [.. State.ExtraFolders.Where(Directory.Exists)],
                Model = accountLaunch?.Model is { } localModel ? LocalModelToStart(localModel) : State.Overrides.Model ?? settings.NewTabs.DefaultModel,
                Effort = IsOnLocalModel ? null : State.Overrides.Effort ?? settings.NewTabs.DefaultEffort,
                DisallowedTools = accountLaunch?.DisallowedTools ?? [],
                PermissionMode = chosenMode ?? (resume is null ? starting.LaunchMode : null),
                AdditionalArguments = settings.Advanced.ExtraArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                ProtocolLogPath = _services.ProtocolLogPath(FolderName),
                // The presence file, among others: no pushes to the phone while Deventry is in front (DESIGN.md §10).
                EnvironmentOverrides = environment,
            }));
            // Every tab has the threads' hook, so making it a thread later needs no restart (DESIGN.md §18, "Threads"), and
            // the subagents' one, so turning them off applies at once (DESIGN.md §5, "Subagents"), and so does Perforce's
            // check-out before Claude's file tools (DESIGN.md §18, "Opening files in Perforce").
            var withSubagents = WithSubagentNote(withPerforce);
            var options = withSubagents with { Hooks = [.. withSubagents.Hooks, ThreadHook(), SubagentHook(), ChangedFiles.BeforeHook(), Perforce.CheckOutHook()] };
            // Closed while the start was under way: nothing is started for a tab that's gone.
            _closing.Token.ThrowIfCancellationRequested();
            var session = await sessions.StartAsync(options, _closing.Token);
            if (_closing.IsCancellationRequested)
            {
                await session.DisposeAsync();
                return;
            }
            _session = session;
            _appliedState = SessionState.Starting;
            _sentSinceStart = false;
            LibraryCheckTicker.Run(State.SyncToLibrary);
            _claudeName = options.Name;
            _claudeVariables = options.EnvironmentOverrides;
            _services.LiveSessions.Refresh();
            if (!fork)
            {
                State.ResumeAt = null;
                State.ResumeDropsTurn = null;
            }
            // A new claude has none of the old one's tasks.
            Tasks.Clear();
            _ = LoadSpinnerVerbsAsync();
            _ = LoadPromptCacheConfigAsync();
            _ = LoadTaskListAsync();
            // A local account's list is its server's model under Claude's aliases, not Claude's models.
            if (!IsOnLocalModel)
            {
                _services.RememberModels(Agent, session.Initialization?.Models);
            }
            CheckAccountProvider(session.Initialization?.Account.ApiProvider);
            if (Account is null && session.Initialization?.Account is { } signedIn)
            {
                _services.UseClaudeAccount(signedIn);
            }
            State.SessionStartedAt ??= _services.Time.GetUtcNow();
            // The installed version is what just started; system/init confirms it with the first turn.
            SetRunningVersion(_services.InstalledClaudeVersion);
            // The copy gets a new session id with its first turn. Until then it's still the original's, so the fork and
            // its point stay saved: started again before that, it's a copy again, not the original.
            _forkAwaitingId = fork;
            if (fork)
            {
                _conversation.AddNote(_forkNote ?? "Opened as a copy. The original session is left as it was.");
                _forkNote = null;
            }
            ProcessMonitor.AttachTree(session);
            Effort = IsOnLocalModel ? null : State.Overrides.Effort ?? settings.NewTabs.DefaultEffort;
            PermissionMode = session.PermissionMode;
            _modelId = session.Model ?? State.Overrides.Model;
            ModelName = ModelDisplayName(_modelId ?? settings.NewTabs.DefaultModel) ?? CurrentModelInfo?.DisplayName;
            OnPropertyChanged(nameof(Models));
            OnPropertyChanged(nameof(ModelMenu));
            OnPropertyChanged(nameof(EffortLevels));
            OnPropertyChanged(nameof(PermissionModeChoices));
            OnPropertyChanged(nameof(IsAutoModeAvailable));
            if (State.Ultracode)
            {
                await ApplyUltracodeAsync(session, on: true);
            }
            UpdateOutputStyles(session.Initialization);
            if (chosenMode is null && resume is not null && starting.LaunchMode is { } launchMode
                && session.PermissionMode == PermissionModeInfo.Manual && IsAutoModeAvailable)
            {
                await SwitchModeQuietlyAsync(session, launchMode);
            }
            Status = TabStatus.Idle;
            _pump = PumpAsync(session);
            _contextRefresh = Context.RefreshUsageAsync(session);
            // Before any prompt goes out, so the phone sees the whole turn (DESIGN.md §18, "Remote Control").
            RemoteControl.ConnectOnStart(session);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // Closed: the start's claude, if there was one, is stopped already.
        }
        catch (Exception ex) when (Core.Auth.SignInErrors.IsSignInFailure(ex))
        {
            OnStartFailedForSignIn(ex);
        }
        catch (ClaudeSessionExitedException exited) when (exited.StartupFailure is { } failure)
        {
            // Claude Code said why it refused to start (DESIGN.md §4, "Why it couldn't start").
            ErrorMessage = failure.Summary;
            _conversation.AddNote($"Claude Code couldn't start: {failure.Message}", NoteKind.Error);
            NotifyProcessError($"Claude Code couldn't start: {failure.Summary}");
            if (failure.Fix == StartupFailureFix.ChooseFolder)
            {
                MarkFolderMissing();
            }
            else
            {
                Status = TabStatus.Error;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Couldn't start Claude Code: {ex.Message}";
            Status = TabStatus.Error;
            _conversation.AddNote($"Couldn't start Claude Code: {ex.Message}", NoteKind.Error);
            NotifyProcessError($"Couldn't start Claude Code: {ex.Message}");
        }
    }

    /// <summary>
    /// The running totals the session's transcript saved, which Claude Code starts a resumed or forked process from
    /// (DESIGN.md §6, "Usage history"). None for a new session, or when there's no transcript here to read.
    /// </summary>
    /// <param name="resume">What the start resumes: the session's id, or its local working copy.</param>
    private async Task<IReadOnlyList<ModelUsageTotals>> ReadRestoredUsageAsync(string? resume)
    {
        if (resume is null)
        {
            return [];
        }
        var transcript = Path.IsPathRooted(resume) && File.Exists(resume) ? resume : _services.Library.FindTranscript(resume, State.TranscriptPath);
        return transcript is null ? [] : await CostState.ReadAllAsync(transcript);
    }

    // ---- Missing folder (DESIGN.md §9, "Missing folder") -------------------------------------------------------

    /// <summary>The tab's folder no longer exists, for example a deleted clone: the tab can't start until it's found.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderMissingText), nameof(StatusTip), nameof(RowDetail), nameof(InfoRows), nameof(CanRestart))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    public partial bool IsFolderMissing { get; set; }

    public string FolderMissingText => $"The folder {Folder} no longer exists. If it moved, choose where it is now and the session carries on there.";

    public string CloseMissingText => IsPinned ? "Unpin and close" : "Close tab";

    internal void MarkFolderMissing()
    {
        IsFolderMissing = true;
        Status = TabStatus.Error;
    }

    // ---- Missing session (DESIGN.md §9, "Old sessions") -----------------------------------------------------------

    /// <summary>
    /// A restored tab's transcript is gone from this machine and the session library (for example after Claude Code's
    /// 30-day cleanup): the tab waits for <b>Start a new session</b> rather than silently starting one.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRestart))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    public partial bool IsSessionMissing { get; private set; }

    public const string SessionMissingText =
        "The earlier conversation couldn't be found here or in the session library (Claude Code may have cleaned it up). You can start a new session in this folder.";

    public const string CodexSessionMissingText =
        "Codex couldn't find the earlier conversation (it may have been cleaned up). You can start a new session in this folder.";

    /// <summary>What the composer says when the earlier conversation is gone, in the words of the tab's agent.</summary>
    public string SessionMissingMessage => IsCodex ? CodexSessionMissingText : SessionMissingText;

    /// <summary><b>Start a new session</b> in the same folder, keeping the tab's name, overrides and suffixes.</summary>
    [RelayCommand]
    private async Task StartNewSessionAsync()
    {
        IsSessionMissing = false;
        State.SessionId = null;
        State.SessionStartedAt = null;
        State.TranscriptPath = null;
        State.ForkOnNextStart = false;
        // The marks were for the old session's changes (DESIGN.md §8, "Reviewed").
        State.ReviewedFiles.Clear();
        OnPropertyChanged(nameof(HasSessionId));
        OnSyncSizeChanged();
        _services.SaveState();
        await EnsureStartedAsync();
    }

    /// <summary><b>Choose folder…</b>: where the folder is now, or another clone of the same project.</summary>
    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        if (await _services.Platform.PickFolderAsync($"Where is {FolderName} now?") is { } folder)
        {
            await MoveToFolderAsync(folder);
        }
    }

    /// <summary>
    /// Moves the tab to <paramref name="folder"/> and starts it there, resuming its session from a working copy of the
    /// transcript: Claude Code finds sessions by folder, so a plain resume wouldn't find it from the new one.
    /// </summary>
    internal async Task MoveToFolderAsync(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }
        if (State.SessionId is { } sessionId && _services.Library.FindTranscript(sessionId, State.TranscriptPath) is { } transcript)
        {
            try
            {
                State.TranscriptPath = await SessionLibrary.CopyToWorkingFolderAsync(transcript, sessionId, _services.Paths.LocalSessionsDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _conversation.AddNote($"Couldn't copy the session to carry it on in the new folder: {ex.Message}", NoteKind.Error);
                return;
            }
        }
        _shell.MoveTabToFolder(this, folder);
        IsFolderMissing = false;
        Status = TabStatus.NotStarted;
        OnPropertyChanged(nameof(Folder));
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(IsInWorktree));
        OnPropertyChanged(nameof(WorktreeName));
        OnPropertyChanged(nameof(WorktreeTip));
        OnPropertyChanged(nameof(DisplayName));
        _services.Usage?.OnTabRenamed(Id, DisplayName);
        OnPropertyChanged(nameof(InfoRows));
        ChangedFiles.OnFolderChanged();
        ProjectTools.ReloadCustomActions();
        OnScratchPadFolderChanged();
        OnBranchFolderChanged();
        _conversation.AddNote($"Now working in {State.Folder}.");
        await EnsureStartedAsync();
    }

    /// <summary><b>Unpin and close</b> (or <b>Close tab</b>) for a tab whose folder or session is gone. It's not working, so nothing to confirm.</summary>
    [RelayCommand]
    private void UnpinAndClose()
    {
        if (IsPinned)
        {
            TogglePin();
        }
        _shell.CloseTabCommand.Execute(this);
    }

    /// <summary>
    /// Loads a restored tab's earlier conversation from its transcript (DESIGN.md §9). Returns the session to resume,
    /// or null to start a new one when the transcript is gone (for example after Claude Code's 30-day cleanup).
    /// </summary>
    private async Task<string?> RestoreTranscriptAsync()
    {
        if (State.SessionId is not { } sessionId)
        {
            return null;
        }
        var path = _services.Library.FindTranscript(sessionId, State.TranscriptPath);
        // Another machine may have carried the session on since this one last had it (DESIGN.md §9, "Restore on launch").
        var comparison = path is null ? null : await CompareWithLibraryAsync();
        string? pickUpFailed = null;
        if (comparison is { Standing: LibraryStanding.Ahead })
        {
            try
            {
                path = State.TranscriptPath = await _services.Library.PickUpAsync(sessionId, State.TranscriptPath);
                _services.SaveState();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It goes on from this machine's; the copy after its next turn won't write over the other machine's.
                pickUpFailed = ex.Message;
                comparison = null;
            }
        }
        if (path is null && _services.Library.Library.GetTranscriptPath(sessionId) is not null)
        {
            // Claude Code cleans up old transcripts; the library copy isn't affected (DESIGN.md §9, "Old sessions").
            try
            {
                path = State.TranscriptPath = await _services.Library.CopyToLocalAsync(sessionId);
            }
            catch (Exception)
            {
                path = null;
            }
        }
        if (path is null)
        {
            // The tab says so and waits: starting a new session is the user's choice (DESIGN.md §9, "Old sessions").
            IsSessionMissing = true;
            return null;
        }
        try
        {
            // Up to the point a rewind or branch goes back to, which the resume keeps (DESIGN.md §5, "Rewind and branch").
            var transcript = await TranscriptReader.ReadAsync(path, State.ResumeAt);
            State.SessionStartedAt ??= transcript.StartedAt;
            // The agent map shows the finished tree, with no live status (DESIGN.md §18).
            Agents.IsReplaying = true;
            // Reading the conversation back opens the pinned list; the user may have closed it.
            var todoListClosed = State.TodoListClosed;
            // The view hears of the earlier conversation once, as a whole, rather than once per item.
            using var deferred = Items.DeferNotifications();
            ReplayTranscriptItems(transcript.Items);
            RestoreChosenPlan();
            RestoreTodoListClosed(todoListClosed);
            RefreshPromptCache();
            if (State.AutoName is null && transcript.Title is { } title)
            {
                State.AutoName = title;
                _titleRequested = true;
                NameChanged();
            }
            if (transcript.Items.Count > 0)
            {
                _titleRequested = true;
                if (_forkNote is null)
                {
                    _conversation.AddNote(comparison is { Standing: LibraryStanding.Ahead } ? PickedUpNote(comparison) : "Resumed.");
                }
            }
            if (pickUpFailed is not null)
            {
                _conversation.AddNote($"Couldn't bring this session's later turns from the session library: {pickUpFailed}", NoteKind.Warning);
            }
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't read the earlier conversation: {ex.Message}", NoteKind.Warning);
        }
        finally
        {
            Agents.FinishReplay();
            // The earlier conversation's chains of steps fold, if they're to.
            _conversation.Runs.Refresh();
            // A call the transcript ends before the answer to won't be answered now.
            TodoList.CallsEnded();
            // Rows under the tab come back only for the last turn's subagents (DESIGN.md §5, "Subagents").
            ForgetRestoredSubagents();
        }
        if (comparison is { Standing: LibraryStanding.Diverged })
        {
            // With this machine's conversation shown, which is what's kept apart.
            await KeepApartAsync(comparison.Machine);
        }
        return sessionId;
    }

    /// <summary>Headless sessions don't get a title on their own, so ask after the first prompt (DESIGN.md §13).</summary>
    private async Task RequestTitleAsync()
    {
        if (_titleRequested || State.AutoName is not null || _session is null || _firstPrompt is null)
        {
            return;
        }
        _titleRequested = true;
        string? title = null;
        try
        {
            title = _session is IWritesSessionTitles titles ? await titles.GenerateSessionTitleAsync(_firstPrompt) : null;
        }
        catch (Exception)
        {
            // Fall back to the first line of the prompt.
        }
        if (string.IsNullOrWhiteSpace(title))
        {
            title = Shorten(_firstPrompt.Split('\n')[0].Trim(), 40);
        }
        State.AutoName = title;
        NameChanged();
    }

    /// <summary>Reads events off the UI thread and applies them in batches, so fast streaming doesn't flood the UI.</summary>
    private async Task PumpAsync(IAgentSession session)
    {
        var reader = session.Events;
        var batch = new List<SessionEvent>();
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            // Counted before reading, so the events are always either queued or in flight (see IsSettled).
            Interlocked.Increment(ref _batchesInFlight);
            while (reader.TryRead(out var sessionEvent))
            {
                batch.Add(sessionEvent);
            }
            var events = batch.ToArray();
            batch.Clear();
            _services.Dispatcher.Post(() =>
            {
                try
                {
                    Apply(session, events);
                }
                finally
                {
                    Interlocked.Decrement(ref _batchesInFlight);
                }
            });
        }
    }

    /// <summary>Batches of session events read but not applied yet.</summary>
    private int _batchesInFlight;

    /// <summary>The context usage asked for as the session started.</summary>
    private Task? _contextRefresh;

    /// <summary>The session's state as its last state change applied here said: what it starts in until one is.</summary>
    private SessionState _appliedState = SessionState.Starting;

    private void ReplayTranscriptItems(IReadOnlyList<TranscriptItem> items)
    {
        var recallPrompts = _recall.Count == 0;
        foreach (var item in items)
        {
            switch (item)
            {
                case TranscriptTaskNotification notification:
                    Agents.OnTaskNotification(notification);
                    break;
                case TranscriptPrompt prompt:
                    _conversation.ReplayUserMessage(prompt.Text, prompt.Images, prompt.Time, prompt.Uuid, prompt.ParentUuid);
                    if (recallPrompts)
                    {
                        _recall.Add(prompt.Text);
                    }
                    break;
                case TranscriptNote note:
                    _conversation.AddNote(note.Text);
                    break;
                case TranscriptMessage { Message: AssistantMessage assistant }:
                    var assistantEvent = new AssistantMessageReceived(assistant);
                    _conversation.Replay(assistantEvent, item.Time);
                    ChangedFiles.Record(assistantEvent, live: false, item.Time);
                    if (!IsCopilot)
                    {
                        ReplayForPromptCache(assistant, item.Time);
                    }
                    break;
                case TranscriptMessage { Message: UserMessage results }:
                    var resultsEvent = new ToolResultsReceived(results);
                    _conversation.Replay(resultsEvent, item.Time);
                    ChangedFiles.Record(resultsEvent, live: false, item.Time);
                    break;
            }
        }
    }

    /// <summary>
    /// For tests: the start has finished, every session event so far is applied, and the start's context usage request
    /// has finished. A tab shows Idle as soon as its session starts, while the start's own events (its state changes)
    /// are still queued and its context usage request hasn't gone out yet. The session's state has to have been told
    /// too: a turn's end and the Idle after it are written one after the other, and the end can be applied before the
    /// Idle is written at all.
    /// </summary>
    internal bool IsSettled =>
        _starting is null or { IsCompleted: true }
        && Volatile.Read(ref _batchesInFlight) == 0
        && _session?.Events is not { CanCount: true, Count: > 0 }
        && (_session is not { } session || session.State == _appliedState)
        && _contextRefresh is null or { IsCompleted: true };

    private void Apply(IAgentSession session, IReadOnlyList<SessionEvent> events)
    {
        if (!ReferenceEquals(session, _session))
        {
            return;
        }
        foreach (var sessionEvent in events)
        {
            if (sessionEvent is StateChanged changed)
            {
                _appliedState = changed.State;
            }
            try
            {
                ApplyEvent(session, sessionEvent);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // One event Deventry can't show must never take the app, and every tab's claude, down with it
                // (CLAUDE.md, "Parse tolerantly"). Say so once per kind of event, so a stream of them doesn't flood.
                _services.Loggers.CreateLogger("Tab").LogError(ex, "Couldn't apply a {Event} event.", sessionEvent.GetType().Name);
                if (_failedEvents.Add(sessionEvent.GetType().Name))
                {
                    _conversation.AddNote($"Deventry couldn't show part of this conversation ({ex.Message}). The session carries on.", NoteKind.Warning);
                }
            }
        }
    }

    /// <summary>The kinds of event that failed to apply, each noted once in the conversation.</summary>
    private readonly HashSet<string> _failedEvents = new(StringComparer.Ordinal);

    private void ApplyEvent(IAgentSession session, SessionEvent sessionEvent)
    {
        if (RemoteControl.InterceptCommand(sessionEvent))
        {
            return;
        }
        _conversation.Apply(sessionEvent);
        ChangedFiles.Record(sessionEvent);
        FollowWorktreeMoves(sessionEvent);
        // A tool call's result: the project's Files tab looks at its open files again (DESIGN.md §18, "Project files").
        if (sessionEvent is ToolResultsReceived)
        {
            _shell.OnTabWroteFiles(this);
        }
        TrackReplies(sessionEvent);
        ObserveForComposer(sessionEvent);
        Perforce.OnSessionEvent(sessionEvent);
        Context.OnSessionEvent(session, sessionEvent);
        // The turn running, call by call, for the Tokens window (DESIGN.md §18, "The Tokens tool window").
        Tokens.OnSessionEvent(sessionEvent);
        TrackToolsForWorkingLine(sessionEvent);
        TrackPromptCache(sessionEvent);
        if (ApiTrouble.Reports(sessionEvent))
        {
            // The agent's status may explain it: check now rather than at the next poll (DESIGN.md §18, "Service status").
            _services.StatusFor(Agent.Kind).OnApiTrouble();
        }
        switch (sessionEvent)
        {
            case StateChanged { State: SessionState.Working }:
                _checkIns.TurnStarted();
                _autoContinue.TurnStarted();
                WithdrawContinue();
                UpdateStatus();
                break;
            case StateChanged:
                UpdateStatus();
                break;
            case TurnStarted started:
                // A turn Claude Code started by itself: the session is working by the time it's told, but its state change
                // can come in the next batch. The tab works from the turn's start, so what happens in between (a message
                // sent, Continue after a usage limit) sees a turn under way.
                UpdateStatus();
                _turnsStarted++;
                StartTurnImages();
                HasMcpServers = started.Init.McpServerCount > 0;
                if (State.SessionId != started.Init.SessionId)
                {
                    // A new session, a copy's or after /clear: the info card shows its ID, and the name it's reached by.
                    RecordSessionOrigin(State.SessionId, started.Init.SessionId, _forkAwaitingId);
                    State.SessionId = started.Init.SessionId;
                    OnPropertyChanged(nameof(InfoRows));
                    OnPropertyChanged(nameof(HasSessionId));
                    // The size the library had of the session before is no longer this one's.
                    OnSyncSizeChanged();
                    _services.LiveSessions.Refresh();
                }
                OnWorkingFolderReported(started.Init.Cwd);
                if (_forkAwaitingId)
                {
                    // The copy has its own id now and no longer writes to the original.
                    _forkAwaitingId = false;
                    State.ForkOnNextStart = false;
                    State.ResumeAt = null;
                    State.ResumeDropsTurn = null;
                    State.TranscriptPath = null;
                }
                // Claude Code keeps the session's task list in a folder named for its id (DESIGN.md §5, "Tasks").
                FollowTaskFolder();
                // The session is the tab's own now (a new one, a copy's, or after /clear): it has the tab's mark.
                RememberMark();
                if (!IsCodex && started.Init.ClaudeCodeVersion is { } reported && Version.TryParse(reported, out var version))
                {
                    SetRunningVersion(version);
                }
                _modelId = started.Init.Model ?? _modelId;
                ModelName = ModelDisplayName(_modelId) ?? ModelName;
                PermissionMode = started.Init.PermissionMode ?? PermissionMode;
                _services.SaveState();
                break;
            case AssistantMessageReceived or TextDelta or ThinkingDelta or ToolResultsReceived:
                _checkIns.OutputSeen();
                break;
            case PermissionRequested requested:
                _waitingOnUser.Add(requested.Request.RequestId);
                _checkIns.SetWaitingOnUser(true);
                WatchPermission(requested.Request);
                UpdateStatus();
                NotifyNeedsInput(requested.Request);
                break;
            case PermissionCancelled cancelled:
                PermissionResolved(cancelled.RequestId);
                break;
            case ElicitationRequested elicitation:
                // An MCP server asks for input: the tab waits on the user as it does for a permission (DESIGN.md §7).
                _waitingOnUser.Add(elicitation.Request.RequestId);
                _checkIns.SetWaitingOnUser(true);
                if (Items.OfType<McpInputItem>().LastOrDefault(i => ReferenceEquals(i.Request, elicitation.Request)) is { } input)
                {
                    input.Answered += (_, _) =>
                    {
                        PermissionResolved(elicitation.Request.RequestId);
                        Remote.OnPromptClosed(this, elicitation.Request.RequestId, Core.Remote.RemotePromptEnd.AnsweredAtDesk, input.Outcome, null);
                    };
                    // Only the desk can fill in a server's form (DESIGN.md §18, "Remote clients").
                    Remote.OnPromptWaiting(this, AtDesk(elicitation.Request.RequestId, input.Title, input.Message));
                }
                UpdateStatus();
                _services.Notifications.Notify(NotificationKind.NeedsInput, DisplayName, $"{elicitation.Request.ServerName} asks: {Shorten(elicitation.Request.Message, 120)}", Id);
                break;
            case ElicitationCancelled withdrawn:
                PermissionResolved(withdrawn.RequestId);
                Remote.OnPromptClosed(this, withdrawn.RequestId, Core.Remote.RemotePromptEnd.Withdrawn, Core.Remote.RemoteMessages.WithdrawnOutcome, null);
                break;
            case SystemNotice { Message.Subtype: "status" } status:
                // Claude Code reports mode changes it makes itself, such as leaving plan mode.
                PermissionMode = session.PermissionMode ?? PermissionMode;
                // And when it's compacting the conversation: Joulene on the composer sweeps up (DESIGN.md §5).
                SetCompacting(status.Message.Status?.IsCompacting == true);
                break;
            case SystemNotice { Message.Subtype: "task_started" } task:
                StopSubagentIfNotAllowed(task.Message);
                break;
            case SystemNotice { Message.Subtype: "bridge_state" or "worker_shutting_down" } remote:
                RemoteControl.OnNotice(remote.Message);
                break;
            case Core.Codex.RateLimitsReported codexLimits:
                // Codex's account's limits, for the header while a Codex tab is selected (DESIGN.md §18, "The usage header").
                _services.Usage?.OnCodexRateLimits(codexLimits.RateLimits);
                // One it has reached stops the turn: the tab waits for its reset, as at Claude's (DESIGN.md §6).
                if (Usage.CodexUsage.Rejection(codexLimits.RateLimits, _services.Time.GetUtcNow()) is { } rejected)
                {
                    _autoContinue.RateLimit(rejected);
                }
                break;
            case Core.Copilot.CopilotUsageReported copilotUsage:
                // ACP reports cumulative counters, not a remaining quota: show those counts without percentages or projections.
                _services.Usage?.OnCopilotUsage(copilotUsage);
                break;
            case Core.Copilot.CopilotConfigChanged copilotConfig:
                OnCopilotConfigChanged(copilotConfig);
                break;
            case RateLimitUpdated rateLimit:
                // The header's plan usage is the Default account's (DESIGN.md §4, "Accounts").
                if (Account is null)
                {
                    _services.Usage?.OnRateLimitEvent(rateLimit.Message, _modelId);
                }
                _autoContinue.RateLimit(rateLimit.Message.Info);
                // Usage credits began paying, and the tab doesn't use them (DESIGN.md §6, "Tabs that don't use usage credits").
                StopIfCreditsPay(rateLimit.Message.Info);
                break;
            case TurnCompleted completed:
                // The session is idle by the time its turn's end is told, but its state change can come in the next batch:
                // the tab stops working with the turn's end, so what the user does in between doesn't wait for a turn end
                // that has already gone by.
                UpdateStatus();
                _checkIns.TurnEnded();
                _creditsAllowedThisTurn = false;
                _stoppingForCredits = false;
                _autoContinue.TurnEnded(completed.Result);
                State.SessionId = completed.Result.SessionId ?? State.SessionId;
                // Its card has its number and its id in the usage history, so Breakdown › opens the breakdown on it, and the
                // breakdown numbers it as the card does (DESIGN.md §18, "A turn's card").
                var turnId = completed.Usage.IsEmpty || _services.Usage is null ? null : Guid.NewGuid().ToString("N");
                if (Items.LastOrDefault() is TurnSummaryItem card && turnId is not null)
                {
                    card.TurnNumber = State.Tokens.Turns;
                    card.TurnId = turnId;
                }
                _services.Usage?.OnTurnCompleted(Id, DisplayName, completed, Folder, Account?.Id, Account?.Name, turnId, State.Tokens.Turns, Agent.Kind);
                // Only a tab that syncs writes to the library (DESIGN.md §9, "Session library").
                CopyToLibrary();
                _services.SaveState();
                if (!IsShown && !completed.Result.IsError)
                {
                    Status = TabStatus.Unread;
                }
                // Where the task list stands, with Continue while tasks are left (DESIGN.md §5, "Tasks").
                OnTurnEndedForTasks();
                // A local account's server that stopped answering (DESIGN.md §18).
                OnTurnEndedForLocalServer(completed.Result);
                if (!completed.Result.IsError)
                {
                    NotifyTurnFinished(completed.Result);
                    TellMascot(mascot => mascot.TurnFinished());
                }
                else if (completed.Result.TerminalReason != "aborted_streaming")
                {
                    // A turn that failed, rather than one the user stopped.
                    TellMascot(mascot => mascot.TurnFailed());
                }
                SetCompacting(false);
                // Claude may have edited deventry.json or switched branches: the actions and links follow, and the badge.
                _ = ProjectTools.RefreshFileAsync();
                RefreshBranch();
                // The switch changed while Claude worked (DESIGN.md §18, "Remote Control").
                RemoteControl.OnTurnCompleted(session);
                // The files this turn changed, on its footer (DESIGN.md §8, "Changes per turn").
                ChangedFiles.EndTurn(Items.LastOrDefault() as TurnSummaryItem);
                // Bash may have changed files too: the project's Files tab looks at its open ones (DESIGN.md §18, "Project files").
                _shell.OnTabWroteFiles(this);
                // A thread waiting on this tab hears how the turn ended, before the thread's next message goes (DESIGN.md §18, "Threads").
                OnTurnEndedForThread(completed.Result);
                // A message held until the turn ended goes now (DESIGN.md §5, "Queued messages").
                SendNextHeld();
                if (_restartForExtraFolders)
                {
                    // After this event is handled: the restart stops the session it came from.
                    var turn = _turnsStarted;
                    _services.Dispatcher.Post(() => _ = RestartForExtraFoldersAsync(afterTurn: turn));
                }
                else if (_restartForAccount)
                {
                    var turn = _turnsStarted;
                    _services.Dispatcher.Post(() => _ = RestartForAccountAsync(afterTurn: turn));
                }
                else if (_restartCopilot)
                {
                    var turn = _turnsStarted;
                    _services.Dispatcher.Post(() => _ = RestartCopilotAsync(afterTurn: turn));
                }
                break;
            case ConversationReset:
                // Later calls no longer read what was in it (DESIGN.md §18, "Token breakdown").
                _services.Usage?.OnConversationCleared(Id, State.SessionId);
                State.SessionStartedAt = _services.Time.GetUtcNow();
                // The new conversation's changes start from nothing (DESIGN.md §8).
                ChangedFiles.Clear();
                OnPropertyChanged(nameof(InfoRows));
                TodoList.Clear();
                // The new session's list is followed once its id comes, with its first turn.
                TaskFolder.Follow(null);
                _tasksSummary = null;
                State.Plan = null;
                State.AutoName = null;
                _titleRequested = false;
                _firstPrompt = null;
                NameChanged();
                break;
            case AuthenticationRequired:
                OnAuthenticationRequired();
                break;
            case SessionExited exited:
                _session = null;
                RecordCutShortTurn();
                Tokens.OnSessionEnded();
                SetCompacting(false);
                _claudeName = null;
                RemoteControl.Reset();
                SetRunningVersion(null);
                FollowTaskFolder();
                _checkIns.TurnEnded();
                _waitingOnUser.Clear();
                // Held messages can't go to an agent that's gone: they come back to the composer.
                TakeBack(TakeAllHeld());
                ErrorMessage = exited.Exit.ExitCode == 0 ? null : ExitErrorMessage(exited.Exit, Agent.Name);
                // What it was doing for a thread ended with it (DESIGN.md §18, "Threads").
                _threadMessagesSent = 0;
                OnThreadWorkEnded(SubThreadOutcome.Failed, ErrorMessage ?? $"{Agent.Name} exited.");
                Status = exited.Exit.ExitCode == 0 ? TabStatus.Exited : TabStatus.Error;
                OnPropertyChanged(nameof(CanRestart));
                _services.Notifications.ClearTab(Id, NotificationKind.NeedsInput);
                if (exited.Exit.ExitCode != 0)
                {
                    NotifyProcessError(exited.Exit.ExitCode is { } code
                        ? $"{Agent.Name} stopped unexpectedly (exit code {code.ToString(CultureInfo.InvariantCulture)})."
                        : $"{Agent.Name} stopped unexpectedly.");
                }
                break;
        }
    }

    private void WatchPermission(PermissionRequest request)
    {
        var item = Items.OfType<PromptItem>().LastOrDefault(p => ReferenceEquals(p.Request, request));
        if (item is not null)
        {
            WatchForRemote(item);
            item.Answered += (_, _) => PermissionResolved(request.RequestId);
            // Answered, withdrawn or cancelled with the session: the others are numbered again.
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PromptItem.State))
                {
                    NumberWaitingPrompts();
                }
            };
        }
        NumberWaitingPrompts();
    }

    /// <summary>The prompts waiting in the tab, oldest first (DESIGN.md §7, "Several prompts waiting").</summary>
    private List<PromptItem> WaitingPrompts() => [.. Items.OfType<PromptItem>().Where(p => p.IsPending)];

    /// <summary>Numbers the waiting prompts, so each card says where it stands: "Prompt 2 of 5".</summary>
    private void NumberWaitingPrompts()
    {
        var waiting = WaitingPrompts();
        for (var i = 0; i < waiting.Count; i++)
        {
            waiting[i].Position = i + 1;
            waiting[i].WaitingCount = waiting.Count;
        }
    }

    /// <summary>Goes to the waiting prompt before this one, or the newest from the oldest.</summary>
    [RelayCommand]
    private void ShowPreviousWaitingPrompt(PromptItem? prompt) => ShowWaitingPrompt(prompt, -1);

    /// <summary>Goes to the waiting prompt after this one, or the oldest from the newest.</summary>
    [RelayCommand]
    private void ShowNextWaitingPrompt(PromptItem? prompt) => ShowWaitingPrompt(prompt, 1);

    private void ShowWaitingPrompt(PromptItem? from, int step)
    {
        var waiting = WaitingPrompts();
        if (from is null || waiting.IndexOf(from) is not (>= 0 and var index) || waiting.Count < 2)
        {
            return;
        }
        ScrollToRequested?.Invoke(waiting[(index + step + waiting.Count) % waiting.Count]);
    }

    private void PermissionResolved(object key)
    {
        if (!_waitingOnUser.Remove(key))
        {
            return;
        }
        if (_waitingOnUser.Count == 0)
        {
            _checkIns.SetWaitingOnUser(false);
            _services.Notifications.ClearTab(Id, NotificationKind.NeedsInput);
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_session is null)
        {
            return;
        }
        Status = _waitingOnUser.Count > 0 ? TabStatus.NeedsInput
            : _session.State == SessionState.Working ? TabStatus.Working
            : Status == TabStatus.Unread ? TabStatus.Unread
            : TabStatus.Idle;
        OnPropertyChanged(nameof(CanRestart));
    }

    /// <summary>The tab has its own settings: its menu marks <b>Tab settings…</b> with a dot (DESIGN.md §14).</summary>
    public bool HasOverrides => State.Overrides.HasAny;

    /// <summary>Applies changed per-tab overrides to the running session.</summary>
    public async Task ApplyOverridesAsync(TabOverrides previous)
    {
        OnPropertyChanged(nameof(HasOverrides));
        _services.SaveState();
        ProcessMonitor.UpdateSampler();
        _autoContinue.SettingsChanged();
        OnUsageCreditsChoiceChanged();
        OnFoldChainsChanged();
        ShowStartingMode();
        if (_session is null)
        {
            ShowStartingModel();
            return;
        }
        try
        {
            // Codex's own default is a model on its list, and its effort the model's, which it goes back to by name.
            // Copilot's is the model it starts a new session on, which a resumed one only knows from an earlier tab.
            var model = State.Overrides.Model ?? DefaultModelSetting
                ?? (IsCodex || IsCopilot ? Models.FirstOrDefault(m => m.IsDefault)?.Value ?? _services.KnownDefaultModel(Agent) : null);
            if (State.Overrides.Model != previous.Model)
            {
                await _session.SetModelAsync(model);
                _modelId = FindModel(model)?.ResolvedModel ?? model;
                ModelName = ModelDisplayName(_modelId) ?? model;
                ForgetPromptCache();
            }
            var effort = State.Overrides.Effort ?? DefaultEffortSetting ?? (IsCodex ? FindModel(_modelId)?.DefaultEffort : null);
            if (State.Overrides.Effort != previous.Effort)
            {
                await _session.SetEffortAsync(effort);
                Effort = effort;
            }
            if (State.Overrides.PermissionMode != previous.PermissionMode)
            {
                if (IsCodex)
                {
                    // Codex's modes, and its default from Settings → Agents → Codex (DESIGN.md §18, "Modes").
                    var codexMode = Core.Codex.CodexModes.Normalize(State.Overrides.PermissionMode ?? _services.Settings.Codex.DefaultMode);
                    PermissionMode = await _session.SetPermissionModeAsync(codexMode);
                }
                else if (IsCopilot)
                {
                    var copilotMode = Core.Copilot.CopilotModes.Normalize(State.Overrides.PermissionMode ?? _services.Settings.Copilot.DefaultMode);
                    PermissionMode = await _session.SetPermissionModeAsync(copilotMode);
                }
                else if ((State.Overrides.PermissionMode ?? _services.Settings.NewTabs.DefaultPermissionMode) is { } mode)
                {
                    PermissionMode = await _session.SetPermissionModeAsync(mode);
                }
                else if (_startingMode?.LaunchMode is { } launchMode && IsAutoModeAvailable)
                {
                    await SwitchModeQuietlyAsync(_session, launchMode);
                }
            }
        }
        catch (Exception ex)
        {
            _conversation.AddNote($"Couldn't apply the tab settings: {ex.Message}", NoteKind.Error);
        }
        await OnCopilotSubagentsChangedAsync();
    }

    /// <param name="killProcesses">Also end every process the session started (DESIGN.md §4, "Cleanup").</param>
    /// <param name="interruptTurn">
    /// Interrupt a turn first, so it ends cleanly. A restart of Deventry leaves it as it is instead, for Claude Code to
    /// carry on afterwards.
    /// </param>
    private async Task StopSessionAsync(bool killProcesses = false, bool interruptTurn = true)
    {
        var session = _session;
        _session = null;
        RemoteControl.Reset();
        SetRunningVersion(null);
        // Its events are no longer applied, so its exit won't clear them: its tasks end with it. On the UI thread, like
        // the events, since closing can finish elsewhere.
        _services.Dispatcher.Post(Tasks.Clear);
        if (session is null)
        {
            await ProcessMonitor.EndTreeAsync(killProcesses);
            return;
        }
        if (session.State == SessionState.Working && interruptTurn)
        {
            // Interrupt first, so the turn ends cleanly with a result (DESIGN.md §13, "Shutdown").
            try
            {
                await session.InterruptAsync().WaitAsync(TimeSpan.FromSeconds(3), _services.Time);
            }
            catch (Exception)
            {
                // Best effort; the process is stopped next either way.
            }
        }
        if (killProcesses)
        {
            // Note the children while claude is still their parent; on macOS and Linux they can't be found afterwards.
            await Task.Run(() => ProcessMonitor.RunningChildProcesses([]));
        }
        // Let claude exit on its own, so it finishes its transcript; then end what it left running, before disposing
        // the session releases the process tree.
        await session.StopAsync(TimeSpan.FromSeconds(3));
        await ProcessMonitor.EndTreeAsync(killProcesses);
        await session.DisposeAsync();
        if (_pump is not null)
        {
            await _pump;
        }
    }

    /// <summary>Closing the tab. By default everything the tab started is stopped too; the user can keep it running.</summary>
    /// <param name="interruptTurn">Interrupt a turn under way; a restart of Deventry leaves it for Claude Code to carry on.</param>
    public async ValueTask CloseAsync(bool killProcesses, bool interruptTurn = true)
    {
        // Before closing stops the draft from being written again: quitting keeps it.
        FlushDraft();
        await _closing.CancelAsync();
        _services.Drafts.StashChanged -= OnStashChanged;
        _services.LiveSessions.Changed -= OnLiveSessionsChanged;
        _checkIns.Dispose();
        _autoContinue.Dispose();
        if (_hookPipe is { } hookPipe)
        {
            await hookPipe.DisposeAsync();
        }
        _copied?.Dispose();
        AgentTicker.Stop();
        TaskTicker.Stop();
        CheckInTicker.Stop();
        PromptCacheTicker.Stop();
        LibraryCheckTicker.Stop();
        // The session's last events aren't applied once it stops, so nothing else would end the turn's line, and its
        // timer would keep this tab alive.
        Working.Dispose();
        _services.Notifications.ClearTab(Id);
        Perforce.Stop();
        ProjectTools.Runs.CloseRuns(killProcesses);
        ChangedFiles.StopReviewSync();
        MarkSync.Cancel();
        ReleaseScratchPad();
        TaskFolder.Dispose();
        if (_starting is { } starting)
        {
            // A start under way stops at the cancellation, or finishes: either way, what it started is stopped next.
            try
            {
                await starting;
            }
            catch (Exception)
            {
                // It reported its own failure.
            }
        }
        ReleaseLease();
        await StopSessionAsync(killProcesses, interruptTurn);
        ChangedFiles.CleanUpDiffFiles();
    }

    public ValueTask DisposeAsync() => CloseAsync(killProcesses: true);

    // ---- Helpers --------------------------------------------------------------------------------------------

    private ModelInfo? FindModel(string? id)
    {
        if (id is null || _session?.Initialization?.Models is not { } models)
        {
            return null;
        }
        static string Base(string m) => m.Split('[')[0];
        return models.FirstOrDefault(m => m.Value == id)
            ?? models.Where(m => m.Value != "default").FirstOrDefault(m => m.ResolvedModel == id)
            ?? models.Where(m => m.Value != "default").FirstOrDefault(m => m.ResolvedModel is { } r && Base(r) == Base(id))
            ?? models.FirstOrDefault(m => m.IsNewestAlias && m.Value == ModelAliases.FamilyOf(id));
    }

    /// <summary>"Opus (1M context)" for <c>claude-opus-5-5[1m]</c>, or the id itself if Claude Code didn't list it.</summary>
    private string? ModelDisplayName(string? id) => IsCopilot && id is "auto" or "fusion" ? Core.Copilot.CopilotModelCatalog.AutoName
        : id is null ? null
        : FindModel(id) is not { } model ? id
        : model.IsNewestAlias && model.Value != id ? ModelAliases.NameOf(id) ?? model.DisplayName
        : model.DisplayName;

    /// <summary>Cuts text to about <paramref name="max"/> characters, at a word boundary where there is one.</summary>
    private static string Shorten(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }
        var cut = text[..max];
        var space = cut.LastIndexOf(' ');
        return (space > max / 2 ? cut[..space] : cut[..(max - 1)]).TrimEnd() + "…";
    }

    private static string ShortModel(string? name) => name?.Split(' ', '(')[0] is { Length: > 0 } s ? s : "Default";

}
