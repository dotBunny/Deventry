using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Threading.Channels;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Transcripts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Core.Copilot;

/// <summary>One Copilot CLI ACP process and conversation.</summary>
public sealed class CopilotSession : IAgentSession
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private readonly IClaudeTransport _transport;
    private readonly TimeProvider _time;
    private readonly CopilotRpc _rpc;
    private readonly ILogger _logger;
    private readonly Channel<SessionEvent> _events = Channel.CreateUnbounded<SessionEvent>(new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _readLoop;
    private readonly ConcurrentDictionary<string, ElicitationRequest> _elicitationRequests = new(StringComparer.Ordinal);
    // The permission requests waiting for the user: Stop answers them cancelled, as ACP requires, and an exit drops them.
    private readonly ConcurrentDictionary<string, PermissionRequest> _pendingPermissions = new(StringComparer.Ordinal);
    // The state is checked and changed in one step, by the caller, the prompt's end and the read loop's exit.
    private readonly Lock _stateLock = new();
    private volatile SessionState _state = SessionState.Starting;
    private string? _workingDirectory;
    private string? _mode;
    private string? _model;
    // The model a new session starts on without one chosen; a loaded session reports its own instead.
    private string? _defaultModel;
    private string? _effort;
    // The effort Deventry started Copilot with, which a model switch can go back to instead of the model's own default.
    private string? _launchEffort;
    // The config options, the reasoning levels and the defaults are read and replaced together, from the read loop and
    // from requests' answers: under this lock.
    private readonly Lock _configLock = new();
    private volatile FrozenSet<string> _configOptionIds = FrozenSet<string>.Empty;
    private readonly Dictionary<string, string[]> _effortLevels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _defaultEfforts = new(StringComparer.Ordinal);
    private volatile IReadOnlyDictionary<string, string> _effortDescriptions = FrozenDictionary<string, string>.Empty;
    private ContextUsage _context = new(0, 0, 0, 0, false, []);
    private readonly StringBuilder _reply = new();
    private readonly CopilotSubagents _subagents = new();
    /// <summary>The calls without a result yet, as shown, for the permission requests that ask about them.</summary>
    private readonly ConcurrentDictionary<string, (string Name, ToolCall Call, JsonObject Input)> _toolCalls = new(StringComparer.Ordinal);
    // The MCP servers' names, which an MCP tool's call is titled with: set before the session starts, read by the read loop.
    private volatile IReadOnlyList<string> _mcpServers = [];
    private volatile string? _loadingSession;
    private readonly ConcurrentQueue<JsonObject> _replay = new();
    private IReadOnlyList<TranscriptItem> _history = [];
    private int _unknownMessageCount;
    private int _protocolErrorCount;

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

    public IReadOnlyList<TranscriptItem> TakeHistory() => Interlocked.Exchange(ref _history, []);

    public string? Model => _model;

    public string? Effort => _effort;

    /// <summary>What Copilot says each reasoning level does (<c>reasoning_effort</c>'s options), by level.</summary>
    public IReadOnlyDictionary<string, string> EffortDescriptions => _effortDescriptions;

    public IReadOnlyList<string> AvailableModes { get; private set; } = [];

    public string? PermissionMode => _mode;

    public string? Version { get; private set; }

    public StartupFailure? StartupFailure => null;

    public int? ProcessId => _transport.ProcessId;

    public int UnknownMessageCount => _unknownMessageCount;

    public int ProtocolErrorCount => _protocolErrorCount;

    public Task Completion => _readLoop;

    public async Task StartAsync(CopilotStartOptions options, CancellationToken cancellationToken = default)
    {
        _workingDirectory = options.WorkingDirectory;
        _mode = CopilotModes.Normalize(options.Mode);
        _model = options.Model;
        _effort = options.Effort;
        _launchEffort = options.Effort;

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
                        ["events"] = new JsonArray("assistant.turn_start", "assistant.idle", "session.idle", "session.usage_checkpoint",
                            "subagent.started", "subagent.completed", "subagent.failed"),
                    },
                },
            },
        }, StartTimeout, cancellationToken).ConfigureAwait(false);
        Version = initialized.GetObject("agentInfo")?.GetString("version");
        await _rpc.NotifyAsync("initialized", null, cancellationToken).ConfigureAwait(false);
        _mcpServers = CopilotProjectConfiguration.McpServerNames(options.WorkingDirectory, options.CopilotHome);

        var parameters = new JsonObject
        {
            ["cwd"] = options.WorkingDirectory,
            ["mcpServers"] = options.McpServers?.DeepClone() ?? new JsonArray(),
        };
        JsonObject started;
        try
        {
            if (options.Resume is { Length: > 0 } resume)
            {
                if (initialized.GetObject("agentCapabilities")?.GetBool("loadSession") != true)
                {
                    throw new NotSupportedException("This version of Copilot CLI doesn't support loading earlier conversations.");
                }
                parameters["sessionId"] = resume;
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
        catch (CopilotRequestException ex) when (ex.Message.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
        {
            throw new CopilotAuthenticationRequiredException(ex);
        }

        SessionId = started.GetString("sessionId") ?? options.Resume;
        if (SessionId is null)
        {
            throw new InvalidDataException("GitHub Copilot's ACP response didn't include a session id.");
        }
        _mode = started.GetObject("modes")?.GetString("currentModeId") ?? _mode;
        var currentModel = started.GetObject("models")?.GetString("currentModelId");
        _model = currentModel ?? _model;
        if (options.Resume is not null)
        {
            _history = CopilotReplay.Read(_replay, _model, _mcpServers);
        }
        else
        {
            _defaultModel = currentModel;
        }
        AvailableModes = started.GetObject("modes")?.GetArray("availableModes")?.OfType<JsonObject>()
            .Select(mode => mode.GetString("id"))
            .OfType<string>()
            .ToArray() ?? (_mode is { } currentMode ? [currentMode] : []);
        lock (_configLock)
        {
            Initialization = new InitializeResult(
                ModelsFrom(started.GetObject("models"), _defaultModel),
                CommandsFrom(started.GetArray("commands")),
                new AccountInfo(null, null, null, null, null),
                _mode,
                started);
        }
        // A new session started without an effort is at its model's own default; a loaded one is at the effort it was left on.
        ApplyConfigOptions(started.GetArray("configOptions"), learnDefault: options.Resume is null && options.Effort is null);

        if (options.Model is { Length: > 0 } model && model != _model)
        {
            if (!await SetConfigOptionAsync("model", model, cancellationToken).ConfigureAwait(false))
            {
                _model = model;
            }
        }
        if (options.Effort is { Length: > 0 } effort && EffortConfigId is not null && effort != _effort && OffersEffort(_model, effort))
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
        if (options.Mode is { Length: > 0 } mode && CopilotModes.Normalize(mode) != _mode && AvailableModes.Contains(CopilotModes.Normalize(mode), StringComparer.Ordinal))
        {
            await SetPermissionModeAsync(mode, cancellationToken).ConfigureAwait(false);
        }
        TrySetState(SessionState.Starting, SessionState.Idle);
    }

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
            prompt.Add(new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(image.Data),
                ["mimeType"] = image.MediaType,
            });
        }

        if (!TrySetState(SessionState.Idle, SessionState.Working))
        {
            throw new InvalidOperationException($"Can't send a prompt while the Copilot session is {_state}.");
        }
        _reply.Clear();
        var raw = new JsonObject
        {
            ["type"] = "user",
            ["uuid"] = stamp?.Uuid,
            ["message"] = new JsonObject { ["content"] = whole },
        };
        Publish(new PromptReplayed(new UserMessage([new TextBlock(whole, new JsonObject { ["type"] = "text", ["text"] = whole })], null, null, raw)));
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

    public Task<InterruptReceipt> InterruptAsync(bool cancelQueued, CancellationToken cancellationToken = default) =>
        InterruptWithReceiptAsync(cancellationToken);

    private async Task<InterruptReceipt> InterruptWithReceiptAsync(CancellationToken cancellationToken)
    {
        await InterruptAsync(cancellationToken).ConfigureAwait(false);
        return new InterruptReceipt([], []);
    }

    public Task<bool> CancelQueuedMessageAsync(string messageId, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public async Task SetModelAsync(string? model, CancellationToken cancellationToken = default)
    {
        // ACP can't unset a model: going back to the default chooses the one Copilot started a new session on.
        var selected = model ?? _defaultModel
            ?? throw new NotSupportedException("Copilot CLI didn't say which model it starts new sessions on. Choose a model.");
        if (!await SetConfigOptionAsync("model", selected, cancellationToken).ConfigureAwait(false))
        {
            _model = selected;
        }
    }

    public async Task SetEffortAsync(string? level, CancellationToken cancellationToken = default)
    {
        var configId = EffortConfigId ?? throw new NotSupportedException("Copilot ACP doesn't advertise a reasoning-effort option.");
        // ACP can't unset the effort either, and refuses an empty one: going back to the default chooses the level the
        // model started at.
        var selected = CopilotModelCatalog.IsReasoningLevel(level) ? level!
            : DefaultEffortFor(_model)
                ?? throw new NotSupportedException("Copilot CLI didn't say which reasoning effort this model starts at. Choose a level.");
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
            throw new NotSupportedException($"Copilot CLI doesn't advertise the '{CopilotModes.Label(normalized)}' mode.");
        }
        await RequestAsync("session/set_mode", new JsonObject { ["sessionId"] = SessionId, ["modeId"] = normalized }, RequestTimeout, cancellationToken)
            .ConfigureAwait(false);
        _mode = normalized;
        return normalized;
    }

    public async Task RenameSessionAsync(string title, CancellationToken cancellationToken = default)
    {
        if (Initialization?.Commands.Any(command => command.Name.Equals("rename", StringComparison.OrdinalIgnoreCase)) != true)
        {
            throw new NotSupportedException("Copilot ACP doesn't advertise the /rename command.");
        }
        await SendUserMessageAsync($"/rename {title}", [], null, null, cancellationToken).ConfigureAwait(false);
    }

    public Task<ContextUsage> GetContextUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult(_context);

    public Task StopTaskAsync(string taskId, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("Copilot ACP doesn't advertise stopping individual tasks."));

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
        if (!_transport.Completion.IsCompleted)
        {
            await StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task RunPromptAsync(JsonArray prompt)
    {
        try
        {
            var result = await RequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = SessionId,
                ["prompt"] = prompt,
            }, TimeSpan.FromMinutes(30), _lifetime.Token).ConfigureAwait(false);
            var raw = result.DeepClone().AsObject();
            var stopReason = result.GetString("stopReason") ?? "end_turn";
            var usage = result.GetObject("usage");
            var reply = _reply.ToString();
            var assistantRaw = new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = reply } };
            var content = reply.Length == 0 ? [] : new ContentBlock[] { new TextBlock(reply, new JsonObject { ["type"] = "text", ["text"] = reply }) };
            Publish(new AssistantMessageReceived(new AssistantMessage(null, _model, content, null, null, assistantRaw)));
            var counts = usage is null ? ModelUsageTotals.Empty : new ModelUsageTotals(new Dictionary<string, UsageCounts>
            {
                [_model ?? "auto"] = new(
                    usage["inputTokens"].AsWholeNumber() ?? 0,
                    usage["outputTokens"].AsWholeNumber() ?? 0,
                    usage["cachedWriteTokens"].AsWholeNumber() ?? 0,
                    usage["cachedReadTokens"].AsWholeNumber() ?? 0,
                    0),
            });
            // Stopped by the user: told as Claude Code tells it, so the tab says Stopped rather than finished.
            var message = stopReason == "cancelled"
                ? new ResultMessage("error_during_execution", true, null, "aborted_streaming", SessionId, null, usage, null, raw)
                : new ResultMessage(stopReason, stopReason is "error" or "refusal", reply, stopReason, SessionId, null, usage, null, raw);
            EndTurn(new TurnCompleted(message, counts) { Calls = TurnCallLog.Empty });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Publish(new ProtocolError("", ex.Message));
            TrySetState(SessionState.Working, SessionState.Idle);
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
        foreach (var request in _elicitationRequests.Values)
        {
            request.Cancel();
        }
        _elicitationRequests.Clear();
        // Nothing can answer an exited process: the cards go with the session.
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
        if (method != "session/update" || parameters.GetString("sessionId") is not { } idForUpdate || parameters.GetObject("update") is not { } update)
        {
            return;
        }
        // ACP sends the historical chunks *before* session/load answers. They must never reach live turn handling.
        if (idForUpdate == _loadingSession)
        {
            _replay.Enqueue(update);
            return;
        }
        if (idForUpdate != SessionId)
        {
            return;
        }
        var type = update.GetString("sessionUpdate");
        // A subagent's work goes in its group. Where Deventry can't tell which, its words are left out rather than
        // shown as the reply, and its calls are shown in the turn.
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
            case "available_commands_update":
                lock (_configLock)
                {
                    if (Initialization is { } initialization)
                    {
                        Initialization = initialization with { Commands = CommandsFrom(update.GetArray("availableCommands")) };
                    }
                }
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
        _ = _rpc.RespondErrorAsync(id, -32601, $"Unsupported ACP client method '{method}'.", _lifetime.Token);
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
        }
        // A subagent's own turns and idles aren't the session's.
        if (parameters.GetString("agentId") is not null)
        {
            return;
        }
        switch (parameters.GetString("type"))
        {
            case "assistant.turn_start":
                _subagents.TurnStarted();
                Publish(new TurnStarted(InitMessage()));
                break;
            case "session.usage_checkpoint":
                if (parameters.GetObject("data") is { } usage)
                {
                    Publish(new CopilotUsageReported(usage["totalNanoAiu"].AsWholeNumber(), usage["totalPremiumRequests"].AsWholeNumber(), usage));
                }
                break;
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

    private async Task HandleElicitationAsync(JsonNode id, JsonObject parameters)
    {
        var requestId = RpcIdText(id);
        var elicitationPayload = new JsonObject
        {
            ["mode"] = parameters.GetString("mode"),
            ["serverName"] = "GitHub Copilot",
            ["message"] = parameters.GetString("message"),
            ["requestedSchema"] = parameters.GetObject("requestedSchema")?.DeepClone(),
            ["title"] = parameters.GetString("message"),
            ["toolCallId"] = parameters.GetString("toolCallId"),
        };
        var request = new ElicitationRequest(new ControlRequestMessage(requestId, "elicitation", elicitationPayload, elicitationPayload));
        if (!ShowsElicitations)
        {
            request.Decline();
        }
        else
        {
            _elicitationRequests[requestId] = request;
            Publish(new ElicitationRequested(request));
        }
        try
        {
            var answer = await request.Answer.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            await _rpc.RespondAsync(id, answer, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _rpc.RespondAsync(id, new JsonObject { ["action"] = "cancel" }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _elicitationRequests.TryRemove(requestId, out _);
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
        var raw = new JsonObject { ["type"] = "tool_use", ["id"] = id, ["name"] = name, ["input"] = input.DeepClone() };
        var block = new ToolUseBlock(id, name, input, raw) { Call = call };
        return new AssistantMessage(id, model, [block], parent, null, new JsonObject { ["type"] = "assistant" });
    }

    internal static UserMessage? ToolResult(JsonObject update, string? parent = null)
    {
        if (update.GetString("status") is not ("completed" or "failed") || update.GetString("toolCallId") is not { } id)
        {
            return null;
        }
        var text = string.Join("\n", update.GetArray("content")?.OfType<JsonObject>().Select(c => c.GetObject("content")?.GetString("text") ?? c.GetObject("text")?.GetString("text") ?? c.GetString("text")).OfType<string>() ?? []);
        var failed = update.GetString("status") == "failed";
        if (failed && text.Length == 0)
        {
            text = update.GetObject("rawOutput")?.GetString("message") ?? "";
        }
        var raw = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = text, ["is_error"] = failed };
        var block = new ToolResultBlock(id, text, failed, raw);
        return new UserMessage([block], null, parent, new JsonObject { ["type"] = "user" });
    }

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
        var raw = new JsonObject { ["type"] = "copilot_plan", ["uuid"] = id };
        var tool = new ToolUseBlock(id, "TodoWrite", new JsonObject { ["todos"] = new JsonArray(steps) }, new JsonObject { ["type"] = "tool_use", ["id"] = id })
        {
            Call = new ToolCall(ToolKind.Todo, "TodoWrite"),
        };
        Publish(new AssistantMessageReceived(new AssistantMessage(id, _model, [tool], null, null, raw)));
        Publish(new ToolResultsReceived(new UserMessage([new ToolResultBlock(id, "Updated the to-do list.", false, new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id })], null, null, raw)));
    }

    private void UpdateContext(JsonObject update)
    {
        var used = update.GetDouble("used") is { } current ? (long)current : 0;
        var size = update.GetDouble("size") is { } maximum ? (long)maximum : 0;
        _context = new ContextUsage(used, size, size > 0 ? 100.0 * used / size : 0, null, false, (JsonObject)update.DeepClone());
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
    /// Takes the model, the reasoning effort and the levels the model offers from Copilot's config options, and tells the
    /// tab when one of them changed. A model's default effort is the one a new session starts at, or the one Copilot goes
    /// back to when a switch leaves the model at a level it doesn't offer.
    /// </summary>
    private void ApplyConfigOptions(JsonArray? options, bool learnDefault)
    {
        if (options is null)
        {
            return;
        }
        bool changed;
        string? model;
        string? effort;
        lock (_configLock)
        {
            var entries = options.OfType<JsonObject>().ToArray();
            _configOptionIds = entries.Select(option => option.GetString("id")).OfType<string>().Where(id => id.Length > 0).ToFrozenSet(StringComparer.Ordinal);
            var previousModel = _model;
            var previousEffort = _effort;
            if (entries.FirstOrDefault(option => option.GetString("id") == "model")?.GetString("currentValue") is { Length: > 0 } current)
            {
                _model = current;
            }
            string[] levels = [];
            if (entries.FirstOrDefault(option => option.GetString("id") is "reasoning_effort" or "effort") is { } effortOption)
            {
                var values = SelectValues(effortOption.GetArray("options")).ToArray();
                levels = [.. values.Select(value => value.GetString("value")).Where(CopilotModelCatalog.IsReasoningLevel).OfType<string>().Distinct(StringComparer.Ordinal)];
                var currentEffort = effortOption.GetString("currentValue");
                _effort = CopilotModelCatalog.IsReasoningLevel(currentEffort) ? currentEffort : null;
                var descriptions = new Dictionary<string, string>(_effortDescriptions, StringComparer.Ordinal);
                foreach (var value in values)
                {
                    if (value.GetString("value") is { } level && CopilotModelCatalog.IsReasoningLevel(level) && value.GetString("description") is { Length: > 0 } description)
                    {
                        descriptions[level] = description;
                    }
                }
                if (descriptions.Count != _effortDescriptions.Count || descriptions.Any(pair => _effortDescriptions.GetValueOrDefault(pair.Key) != pair.Value))
                {
                    _effortDescriptions = descriptions;
                }
            }
            else
            {
                _effort = null;
            }
            changed = _model != previousModel || _effort != previousEffort;
            if (_model is { } now)
            {
                if (!_effortLevels.TryGetValue(now, out var known) || !known.SequenceEqual(levels, StringComparer.Ordinal))
                {
                    _effortLevels[now] = levels;
                    changed = true;
                }
                if (_effort is { } level
                    && (learnDefault || (now != previousModel && level != previousEffort && level != _launchEffort))
                    && _defaultEfforts.GetValueOrDefault(now) != level)
                {
                    _defaultEfforts[now] = level;
                    changed = true;
                }
            }
            if (changed && Initialization is { } initialization)
            {
                Initialization = initialization with { Models = WithEfforts(initialization.Models) };
            }
            model = _model;
            effort = _effort;
        }
        if (changed && _state != SessionState.Starting)
        {
            Publish(new CopilotConfigChanged(model, effort));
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

    /// <summary>
    /// ACP's <c>availableModels</c>, each model once: Copilot CLI lists <c>auto</c> twice, the second time with its
    /// usage, so the entry that says more is kept, in the first one's place.
    /// </summary>
    private static IReadOnlyList<ModelInfo> ModelsFrom(JsonObject? models, string? defaultModel)
    {
        var entries = models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [];
        return [.. entries.Select(model =>
        {
            var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
            var description = id == "auto" ? CopilotModelCatalog.AutoDescription : model.GetString("description");
            return new ModelInfo(id, null, CopilotModelCatalog.DisplayName(id, model.GetString("name")), description, false, [])
            {
                IsDefault = id == defaultModel,
                UsageDetails = model.GetObject("_meta")?.GetString("copilotUsage") is { Length: > 0 } usage ? $"Usage: {usage}" : null,
            };
        }).Where(model => model.Value.Length > 0)
            .GroupBy(model => model.Value, StringComparer.Ordinal)
            .Select(same => same.FirstOrDefault(model => model.UsageDetails is not null) ?? same.First())];
    }

    private static IReadOnlyList<SlashCommandInfo> CommandsFrom(JsonArray? commands) =>
        commands?.OfType<JsonObject>()
            .Select(command => new SlashCommandInfo(command.GetString("name") ?? "", command.GetString("description"), command.GetString("inputHint")))
            .Where(command => command.Name.Length > 0).ToArray() ?? [];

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

public sealed class CopilotAuthenticationRequiredException(Exception inner)
    : Exception("GitHub Copilot CLI needs you to sign in. Use Copilot's own login flow, then restart the tab.", inner);
