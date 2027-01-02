using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Core.Acp;

/// <summary>
/// One tab's agent over the Agent Client Protocol (DESIGN.md §18, "How it's built: Antigravity"): its endpoint's process and
/// conversation. ACP streams a reply as chunks, and replays a loaded session's conversation before it answers
/// <c>session/load</c>, which <see cref="ReadTurnsAsync"/> hands back. An agent's session derives from it and says what's its
/// own: what it asks of the client, its tools, models and options, its subagents, and how its turns fail. From GitHub Copilot
/// CLI support by Nick Helish (pull request #152).
/// </summary>
/// <remarks>
/// The constructor starts reading, so a derived session sets what its overrides read in field initializers, which run first.
/// </remarks>
public abstract class AcpSession : IAgentSession, IReplaysConversation
{
    /// <summary>How long the agent is quiet, with no turn open, before what it said is taken as whole.</summary>
    internal static readonly TimeSpan QuietAfterTurn = TimeSpan.FromSeconds(1);

    protected static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    protected static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private readonly IClaudeTransport _transport;
    private readonly TimeProvider _time;
    private readonly AcpRpc _rpc;
    private readonly Channel<SessionEvent> _events = Channel.CreateUnbounded<SessionEvent>(new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _readLoop;
    private readonly ConcurrentDictionary<string, ElicitationRequest> _elicitations = new(StringComparer.Ordinal);
    // The cards waiting for the user that the agent waits for too: Stop answers them cancelled, as ACP requires, and an exit
    // drops them.
    private readonly ConcurrentDictionary<string, PermissionRequest> _pendingRequests = new(StringComparer.Ordinal);

    // The turn, its state and its messages are read and changed in one step, by the caller, the prompts' ends, the read loop
    // and the quiet timer: all under this lock.
    private readonly Lock _turnLock = new();
    private volatile SessionState _state = SessionState.Starting;
    private int _prompts;
    private readonly List<OutgoingMessage> _waiting = [];
    // The agent refused a message for now: none goes until it has got further, which each answer and each finished call is.
    private bool _isHeldBack;
    private int _progress;
    // The results of calls whose subagents work on, for the turn's end.
    private readonly List<(JsonObject Update, UserMessage Result)> _held = [];
    private readonly StringBuilder _message = new();
    private string? _messageId;
    private string? _lastMessageId;
    private string? _lastReply;
    private string? _turnFailure;
    private UsageCounts? _turnCounts;
    private long _turnStarted;
    private ITimer? _quiet;

    private string? _workingDirectory;
    private volatile string? _mode;
    private volatile string? _model;
    // The model a new session starts on without one chosen; a loaded session reports its own instead.
    private string? _defaultModel;
    private volatile string? _effort;
    // The config options, the effort levels and the defaults are read and replaced together, from the read loop and from
    // requests' answers: under this lock.
    private readonly Lock _configLock = new();
    // ACP can publish a whole replacement before session/new hands back the id, or during session/load's replay.
    private readonly Dictionary<string, IReadOnlyList<SlashCommandInfo>> _startingCommands = new(StringComparer.Ordinal);
    private volatile FrozenSet<string> _configOptionIds = FrozenSet<string>.Empty;
    private readonly Dictionary<string, string[]> _effortLevels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _defaultEfforts = new(StringComparer.Ordinal);
    private volatile ContextUsage _context = new(0, 0, 0, null, false, []);
    // The calls without a result yet, as shown, for the permission requests that ask about them.
    private readonly ConcurrentDictionary<string, (string Name, ToolCall Call, JsonObject Input)> _toolCalls = new(StringComparer.Ordinal);
    private volatile string? _loadingSession;
    private readonly ConcurrentQueue<JsonObject> _replay = new();
    private IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)> _replayed = [];
    private readonly List<IAsyncDisposable> _owned = [];
    private int _unknownMessageCount;
    private int _protocolErrorCount;
    private int _disposed;

    /// <param name="subagents">How the agent marks its subagents' updates; none for an agent without any.</param>
    protected AcpSession(IAgentType agent, IClaudeTransport transport, TimeProvider timeProvider, ILogger? logger = null, AcpSubagents? subagents = null)
    {
        Agent = agent;
        Logger = logger ?? NullLogger.Instance;
        Subagents = subagents ?? new AcpSubagents();
        _transport = transport;
        _time = timeProvider;
        _rpc = new AcpRpc(agent.Name, transport.SendAsync, timeProvider);
        _readLoop = Task.Run(ReadLoopAsync);
    }

    /// <summary>A message on its way to the agent, or waiting until it can be taken.</summary>
    /// <param name="IsTold">Its card knows it went: the agent refused it since, and it's on its way again.</param>
    /// <param name="SentAt">How far the agent had got (<see cref="_progress"/>) as it went.</param>
    private sealed record OutgoingMessage(string? Id, string Text, JsonArray Prompt, bool IsTold = false, int SentAt = 0);

    public IAgentType Agent { get; }

    protected ILogger Logger { get; }

    /// <summary>The live session's subagents. Under the turn's lock, which the overrides the read loop calls already have.</summary>
    protected AcpSubagents Subagents { get; }

    /// <summary>Cancelled as the session is disposed.</summary>
    protected CancellationToken Lifetime => _lifetime.Token;

    public ChannelReader<SessionEvent> Events => _events.Reader;

    public bool ShowsElicitations { get; set; }

    public SessionState State => _state;

    public TimeProvider Time => _time;

    public InitializeResult? Initialization { get; private set; }

    public string? SessionId { get; private set; }

    public string? Model => _model;

    public virtual string? Effort => _effort;

    /// <summary>The modes the agent offered as the session started, by their ids.</summary>
    public IReadOnlyList<string> AvailableModes { get; private set; } = [];

    public string? PermissionMode => _mode;

    public string? Version { get; private set; }

    public StartupFailure? StartupFailure => null;

    public int? ProcessId => _transport.ProcessId;

    public int UnknownMessageCount => _unknownMessageCount;

    public int ProtocolErrorCount => _protocolErrorCount;

    public Task Completion => _readLoop;

    // ---- What's the agent's own ------------------------------------------------------------------------------------------

    /// <summary>The program, as what it can't do is said: <i>GitHub Copilot CLI</i>.</summary>
    protected abstract string Program { get; }

    /// <summary>An ACP <c>ToolCall</c>, an update's or a permission request's, as Deventry's: its name, what it does and its input.</summary>
    protected abstract (string Name, ToolCall Call, JsonObject Input) Classify(JsonObject toolCall);

    /// <summary>The models a session offers, from the answer that started it.</summary>
    protected abstract IReadOnlyList<ModelInfo> ModelsFrom(JsonObject started, string? defaultModel);

