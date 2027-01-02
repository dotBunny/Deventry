using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Remote;
using Deventry.Core.Threads;

namespace Deventry.App.ViewModels;

/// <summary>
/// A message a thread's Claude wants to send to a sub-thread, waiting for the user to let it go (DESIGN.md §18,
/// "Threads": <b>Ask before sending to sub-threads</b>).
/// </summary>
public sealed partial class ThreadSendApproval(string name, string message)
{
    public string Title { get; } = $"Send this to {name}?";

    public string Message { get; } = message;

    /// <summary>The sub-thread it would go to.</summary>
    public string Recipient { get; } = name;

    /// <summary>What the remote clients know it by (DESIGN.md §18, "Remote clients").</summary>
    internal string Id { get; } = $"thread-{Guid.NewGuid():N}"[..19];

    /// <summary>The remote client that answered it, when one did.</summary>
    internal string? AnsweredFrom { get; set; }

    /// <summary>True to send, false not to.</summary>
    internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [RelayCommand]
    private void Send() => Answer.TrySetResult(true);

    [RelayCommand]
    private void DontSend() => Answer.TrySetResult(false);
}

/// <summary>A sub-thread waiting on the user, in its thread's strip over the composer (DESIGN.md §18, "Threads").</summary>
/// <param name="permission">Its waiting permission prompt, which <b>Allow</b> and <b>Deny</b> answer from here; null for anything else.</param>
public sealed partial class WaitingSubThread(TabViewModel subThread, string text, PermissionItem? permission)
{
    public TabViewModel SubThread => subThread;

    public string Name => subThread.ShownName;

    /// <summary>What it asks, as its notification says it: "Allow this command? npm test". A private one's isn't said.</summary>
    public string Text => subThread.IsPrivate ? subThread.PrivateDetail : text;

    /// <summary>Not for a private one: allowing what can't be read would be a guess.</summary>
    public bool CanAnswer => permission is not null && !subThread.IsPrivate;

    [RelayCommand]
    private void Allow() => permission?.AllowCommand.Execute(null);

    [RelayCommand]
    private void Deny() => permission?.DenyCommand.Execute(null);
}

/// <summary>One of the group's threads, in a tab's <b>Assign to thread</b> submenu.</summary>
public sealed record ThreadMenuItem(TabViewModel Thread, IRelayCommand<TabViewModel> Assign)
{
    public string Name => Thread.ShownName;
}

/// <summary>
/// An agent in a thread's <b>New sub-thread with ▸</b> (DESIGN.md §18, "Agents side by side"): a sub-thread of it, the one
/// the thread's next <b>New sub-thread</b> starts ticked.
/// </summary>
public sealed record SubThreadAgentMenuItem(IAgentType Agent, bool IsNext, IAsyncRelayCommand<IAgentType> Open)
{
    public string Name => Agent.Name;

    public string IconKey => Agent.IconKey;
}

/// <summary>
/// Threads (DESIGN.md §18): a tab whose Claude hands work to other tabs in its group, its sub-threads, through Claude
/// Code's own <c>SendMessage</c>. A thread's hook delivers the messages, asks first when it should, and sends one report
/// once the sub-threads it messaged have finished; a sub-thread takes the messages and reports how its turns ended. The
/// shell keeps who belongs to which thread (<see cref="ShellViewModel"/>, <c>ShellViewModel.Threads.cs</c>).
/// </summary>
public sealed partial class TabViewModel
{
    /// <summary>How long Claude Code waits for the threads' hook: past the approval window, so Deventry always answers first.</summary>
    internal static readonly TimeSpan ThreadHookTimeout = ThreadMessages.ApprovalWindow + TimeSpan.FromMinutes(1);

    // ---- Who belongs where ----------------------------------------------------------------------------------------

    /// <summary>The tab is a thread: its sub-threads are other tabs in its group.</summary>
    public bool IsThread => State.IsThread;

