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

namespace Deventry.Agents.Copilot;

/// <summary>How a Copilot session starts, in ACP's words.</summary>
public sealed record CopilotStartOptions
{
    public required string WorkingDirectory { get; init; }

    /// <summary>The session to load, by its id; null starts a new one.</summary>
    public string? Resume { get; init; }

    public string? Model { get; init; }

    /// <summary>One of <see cref="CopilotModes"/>; null for Copilot's own default.</summary>
    public string? Mode { get; init; }

    public string? Effort { get; init; }

    /// <summary>Copilot's home, whose <c>mcp-config.json</c> names the user's MCP servers; null to read only the project's.</summary>
    public string? CopilotHome { get; init; }

    public SkillPreferences Skills { get; init; } = new();

    internal Func<CancellationToken, Task<SkillCatalog>>? ReadSkillCatalog { get; init; }

    public string ClientVersion { get; init; } = "0.0.0";
}

/// <summary>Copilot CLI wants the user to sign in before it starts a session.</summary>
public sealed class CopilotSignInRequiredException(Exception inner)
    : AgentSignInRequiredException("GitHub Copilot CLI needs you to sign in.", inner);

/// <summary>
/// One tab's GitHub Copilot CLI (DESIGN.md §18, "GitHub Copilot CLI, a third agent"): its ACP endpoint's process and
/// conversation. ACP streams a reply as chunks, names no tools (<see cref="CopilotToolCalls"/> reads them), and replays a
/// loaded session's conversation before it answers <c>session/load</c>, which <see cref="ReadTurnsAsync"/> hands back.
/// Adapted from GitHub Copilot CLI support by Nick Helish (pull request #152).
/// </summary>
public sealed class CopilotSession : IAgentSession, IReplaysConversation, IHasSkills
{
    /// <summary>ACP's error for a request that needs the user to sign in first.</summary>
    private const int AuthRequired = -32000;

    /// <summary>ACP's error for something the request names that isn't there, such as a session to load.</summary>
    private const int ResourceNotFound = -32002;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan PromptTimeout = TimeSpan.FromMinutes(30);

    private readonly IClaudeTransport _transport;
    private readonly TimeProvider _time;
    private readonly CopilotRpc _rpc;
    private readonly ILogger _logger;
    private readonly Channel<SessionEvent> _events = Channel.CreateUnbounded<SessionEvent>(new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _readLoop;
    private readonly ConcurrentDictionary<string, ElicitationRequest> _elicitations = new(StringComparer.Ordinal);
    // The permission requests waiting for the user: Stop answers them cancelled, as ACP requires, and an exit drops them.
    private readonly ConcurrentDictionary<string, PermissionRequest> _pendingPermissions = new(StringComparer.Ordinal);
    // The state is checked and changed in one step, by the caller, the prompt's end and the read loop's exit.
    private readonly Lock _stateLock = new();
    private volatile SessionState _state = SessionState.Starting;
    private string? _workingDirectory;
    private volatile string? _mode;
    private volatile string? _model;
    // The model a new session starts on without one chosen; a loaded session reports its own instead.
    private string? _defaultModel;
    private string? _fusionTier;
    private volatile string? _effort;
    // The config options, the reasoning levels and the defaults are read and replaced together, from the read loop and
    // from requests' answers: under this lock.
    private readonly Lock _configLock = new();
    // ACP can publish a whole replacement before session/new hands back the id, or during session/load's replay.
    private readonly Dictionary<string, IReadOnlyList<SlashCommandInfo>> _startingCommands = new(StringComparer.Ordinal);
    private bool _commandsReported;
    private Func<CancellationToken, Task<SkillCatalog>>? _readSkillCatalog;
    private volatile FrozenSet<string> _configOptionIds = FrozenSet<string>.Empty;
    private readonly Dictionary<string, string[]> _effortLevels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _defaultEfforts = new(StringComparer.Ordinal);
    private volatile ContextUsage _context = new(0, 0, 0, null, false, []);
    private readonly StringBuilder _reply = new();
    private readonly CopilotSubagents _subagents = new();
    // The calls without a result yet, as shown, for the permission requests that ask about them.
    private readonly ConcurrentDictionary<string, (string Name, ToolCall Call, JsonObject Input)> _toolCalls = new(StringComparer.Ordinal);
    // The MCP servers' names, which an MCP tool's call is titled with: set before the session starts, read by the read loop.
    private volatile IReadOnlyList<string> _mcpServers = [];
    private volatile string? _loadingSession;
    private readonly ConcurrentQueue<JsonObject> _replay = new();
    private IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)> _replayed = [];
    private readonly List<IAsyncDisposable> _owned = [];
    private int _unknownMessageCount;
    private int _protocolErrorCount;
    private int _disposed;
    // When the turn's prompt went, for how long the turn took.
    private long _turnStarted;