    /// <summary>The ids the agent's effort goes by among its config options, the first it has being the one.</summary>
    protected abstract IReadOnlyList<string> EffortOptions { get; }

    /// <summary>It needs the user to sign in first.</summary>
    protected virtual AgentSignInRequiredException SignInRequired(Exception inner) => new($"{Program} needs you to sign in.", inner);

    /// <summary>What Deventry can do for the agent, as <c>initialize</c> says it.</summary>
    protected virtual JsonObject ClientCapabilities() => new() { ["elicitation"] = new JsonObject { ["form"] = new JsonObject() } };

    /// <summary>Once <c>initialize</c> answered, before the session starts.</summary>
    protected virtual Task InitializedAsync(JsonObject initialized, AcpStartOptions options, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The model a session started on.</summary>
    protected virtual string? CurrentModelOf(JsonObject started) => started.GetObject("models")?.GetString("currentModelId");

    /// <summary>The agent's version, from its <c>initialize</c> answer.</summary>
    protected virtual string? VersionIn(JsonObject initialized) => initialized.GetObject("agentInfo")?.GetString("version");

    /// <summary>The mode a session started in, by its id; null when the agent doesn't say, and the mode asked for is taken as its.</summary>
    protected virtual string? StartingModeOf(JsonObject started) => started.GetObject("modes")?.GetString("currentModeId");

    /// <summary>The modes a session can be set to, by their ids, for an agent that doesn't list them as it starts; null to read its list.</summary>
    protected virtual IReadOnlyList<string>? ModesOf(JsonObject started) => null;

    /// <summary>Whether a model's effort is a config option, which can change as the session goes.</summary>
    protected virtual bool TakesEffort(string? model) => true;

    /// <summary>A level the effort can be set to.</summary>
    protected virtual bool IsEffortLevel(string? level) => !string.IsNullOrWhiteSpace(level);

    /// <summary>A message sent during a turn goes into it; without, it waits for the turn to end.</summary>
    protected virtual bool TakesMessagesDuringTurn => false;

    /// <summary>The agent refused a message during a turn only for now, such as while a permission waits: it's sent again.</summary>
    protected virtual bool IsRefusedForNow(AcpRequestException refusal) => false;

    /// <summary>What a chunk of the reply says went wrong, for an agent that reports a failed turn in its reply; null for a reply.</summary>
    protected virtual string? FailureIn(string text) => null;

    /// <summary>A turn's tokens, from its <c>usage</c>.</summary>
    protected virtual UsageCounts CountsFrom(JsonObject usage) => new(
        usage["inputTokens"].AsWholeNumber() ?? 0,
        usage["outputTokens"].AsWholeNumber() ?? 0,
        usage["cachedWriteTokens"].AsWholeNumber() ?? 0,
        usage["cachedReadTokens"].AsWholeNumber() ?? 0,
        0);

    /// <summary>A loaded session's prompts come back whole, one to a chunk, rather than in several.</summary>
    protected virtual bool PromptsComeWhole => false;

    /// <summary>The point a copy can go on from at a message of the agent's, by its id; null for an agent without copies.</summary>
    protected virtual string? PointAt(string? messageId) => null;

    /// <summary>
    /// The point a copy can go on from once a call of the session's own has its result, for a turn that ends without a reply,
    /// from the id of the agent's last message before it; null for none.
    /// </summary>
    protected virtual string? PointAfterCall(string? lastMessageId) => null;

    /// <summary>A notification that isn't ACP's own. False for one it doesn't know. Under the turn's lock.</summary>
    protected virtual bool HandleNotification(string method, JsonObject parameters) => false;

    /// <summary>A request of the agent's that isn't ACP's own, or that the agent uses its own way. False leaves it to ACP's handling.</summary>
    protected virtual bool HandleRequest(JsonNode id, string method, JsonObject parameters) => false;

    /// <summary>A finished call's change to a file, for an agent that gives the file whole before and after; null otherwise.</summary>
    protected virtual WholeFileChange? ChangeIn(JsonObject update) => null;

    /// <summary>A call finished, with its last update. Under the turn's lock.</summary>
    protected virtual void CallFinished(JsonObject update, ToolCall? call)
    {
    }

    /// <summary>A prompt is about to go to the agent, from the user or Deventry. Under the turn's lock.</summary>
    protected virtual void PromptSending()
    {
    }

    /// <summary>A turn is ending, as <paramref name="outcome"/> says: what goes before its end. Under the turn's lock.</summary>
    protected virtual void TurnEnding(TurnOutcome outcome)
    {
    }

    /// <summary>A turn ended, and the session is idle.</summary>
    protected virtual void TurnEnded(TurnOutcome outcome)
    {
    }

    /// <summary>The session's commands changed.</summary>
    protected virtual void CommandsChanged()
    {
    }

    /// <summary>
    /// Starts the session, or loads <see cref="AcpStartOptions.Resume"/>: the answer, as <c>session/new</c>'s.
    /// <paramref name="parameters"/> are the two's own, its folder and MCP servers.
    /// </summary>
    protected virtual Task<JsonObject> OpenAsync(JsonObject initialized, AcpStartOptions options, JsonObject parameters, CancellationToken cancellationToken) =>
        options.Resume is { Length: > 0 } resume
            ? LoadAsync(initialized, resume, parameters, cancellationToken)
            : RequestAsync("session/new", parameters, StartTimeout, cancellationToken);

    /// <summary>MCP servers of Deventry's for the session.</summary>
    protected virtual JsonArray McpServers(AcpStartOptions options) => [];

    /// <summary>The agent said it can't do something to a session that isn't there any more.</summary>
    private static bool IsMissing(AcpRequestException ex) => ex.Code == AcpRequestException.ResourceNotFound;

    // ---- Starting --------------------------------------------------------------------------------------------------------

    /// <summary>Disposes <paramref name="resource"/> with the session.</summary>
    public void Own(IAsyncDisposable resource) => _owned.Add(resource);

    /// <summary>
    /// Initializes ACP, then starts a new session or loads <see cref="AcpStartOptions.Resume"/>, and sets the model, effort
    /// and mode the agent didn't start on.
    /// </summary>
    protected async Task StartSessionAsync(AcpStartOptions options, CancellationToken cancellationToken)
    {
        _workingDirectory = options.WorkingDirectory;
        _mode = Agent.Modes.NormalizeMode(options.Mode);
        _model = options.Model;
        if (TakesEffort(options.Model))
        {
            _effort = options.Effort;
        }

        var initialized = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = 1,
            ["clientInfo"] = new JsonObject { ["name"] = "deventry", ["title"] = "Deventry", ["version"] = options.ClientVersion },
            ["clientCapabilities"] = ClientCapabilities(),
        }, StartTimeout, cancellationToken).ConfigureAwait(false);
        Version = VersionIn(initialized);
        await InitializedAsync(initialized, options, cancellationToken).ConfigureAwait(false);