    /// <summary>The thread this tab is a sub-thread of, or null.</summary>
    public TabViewModel? ThreadHead { get; private set; }

    public bool IsSubThread => ThreadHead is not null;

    /// <summary>A thread's sub-threads, in the order they joined it, which decides their names when two share one.</summary>
    public ObservableCollection<TabViewModel> SubThreads { get; } = [];

    /// <summary>A thread with sub-threads, which <b>Show with its sub-threads</b> puts beside it (DESIGN.md §18, "Split panes").</summary>
    public bool HasSubThreads => IsThread && SubThreads.Count > 0;

    /// <summary>
    /// Neither a thread nor a sub-thread, and its agent has a tool to send sub-threads messages with: it can become a
    /// thread. Threads don't nest.
    /// </summary>
    public bool CanMakeThread => !IsThread && !IsSubThread && Offers(AgentFeatures.Threads);

    /// <summary>
    /// <b>New sub-thread in a worktree</b>: a thread of an agent that makes worktrees, Claude Code, whose sub-thread starts
    /// Claude Code in one (DESIGN.md §4, "Worktree tabs").
    /// </summary>
    public bool OffersSubThreadsInWorktrees => IsThread && Offers(AgentFeatures.Worktrees);

    /// <summary>The thread asks the user before its Claude's message goes to a sub-thread.</summary>
    public bool AskBeforeSendingToSubThreads => State.AskBeforeSendingToSubThreads;

    /// <summary>The names the thread's Claude knows its sub-threads by, in <see cref="SubThreads"/>' order.</summary>
    internal IReadOnlyList<string> SubThreadNames => ThreadNames.Unique([.. SubThreads.Select(s => s.DisplayName)]);

    /// <summary>The group's threads this tab could join, for the menu.</summary>
    public IReadOnlyList<ThreadMenuItem> AssignableThreads => [.. _shell.ThreadsFor(this).Select(t => new ThreadMenuItem(t, AssignToThreadCommand))];

    public bool CanBeAssigned => _shell.ThreadsFor(this).Count > 0;

    /// <summary>The agents a thread's <b>New sub-thread with ▸</b> offers, the one <b>New sub-thread</b> starts ticked; none while only one can start.</summary>
    public IReadOnlyList<SubThreadAgentMenuItem> SubThreadAgents
    {
        get
        {
            if (!IsThread)
            {
                return [];
            }
            var next = _shell.SubThreadAgentFor(this);
            return [.. _shell.SubThreadAgentChoices().Select(agent => new SubThreadAgentMenuItem(agent, agent.Kind == next.Kind, NewSubThreadWithCommand))];
        }
    }

    public bool OffersSubThreadAgents => IsThread && _shell.SubThreadAgentChoices().Count > 0;

    /// <summary><b>New sub-thread</b>'s tip: the agent it starts.</summary>
    public string NewSubThreadTip => IsThread ? $"A new {_shell.SubThreadAgentFor(this).Name} tab in this folder, as this thread's sub-thread" : "";

    /// <summary>The agent the thread's next <b>New sub-thread</b> starts, from now: the one just chosen.</summary>
    internal void RememberSubThreadAgent(IAgentType agent)
    {
        if (State.SubThreadAgent == agent.Kind)
        {
            return;
        }
        State.SubThreadAgent = agent.Kind;
        OnPropertyChanged(nameof(SubThreadAgents));
        OnPropertyChanged(nameof(NewSubThreadTip));
        _services.SaveState();
    }

    [RelayCommand]
    private Task NewSubThreadWithAsync(IAgentType? agent) => agent is null ? Task.CompletedTask : _shell.NewSubThreadWithAsync(this, agent);

    /// <summary>The thread icon's tip on its row.</summary>
    public string ThreadTip => SubThreads.Count switch
    {
        0 => "A thread, with no sub-threads yet",
        1 => "A thread, with 1 sub-thread",
        var n => $"A thread, with {n} sub-threads",
    };

