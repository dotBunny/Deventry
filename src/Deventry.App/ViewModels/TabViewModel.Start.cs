using Deventry.App.Agents;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;
using Deventry.Core.Library;
using Deventry.Core.Processes;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.App.ViewModels;

/// <summary>
/// A tab's start, one for every agent (DESIGN.md §13, "Agents as plugins"): its earlier conversation read from its
/// transcript or brought here from the session library, what its agent asks first, the library's lease, the launch every
/// tab says with what only its agent adds, then the session through its runtime. Each agent's half in the App adds its
/// own steps (<see cref="IAgentUi"/>), and a start that fails says why in the same words, whichever the agent.
/// </summary>
public partial class TabViewModel
{
    /// <summary>Starts the tab's session through its agent's runtime.</summary>
    /// <param name="keepMode">The mode to start in, rather than the tab's: the one a session started again was in.</param>
    /// <param name="mustMatch">With <paramref name="keepMode"/>: a start that came to another mode, model or session has failed.</param>
    private async Task StartAsync(string? keepMode = null, bool mustMatch = true)
    {
        var ui = AgentsService.Ui(Agent);
        if (_services.Agents.For(Agent).Sessions is not { } sessions)
        {
            ShowAgentNotFound();
            return;
        }
        // This start takes the extra folders and the account as they are now.
        _restartForExtraFolders = false;
        _restartForAccount = false;
        _restartForThreadTool = false;
        _beforeEffortRestart = null;
        if (!Directory.Exists(Folder))
        {
            MarkFolderMissing();
            return;
        }
        if (!OffersSessionLibrary && State.SyncToLibrary)
        {
            // Its sessions stay on this machine (DESIGN.md §9).
            State.SyncToLibrary = false;
            OnPropertyChanged(nameof(SyncToLibrary));
        }
        ErrorMessage = null;
        Status = TabStatus.Starting;

        // Its earlier conversation: read from its transcript, or, for an agent that keeps it, its session brought here
        // from the library first.
        var resume = State.SessionId;
        LibraryComparison? pickedUp = null;
        if (Offers(AgentFeatures.Transcripts))
        {
            (var go, resume) = await ReadTranscriptToStartAsync();
            if (!go)
            {
                return;
            }
        }
        else if (resume is not null && !State.ForkOnNextStart && State.SyncToLibrary)
        {
            (var go, pickedUp) = await SyncFromLibraryAsync(resume);
            if (!go || _closing.IsCancellationRequested)
            {
                return;
            }
        }
        var start = new AgentStart { Resume = resume, Fork = State.ForkOnNextStart && resume is not null };
        // What the agent asks first, such as whether to go on under another account, then whether to trust the folder,
        // for every agent: the tab starts once they're answered.
        if (_closing.IsCancellationRequested || !await ui.PrepareStartAsync(this, start) || await AskTrustAsync())
        {
            return;
        }
        // Only a tab that syncs takes part in leases (DESIGN.md §9, "One machine at a time").
        if (start.Resume is not null && !start.Fork && State.SyncToLibrary && !await ClaimLeaseAsync())
        {
            return;
        }

        try
        {
            var settings = Agent.SettingsIn(_services.Settings.Agents);
            if (keepMode is null)
            {
                ShowStartingMode();
            }
            var (model, effort) = ModelAndEffortToStart(settings.NewTabs, start.Resume is null);
            var launch = await ui.ExtendLaunchAsync(this, new AgentLaunch
            {
                WorkingDirectory = Folder,
                Resume = start.Resume,
                Fork = start.Fork,
                // What other sessions message it by (DESIGN.md §13, "Session naming"), for an agent that has such a name.
                Name = NameForClaudeCode,
                ExtraFolders = [.. State.ExtraFolders.Where(Directory.Exists)],
                Model = model,
                Effort = effort,
                // The agent's modes, and its default from its Settings page (DESIGN.md §18, "Modes").
                Mode = keepMode ?? Agent.Modes.NormalizeMode(State.Overrides.PermissionMode ?? settings.NewTabs.Mode),
                ClientVersion = _services.AppVersion.ToString(),
                ProtocolLogPath = _services.ProtocolLogPath(FolderName),
                // The user's own, from the agent's Settings page, for this tab's program alone (DESIGN.md §14).
                ExtraArguments = CommandLineArguments.Split(settings.ExtraArguments),
                Skills = _services.Demo is null ? settings.Skills : new(),
            }, start);
            // The notes every agent's session gets (the project's, the Perforce workspace's and the subagents'), and the
            // gates and client tools every tab's launch has.
            launch = WithTabGates(WithSubagentNote(await Perforce.WithPerforceAsync(await ProjectTools.WithNoteAsync(launch))));
            // Closed while the start was under way: nothing is started for a tab that's gone.
            _closing.Token.ThrowIfCancellationRequested();
            var session = await sessions.StartAsync(launch, _closing.Token);
            if (_closing.IsCancellationRequested)
            {
                await session.DisposeAsync();
                return;
            }
            if (keepMode is not null && mustMatch && (session.PermissionMode != keepMode || session.SessionId != start.Resume || session.Model != launch.Model))
            {
                await session.DisposeAsync();
                throw new InvalidOperationException($"{Agent.Name} couldn't resume the same conversation with the selected model and {Agent.Modes.Label(keepMode)} mode.");
            }
            _session = session;
            Skills.Attach(session, launch.Skills);
            _appliedState = SessionState.Starting;
            _sentSinceStart = false;
            // A local server's list is its model under Claude's aliases, not the agent's models.
            if (!IsOnLocalModel)
            {
                _services.RememberModels(Agent, session.Initialization?.Models);
            }
            State.SessionStartedAt ??= _services.Time.GetUtcNow();
            TakeSessionId(session, start);
            // A new session has none of the old one's tasks.
            Tasks.Clear();
            ProcessMonitor.AttachTree(session);
            Effort = State.Overrides.Effort ?? launch.Effort;
            PermissionMode = session.PermissionMode;
            _modelId = session.Model;
            ModelName = ModelDisplayName(_modelId) ?? CurrentModelInfo?.DisplayName;
            // The installed version is what just started (DESIGN.md §12); Claude Code's system/init confirms it with the first turn.
            SetRunningVersion(_services.InstalledVersion(Agent));
            await ui.StartedAsync(this, session, launch, start);
            OnPropertyChanged(nameof(Models));
            OnPropertyChanged(nameof(EffortLevels));
            OnPropertyChanged(nameof(DefaultEffortLabel));
            OnPropertyChanged(nameof(EffortKindName));
            OnPropertyChanged(nameof(EffortLevelName));
            OnPropertyChanged(nameof(PermissionModeChoices));
            OnPropertyChanged(nameof(IsAutoModeAvailable));
            if (start.Resume is not null && !_restoredTranscript && session is IReplaysConversation replays)
            {
                // Before the session's own events, which wait for the pump.
                _restoredTranscript = true;
                await ReplayTurnsAsync(replays, start.Fork ? TakeForkNote() : pickedUp is not null ? PickedUpNote(pickedUp) : "Resumed.");
            }
            else if (start.Fork)
            {
                _conversation.AddNote(TakeForkNote());
            }
            Status = TabStatus.Idle;
            if (LacksThreadTool && !HasToolInUse(launch))
            {
                // It became a thread while it started.
                _services.Dispatcher.Post(() => _ = RestartForThreadToolAsync());
            }
            _pump = PumpAsync(session);
            _contextRefresh = Context.RefreshUsageAsync(session);
            // Before any prompt goes out, so the phone sees the whole turn (DESIGN.md §18, "Remote Control").
            if (Offers(AgentFeatures.RemoteControl))
            {
                RemoteControl.ConnectOnStart(session);
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // Closed: the start's process, if there was one, is stopped already.
        }
        catch (AgentSessionMissingException)
        {
            // The tab says so and waits: starting a new session is the user's choice (DESIGN.md §9, "Old sessions").
            ShowSessionMissing();
        }
        catch (Exception ex) when (ui.ExplainStartFailure(this, ex))
        {
            // Its agent said why, in its own words.
        }
        catch (AgentSignInRequiredException ex)
        {
            ShowSignInNeeded(ex);
        }
        catch (ClaudeSessionExitedException exited) when (exited.StartupFailure is { } failure)
        {
            // The agent said why it refused to start (DESIGN.md §4, "Why it couldn't start").
            ErrorMessage = failure.Summary;
            _conversation.AddNote($"{Agent.Name} couldn't start: {failure.Message}", NoteKind.Error);
            NotifyProcessError($"{Agent.Name} couldn't start: {failure.Summary}");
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
            ErrorMessage = $"Couldn't start {Agent.Name}: {ex.Message}";
            Status = TabStatus.Error;
            _conversation.AddNote($"Couldn't start {Agent.Name}: {ex.Message}", NoteKind.Error);
            NotifyProcessError($"Couldn't start {Agent.Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// The model and effort a tab starts its agent with. The tab's own choices come first. Settings' effort is taken only when
    /// the session is a new one and its model offers it (a model refuses a level it doesn't have), and then the model is
    /// named, so the agent knows whether the effort is a reasoning effort or Auto (Fusion)'s tier. Claude Code's half of the
    /// launch takes Settings' as they stand instead.
    /// </summary>
    private (string? Model, string? Effort) ModelAndEffortToStart(AgentNewTabSettings newTabs, bool newSession)
    {
        var model = State.Overrides.Model ?? newTabs.Model;
        var effort = State.Overrides.Effort ?? newTabs.Effort;
        var known = _services.KnownModels(Agent);
        if (State.Overrides.Effort is null)
        {
            effort = newSession ? NewTabModelChoices.StartEffort(known, model, effort) : null;
        }
        if (effort is not null)
        {
            model ??= known.FirstOrDefault(m => m.IsDefault)?.Value;
        }
        return (model, effort);
    }

    /// <summary>
    /// The earlier conversation of an agent whose transcript Deventry reads (<see cref="AgentFeatures.Transcripts"/>), before
    /// it starts: read as the tab was shown, or now, and read again from the library when another machine carried it on
    /// since. Returns what the start resumes, the library session's local working copy when it has one, or false when the
    /// tab doesn't start: it's read-only, its session is gone, or it's kept apart from another machine's.
    /// </summary>
    private async Task<(bool Start, string? Resume)> ReadTranscriptToStartAsync()
    {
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
                return (false, null);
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
                return (false, null);
            }
            if (IsSessionMissing)
            {
                ShowSessionMissing();
                return (false, null);
            }
        }
        // A library session resumes from its local working copy, which the agent keeps writing to (DESIGN.md §9).
        if (resume is not null && State.TranscriptPath is { } localCopy && File.Exists(localCopy))
        {
            resume = localCopy;
        }
        return (true, resume);
    }

    /// <summary>
    /// Before a tab that syncs resumes the session of an agent that keeps it in a folder of its own (DESIGN.md §18, "The
    /// session library"): another machine's later turns are brought from the library into this machine's file of the
    /// session (<see cref="IAgentSessionStore"/>), as is the whole session when this machine has none of it, and a session
    /// that went on in both places is kept apart (DESIGN.md §9, "One machine at a time"). Returns whether the tab starts,
    /// and the comparison that brought turns here.
    /// </summary>
    private async Task<(bool Start, LibraryComparison? PickedUp)> SyncFromLibraryAsync(string sessionId)
    {
        var store = _services.Agents.For(Agent).Store;
        var here = State.TranscriptPath is { } path && File.Exists(path) ? path
            : store is null ? null
            : await Task.Run(() => store.Find(sessionId));
        State.TranscriptPath = here ?? State.TranscriptPath;
        var comparison = here is null ? null : await CompareWithLibraryAsync();
        if (comparison is { Standing: LibraryStanding.Diverged })
        {
            await KeepApartAsync(comparison.Machine);
            return (false, null);
        }
        var bring = comparison is { Standing: LibraryStanding.Ahead } || here is null && _services.Library.Library.GetTranscriptPath(sessionId) is not null;
        if (!bring || store is null)
        {
            return (true, null);
        }
        try
        {
            var target = here ?? store.PlaceFor(sessionId, _services.Time.GetUtcNow());
            State.TranscriptPath = await _services.Library.PickUpAsync(sessionId, target);
            _services.SaveState();
            return (true, comparison ?? new LibraryComparison(LibraryStanding.Ahead, null, null));
        }
        catch (InvalidOperationException)
        {
            // Deventry doesn't know where the agent keeps its sessions: it goes on from whatever the agent has.
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It goes on from this machine's; the copy after its next turn won't write over the other machine's.
            _conversation.AddNote($"Couldn't bring this session's later turns from the session library: {ex.Message}", NoteKind.Warning);
            return (true, null);
        }
    }

    /// <summary>
    /// The session's id as it starts: a new session's, or a copy's own. An agent that gives a copy its id only with its
    /// first turn (Claude Code) leaves the copy waiting for it, still the original's until then, so started again before
    /// that it's a copy again, not the original.
    /// </summary>
    private void TakeSessionId(IAgentSession session, AgentStart start)
    {
        if (!start.Fork)
        {
            if (session.SessionId is { } id)
            {
                State.SessionId = id;
            }
            State.ResumeAt = null;
            State.ResumeDropsTurn = null;
            return;
        }
        if (session.SessionId is not { } copy || copy == State.SessionId)
        {
            _forkAwaitingId = true;
            return;
        }
        // A copy that has its own session from the start: the original is left as it was.
        RecordSessionOrigin(State.SessionId, copy, isCopy: true);
        State.SessionId = copy;
        State.ForkOnNextStart = false;
        State.ResumeAt = null;
        State.ResumeDropsTurn = null;
        OnPropertyChanged(nameof(InfoRows));
        OnSyncSizeChanged();
    }

    /// <summary>What a copy says under its earlier conversation: how it was made, or that it's a copy.</summary>
    private string TakeForkNote()
    {
        var note = _forkNote ?? "Opened as a copy. The original session is left as it was.";
        _forkNote = null;
        return note;
    }

    /// <summary>
    /// The tab's agent wasn't found, so its session can't start: Deventry can open on another agent without it (DESIGN.md
    /// §11, "The start screen").
    /// </summary>
    internal void ShowAgentNotFound()
    {
        ErrorMessage = $"{Agent.Name} isn't set up";
        Status = TabStatus.Error;
        _conversation.AddNote($"Deventry hasn't found {Agent.Name}. Set it up in Settings → Agents → {Agent.Name}; then restart the tab.", NoteKind.Error);
    }

    /// <summary>The session it resumes is gone: the tab waits for <b>Start a new session</b> (DESIGN.md §9, "Old sessions").</summary>
    private void ShowSessionMissing()
    {
        _restoredTranscript = true;
        IsSessionMissing = true;
        ErrorMessage = "Its earlier conversation is gone";
        Status = TabStatus.Error;
    }

    /// <summary>
    /// The agent wants the user to sign in before the tab can start (<see cref="AgentSignInRequiredException"/>): the tab
    /// says where, and starts with its next message, or <b>Restart</b>, once they have (DESIGN.md §11, "Signing in").
    /// </summary>
    private void ShowSignInNeeded(AgentSignInRequiredException ex)
    {
        var body = $"{Agent.Name} needs you to sign in before this tab can start. Sign in from Settings → Agents → {Agent.Name}, or its line in the header, then restart the tab.";
        ErrorMessage = $"{Agent.Name} isn't signed in";
        Status = TabStatus.Error;
        _conversation.AddNote(body, NoteKind.Warning);
        _services.Loggers.CreateLogger("Tab").LogInformation(ex, "{Agent} wants a sign-in before the tab starts.", Agent.Name);
        _services.Notifications.Notify(Services.NotificationKind.ProcessError, DisplayName, body, Id);
        _shell.Announce($"{DisplayName}: {body}");
        Remote.OnTabFailed(this, body, needsSignIn: true);
    }

    /// <summary>
    /// A resumed tab's earlier conversation, which its agent keeps and hands back (DESIGN.md §9, "History"), shown as a
    /// transcript Deventry reads is (<see cref="RestoreTranscriptAsync"/>).
    /// </summary>
    /// <param name="note">What the tab says under it: resumed, picked up from another machine, or opened as a copy.</param>
    private async Task ReplayTurnsAsync(IReplaysConversation session, string note)
    {
        IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)> turns;
        try
        {
            turns = await session.ReadTurnsAsync(_closing.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _conversation.AddNote($"Couldn't read the earlier conversation: {ex.Message}", NoteKind.Warning);
            return;
        }
        Agents.IsReplaying = true;
        var todoListClosed = State.TodoListClosed;
        var recallPrompts = _recall.Count == 0;
        using (Items.DeferNotifications())
        {
            foreach (var (sessionEvent, time) in turns)
            {
                if (sessionEvent is PromptReplayed { Message: var prompt })
                {
                    var text = prompt.PromptText ?? "";
                    _conversation.ReplayUserMessage(text, [], time, prompt.Uuid);
                    if (recallPrompts)
                    {
                        _recall.Add(text);
                    }
                    continue;
                }
                _conversation.Replay(sessionEvent, time);
                ChangedFiles.Record(sessionEvent, live: false, time);
            }
        }
        RestoreChosenPlan();
        RestoreTodoListClosed(todoListClosed);
        ChangedFiles.ChangesRead();
        if (turns.Count > 0)
        {
            _titleRequested = true;
            _conversation.AddNote(note);
        }
    }
}