        var parameters = new JsonObject { ["cwd"] = options.WorkingDirectory, ["mcpServers"] = McpServers(options) };
        JsonObject started;
        try
        {
            started = await OpenAsync(initialized, options, parameters, cancellationToken).ConfigureAwait(false);
        }
        catch (AcpRequestException ex) when (ex.Code == AcpRequestException.AuthRequired || ex.Message.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
        {
            throw SignInRequired(ex);
        }
        catch (AcpRequestException ex) when (options.Resume is { } gone && IsMissing(ex))
        {
            throw new AgentSessionMissingException(gone, $"{Agent.Name} couldn't find its earlier conversation: {ex.Message}", ex);
        }

        SessionId = started.GetString("sessionId") ?? options.Resume
            ?? throw new InvalidDataException($"{Agent.Name}'s answer to session/new had no session id.");
        _mode = StartingModeOf(started) ?? _mode;
        var currentModel = CurrentModelOf(started);
        _model = currentModel ?? _model;
        if (options.Resume is null)
        {
            _defaultModel = currentModel;
        }
        else
        {
            _replayed = Replayed(_replay, _model, NewSubagents());
        }
        AvailableModes = ModesOf(started) ?? started.GetObject("modes")?.GetArray("availableModes")?.OfType<JsonObject>()
            .Select(mode => mode.GetString("id"))
            .OfType<string>()
            .ToArray() ?? (_mode is { } currentMode ? [currentMode] : []);
        lock (_configLock)
        {
            var commands = _startingCommands.GetValueOrDefault(SessionId);
            _startingCommands.Clear();
            CommandsReported = commands is not null || started.GetArray("commands") is not null;
            Initialization = new InitializeResult(
                ModelsFrom(started, _defaultModel),
                commands ?? CommandsFrom(started.GetArray("commands")),
                new AccountInfo(null, null, null, null, null),
                _mode,
                started);
        }
        // A new session started without an effort is at its model's own default; a loaded one is at the effort it was left on.
        ApplyConfigOptions(started.GetArray("configOptions"), learnDefault: options.Resume is null && options.Effort is null);

        if (options.Model is { Length: > 0 } model && model != _model && !await SetConfigOptionAsync("model", model, cancellationToken).ConfigureAwait(false))
        {
            _model = model;
        }
        if (TakesEffort(options.Model) && TakesEffort(_model) && options.Effort is { Length: > 0 } effort
            && EffortConfigId is not null && effort != _effort && OffersEffort(_model, effort))
        {
            try
            {
                await SetEffortAsync(effort, cancellationToken).ConfigureAwait(false);
            }
            catch (AcpRequestException ex)
            {
                // The tab still starts, at the effort the agent reports, which is what it shows.
                Logger.LogWarning(ex, "{Agent} didn't take the effort {Effort} for {Model}.", Agent.Name, effort, _model);
            }
        }
        if (options.Mode is not null && Agent.Modes.NormalizeMode(options.Mode) is { } mode && mode != _mode && AvailableModes.Contains(mode, StringComparer.Ordinal))
        {
            await SetPermissionModeAsync(mode, cancellationToken).ConfigureAwait(false);
        }
        TrySetState(SessionState.Starting, SessionState.Idle);
    }

    /// <summary>Subagents for a replay, which is read apart from the live session's.</summary>
    protected virtual AcpSubagents NewSubagents() => new();