    /// <summary>On a thread's row while its sub-threads work, when nothing else needs saying: "Thread · 2 of 3 working".</summary>
    private string? ThreadRowDetail => IsThread && SubThreads.Count(s => s.IsWorking) is > 0 and var working
        ? $"Thread · {working} of {SubThreads.Count} working"
        : null;

    /// <summary>Called by the shell as the tab becomes a thread or stops being one.</summary>
    internal void SetIsThread(bool on)
    {
        State.IsThread = on;
        if (!on)
        {
            foreach (var approval in ThreadApprovals.ToArray())
            {
                approval.Answer.TrySetResult(false);
            }
        }
        ThreadRoleChanged();
        if (LacksThreadTool)
        {
            _ = RestartForThreadToolAsync();
        }
    }

    /// <summary>The tab became a thread, and its agent, which has the tool it needs only in a thread, starts again once its turn ends.</summary>
    private bool _restartForThreadTool;

    /// <summary>
    /// The tab is a thread whose running agent hasn't Deventry's tool for its messages: one that's given it only in a thread
    /// (<see cref="ClientTool.IsInUse"/>), as Antigravity is, and started before the tab was one.
    /// </summary>
    private bool LacksThreadTool => IsThread && _session is IHostsClientTools hosts && !hosts.ClientToolNames.Contains(ThreadMessages.ToolName);

    /// <summary>The launch was told the tab has a use for the tool, so an agent without it couldn't be given it.</summary>
    private static bool HasToolInUse(AgentLaunch launch) => launch.ClientTools.Any(tool => tool.IsInUse);

    /// <summary>
    /// Starts the agent again with the tool a thread's messages need, keeping its conversation and mode; one that's working,
    /// once its turn and those waiting have ended.
    /// </summary>
    /// <param name="afterTurn">The turn whose end asked for it: a turn started since then is running.</param>
    private async Task RestartForThreadToolAsync(int? afterTurn = null)
    {
        if (!LacksThreadTool || _closing.IsCancellationRequested)
        {
            _restartForThreadTool = false;
            return;
        }
        if (_starting is { IsCompleted: false })
        {
            // It looks again once it has started.
            return;
        }
        if (IsWorking || IsInTurn || _awaitingReply.Count > 0 || afterTurn is { } turn && turn != _turnsStarted || Items.OfType<UserMessageItem>().Any(m => m.IsQueued))
        {
            if (!_restartForThreadTool && afterTurn is null)
            {
                _conversation.AddNote($"{AgentShortName} can message sub-threads once this turn ends, when it starts again.");
            }
            _restartForThreadTool = true;
            return;
        }
        _restartForThreadTool = false;
        var mode = _session?.PermissionMode;
        var unread = IsUnread;
        Status = TabStatus.Starting;
        // A message sent meanwhile waits for this start, rather than starting another.
        _starting = RestartAsync();
        await WaitForStartAsync(_starting);

        async Task RestartAsync()
        {
            await StopSessionAsync(interruptTurn: false);
            await StartAsync(mode, mustMatch: false);
            if (_session is null || Status == TabStatus.Error)
            {
                return;
            }
            if (unread && !IsShown && Status == TabStatus.Idle)
            {
                Status = TabStatus.Unread;
            }
            if (!LacksThreadTool)
            {
                _conversation.AddNote($"Started {Agent.Name} again, so it can message this thread's sub-threads.");
            }
        }
    }

    /// <summary>Called by the shell as the tab joins a thread or leaves it.</summary>
    internal void SetThreadHead(TabViewModel? head)
    {
        ThreadHead = head;
        State.ThreadId = head?.Id;
        _threadReply = null;
        ThreadRoleChanged();
    }