    public CopilotSession(IClaudeTransport transport, TimeProvider timeProvider, ILogger<CopilotSession>? logger = null)
    {
        _transport = transport;
        _time = timeProvider;
        _logger = logger ?? NullLogger<CopilotSession>.Instance;
        _rpc = new CopilotRpc(transport.SendAsync, timeProvider);
        _readLoop = Task.Run(ReadLoopAsync);
    }

    public IAgentType Agent => CopilotAgent.Instance;

    public ChannelReader<SessionEvent> Events => _events.Reader;

    public bool ShowsElicitations { get; set; }

    public SessionState State => _state;

    public TimeProvider Time => _time;

    public InitializeResult? Initialization { get; private set; }

    public string? SessionId { get; private set; }

    public string? Model => _model;

    public string? Effort => CopilotModels.IsFusion(_model) ? _fusionTier : _effort;

    /// <summary>The modes Copilot offered as the session started, by their ids.</summary>
    public IReadOnlyList<string> AvailableModes { get; private set; } = [];

    public string? PermissionMode => _mode;

    public string? Version { get; private set; }

    public StartupFailure? StartupFailure => null;

    public int? ProcessId => _transport.ProcessId;

    public int UnknownMessageCount => _unknownMessageCount;

    public int ProtocolErrorCount => _protocolErrorCount;

    public Task Completion => _readLoop;

    public event Action? SkillsChanged;

    public async Task<SkillCatalog> ReadSkillsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Func<CancellationToken, Task<SkillCatalog>> read;
        lock (_configLock)
        {
            if (!_commandsReported || _readSkillCatalog is null)
            {
                return new([], Notice: "Not reported yet. Copilot hasn't sent this session's commands.", Reported: false);
            }
            if (Initialization!.Commands.Count == 0)
            {
                return new([], Notice: "Copilot lists only skills you can invoke as commands.");
            }
            read = _readSkillCatalog;
        }
        var catalog = await Task.Run(() => read(cancellationToken), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<SlashCommandInfo> commands;
        lock (_configLock)
        {
            commands = Initialization!.Commands;
        }
        return CopilotSkills.Reported(commands, catalog);
    }

    /// <summary>Disposes <paramref name="resource"/> with the session: its instructions' folder.</summary>
    public void Own(IAsyncDisposable resource) => _owned.Add(resource);