    /// <summary>Loads a session. ACP replays its conversation before it answers, which is kept apart from the live session's updates.</summary>
    /// <exception cref="NotSupportedException">This version of the agent can't.</exception>
    protected async Task<JsonObject> LoadAsync(JsonObject initialized, string sessionId, JsonObject parameters, CancellationToken cancellationToken)
    {
        if (initialized.GetObject("agentCapabilities")?.GetBool("loadSession") != true)
        {
            throw new NotSupportedException($"This version of {Program} can't load an earlier conversation.");
        }
        parameters["sessionId"] = sessionId;
        _loadingSession = sessionId;
        try
        {
            return await RequestAsync("session/load", parameters, StartTimeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _loadingSession = null;
        }
    }

    /// <summary>The loaded session's conversation, as the agent replayed it before it answered <c>session/load</c>.</summary>
    public Task<IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)>> ReadTurnsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_replayed);

    // ---- Turns -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Starts a turn, or during one goes into it, where the agent takes that. One it can't take yet waits here, and goes once
    /// the turn ends or what it waits for is answered.
    /// </summary>
    public ValueTask SendUserMessageAsync(string text, IReadOnlyList<MessageImage> images, string? suffix, MessageStamp? stamp, CancellationToken cancellationToken = default)
    {
        if (SessionId is null)
        {
            return ValueTask.FromException(new InvalidOperationException($"The {Agent.ShortName} session hasn't started."));
        }
        var whole = suffix is { Length: > 0 } ? $"{text}\n\n{suffix}" : text;
        var prompt = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = whole } };
        foreach (var image in images)
        {
            prompt.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(image.Data), ["mimeType"] = image.MediaType });
        }
        var message = new OutgoingMessage(stamp?.Uuid, whole, prompt);
        lock (_turnLock)
        {
            if (_state is not (SessionState.Idle or SessionState.Working))
            {
                return ValueTask.FromException(new InvalidOperationException($"Can't send a prompt while the {Agent.ShortName} session is {_state}."));
            }
            _waiting.Add(message);
        }
        SendWaiting();
        return ValueTask.CompletedTask;
    }

    /// <summary>Sends the messages waiting, as far as the agent can take them now.</summary>
    private void SendWaiting()
    {
        while (true)
        {
            OutgoingMessage message;
            lock (_turnLock)
            {
                if (_waiting.Count == 0
                    || !(_state == SessionState.Idle || _state == SessionState.Working && TakesMessagesDuringTurn && _prompts > 0 && !_isHeldBack && !IsAsking))
                {
                    return;
                }
                message = _waiting[0] with { SentAt = _progress };
                _waiting.RemoveAt(0);
                PromptSending();
                FlushMessage();
                var starts = _state == SessionState.Idle;
                if (starts)
                {
                    // Working before the prompt is written, so its first update finds the turn started.
                    TrySetState(SessionState.Idle, SessionState.Working);
                    _turnStarted = _time.GetTimestamp();
                    _isHeldBack = false;
                    _lastReply = _turnFailure = null;
                    _turnCounts = null;
                }
                _prompts++;
                if (!message.IsTold)
                {
                    Publish(Prompt(message.Text, message.Id));
                }
                if (starts)
                {
                    Publish(new TurnStarted(InitMessage()));
                }
            }
            _ = RunPromptAsync(message);
        }
    }

    /// <summary>The agent waits for an answer of the user's.</summary>
    private bool IsAsking => !_pendingRequests.IsEmpty || !_elicitations.IsEmpty;

    private async Task RunPromptAsync(OutgoingMessage message)
    {
        JsonObject? result = null;
        string? error = null;
        try
        {
            // A turn takes as long as it takes: its exit, Stop or its end finishes it, never the clock.
            result = await RequestAsync("session/prompt", new JsonObject { ["sessionId"] = SessionId, ["prompt"] = message.Prompt }, Timeout.InfiniteTimeSpan, _lifetime.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (AcpRequestException ex) when (IsRefusedForNow(ex) && TryPutBack(message))
        {
            SendWaiting();
            return;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        EndPrompt(result, error);
    }

    /// <summary>
    /// A message the agent couldn't take yet waits again, at the front, while another prompt keeps the turn going. It can go
    /// again at once when the agent has got further since it went: what it was refused for may be over.
    /// </summary>
    private bool TryPutBack(OutgoingMessage message)
    {
        lock (_turnLock)
        {
            if (_prompts < 2)
            {
                return false;
            }
            _prompts--;
            _isHeldBack = message.SentAt == _progress;
            _waiting.Insert(0, message with { Prompt = message.Prompt.DeepClone().AsArray(), IsTold = true });
            return true;
        }
    }

    /// <summary>
    /// A prompt ended. The turn does with its last one: a message sent into a turn ends the prompt before it, and carries the
    /// turn on. The session is Idle before the end is told, so whatever the end sends next finds it ready.
    /// </summary>
    private void EndPrompt(JsonObject? result, string? error)
    {
        TurnOutcome outcome;
        lock (_turnLock)
        {
            _turnFailure ??= error;
            if (result?.GetObject("usage") is { } usage)
            {
                var counts = CountsFrom(usage);
                _turnCounts = _turnCounts is { } before
                    ? new UsageCounts(before.Input + counts.Input, before.Output + counts.Output, before.CacheWrite + counts.CacheWrite, before.CacheRead + counts.CacheRead, 0)
                    : counts;
            }
            if (--_prompts > 0)
            {
                return;
            }
            foreach (var (update, held) in _held)
            {
                FinishCall(update, held);
            }
            _held.Clear();
            FlushMessage();
            (outcome, var failure) = result?.GetString("stopReason") switch
            {
                "cancelled" => (TurnOutcome.Stopped, null),
                "refusal" => (TurnOutcome.Failed, $"{Agent.Name} declined to answer."),
                _ when _turnFailure is { } reason => (TurnOutcome.Failed, reason),
                _ => (TurnOutcome.Completed, (string?)null),
            };
            TurnEnding(outcome);
            var totals = _turnCounts is { } used ? new ModelUsageTotals(new Dictionary<string, UsageCounts> { [_model ?? "auto"] = used }) : ModelUsageTotals.Empty;
            var completed = AgentEvents.TurnEnded(outcome, _lastReply ?? "", failure, SessionId, totals, result?.DeepClone().AsObject(), _time.GetElapsedTime(_turnStarted));
            var changed = _state == SessionState.Working;
            if (changed)
            {
                _state = SessionState.Idle;
            }
            Publish(completed);
            if (changed)
            {
                Publish(new StateChanged(SessionState.Idle));
            }
        }
        TurnEnded(outcome);
        SendWaiting();
    }

    /// <summary>What the agent has said since its last call, as a message. Under the turn's lock.</summary>
    private void FlushMessage()
    {
        _quiet?.Dispose();
        _quiet = null;
        if (_message.Length == 0)
        {
            return;
        }
        // One after others in its turn can start with the lines between them.
        var text = _message.ToString().TrimStart('\n', '\r');
        _message.Clear();
        if (text.Length == 0)
        {
            return;
        }
        _lastReply = text;
        Publish(AgentEvents.Reply(text, _model, uuid: PointAt(_messageId)));
        _messageId = null;
    }

    public async Task InterruptAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _rpc.NotifyAsync("session/cancel", new JsonObject { ["sessionId"] = SessionId }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // ACP: once the turn is cancelled, every permission request still waiting is answered cancelled.
            foreach (var requestId in _pendingRequests.Keys.ToArray())
            {
                Withdraw(requestId);
            }
        }
    }

    /// <summary>Takes a card waiting for the user back.</summary>
    protected void Withdraw(string requestId)
    {
        if (_pendingRequests.TryRemove(requestId, out var request))
        {
            request.Cancel();
            Publish(new PermissionCancelled(requestId));
        }
    }

    public async Task<InterruptReceipt> InterruptAsync(bool cancelQueued, CancellationToken cancellationToken = default)
    {
        string[] stillWaiting = [], cancelled = [];
        lock (_turnLock)
        {
            var ids = _waiting.Select(m => m.Id).OfType<string>().ToArray();
            if (cancelQueued)
            {
                _waiting.Clear();
                cancelled = ids;
            }
            else
            {
                stillWaiting = ids;
            }
        }
        await InterruptAsync(cancellationToken).ConfigureAwait(false);
        return new InterruptReceipt(stillWaiting, cancelled);
    }

    /// <summary>Takes back a message that's waiting here; one the agent has isn't its to give back.</summary>
    public Task<bool> CancelQueuedMessageAsync(string messageId, CancellationToken cancellationToken = default)
    {
        lock (_turnLock)
        {
            return Task.FromResult(_waiting.RemoveAll(m => m.Id == messageId) > 0);
        }
    }

    // ---- What the session is set to --------------------------------------------------------------------------------------

    public async Task SetModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        // ACP can't unset a model: going back to the default chooses the one the agent started a new session on.
        var selected = model ?? _defaultModel
            ?? throw new NotSupportedException($"{Program} didn't say which model it starts new sessions on. Choose a model.");
        if (!await SetConfigOptionAsync("model", selected, cancellationToken).ConfigureAwait(false))
        {
            _model = selected;
        }
    }

    public virtual async Task SetEffortAsync(string? level, CancellationToken cancellationToken = default)
    {
        if (EffortConfigId is not { } configId)
        {
            throw new NotSupportedException($"{Program} doesn't offer a reasoning effort for this model.");
        }
        // ACP can't unset the effort either, and refuses an empty one: going back to the default chooses the level the
        // model started at.
        var selected = IsEffortLevel(level) ? level!
            : DefaultEffortFor(_model)
                ?? throw new NotSupportedException($"{Program} didn't say which reasoning effort this model starts at. Choose a level.");
        if (!await SetConfigOptionAsync(configId, selected, cancellationToken).ConfigureAwait(false))
        {
            _effort = selected;
        }
    }

    public async Task<string> SetPermissionModeAsync(string mode, CancellationToken cancellationToken = default)
    {
        var set = await RequestModeAsync(mode, cancellationToken).ConfigureAwait(false);
        _mode = set;
        return set;
    }

    private async Task<string> RequestModeAsync(string mode, CancellationToken cancellationToken)
    {
        var normalized = Agent.Modes.NormalizeMode(mode) ?? mode;
        if (!AvailableModes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new NotSupportedException($"{Program} doesn't offer the '{Agent.Modes.Label(normalized)}' mode.");
        }
        await RequestAsync("session/set_mode", new JsonObject { ["sessionId"] = SessionId, ["modeId"] = normalized }, RequestTimeout, cancellationToken)
            .ConfigureAwait(false);
        return normalized;
    }

    /// <summary>
    /// Not over ACP, which has no request for it. An agent's own <c>/rename</c> goes as a prompt, which would be a turn in the
    /// tab: the tab keeps its name in Deventry.
    /// </summary>
    public Task RenameSessionAsync(string title, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException($"{Program} has no way to rename a session but a prompt."));

    /// <summary>As the agent last said it (<c>usage_update</c>).</summary>
    public Task<ContextUsage> GetContextUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult(_context);

    public Task StopTaskAsync(string taskId, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException($"{Program} can't stop one task by itself."));

    // ---- Stopping --------------------------------------------------------------------------------------------------------

    public async Task StopAsync(TimeSpan grace)
    {
        _transport.CloseInput();
        try
        {
            await _transport.Completion.WaitAsync(grace, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Logger.LogWarning("{Agent} didn't exit within {Grace}; ending it.", Agent.Name, grace);
            _transport.Terminate();
        }
        try
        {
            await _readLoop.WaitAsync(grace, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        if (!_transport.Completion.IsCompleted)
        {
            await StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        lock (_turnLock)
        {
            _quiet?.Dispose();
            _quiet = null;
        }
        foreach (var resource in _owned)
        {
            await resource.DisposeAsync().ConfigureAwait(false);
        }
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    // ---- What the agent sends --------------------------------------------------------------------------------------------

    private async Task ReadLoopAsync()
    {
        try
        {
            await foreach (var line in _transport.Output.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                try
                {
                    if (JsonNode.Parse(line) is not JsonObject message)
                    {
                        throw new JsonException("Not a JSON object.");
                    }
                    Handle(message);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One bad line never ends the session.
                    Interlocked.Increment(ref _protocolErrorCount);
                    Logger.LogWarning(ex, "Skipped a line from {Agent}.", Agent.Name);
                    Publish(new ProtocolError(line, ex.Message));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        var exit = await _transport.Completion.ConfigureAwait(false);
        lock (_turnLock)
        {
            // Before the turn's prompt fails, which would send the next.
            _waiting.Clear();
        }
        _rpc.FailAll(new ClaudeSessionExitedException(exit));
        // Nothing can answer an exited process: the cards go with the session.
        foreach (var request in _elicitations.Values)
        {
            request.Cancel();
        }
        _elicitations.Clear();
        foreach (var request in _pendingRequests.Values)
        {
            request.Cancel();
        }
        _pendingRequests.Clear();
        lock (_turnLock)
        {
            FlushMessage();
            if (_state != SessionState.Exited)
            {
                _state = SessionState.Exited;
                Publish(new StateChanged(SessionState.Exited));
            }
        }
        Publish(new SessionExited(exit));
        _events.Writer.TryComplete();
    }

    private void Handle(JsonObject message)
    {
        if (message.GetString("method") is not { } method)
        {
            _rpc.TryComplete(message);
            return;
        }
        var parameters = message.GetObject("params") ?? [];
        if (message["id"] is { } id)
        {
            if (HandleRequest(id, method, parameters))
            {
                return;
            }
            switch (method)
            {
                case "session/request_permission":
                    _ = HandlePermissionAsync(id, parameters);
                    return;
                case "elicitation/create":
                    _ = HandleElicitationAsync(id, parameters);
                    return;
                default:
                    _ = _rpc.RespondErrorAsync(id, -32601, $"Deventry doesn't answer '{method}'.", _lifetime.Token);
                    return;
            }
        }
        if (method != "session/update")
        {
            lock (_turnLock)
            {
                if (HandleNotification(method, parameters))
                {
                    return;
                }
            }
        }
        if (method != "session/update" || parameters.GetString("sessionId") is not { } updated || parameters.GetObject("update") is not { } update)
        {
            Interlocked.Increment(ref _unknownMessageCount);
            return;
        }
        var type = update.GetString("sessionUpdate");
        if (type == "available_commands_update")
        {
            if (update.GetArray("availableCommands") is { } commands)
            {
                ReplaceCommands(updated, CommandsFrom(commands));
            }
            return;
        }
        // ACP sends a loaded session's conversation before session/load answers: never to the live turn.
        if (updated == _loadingSession)
        {
            _replay.Enqueue(update);
            return;
        }
        if (updated != SessionId)
        {
            return;
        }
        lock (_turnLock)
        {
            HandleUpdate(type, update);
        }
    }

    private void HandleUpdate(string? type, JsonObject update)
    {
        // A subagent's work goes in its group. Where Deventry can't tell which, its words are left out rather than shown
        // as the reply, and its calls are shown in the turn.
        var agentId = Subagents.AgentOf(update);
        var parent = agentId is null ? null : Subagents.ParentOf(agentId);
        switch (type)
        {
            case "agent_message_chunk" or "agent_thought_chunk":
                if (update.GetObject("content")?.GetString("text") is not { Length: > 0 } text)
                {
                    break;
                }
                var thinking = type == "agent_thought_chunk";
                if (agentId is null)
                {
                    _lastMessageId = update.GetString("messageId") ?? _lastMessageId;
                }
                if (agentId is not null)
                {
                    if (parent is null)
                    {
                        break;
                    }
                    Subagents.Add(agentId, text, thinking);
                }
                else if (!thinking)
                {
                    if (_state == SessionState.Working && FailureIn(text) is { } failure)
                    {
                        _turnFailure = failure;
                        break;
                    }
                    AddToMessage(text, update.GetString("messageId"));
                }
                Publish(thinking ? new ThinkingDelta(text, parent) : new TextDelta(text, parent));
                break;
            case "tool_call":
                if (agentId is null)
                {
                    FlushMessage();
                }
                else if (Subagents.Flush(agentId, _model) is { } before)
                {
                    Publish(new AssistantMessageReceived(before));
                }
                var toolUse = ToolUse(update, _model, parent);
                if (toolUse.Content is [ToolUseBlock block])
                {
                    Subagents.Called(block);
                    _toolCalls[block.Id] = (block.Name, block.Call, block.Input);
                }
                Publish(new AssistantMessageReceived(toolUse));
                TakeResult(update, parent);
                break;
            case "tool_call_update":
                TakeResult(update, parent);
                break;
            case "usage_update":
                // A subagent's context arrives as the session's while the turn waits for it, and isn't the tab's.
                if (!Subagents.InForeground)
                {
                    UpdateContext(update);
                }
                break;
            case "current_mode_update":
                if (update.GetString("currentModeId") is { Length: > 0 } mode)
                {
                    TakeMode(mode);
                }
                break;
            case "config_option_update":
                // The agent sends every option with its current value, not just the one that changed.
                ApplyConfigOptions(update.GetArray("configOptions"), learnDefault: false);
                break;
            case "plan":
                PublishPlan(update);
                break;
            case "session_info_update" or "user_message_chunk":
                break;
            default:
                Interlocked.Increment(ref _unknownMessageCount);
                break;
        }
    }

    /// <summary>A call's result, when the update finished it.</summary>
    private void TakeResult(JsonObject update, string? parent)
    {
        if (ToolResult(update, parent, ChangeIn(update), parent is null ? PointAfterCall(_lastMessageId) : null) is not { } result)
        {
            return;
        }
        if (_state == SessionState.Working && update.GetString("status") == "completed" && Subagents.GoesOnAfter(update.GetString("toolCallId")!))
        {
            _held.Add((update, result));
            return;
        }
        FinishCall(update, result);
    }

    private void FinishCall(JsonObject update, UserMessage result)
    {
        var callId = update.GetString("toolCallId")!;
        foreach (var reply in Subagents.Finished(callId, _model))
        {
            Publish(new AssistantMessageReceived(reply));
        }
        Subagents.Ended(callId);
        _toolCalls.TryRemove(callId, out var call);
        Publish(new ToolResultsReceived(result));
        CallFinished(update, call.Call);
        _progress++;
        if (_isHeldBack)
        {
            _isHeldBack = false;
            // Off the read loop, which has the turn's lock.
            _ = Task.Run(SendWaiting);
        }
    }

    /// <summary>
    /// Adds to what the agent is saying. With no turn open, such as once a program it left running ended, nothing says when
    /// it's done: it's whole once it has been quiet for a moment.
    /// </summary>
    private void AddToMessage(string text, string? messageId)
    {
        if (messageId != _messageId)
        {
            FlushMessage();
            _messageId = messageId;
        }
        _message.Append(text);
        if (_state == SessionState.Idle)
        {
            _quiet ??= _time.CreateTimer(_ =>
            {
                lock (_turnLock)
                {
                    if (_state == SessionState.Idle)
                    {
                        FlushMessage();
                    }
                }
            }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _quiet.Change(QuietAfterTurn, Timeout.InfiniteTimeSpan);
        }
    }

    // ---- Commands --------------------------------------------------------------------------------------------------------

    /// <summary>The agent has sent the session's commands. Read under <see cref="ConfigLock"/>.</summary>
    protected bool CommandsReported { get; private set; }

    /// <summary>Guards what the session is set to and its commands.</summary>
    protected Lock ConfigLock => _configLock;

    private void ReplaceCommands(string updated, IReadOnlyList<SlashCommandInfo> commands)
    {
        lock (_configLock)
        {
            if (Initialization is not { } initialization)
            {
                _startingCommands[updated] = commands;
                return;
            }
            if (updated != SessionId)
            {
                return;
            }
            CommandsReported = true;
            Initialization = initialization with { Commands = commands };
        }
        CommandsChanged();
    }

    private static IReadOnlyList<SlashCommandInfo> CommandsFrom(JsonArray? commands) =>
        commands?.OfType<JsonObject>()
            .Select(command => new SlashCommandInfo(command.GetString("name") ?? "", command.GetString("description"), command.GetObject("input")?.GetString("hint") ?? command.GetString("inputHint")))
            .Where(command => command.Name.Length > 0).ToArray() ?? [];

    // ---- What the agent asks ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Shows a card the agent waits for, and waits for its answer: null when it was withdrawn, because the turn was stopped or
    /// the agent exited.
    /// </summary>
    protected async Task<PermissionDecision?> AskAsync(PermissionRequest request)
    {
        _pendingRequests[request.RequestId] = request;
        Publish(new PermissionRequested(request));
        try
        {
            return await request.Decision.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _pendingRequests.TryRemove(request.RequestId, out _);
        }
    }

    /// <summary>Answers a request of the agent's, and sends what waited for that. There's no one left to answer once it has exited.</summary>
    protected async Task AnswerAsync(JsonNode id, JsonObject result)
    {
        if (!_lifetime.IsCancellationRequested && !_transport.Completion.IsCompleted)
        {
            await RespondSafelyAsync(id, result).ConfigureAwait(false);
        }
        lock (_turnLock)
        {
            _progress++;
            _isHeldBack = false;
        }
        SendWaiting();
    }

    private async Task HandlePermissionAsync(JsonNode id, JsonObject parameters)
    {
        var toolCall = parameters.GetObject("toolCall") ?? [];
        // The request's own input can be less than the call it asks about, where that came first, whole.
        var (toolName, call, input) = toolCall.GetString("toolCallId") is { } callId && _toolCalls.TryGetValue(callId, out var known)
            ? known
            : Classify(toolCall);
        var options = parameters.GetArray("options")?.OfType<JsonObject>().ToArray() ?? [];
        var decision = IsOwnTool(toolCall)
            ? new AllowDecision(input, null)
            : await AskAsync(new PermissionRequest(RequestIdOf(id), toolName, toolCall.GetString("toolCallId"), input, call, parameters.GetString("reason"), ModeAllowing(call))).ConfigureAwait(false);
        if (decision is AllowDecision allow && AgentCards.ModeAskedFor(allow) is { } mode)
        {
            // Before the answer, so the turn's next call finds it.
            await SwitchModeSafelyAsync(mode).ConfigureAwait(false);
        }
        var selected = decision switch
        {
            AllowDecision => options.FirstOrDefault(o => o.GetString("kind") == "allow_once") ?? options.FirstOrDefault(o => o.GetString("kind")?.StartsWith("allow", StringComparison.Ordinal) == true),
            DenyDecision => options.FirstOrDefault(o => o.GetString("kind") == "reject_once"),
            _ => null,
        };
        await AnswerAsync(id, selected is null
            ? new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }
            : new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = selected.GetString("optionId") } }).ConfigureAwait(false);
    }

    /// <summary>A call to one of Deventry's own tools, which asks for itself what there is to ask: the agent's permission for it isn't the user's to give.</summary>
    protected virtual bool IsOwnTool(JsonObject toolCall) => false;

    /// <summary>The mode a permission card offers, by Claude Code's name for it, that wouldn't ask about calls like this; null for none.</summary>
    protected virtual string? ModeAllowing(ToolCall call) => null;

    /// <summary>Switches to the mode a card's answer asked for, and tells the tab. One the agent refuses leaves the mode as it was.</summary>
    private async Task SwitchModeSafelyAsync(string mode)
    {
        try
        {
            var set = await RequestModeAsync(mode, _lifetime.Token).ConfigureAwait(false);
            lock (_turnLock)
            {
                TakeMode(set);
            }
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            Logger.LogWarning(ex, "{Agent} didn't switch to the mode {Mode}.", Agent.Name, mode);
        }
    }

    /// <summary>The session's mode is another than the tab set, which it's told once. Under the turn's lock.</summary>
    private void TakeMode(string mode)
    {
        if (mode != _mode)
        {
            _mode = mode;
            Publish(AgentEvents.ModeChanged(mode));
        }
    }

    /// <summary>A request the agent refused, or couldn't answer any more, rather than a mistake of Deventry's.</summary>
    protected static bool IsRefusal(Exception ex) =>
        ex is AcpRequestException or TimeoutException or NotSupportedException or ClaudeSessionExitedException or IOException
            or ObjectDisposedException or OperationCanceledException or InvalidOperationException;

    private async Task RespondSafelyAsync(JsonNode id, JsonObject result)
    {
        try
        {
            await _rpc.RespondAsync(id, result, _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            Logger.LogDebug(ex, "Couldn't answer {Agent}; the process has probably exited.", Agent.Name);
        }
    }

    /// <summary>An MCP server asking for input through the agent, shown as Claude Code's are (DESIGN.md §7, "MCP servers asking for input").</summary>
    private async Task HandleElicitationAsync(JsonNode id, JsonObject parameters)
    {
        var requestId = RequestIdOf(id);
        var payload = new JsonObject
        {
            ["mode"] = parameters.GetString("mode"),
            ["serverName"] = Agent.Name,
            ["message"] = parameters.GetString("message"),
            ["requestedSchema"] = parameters.GetObject("requestedSchema")?.DeepClone(),
            ["title"] = parameters.GetString("message"),
        };
        var request = new ElicitationRequest(new ControlRequestMessage(requestId, "elicitation", payload, payload));
        if (!ShowsElicitations)
        {
            request.Decline();
        }
        else
        {
            _elicitations[requestId] = request;
            Publish(new ElicitationRequested(request));
        }
        try
        {
            var answer = await request.Answer.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            _elicitations.TryRemove(requestId, out _);
            await AnswerAsync(id, answer).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Disposed: no one is left to answer.
        }
        finally
        {
            _elicitations.TryRemove(requestId, out _);
        }
    }

    /// <summary>A request's id, as its card goes by it.</summary>
    protected static string RequestIdOf(JsonNode id) =>
        id is JsonValue value && value.TryGetValue<string>(out var text) ? text : id.ToJsonString();

    // ---- Calls -----------------------------------------------------------------------------------------------------------

    /// <summary>An ACP <c>tool_call</c> as a tool use, in its subagent's group when <paramref name="parent"/> says.</summary>
    private AssistantMessage ToolUse(JsonObject update, string? model, string? parent)
    {
        var id = update.GetString("toolCallId") ?? Guid.NewGuid().ToString("N");
        var (name, call, input) = Classify(update);
        return AgentEvents.ToolUse(id, name, call, input.DeepClone().AsObject(), model, parent).Message;
    }

    /// <summary>An ACP <c>tool_call_update</c> that finished the call, as its result; null for one still running.</summary>
    internal static UserMessage? ToolResult(JsonObject update, string? parent = null, WholeFileChange? change = null, string? point = null)
    {
        if (update.GetString("status") is not ("completed" or "failed") || update.GetString("toolCallId") is not { } id)
        {
            return null;
        }
        var text = string.Join("\n", update.GetArray("content")?.OfType<JsonObject>()
            .Select(c => c.GetObject("content")?.GetString("text") ?? c.GetString("text"))
            .OfType<string>() ?? []);
        var failed = update.GetString("status") == "failed";
        if (failed && text.Length == 0)
        {
            text = update.GetObject("rawOutput")?.GetString("message") ?? update.GetString("rawOutput") ?? "";
        }
        return AgentEvents.ToolResult(id, text, failed, parent, failed ? null : change, point).Message;
    }

    /// <summary>The agent's plan as the pinned to-do list: a <c>TodoWrite</c> call of the plan's steps, and its result.</summary>
    private void PublishPlan(JsonObject update)
    {
        var id = $"plan-{Guid.NewGuid():N}";
        var steps = update.GetArray("entries")?.OfType<JsonObject>().Select(step => (step.GetString("content"), step.GetString("status"))) ?? [];
        Publish(AgentEvents.ToolUse(id, AcpTodos.Tool, new ToolCall(ToolKind.Todo, AcpTodos.Tool), AcpTodos.Input(steps), _model));
        Publish(AgentEvents.ToolResult(id, "Updated the to-do list.", false));
    }

    private void UpdateContext(JsonObject update)
    {
        var used = update.GetDouble("used") is { } current ? (long)current : 0;
        var size = update.GetDouble("size") is { } maximum ? (long)maximum : 0;
        _context = new ContextUsage(used, size, size > 0 ? 100.0 * used / size : 0, null, false, update.DeepClone().AsObject());
    }

    // ---- Config options --------------------------------------------------------------------------------------------------

    /// <summary>Sets a config option, and applies the options the agent answers with. False when it answered without them.</summary>
    private async Task<bool> SetConfigOptionAsync(string configId, string value, CancellationToken cancellationToken)
    {
        var result = await RequestAsync("session/set_config_option", new JsonObject
        {
            ["sessionId"] = SessionId,
            ["configId"] = configId,
            ["value"] = value,
        }, RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (result.GetArray("configOptions") is not { } options)
        {
            return false;
        }
        ApplyConfigOptions(options, learnDefault: false);
        return true;
    }

    private string? EffortConfigId => EffortOptions.FirstOrDefault(_configOptionIds.Contains);

    /// <summary>Whether the model offers the level, as far as the agent has said: an option without levels is asked anyway.</summary>
    private bool OffersEffort(string? model, string level)
    {
        lock (_configLock)
        {
            return model is null || !_effortLevels.TryGetValue(model, out var levels) || levels.Length == 0 || levels.Contains(level, StringComparer.Ordinal);
        }
    }

    private string? DefaultEffortFor(string? model)
    {
        lock (_configLock)
        {
            return model is not null && _defaultEfforts.TryGetValue(model, out var effort) ? effort : null;
        }
    }

    /// <summary>
    /// Takes the model, the effort and the levels the model offers from the agent's config options. A model's default effort
    /// is the one a new session starts at.
    /// </summary>
    private void ApplyConfigOptions(JsonArray? options, bool learnDefault)
    {
        if (options is null)
        {
            return;
        }
        lock (_configLock)
        {
            var entries = options.OfType<JsonObject>().ToArray();
            _configOptionIds = entries.Select(option => option.GetString("id")).OfType<string>().Where(id => id.Length > 0).ToFrozenSet(StringComparer.Ordinal);
            if (entries.FirstOrDefault(option => option.GetString("id") == "model")?.GetString("currentValue") is { Length: > 0 } current)
            {
                _model = current;
            }
            string[] levels = [];
            if (EffortConfigId is { } effortId && entries.FirstOrDefault(option => option.GetString("id") == effortId) is { } effortOption)
            {
                levels = [.. SelectValues(effortOption.GetArray("options")).Select(value => value.GetString("value"))
                    .Where(IsEffortLevel).OfType<string>().Distinct(StringComparer.Ordinal)];
                var currentEffort = effortOption.GetString("currentValue");
                _effort = IsEffortLevel(currentEffort) ? currentEffort : null;
            }
            else
            {
                _effort = null;
            }
            // The absence of an effort option on a model that takes its effort another way says nothing about its levels.
            if (_model is { } model && TakesEffort(model))
            {
                _effortLevels[model] = levels;
                if (learnDefault && _effort is { } level)
                {
                    _defaultEfforts[model] = level;
                }
            }
            if (Initialization is { } initialization)
            {
                Initialization = initialization with { Models = WithEfforts(initialization.Models) };
            }
        }
    }

    // Under _configLock.
    private IReadOnlyList<ModelInfo> WithEfforts(IReadOnlyList<ModelInfo> models) =>
        [.. models.Select(model => _effortLevels.TryGetValue(model.Value, out var levels)
            ? model with
            {
                SupportsEffort = levels.Length > 0,
                SupportedEffortLevels = levels,
                DefaultEffort = _defaultEfforts.GetValueOrDefault(model.Value) ?? model.DefaultEffort,
            }
            : model)];

    /// <summary>A select option's values, out of the groups ACP may put them in.</summary>
    protected static IEnumerable<JsonObject> SelectValues(JsonArray? options)
    {
        foreach (var option in options?.OfType<JsonObject>() ?? [])
        {
            if (option.GetArray("options") is { } group)
            {
                foreach (var inner in SelectValues(group))
                {
                    yield return inner;
                }
            }
            else
            {
                yield return option;
            }
        }
    }

    // ---- The rest --------------------------------------------------------------------------------------------------------

    protected Task<JsonObject> RequestAsync(string method, JsonObject? parameters, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rpc.RequestAsync(method, parameters, timeout, cancellationToken);

    protected ValueTask NotifyAsync(string method, CancellationToken cancellationToken) => _rpc.NotifyAsync(method, null, cancellationToken);

    private SystemInitMessage InitMessage() => new(SessionId ?? "", _model, _mode, _workingDirectory, Version, [], new JsonObject
    {
        ["type"] = "system",
        ["subtype"] = "init",
        ["session_id"] = SessionId,
        ["model"] = _model,
        ["permissionMode"] = _mode,
        ["cwd"] = _workingDirectory,
        ["capabilities"] = new JsonArray(),
    });

    /// <summary>
    /// A loaded session's replayed updates as the events a live session sends: ACP replays each message as chunks, which
    /// are joined, and has no times. A subagent's words go to the call <paramref name="subagents"/> says, or are left out.
    /// </summary>
    private List<(SessionEvent Event, DateTimeOffset? Time)> Replayed(ConcurrentQueue<JsonObject> updates, string? model, AcpSubagents subagents)
    {
        var events = new List<(SessionEvent, DateTimeOffset?)>();
        var text = new StringBuilder();
        string? kind = null, id = null, parent = null, lastMessage = null;
        while (updates.TryDequeue(out var update))
        {
            var next = update.GetString("sessionUpdate");
            var agentId = subagents.AgentOf(update);
            var nextParent = agentId is null ? null : subagents.ParentOf(agentId);
            if (next is "user_message_chunk" or "agent_message_chunk" or "agent_thought_chunk")
            {
                if (agentId is not null && nextParent is null)
                {
                    continue;
                }
                var nextId = update.GetString("messageId");
                if (next != kind || nextId != id || nextParent != parent || next == "user_message_chunk" && PromptsComeWhole)
                {
                    Flush();
                    (kind, id, parent) = (next, nextId, nextParent);
                    lastMessage = next != "user_message_chunk" && nextParent is null && nextId is not null ? nextId : lastMessage;
                }
                if (update.GetObject("content") is { } content && content.GetString("type") == "text")
                {
                    text.Append(content.GetString("text"));
                }
            }
            else if (next == "tool_call")
            {
                Flush();
                var toolUse = ToolUse(update, model, nextParent);
                if (toolUse.Content is [ToolUseBlock block])
                {
                    subagents.Called(block);
                }
                events.Add((new AssistantMessageReceived(toolUse), null));
                // One that had finished is replayed whole, without an update of its own.
                AddResult(update, nextParent);
            }
            else if (next == "tool_call_update")
            {
                AddResult(update, nextParent);
            }
        }
        Flush();
        _lastMessageId = lastMessage;
        return events;

        void AddResult(JsonObject update, string? group)
        {
            if (ToolResult(update, group, ChangeIn(update), group is null ? PointAfterCall(lastMessage) : null) is { } result)
            {
                Flush();
                subagents.Ended(update.GetString("toolCallId")!);
                events.Add((new ToolResultsReceived(result), null));
            }
        }

        void Flush()
        {
            if (text.Length == 0)
            {
                return;
            }
            var message = text.ToString().TrimStart('\n', '\r');
            text.Clear();
            if (message.Length == 0)
            {
                return;
            }
            SessionEvent replayed = kind switch
            {
                "user_message_chunk" => Prompt(PromptsComeWhole ? message.Trim() : message, id),
                "agent_thought_chunk" => new AssistantMessageReceived(new AssistantMessage(id, model, [new ThinkingBlock(message, new JsonObject { ["type"] = "thinking" })], parent, null,
                    new JsonObject { ["type"] = "assistant" })),
                _ => AgentEvents.Reply(message, model, parent, parent is null ? PointAt(id) : null),
            };
            events.Add((replayed, null));
        }
    }

    private static PromptReplayed Prompt(string text, string? id) =>
        new(new UserMessage([new TextBlock(text, new JsonObject { ["type"] = "text", ["text"] = text })], null, null,
            new JsonObject { ["type"] = "user", ["uuid"] = id, ["message"] = new JsonObject { ["content"] = text } }));

    private bool TrySetState(SessionState expected, SessionState next)
    {
        lock (_turnLock)
        {
            if (_state != expected)
            {
                return false;
            }
            _state = next;
            Publish(new StateChanged(next));
            return true;
        }
    }

    protected void Publish(SessionEvent sessionEvent) => _events.Writer.TryWrite(sessionEvent);
}