    private void ThreadRoleChanged()
    {
        OnPropertyChanged(nameof(IsThread));
        OnPropertyChanged(nameof(OffersSubThreadsInWorktrees));
        OnPropertyChanged(nameof(ThreadHead));
        OnPropertyChanged(nameof(IsSubThread));
        OnPropertyChanged(nameof(IsFoldedAway));
        OnPropertyChanged(nameof(CanMakeThread));
        OnPropertyChanged(nameof(SubThreadAgents));
        OnPropertyChanged(nameof(OffersSubThreadAgents));
        OnPropertyChanged(nameof(NewSubThreadTip));
        OnPropertyChanged(nameof(AskBeforeSendingToSubThreads));
        SubThreadsChanged();
        _services.SaveState();
    }

    /// <summary>The group's threads changed: the <b>Assign to thread</b> submenu follows.</summary>
    internal void ThreadMenuChanged()
    {
        OnPropertyChanged(nameof(AssignableThreads));
        OnPropertyChanged(nameof(CanBeAssigned));
        OnPropertyChanged(nameof(SubThreadAgents));
        OnPropertyChanged(nameof(OffersSubThreadAgents));
        OnPropertyChanged(nameof(NewSubThreadTip));
    }

    [RelayCommand]
    private void AssignToThread(TabViewModel? head)
    {
        if (head is not null)
        {
            _shell.AssignToThread(this, head);
        }
    }

    [RelayCommand]
    private void ToggleAskBeforeSendingToSubThreads()
    {
        State.AskBeforeSendingToSubThreads = !State.AskBeforeSendingToSubThreads;
        OnPropertyChanged(nameof(AskBeforeSendingToSubThreads));
        _services.SaveState();
    }

    /// <summary>A sub-thread joins this thread.</summary>
    internal void AttachSubThread(TabViewModel subThread)
    {
        SubThreads.Add(subThread);
        subThread.PropertyChanged += OnSubThreadChanged;
        SubThreadsChanged();
    }

    /// <summary>A sub-thread leaves this thread; if the thread waited on it, its report says how.</summary>
    internal void DetachSubThread(TabViewModel subThread, SubThreadOutcome outcome)
    {
        var name = NameOf(subThread);
        subThread.PropertyChanged -= OnSubThreadChanged;
        SubThreads.Remove(subThread);
        if (name is not null)
        {
            OnSubThreadFinished(subThread, new SubThreadReport(name, outcome, null));
        }
        SubThreadsChanged();
    }

    /// <summary>The name a sub-thread goes by in this thread; null for a tab that isn't one of its sub-threads.</summary>
    internal string? NameOf(TabViewModel subThread) =>
        SubThreads.IndexOf(subThread) is >= 0 and var index ? SubThreadNames[index] : null;