    /// <summary>
    /// Initializes ACP, then starts a new session or loads <see cref="CopilotStartOptions.Resume"/>, and sets the model,
    /// effort and mode Copilot didn't start on.
    /// </summary>
    public async Task StartAsync(CopilotStartOptions options, CancellationToken cancellationToken = default)
    {
        _workingDirectory = options.WorkingDirectory;
        _mode = CopilotModes.Normalize(options.Mode);
        _model = options.Model;
        if (CopilotModels.IsFusion(options.Model))
        {
            _fusionTier = options.Effort;
        }
        else
        {
            _effort = options.Effort;
        }

        var initialized = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = 1,
            ["clientInfo"] = new JsonObject { ["name"] = "deventry", ["title"] = "Deventry", ["version"] = options.ClientVersion },
            ["clientCapabilities"] = new JsonObject
            {
                ["elicitation"] = new JsonObject { ["form"] = new JsonObject() },
                ["_meta"] = new JsonObject
                {
                    ["github.com/copilot"] = new JsonObject
                    {
                        ["events"] = new JsonArray("assistant.turn_start", "subagent.started", "subagent.completed", "subagent.failed"),
                    },
                },
            },
        }, StartTimeout, cancellationToken).ConfigureAwait(false);
        Version = initialized.GetObject("agentInfo")?.GetString("version");
        await _rpc.NotifyAsync("initialized", null, cancellationToken).ConfigureAwait(false);
        _mcpServers = CopilotMcpServers.Names(options.WorkingDirectory, options.CopilotHome);

        var parameters = new JsonObject { ["cwd"] = options.WorkingDirectory, ["mcpServers"] = new JsonArray() };
        JsonObject started;
        try
        {
            if (options.Resume is { Length: > 0 } resume)
            {
                if (initialized.GetObject("agentCapabilities")?.GetBool("loadSession") != true)
                {
                    throw new NotSupportedException("This version of GitHub Copilot CLI can't load an earlier conversation.");
                }
                parameters["sessionId"] = resume;
                // ACP replays the conversation before it answers: kept apart from the live session's updates.
                _loadingSession = resume;
                try
                {
                    started = await RequestAsync("session/load", parameters, StartTimeout, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _loadingSession = null;
                }
            }
            else
            {
                started = await RequestAsync("session/new", parameters, StartTimeout, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (CopilotRequestException ex) when (ex.Code == AuthRequired || ex.Message.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
        {
            throw new CopilotSignInRequiredException(ex);
        }
        catch (CopilotRequestException ex) when (options.Resume is { } gone && ex.Code == ResourceNotFound)
        {
            throw new AgentSessionMissingException(gone, $"GitHub Copilot couldn't find its earlier conversation: {ex.Message}", ex);
        }

        SessionId = started.GetString("sessionId") ?? options.Resume
            ?? throw new InvalidDataException("GitHub Copilot's answer to session/new had no session id.");
        _mode = started.GetObject("modes")?.GetString("currentModeId") ?? _mode;
        var currentModel = started.GetObject("models")?.GetString("currentModelId");
        _model = currentModel ?? _model;
        if (options.Resume is null)
        {
            _defaultModel = currentModel;
        }
        else
        {
            _replayed = Replayed(_replay, _model, _mcpServers);
        }
        AvailableModes = started.GetObject("modes")?.GetArray("availableModes")?.OfType<JsonObject>()
            .Select(mode => mode.GetString("id"))
            .OfType<string>()
            .ToArray() ?? (_mode is { } currentMode ? [currentMode] : []);
        lock (_configLock)
        {
            _readSkillCatalog = options.ReadSkillCatalog ?? (token => Task.FromResult(
                CopilotSkillFiles.Read(options.WorkingDirectory, options.Skills, options.CopilotHome, token)));
            var commands = _startingCommands.GetValueOrDefault(SessionId);
            _startingCommands.Clear();
            _commandsReported = commands is not null || started.GetArray("commands") is not null;
            Initialization = new InitializeResult(
                CopilotModels.FromSession(started.GetObject("models"), _defaultModel),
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
        if (_fusionTier is null && !CopilotModels.IsFusion(_model) && options.Effort is { Length: > 0 } effort
            && EffortConfigId is not null && effort != _effort && OffersEffort(_model, effort))
        {
            try
            {
                await SetEffortAsync(effort, cancellationToken).ConfigureAwait(false);
            }
            catch (CopilotRequestException ex)
            {
                // The tab still starts, at the effort Copilot reports, which is what it shows.
                _logger.LogWarning(ex, "Copilot didn't take the reasoning effort {Effort} for {Model}.", effort, _model);
            }
        }
        if (options.Mode is not null && CopilotModes.Normalize(options.Mode) is var mode && mode != _mode && AvailableModes.Contains(mode, StringComparer.Ordinal))
        {
            await SetPermissionModeAsync(mode, cancellationToken).ConfigureAwait(false);
        }
        TrySetState(SessionState.Starting, SessionState.Idle);
    }

    /// <summary>The loaded session's conversation, as Copilot replayed it before it answered <c>session/load</c>.</summary>
    public Task<IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)>> ReadTurnsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_replayed);

    public ValueTask SendUserMessageAsync(string text, IReadOnlyList<MessageImage> images, string? suffix, MessageStamp? stamp, CancellationToken cancellationToken = default)
    {
        if (SessionId is null)
        {
            return ValueTask.FromException(new InvalidOperationException("The Copilot session hasn't started."));
        }
        var whole = suffix is { Length: > 0 } ? $"{text}\n\n{suffix}" : text;
        var prompt = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = whole } };
        foreach (var image in images)
        {
            prompt.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(image.Data), ["mimeType"] = image.MediaType });
        }
        // Working before the prompt is written, so its first update finds the turn started.
        if (!TrySetState(SessionState.Idle, SessionState.Working))
        {
            return ValueTask.FromException(new InvalidOperationException($"Can't send a prompt while the Copilot session is {_state}."));
        }
        _reply.Clear();
        _turnStarted = _time.GetTimestamp();
        var raw = new JsonObject { ["type"] = "user", ["uuid"] = stamp?.Uuid, ["message"] = new JsonObject { ["content"] = whole } };
        Publish(new PromptReplayed(new UserMessage([new TextBlock(whole, new JsonObject { ["type"] = "text", ["text"] = whole })], null, null, raw)));
        // The turn starts with its prompt: Copilot's own assistant.turn_start says it again for each step, and is an extension.
        Publish(new TurnStarted(InitMessage()));
        _ = RunPromptAsync(prompt);
        return ValueTask.CompletedTask;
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
            foreach (var requestId in _pendingPermissions.Keys.ToArray())
            {
                if (_pendingPermissions.TryRemove(requestId, out var request))
                {
                    request.Cancel();
                    Publish(new PermissionCancelled(requestId));
                }
            }
        }
    }

    public async Task<InterruptReceipt> InterruptAsync(bool cancelQueued, CancellationToken cancellationToken = default)
    {
        await InterruptAsync(cancellationToken).ConfigureAwait(false);
        return new InterruptReceipt([], []);
    }

    /// <summary>Copilot takes one prompt at a time: Deventry holds the rest, so none is ever waiting here.</summary>
    public Task<bool> CancelQueuedMessageAsync(string messageId, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public async Task SetModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        // ACP can't unset a model: going back to the default chooses the one Copilot started a new session on.
        var selected = model ?? _defaultModel
            ?? throw new NotSupportedException("GitHub Copilot CLI didn't say which model it starts new sessions on. Choose a model.");
        if (!await SetConfigOptionAsync("model", selected, cancellationToken).ConfigureAwait(false))
        {
            _model = selected;
        }
    }

    public async Task SetEffortAsync(string? level, CancellationToken cancellationToken = default)
    {
        if (CopilotModels.IsFusion(_model))
        {
            throw new NotSupportedException($"Changing {CopilotModels.AutoName}'s tier requires restarting GitHub Copilot CLI.");
        }
        if (EffortConfigId is not { } configId)
        {
            throw new NotSupportedException("GitHub Copilot CLI doesn't offer a reasoning effort for this model.");
        }
        // ACP can't unset the effort either, and refuses an empty one: going back to the default chooses the level the
        // model started at.
        var selected = CopilotModels.IsReasoningLevel(level) ? level!
            : DefaultEffortFor(_model)
                ?? throw new NotSupportedException("GitHub Copilot CLI didn't say which reasoning effort this model starts at. Choose a level.");
        if (!await SetConfigOptionAsync(configId, selected, cancellationToken).ConfigureAwait(false))
        {
            _effort = selected;
        }
    }

    public async Task<string> SetPermissionModeAsync(string mode, CancellationToken cancellationToken = default)
    {
        var normalized = CopilotModes.Normalize(mode);
        if (!AvailableModes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new NotSupportedException($"GitHub Copilot CLI doesn't offer the '{CopilotAgent.Instance.Modes.Label(normalized)}' mode.");
        }
        await RequestAsync("session/set_mode", new JsonObject { ["sessionId"] = SessionId, ["modeId"] = normalized }, RequestTimeout, cancellationToken)
            .ConfigureAwait(false);
        _mode = normalized;
        return normalized;
    }

    /// <summary>
    /// Not over ACP, which has no request for it. Copilot's own <c>/rename</c> goes as a prompt, which would be a turn in the
    /// tab, refuse the user's next message while it ran, and fail while one runs: the tab keeps its name in Deventry.
    /// </summary>
    public Task RenameSessionAsync(string title, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("GitHub Copilot CLI has no way to rename a session but a prompt."));

    /// <summary>As Copilot last said it (<c>usage_update</c>).</summary>
    public Task<ContextUsage> GetContextUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult(_context);

    public Task StopTaskAsync(string taskId, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("GitHub Copilot CLI can't stop one task by itself."));

    public async Task StopAsync(TimeSpan grace)
    {
        _transport.CloseInput();
        try
        {
            await _transport.Completion.WaitAsync(grace, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("GitHub Copilot didn't exit within {Grace}; ending it.", grace);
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
        foreach (var resource in _owned)
        {
            await resource.DisposeAsync().ConfigureAwait(false);
        }
        _lifetime.Dispose();
    }

    private async Task RunPromptAsync(JsonArray prompt)
    {
        try
        {
            var result = await RequestAsync("session/prompt", new JsonObject { ["sessionId"] = SessionId, ["prompt"] = prompt }, PromptTimeout, _lifetime.Token)
                .ConfigureAwait(false);
            var reply = _reply.ToString();
            if (reply.Length > 0)
            {
                Publish(AgentEvents.Reply(reply, _model));
            }
            var usage = result.GetObject("usage");
            var counts = usage is null ? ModelUsageTotals.Empty : new ModelUsageTotals(new Dictionary<string, UsageCounts>
            {
                [_model ?? "auto"] = new(
                    usage["inputTokens"].AsWholeNumber() ?? 0,
                    usage["outputTokens"].AsWholeNumber() ?? 0,
                    usage["cachedWriteTokens"].AsWholeNumber() ?? 0,
                    usage["cachedReadTokens"].AsWholeNumber() ?? 0,
                    0),
            });
            var (outcome, error) = result.GetString("stopReason") switch
            {
                "cancelled" => (TurnOutcome.Stopped, null),
                "refusal" => (TurnOutcome.Failed, "GitHub Copilot declined to answer."),
                _ => (TurnOutcome.Completed, (string?)null),
            };
            EndTurn(AgentEvents.TurnEnded(outcome, reply, error, SessionId, counts, result.DeepClone().AsObject(), _time.GetElapsedTime(_turnStarted)));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            EndTurn(AgentEvents.TurnEnded(TurnOutcome.Failed, null, ex.Message, SessionId, ModelUsageTotals.Empty, duration: _time.GetElapsedTime(_turnStarted)));
        }
    }

    /// <summary>
    /// The turn ends: the session is Idle before its end is told, so whatever the end sends next finds it ready, as
    /// Claude Code's and Codex's sessions do.
    /// </summary>
    private void EndTurn(TurnCompleted completed)
    {
        lock (_stateLock)
        {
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
    }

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
                    _logger.LogWarning(ex, "Skipped a line from GitHub Copilot.");
                    Publish(new ProtocolError(line, ex.Message));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        var exit = await _transport.Completion.ConfigureAwait(false);
        _rpc.FailAll(new ClaudeSessionExitedException(exit));
        // Nothing can answer an exited process: the cards go with the session.
        foreach (var request in _elicitations.Values)
        {
            request.Cancel();
        }
        _elicitations.Clear();
        foreach (var request in _pendingPermissions.Values)
        {
            request.Cancel();
        }
        _pendingPermissions.Clear();
        lock (_stateLock)
        {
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
            HandleRequest(id, method, parameters);
            return;
        }
        if (method == "github.com/copilot/sessionEvent")
        {
            HandleSessionEvent(parameters);
            return;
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
        // A subagent's work goes in its group. Where Deventry can't tell which, its words are left out rather than shown
        // as the reply, and its calls are shown in the turn.
        var agentId = CopilotSubagents.AgentOf(update);
        var parent = agentId is null ? null : _subagents.ParentOf(agentId);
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
                    if (!thinking)
                    {
                        _reply.Append(text);
                    }
                }
                else if (parent is null)
                {
                    break;
                }
                else
                {
                    _subagents.Add(agentId, text, thinking);
                }
                Publish(thinking ? new ThinkingDelta(text, parent) : new TextDelta(text, parent));
                break;
            case "tool_call":
                if (agentId is not null && _subagents.Flush(agentId, _model) is { } before)
                {
                    Publish(new AssistantMessageReceived(before));
                }
                var toolUse = ToolUse(update, _model, parent, _mcpServers);
                if (toolUse.Content is [ToolUseBlock block])
                {
                    _subagents.Called(block.Id, block.Call);
                    _toolCalls[block.Id] = (block.Name, block.Call, block.Input);
                }
                Publish(new AssistantMessageReceived(toolUse));
                break;
            case "tool_call_update":
                if (ToolResult(update, parent) is { } result)
                {
                    var callId = update.GetString("toolCallId")!;
                    foreach (var reply in _subagents.Finished(callId, _model))
                    {
                        Publish(new AssistantMessageReceived(reply));
                    }
                    _subagents.Ended(callId);
                    _toolCalls.TryRemove(callId, out _);
                    Publish(new ToolResultsReceived(result));
                }
                break;
            case "usage_update":
                // A subagent's context arrives as the session's while the turn waits for it, and isn't the tab's.
                if (!_subagents.InForeground)
                {
                    UpdateContext(update);
                }
                break;
            case "current_mode_update":
                _mode = update.GetString("currentModeId") ?? _mode;
                break;
            case "config_option_update":
                // Copilot sends every option with its current value, not just the one that changed.
                ApplyConfigOptions(update.GetArray("configOptions"), learnDefault: false);
                break;
            case "plan":
                PublishPlan(update);
                break;
            case "session_info_update":
                break;
            default:
                Interlocked.Increment(ref _unknownMessageCount);
                break;
        }
    }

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
            _commandsReported = true;
            Initialization = initialization with { Commands = commands };
        }
        SkillsChanged?.Invoke();
    }

    private void HandleRequest(JsonNode id, string method, JsonObject parameters)
    {
        if (method == "session/request_permission")
        {
            _ = HandlePermissionAsync(id, parameters);
            return;
        }
        if (method == "elicitation/create")
        {
            _ = HandleElicitationAsync(id, parameters);
            return;
        }
        _ = _rpc.RespondErrorAsync(id, -32601, $"Deventry doesn't answer '{method}'.", _lifetime.Token);
    }

    private void HandleSessionEvent(JsonObject parameters)
    {
        if (parameters.GetString("sessionId") != SessionId)
        {
            return;
        }
        var data = parameters.GetObject("data");
        switch (parameters.GetString("type"))
        {
            case "subagent.started":
                if (parameters.GetString("agentId") is { } agentId && data?.GetString("toolCallId") is { } parentCall)
                {
                    _subagents.Started(agentId, parentCall, background: data.GetString("executionMode") == "background");
                }
                return;
            case "subagent.completed" or "subagent.failed":
                if (data?.GetString("toolCallId") is { } finishedCall)
                {
                    foreach (var reply in _subagents.Finished(finishedCall, _model))
                    {
                        Publish(new AssistantMessageReceived(reply));
                    }
                }
                return;
            // A subagent's own turns aren't the session's. The prompt started the session's already.
            case "assistant.turn_start" when parameters.GetString("agentId") is null:
                _subagents.TurnStarted();
                return;
        }
    }

    private async Task HandlePermissionAsync(JsonNode id, JsonObject parameters)
    {
        var toolCall = parameters.GetObject("toolCall") ?? [];
        // The request's own input is the change as a diff ({fileName, diff}); the call it asks about came first, whole.
        var (toolName, call, input) = toolCall.GetString("toolCallId") is { } callId && _toolCalls.TryGetValue(callId, out var known)
            ? known
            : Classified(toolCall, _mcpServers);
        var requestId = RpcIdText(id);
        var request = new PermissionRequest(requestId, toolName, toolCall.GetString("toolCallId"), input, call, parameters.GetString("reason"));
        _pendingPermissions[requestId] = request;
        Publish(new PermissionRequested(request));
        try
        {
            var decision = await request.Decision.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            _pendingPermissions.TryRemove(requestId, out _);
            var options = parameters.GetArray("options")?.OfType<JsonObject>().ToArray() ?? [];
            var selected = decision is AllowDecision
                ? options.FirstOrDefault(o => o.GetString("kind") == "allow_once") ?? options.FirstOrDefault(o => o.GetString("kind")?.StartsWith("allow", StringComparison.Ordinal) == true)
                : options.FirstOrDefault(o => o.GetString("kind") == "reject_once");
            await RespondSafelyAsync(id, selected is null
                ? new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }
                : new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = selected.GetString("optionId") } }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _pendingPermissions.TryRemove(requestId, out _);
            // Stopped: the turn's requests are answered cancelled. Exited or disposed: there's no one left to answer.
            if (!_lifetime.IsCancellationRequested && !_transport.Completion.IsCompleted)
            {
                await RespondSafelyAsync(id, new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }).ConfigureAwait(false);
            }
        }
    }

    private async Task RespondSafelyAsync(JsonNode id, JsonObject result)
    {
        try
        {
            await _rpc.RespondAsync(id, result, _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogDebug(ex, "Couldn't answer GitHub Copilot; the process has probably exited.");
        }
    }

    /// <summary>An MCP server asking for input through Copilot, shown as Claude Code's are (DESIGN.md §7, "MCP servers asking for input").</summary>
    private async Task HandleElicitationAsync(JsonNode id, JsonObject parameters)
    {
        var requestId = RpcIdText(id);
        var payload = new JsonObject
        {
            ["mode"] = parameters.GetString("mode"),
            ["serverName"] = "GitHub Copilot",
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
            await RespondSafelyAsync(id, answer).ConfigureAwait(false);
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

    private static string RpcIdText(JsonNode id) =>
        id is JsonValue value && value.TryGetValue<string>(out var text) ? text : id.ToJsonString();

    private static (string Name, ToolCall Call, JsonObject Input) Classified(JsonObject toolCall, IReadOnlyCollection<string>? mcpServers)
    {
        var (name, call) = CopilotToolCalls.From(toolCall, mcpServers);
        return (name, call, toolCall.GetObject("rawInput") ?? []);
    }

    /// <summary>An ACP <c>tool_call</c> as a tool use, in its subagent's group when <paramref name="parent"/> says.</summary>
    internal static AssistantMessage ToolUse(JsonObject update, string? model, string? parent = null, IReadOnlyCollection<string>? mcpServers = null)
    {
        var id = update.GetString("toolCallId") ?? Guid.NewGuid().ToString("N");
        var (name, call, input) = Classified(update, mcpServers);
        return AgentEvents.ToolUse(id, name, call, input.DeepClone().AsObject(), model, parent).Message;
    }

    /// <summary>An ACP <c>tool_call_update</c> that finished the call, as its result; null for one still running.</summary>
    internal static UserMessage? ToolResult(JsonObject update, string? parent = null)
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
            text = update.GetObject("rawOutput")?.GetString("message") ?? "";
        }
        return AgentEvents.ToolResult(id, text, failed, parent).Message;
    }

    /// <summary>Copilot's plan as the pinned to-do list: a <c>TodoWrite</c> call of the plan's steps, and its result.</summary>
    private void PublishPlan(JsonObject update)
    {
        var steps = update.GetArray("entries")?.OfType<JsonObject>().Select(step => (JsonNode)new JsonObject
        {
            ["content"] = step.GetString("content"),
            ["activeForm"] = step.GetString("content"),
            ["status"] = step.GetString("status") switch
            {
                "in_progress" => "in_progress",
                "completed" => "completed",
                _ => "pending",
            },
        }).ToArray() ?? [];
        var id = $"plan-{Guid.NewGuid():N}";
        Publish(AgentEvents.ToolUse(id, "TodoWrite", new ToolCall(ToolKind.Todo, "TodoWrite"), new JsonObject { ["todos"] = new JsonArray(steps) }, _model));
        Publish(AgentEvents.ToolResult(id, "Updated the to-do list.", false));
    }

    private void UpdateContext(JsonObject update)
    {
        var used = update.GetDouble("used") is { } current ? (long)current : 0;
        var size = update.GetDouble("size") is { } maximum ? (long)maximum : 0;
        _context = new ContextUsage(used, size, size > 0 ? 100.0 * used / size : 0, null, false, update.DeepClone().AsObject());
    }

    /// <summary>Sets a config option, and applies the options Copilot answers with. False when it answered without them.</summary>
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

    private string? EffortConfigId =>
        _configOptionIds.Contains("reasoning_effort") ? "reasoning_effort"
        : _configOptionIds.Contains("effort") ? "effort"
        : null;

    /// <summary>Whether the model offers the level, as far as Copilot has said: an option without levels is asked anyway.</summary>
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
    /// Takes the model, the reasoning effort and the levels the model offers from Copilot's config options. A model's
    /// default effort is the one a new session starts at.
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
            if (entries.FirstOrDefault(option => option.GetString("id") is "reasoning_effort" or "effort") is { } effortOption)
            {
                levels = [.. SelectValues(effortOption.GetArray("options")).Select(value => value.GetString("value"))
                    .Where(CopilotModels.IsReasoningLevel).OfType<string>().Distinct(StringComparer.Ordinal)];
                var currentEffort = effortOption.GetString("currentValue");
                _effort = CopilotModels.IsReasoningLevel(currentEffort) ? currentEffort : null;
            }
            else
            {
                _effort = null;
            }
            // The absence of a reasoning option on Auto says nothing about its launch tiers.
            if (_model is { } model && !CopilotModels.IsFusion(model))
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
    private static IEnumerable<JsonObject> SelectValues(JsonArray? options)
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

    private Task<JsonObject> RequestAsync(string method, JsonObject? parameters, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rpc.RequestAsync(method, parameters, timeout, cancellationToken);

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

    private static IReadOnlyList<SlashCommandInfo> CommandsFrom(JsonArray? commands) =>
        commands?.OfType<JsonObject>()
            .Select(command => new SlashCommandInfo(command.GetString("name") ?? "", command.GetString("description"), command.GetObject("input")?.GetString("hint") ?? command.GetString("inputHint")))
            .Where(command => command.Name.Length > 0).ToArray() ?? [];

    /// <summary>
    /// A loaded session's replayed updates as the events a live session sends: ACP replays each message as chunks, which
    /// are joined, and has no times. A replay has no <c>subagent.started</c>: a subagent's words go to the one subagent
    /// call open, or are left out.
    /// </summary>
    internal static IReadOnlyList<(SessionEvent Event, DateTimeOffset? Time)> Replayed(ConcurrentQueue<JsonObject> updates, string? model, IReadOnlyCollection<string>? mcpServers = null)
    {
        var events = new List<(SessionEvent, DateTimeOffset?)>();
        var text = new StringBuilder();
        var subagents = new CopilotSubagents();
        string? kind = null, id = null, parent = null;
        while (updates.TryDequeue(out var update))
        {
            var next = update.GetString("sessionUpdate");
            var agentId = CopilotSubagents.AgentOf(update);
            var nextParent = agentId is null ? null : subagents.ParentOf(agentId);
            if (next is "user_message_chunk" or "agent_message_chunk" or "agent_thought_chunk")
            {
                if (agentId is not null && nextParent is null)
                {
                    continue;
                }
                var nextId = update.GetString("messageId");
                if (next != kind || nextId != id || nextParent != parent)
                {
                    Flush();
                    (kind, id, parent) = (next, nextId, nextParent);
                }
                if (update.GetObject("content") is { } content && content.GetString("type") == "text")
                {
                    text.Append(content.GetString("text"));
                }
            }
            else if (next == "tool_call")
            {
                Flush();
                var toolUse = ToolUse(update, model, nextParent, mcpServers);
                if (toolUse.Content is [ToolUseBlock block])
                {
                    subagents.Called(block.Id, block.Call);
                }
                events.Add((new AssistantMessageReceived(toolUse), null));
            }
            else if (next == "tool_call_update" && ToolResult(update, nextParent) is { } result)
            {
                Flush();
                subagents.Ended(update.GetString("toolCallId")!);
                events.Add((new ToolResultsReceived(result), null));
            }
        }
        Flush();
        return events;

        void Flush()
        {
            if (text.Length == 0)
            {
                return;
            }
            var message = text.ToString();
            text.Clear();
            SessionEvent replayed = kind switch
            {
                "user_message_chunk" => new PromptReplayed(new UserMessage([new TextBlock(message, new JsonObject { ["type"] = "text", ["text"] = message })], null, null,
                    new JsonObject { ["type"] = "user", ["uuid"] = id, ["message"] = new JsonObject { ["content"] = message } })),
                "agent_thought_chunk" => new AssistantMessageReceived(new AssistantMessage(id, model, [new ThinkingBlock(message, new JsonObject { ["type"] = "thinking" })], parent, null,
                    new JsonObject { ["type"] = "assistant" })),
                _ => AgentEvents.Reply(message, model, parent),
            };
            events.Add((replayed, null));
        }
    }

    private bool TrySetState(SessionState expected, SessionState next)
    {
        lock (_stateLock)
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

    private void Publish(SessionEvent sessionEvent) => _events.Writer.TryWrite(sessionEvent);
}