    private void OnSubThreadChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Status) && sender is TabViewModel { Status: TabStatus.NeedsInput })
        {
            // A sub-thread waiting on the user comes out from under its collapsed thread (DESIGN.md §4, "Sidebar").
            ExpandRows();
        }
        if (e.PropertyName is nameof(Status) or nameof(ShownName) or nameof(RowsUrgency))
        {
            SubThreadsChanged();
        }
    }

    private void SubThreadsChanged()
    {
        OnPropertyChanged(nameof(HasSubThreads));
        OnPropertyChanged(nameof(WaitingSubThreads));
        OnPropertyChanged(nameof(HasThreadStrip));
        OnPropertyChanged(nameof(ThreadTip));
        OnPropertyChanged(nameof(RowDetail));
        RowsUnderChanged();
    }

    // ---- A thread's hook on SendMessage ---------------------------------------------------------------------------

    /// <summary>Messages the thread's Claude wants to send, waiting for the user (<see cref="AskBeforeSendingToSubThreads"/>).</summary>
    public ObservableCollection<ThreadSendApproval> ThreadApprovals { get; } = [];

    /// <summary>The sub-threads this thread waits on: it messaged them, and they haven't finished.</summary>
    private readonly HashSet<TabViewModel> _awaitedSubThreads = [];

    /// <summary>What the sub-threads it waited on said, for the report.</summary>
    private readonly List<SubThreadReport> _subThreadReports = [];

    /// <summary>The gate every tab's launch has on the agent's own <c>SendMessage</c>, with a timeout past the approval window.</summary>
    private ToolGate ThreadGate() => new(ToolGateKind.ThreadMessage, OnSendMessageAsync, ThreadHookTimeout);

    /// <summary>
    /// The agent calls its own <c>SendMessage</c> (Claude Code's). For one of this thread's sub-threads, Deventry delivers
    /// the message itself, after asking when it should, and stops the agent's own delivery; anything else goes on as it
    /// would. Called off the UI thread.
    /// </summary>
    private async Task<GateDecision> OnSendMessageAsync(PendingToolCall pending, CancellationToken cancellationToken) =>
        SendMessageCall.From(pending) is { } call && await SendToSubThreadAsync(call, readsAsError: true, cancellationToken) is { } answer
            ? GateDecision.Deny(answer)
            : GateDecision.Allow;

    /// <summary>
    /// Deventry's own tool for a thread's messages (DESIGN.md §18, "Threads"), for an agent without one of its own, such as
    /// Codex: it goes as Claude Code's <c>SendMessage</c> does at its gate.
    /// </summary>
    private ClientTool ThreadClientTool() => new(ThreadMessages.ToolName, ThreadMessages.ToolDescription, ThreadMessages.ToolParameters(), OnThreadToolCallAsync) { IsInUse = IsThread };

    /// <summary>The agent calls Deventry's own tool for a thread's messages. Called off the UI thread.</summary>
    private async Task<ClientToolAnswer> OnThreadToolCallAsync(ClientToolCall call, CancellationToken cancellationToken)
    {
        if (SendMessageCall.FromArguments(call.Arguments) is not { } send)
        {
            return new("Not sent: say which sub-thread it's for, as `to`.", false);
        }
        if (await SendToSubThreadAsync(send, readsAsError: false, cancellationToken, call.Budget) is { } answer)
        {
            return new(answer, ThreadMessages.IsDeliveryAnswer(answer));
        }
        return new(ThreadMessages.NoSuchSubThread(send.To, await OnUiThreadAsync(() => IsThread ? SubThreadNames : [])), false);
    }

    /// <summary>
    /// A message to one of this thread's sub-threads, which Deventry delivers itself, after asking when it should: what
    /// the agent is told of it. Null when <see cref="SendMessageCall.To"/> isn't one of them.
    /// </summary>
    /// <param name="budget">How long the agent waits for the answer, when that's less than the user has to give theirs.</param>
    private async Task<string?> SendToSubThreadAsync(SendMessageCall call, bool readsAsError, CancellationToken cancellationToken, TimeSpan? budget = null)
    {
        var found = await OnUiThreadAsync(() => FindSubThread(call.To));
        if (found is not var (subThread, name))
        {
            return null;
        }
        if (call.Message.Trim().Length == 0)
        {
            return ThreadMessages.NoSubscriptionNeeded(name);
        }
        if (await OnUiThreadAsync(() => AskBeforeSendingToSubThreads))
        {
            var approval = await OnUiThreadAsync(() => ShowApproval(name, call.Message));
            var outlivesCall = budget < ThreadMessages.ApprovalWindow;
            bool? send;
            try
            {
                send = await approval.Answer.Task.WaitAsync(outlivesCall ? budget!.Value : ThreadMessages.ApprovalWindow, _services.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException) when (outlivesCall)
            {
                // Counted before the agent hears, whose turn can end with it.
                await OnUiThreadAsync(() => _undecidedSends.Add(approval));
                _ = SendOnceAnsweredAsync(approval, subThread, name, call.Message);
                return ThreadMessages.StillAsking(name);
            }
            catch (TimeoutException)
            {
                send = null;
            }
            catch
            {
                _services.Dispatcher.Post(() => ResolveApproval(approval));
                throw;
            }
            _services.Dispatcher.Post(() => ResolveApproval(approval));
            if (send != true)
            {
                return send is null ? ThreadMessages.NotAnswered(name) : ThreadMessages.Declined(name);
            }
        }
        var waits = await OnUiThreadAsync(() => SubThreads.Contains(subThread) ? Deliver(subThread, call.Message) : (bool?)null);
        return waits is { } busy ? ThreadMessages.Delivered(name, busy, readsAsError) : ThreadMessages.Gone(name);
    }

    /// <summary>Messages whose card outlived the call that sent them: they go, or the agent hears they didn't, once the user says.</summary>
    private readonly HashSet<ThreadSendApproval> _undecidedSends = [];

    /// <summary>
    /// The user answers a message whose agent couldn't wait any longer: it's delivered, or its refusal goes back as a
    /// sub-thread's result does, with the others' when the thread waits on any.
    /// </summary>
    private async Task SendOnceAnsweredAsync(ThreadSendApproval approval, TabViewModel subThread, string name, string message)
    {
        var send = await approval.Answer.Task.ConfigureAwait(false);
        _services.Dispatcher.Post(() =>
        {
            ResolveApproval(approval);
            if (!_undecidedSends.Remove(approval))
            {
                // No longer a thread: nobody waits to hear.
                return;
            }
            if (send && SubThreads.Contains(subThread))
            {
                Deliver(subThread, message);
                return;
            }
            _subThreadReports.Add(new SubThreadReport(name, send ? SubThreadOutcome.Detached : SubThreadOutcome.NotSent, null));
            ReportOnceFinished();
        });
    }

    /// <summary>The tool that sends to a sub-thread, as the tab's agent knows it.</summary>
    private string ThreadTool => Agent.ThreadTool;

    /// <summary>The sub-thread <paramref name="recipient"/> names, and its name; null when this isn't a thread or none does.</summary>
    private (TabViewModel SubThread, string Name)? FindSubThread(string recipient)
    {
        if (!IsThread)
        {
            return null;
        }
        var names = SubThreadNames;
        return ThreadNames.Find(names, recipient) is { } index ? (SubThreads[index], names[index]) : null;
    }

    /// <summary>Runs <paramref name="work"/> on the UI thread, where the tabs are, and gives back its result.</summary>
    private Task<T> OnUiThreadAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Dispatcher.Post(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    /// <summary>The card over the composer: the tab waits on the user, as for a permission prompt.</summary>
    private ThreadSendApproval ShowApproval(string name, string message)
    {
        var approval = new ThreadSendApproval(name, message);
        ThreadApprovals.Add(approval);
        OnPropertyChanged(nameof(HasThreadStrip));
        _waitingOnUser.Add(approval);
        _checkIns.SetWaitingOnUser(true);
        UpdateStatus();
        var remote = ToRemotePrompt(approval);
        var body = RemoteMessages.PromptLine(remote, AgentShortName);
        _services.Notifications.Notify(NotificationKind.NeedsInput, DisplayName, body, Id);
        _shell.Announce($"{DisplayName}: {body}");
        Remote.OnPromptWaiting(this, remote);
        return approval;
    }

    private void ResolveApproval(ThreadSendApproval approval)
    {
        ThreadApprovals.Remove(approval);
        OnPropertyChanged(nameof(HasThreadStrip));
        PermissionResolved(approval);
        OnApprovalResolvedForRemote(approval);
    }

    /// <summary>Hands the message to <paramref name="subThread"/>, and waits on it. Returns whether it waits for its turn to end.</summary>
    private bool Deliver(TabViewModel subThread, string message)
    {
        _awaitedSubThreads.Add(subThread);
        return subThread.ReceiveFromThread(this, message);
    }

    /// <summary>
    /// The thread closes or stops being one: it waits on none of its sub-threads any more, and gets no report, which
    /// would start a turn for nothing.
    /// </summary>
    internal void ForgetSubThreadWork()
    {
        _awaitedSubThreads.Clear();
        _undecidedSends.Clear();
        _subThreadReports.Clear();
    }

    /// <summary>
    /// A sub-thread finished what this thread sent it, or left, or closed. Once none is waited on any more, the thread
    /// gets one report.
    /// </summary>
    internal void OnSubThreadFinished(TabViewModel subThread, SubThreadReport report)
    {
        if (!_awaitedSubThreads.Remove(subThread))
        {
            return;
        }
        _subThreadReports.Add(report);
        ReportOnceFinished();
    }

    /// <summary>The one report, unless a sub-thread is still at work or a message to one still waits for the user.</summary>
    private void ReportOnceFinished()
    {
        if (_awaitedSubThreads.Count > 0 || _undecidedSends.Count > 0)
        {
            return;
        }
        var text = ThreadMessages.Report(_subThreadReports);
        _subThreadReports.Clear();
        // Into the thread's turn if it's working, as a check-in goes; otherwise as its next turn.
        var stamp = NewStamp(fromUser: false);
        var card = _conversation.AddUserMessage(text, label: "From the sub-threads", isFromThread: true);
        card.SentId = stamp.Uuid;
        if (HoldForCredits(card, new PendingMessage(text, [], null, stamp)))
        {
            return;
        }
        card.IsQueued = IsInTurn;
        _ = SendRawAsync(text, stamp: stamp);
    }

    // ---- A sub-thread's side --------------------------------------------------------------------------------------

    /// <summary>Messages from the thread handed to Claude Code since the last turn ended: the next end reports on them.</summary>
    private int _threadMessagesSent;

    /// <summary>How the sub-thread's last turn for the thread ended, while more of the thread's messages wait.</summary>
    private SubThreadReport? _threadReply;

    /// <summary>
    /// A message from <paramref name="head"/>: labeled with who it's from, and sent at once, or held until the turn
    /// ends when the tab is busy (DESIGN.md §5, "Queued messages"). Claude reads who it's from and where its reply goes.
    /// Returns whether it waits.
    /// </summary>
    internal bool ReceiveFromThread(TabViewModel head, string message)
    {
        var text = ThreadMessages.ForSubThread(head.DisplayName, message);
        var stamp = NewStamp(fromUser: false);
        var card = _conversation.AddUserMessage(message, label: $"From the thread {head.DisplayName}", isFromThread: true);
        card.SentId = stamp.Uuid;
        if (HoldForCredits(card, new PendingMessage(text, [], null, stamp)))
        {
            return true;
        }
        if (IsWorking || IsInTurn)
        {
            Hold(card, new PendingMessage(text, [], null, stamp));
            return true;
        }
        _threadMessagesSent++;
        _ = SendRawAsync(text, stamp: stamp);
        return false;
    }

    /// <summary>A held message goes to Claude Code: one from the thread counts toward the report.</summary>
    private void OnHeldMessageSent(UserMessageItem card)
    {
        if (card.IsFromThread)
        {
            _threadMessagesSent++;
        }
    }

    private bool HoldsThreadMessages => _held.Any(h => h.Card.IsFromThread);

    /// <summary>
    /// A turn ended. If it ran messages from the thread, how it ended goes to the thread, once no more of its messages
    /// wait here.
    /// </summary>
    private void OnTurnEndedForThread(ResultMessage result)
    {
        if (_threadMessagesSent == 0)
        {
            return;
        }
        _threadMessagesSent = 0;
        var name = ThreadHead?.NameOf(this) ?? DisplayName;
        _threadReply = result.Outcome == TurnOutcome.Stopped
            ? new SubThreadReport(name, SubThreadOutcome.Stopped, LastReplyForThread())
            : result.Outcome == TurnOutcome.Failed
                ? new SubThreadReport(name, SubThreadOutcome.Failed, null, result.Result?.Trim())
                : new SubThreadReport(name, SubThreadOutcome.Finished, result.Result?.Trim());
        if (!HoldsThreadMessages)
        {
            ReportToThread();
        }
    }

    /// <summary>
    /// The thread's work here may have ended without a turn ending it (Stop or Cancel took its messages back, or Claude
    /// Code exited): if the thread waits on this tab and nothing of its is under way or waiting here, it hears how.
    /// </summary>
    private void OnThreadWorkEnded(SubThreadOutcome outcome, string? error = null)
    {
        if (_threadMessagesSent > 0 || HoldsThreadMessages || ThreadHead is not { } head || !head._awaitedSubThreads.Contains(this))
        {
            return;
        }
        _threadReply ??= new SubThreadReport(head.NameOf(this) ?? DisplayName, outcome, LastReplyForThread(), error);
        ReportToThread();
    }

    private void ReportToThread()
    {
        if (_threadReply is { } report && ThreadHead is { } head)
        {
            head.OnSubThreadFinished(this, report);
        }
        _threadReply = null;
    }

    /// <summary>The last reply after the thread's last message, for a turn that stopped before its end.</summary>
    private string? LastReplyForThread()
    {
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            switch (Items[i])
            {
                case AssistantTextItem reply when reply.Text.Trim().Length > 0:
                    return reply.Text.Trim();
                case UserMessageItem { IsFromThread: true }:
                    return null;
            }
        }
        return null;
    }

    // ---- The strip over the composer ------------------------------------------------------------------------------

    /// <summary>The thread's sub-threads that wait on the user, each with what it asks.</summary>
    public IReadOnlyList<WaitingSubThread> WaitingSubThreads =>
        [.. SubThreads.Where(s => s.Status == TabStatus.NeedsInput).Select(s => new WaitingSubThread(s, s.WaitingText, s.WaitingPrompt as PermissionItem))];

    /// <summary>The strip shows: a message waits to be let go, or a sub-thread waits on the user.</summary>
    public bool HasThreadStrip => ThreadApprovals.Count > 0 || SubThreads.Any(s => s.Status == TabStatus.NeedsInput);

    /// <summary>What the tab waits on the user for, as its notification says it.</summary>
    internal string WaitingText => WaitingPrompt is { } prompt
        ? PromptText(prompt)
        : ThreadApprovals.FirstOrDefault() is { } approval ? approval.Title : "Waiting for you.";

    [RelayCommand]
    private void GoToSubThread(WaitingSubThread? waiting)
    {
        if (waiting is not null)
        {
            _shell.SelectTab(waiting.SubThread.Id);
        }
    }

    // ---- What the thread's Claude is told --------------------------------------------------------------------------

    /// <summary>
    /// The note on threads for the user's next message: the sub-threads, when they changed since the last one, or that
    /// the tab is no longer a thread. Null when there's nothing new to say.
    /// </summary>
    private string? TakeThreadNote()
    {
        if (LacksThreadTool)
        {
            // Said once it has the tool the note names.
            return null;
        }
        if (IsThread)
        {
            var names = SubThreadNames;
            var roster = string.Join("\n", names);
            if (State.ThreadNote == roster)
            {
                return null;
            }
            State.ThreadNote = roster;
            _services.SaveState();
            return ThreadMessages.Note(names, ThreadTool);
        }
        if (State.ThreadNote is null)
        {
            return null;
        }
        State.ThreadNote = null;
        _services.SaveState();
        return ThreadMessages.NoLongerAThreadFor(ThreadTool);
    }

    /// <summary>A message that carried a note was taken back: the next one carries it again.</summary>
    private void ThreadNoteTakenBack() => State.ThreadNote = IsThread ? null : "";
}
