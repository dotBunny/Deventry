using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Copilot;

/// <summary>A stand-in's reply to a message, streamed in a few pieces with <paramref name="Pause"/> between them; null for the stand-in's own.</summary>
public sealed record StandInReply(string Text, TimeSpan? Pause = null);

/// <summary>
/// Deventry standing in for its demo's <c>copilot</c> (DESIGN.md §11, "Demo mode"; §18, "GitHub Copilot CLI, a third
/// agent"), as <c>StandInCodex</c> stands in for Codex: it speaks the Agent Client Protocol (<c>copilot --acp --stdio</c>),
/// replays a session's conversation from its folder in <c>COPILOT_HOME</c> (<see cref="DemoCopilot.UpdatesFile"/>), answers
/// each message with the next of a few example turns, and says who it's signed in as and the premium requests used
/// (<c>copilot --headless --stdio</c>). It reads no project and runs nothing. The screenshots' <c>fake-copilot</c> is it too,
/// with replies of its own.
/// </summary>
public sealed class StandInCopilot
{
    /// <summary>In the environment of the demo's <c>copilot</c>: Deventry, started so, stands in for it.</summary>
    public const string Variable = "DEVENTRY_STAND_IN_COPILOT";

    /// <summary>The Copilot CLI it says it is: one Deventry supports.</summary>
    public const string Version = "1.0.129";

    /// <summary>ACP's error for a request that needs the user to sign in first.</summary>
    private const int AuthRequired = -32000;

    /// <summary>ACP's error for something the request names that isn't there.</summary>
    private const int ResourceNotFound = -32002;

    private readonly Stream _input;
    private readonly StreamWriter _output;
    private readonly TimeProvider _time;
    private readonly string _home;
    private readonly string _folder;
    private readonly TimeSpan _delay;
    private readonly Func<string, StandInReply>? _reply;
    private readonly bool _signedIn;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Lock _turnLock = new();
    private string _session = "";
    private string _model = DemoCopilot.Model;
    private string _mode = CopilotModes.Agent;
    private readonly Dictionary<string, string> _efforts = new(StringComparer.Ordinal);
    private CancellationTokenSource? _turn;
    private int _turns;

    /// <param name="copilotHome">Its <c>COPILOT_HOME</c>, the demo's, where the sessions are kept.</param>
    /// <param name="folder">The folder it runs in, the tab's.</param>
    /// <param name="delay">How long it pauses between the pieces of a reply as it streams; none in tests.</param>
    /// <param name="reply">Its reply to a message, in place of the demo's example turns.</param>
    /// <param name="signedIn">Whether it's signed in, as the demo's always is.</param>
    public StandInCopilot(Stream input, Stream output, TimeProvider time, string copilotHome, string folder, TimeSpan? delay = null,
        Func<string, StandInReply>? reply = null, bool signedIn = true)
    {
        _input = input;
        _output = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { NewLine = "\n" };
        _time = time;
        _home = copilotHome;
        _folder = folder;
        _delay = delay ?? TimeSpan.FromMilliseconds(60);
        _reply = reply;
        _signedIn = signedIn;
    }

    /// <summary>Does what <c>copilot</c> with <paramref name="args"/> would; returns its exit code.</summary>
    public async Task<int> RunAsync(string[] args)
    {
        if (args.Contains("--acp", StringComparer.Ordinal))
        {
            await ServeAsync();
            return 0;
        }
        if (args.Contains("--headless", StringComparer.Ordinal))
        {
            await ServeAccountAsync();
            return 0;
        }
        var (text, exit) = args switch
        {
            ["--version"] => ($"GitHub Copilot CLI {Version}.", 0),
            ["login", ..] => ("This is Deventry's demo: its Copilot is always signed in.", 0),
            _ => ($"Deventry's demo stands in for copilot --acp, not copilot {string.Join(' ', args)}.", 2),
        };
        await _output.WriteLineAsync(text);
        await _output.FlushAsync();
        return exit;
    }

    // ---- The headless endpoint: its account ------------------------------------------------------------------------

    /// <summary>Copilot's SDK endpoint, for what Deventry asks of it: who's signed in, the models and the quota.</summary>
    private async Task ServeAccountAsync()
    {
        while (await Task.Run(() => ContentLengthMessages.Read(_input)) is { } text)
        {
            if (JsonNode.Parse(text) is not JsonObject request || request["id"] is not { } id)
            {
                continue;
            }
            var answer = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone() };
            JsonNode? result = request.GetString("method") switch
            {
                "auth.getStatus" when !_signedIn => new JsonObject { ["isAuthenticated"] = false },
                "auth.getStatus" => new JsonObject { ["isAuthenticated"] = true, ["login"] = DemoCopilot.Login, ["host"] = "github.com", ["authType"] = "user" },
                "models.list" => new JsonObject { ["models"] = DemoCopilot.Models() },
                "account.getQuota" => DemoCopilot.Quota(_time.GetUtcNow()),
                _ => null,
            };
            if (result is null)
            {
                answer["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"The demo's Copilot doesn't do {request.GetString("method")}: it's always signed in." };
            }
            else
            {
                answer["result"] = result;
            }
            await ContentLengthMessages.WriteAsync(_output.BaseStream, answer.ToJsonString());
        }
    }

    // ---- ACP: a tab's session --------------------------------------------------------------------------------------

    private async Task ServeAsync()
    {
        using var input = new StreamReader(_input, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        string? line;
        while ((line = await input.ReadLineAsync()) is not null)
        {
            JsonObject? message;
            try
            {
                message = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                continue;
            }
            var parameters = message?.GetObject("params") ?? [];
            if (message?.GetString("method") is not { } method)
            {
                continue;
            }
            if (message["id"] is { } id)
            {
                await AnswerAsync(id, method, parameters);
            }
            else if (method == "session/cancel")
            {
                Stop();
            }
        }
        Stop();
    }

    /// <summary>Stops the running turn: its prompt is answered cancelled.</summary>
    private void Stop()
    {
        lock (_turnLock)
        {
            _turn?.Cancel();
        }
    }

    private async Task AnswerAsync(JsonNode id, string method, JsonObject parameters)
    {
        switch (method)
        {
            case "initialize":
                await RespondAsync(id, new JsonObject
                {
                    ["protocolVersion"] = 1,
                    ["agentInfo"] = new JsonObject { ["name"] = "copilot", ["title"] = "GitHub Copilot", ["version"] = Version },
                    ["agentCapabilities"] = new JsonObject { ["loadSession"] = true, ["promptCapabilities"] = new JsonObject { ["image"] = true } },
                });
                return;
            case "session/new" or "session/load" when !_signedIn:
                await ErrorAsync(id, AuthRequired, "Authentication required");
                return;
            case "session/new":
                _session = Guid.NewGuid().ToString();
                // As Copilot keeps a session: a folder of its own, which a tab picks up again by.
                Directory.CreateDirectory(DemoCopilot.SessionFolder(_home, _session));
                await StartedAsync(id);
                return;
            case "session/load":
                var session = parameters.GetString("sessionId") ?? "";
                if (!Directory.Exists(DemoCopilot.SessionFolder(_home, session)))
                {
                    await ErrorAsync(id, ResourceNotFound, $"Resource not found: Session {session} not found");
                    return;
                }
                _session = session;
                if (File.Exists(DemoCopilot.UpdatesFile(_home, session)))
                {
                    // The conversation comes first, then the answer.
                    foreach (var line in await File.ReadAllLinesAsync(DemoCopilot.UpdatesFile(_home, session)))
                    {
                        if (JsonNode.Parse(line) is JsonObject update)
                        {
                            await UpdateAsync(update);
                        }
                    }
                }
                await StartedAsync(id);
                return;
            case "session/set_mode":
                _mode = CopilotModes.Normalize(parameters.GetString("modeId"));
                await RespondAsync(id, []);
                return;
            case "session/set_config_option":
                if (parameters.GetString("value") is { } value)
                {
                    if (parameters.GetString("configId") == "model")
                    {
                        _model = value;
                    }
                    else
                    {
                        _efforts[_model] = value;
                    }
                }
                await RespondAsync(id, new JsonObject { ["configOptions"] = ConfigOptions() });
                return;
            case "session/prompt":
                var text = string.Join("\n", (parameters.GetArray("prompt") ?? []).OfType<JsonObject>().Select(p => p.GetString("text")).OfType<string>());
                CancellationTokenSource turn;
                lock (_turnLock)
                {
                    turn = _turn = new CancellationTokenSource();
                }
                _ = Task.Run(() => RunTurnAsync(id.DeepClone(), text, turn.Token));
                return;
            default:
                await ErrorAsync(id, -32601, $"The demo's Copilot doesn't do {method}.");
                return;
        }
    }

    /// <summary>The session's answer: its modes, its models and what they're set to; then its commands.</summary>
    private async Task StartedAsync(JsonNode id)
    {
        await RespondAsync(id, new JsonObject
        {
            ["sessionId"] = _session,
            ["modes"] = new JsonObject
            {
                ["currentModeId"] = _mode,
                ["availableModes"] = new JsonArray(Mode(CopilotModes.Agent, "Agent"), Mode(CopilotModes.Plan, "Plan"), Mode(CopilotModes.Autopilot, "Autopilot")),
            },
            ["models"] = new JsonObject
            {
                ["currentModelId"] = _model,
                ["availableModels"] = new JsonArray([.. DemoCopilot.Offered.Select(m => (JsonNode)new JsonObject { ["modelId"] = m.Value, ["name"] = m.DisplayName, ["description"] = m.Description })]),
            },
            ["configOptions"] = ConfigOptions(),
        });
        await UpdateAsync(new JsonObject
        {
            ["sessionUpdate"] = "available_commands_update",
            ["availableCommands"] = new JsonArray(
                Command("compact", "Summarize the conversation to free up context"),
                Command("context", "Show how full the context window is"),
                Command("usage", "Show this session's usage")),
        });
    }

    private JsonArray ConfigOptions()
    {
        var options = new JsonArray(new JsonObject
        {
            ["id"] = "model",
            ["type"] = "select",
            ["currentValue"] = _model,
            ["options"] = new JsonArray([.. DemoCopilot.Offered.Select(m => (JsonNode)new JsonObject { ["value"] = m.Value, ["name"] = m.DisplayName })]),
        });
        // Auto has no reasoning effort of its own: its tier is chosen as it starts.
        if (DemoCopilot.Offered.FirstOrDefault(m => m.Value == _model) is { DefaultEffort: { } usual } model && !CopilotModels.IsFusion(_model))
        {
            options.Add(new JsonObject
            {
                ["id"] = "reasoning_effort",
                ["type"] = "select",
                ["currentValue"] = _efforts.GetValueOrDefault(_model, usual),
                ["options"] = new JsonArray([.. model.SupportedEffortLevels.Select(e => (JsonNode)new JsonObject { ["value"] = e, ["name"] = e })]),
            });
        }
        return options;
    }

    private static JsonObject Mode(string id, string name) => new() { ["id"] = id, ["name"] = name };

    private static JsonObject Command(string name, string description) => new() { ["name"] = name, ["description"] = description };

    /// <summary>A message's turn: the next of the example turns, kept with the session as Copilot would keep it.</summary>
    private async Task RunTurnAsync(JsonNode id, string text, CancellationToken cancellationToken)
    {
        var turn = _turns++;
        var stop = "end_turn";
        Keep(DemoCopilot.Message("user_message_chunk", Guid.NewGuid().ToString(), text));
        try
        {
            if (_reply is not null)
            {
                await ReplyAsync(_reply(text), cancellationToken);
            }
            else if (turn % 2 == 1)
            {
                await UpdateAsync(DemoCopilot.Message("agent_thought_chunk", Guid.NewGuid().ToString(),
                    "The demo's next turn shows a file read. Deventry shows Copilot's tool calls as it shows every agent's, by what they do."));
                var read = Guid.NewGuid().ToString();
                await ToldAsync(DemoCopilot.Call(read, "Viewing README.md", "read", new JsonObject { ["path"] = Path.Combine(_folder, "README.md") }));
                await PauseAsync(_delay, cancellationToken);
                await ToldAsync(DemoCopilot.Result(read, "(The demo's files are made up, so there's nothing here to read.)"));
                await ReplyAsync(new("That was a tool call, shown by what it did: Copilot read a file. A real Copilot would go on from what it found; the demo's stops here."), cancellationToken);
            }
            else
            {
                await ReplyAsync(new("""
                    This is **Deventry's demo**, and I'm a stand-in for GitHub Copilot: I can't read your projects or run anything, and nothing you send leaves this computer.

                    Each message gets the next of two example turns: a reply like this one, and one that reads a file. The conversation above is a whole one with Copilot, replayed as Copilot keeps it.
                    """), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            stop = "cancelled";
        }
        await UpdateAsync(new JsonObject { ["sessionUpdate"] = "usage_update", ["used"] = 31_000 + (6_200 * _turns), ["size"] = 200_000 });
        await RespondAsync(id, new JsonObject
        {
            ["stopReason"] = stop,
            ["usage"] = new JsonObject { ["inputTokens"] = 2_900, ["outputTokens"] = 280, ["cachedReadTokens"] = 28_400, ["cachedWriteTokens"] = 0 },
        });
    }

    /// <summary>Streams a reply in a few pieces, and keeps it whole, or as much of it as was sent.</summary>
    private async Task ReplyAsync(StandInReply reply, CancellationToken cancellationToken)
    {
        var text = reply.Text.ReplaceLineEndings("\n").Trim();
        var id = Guid.NewGuid().ToString();
        const int pieces = 6;
        var size = Math.Max(1, (text.Length + pieces - 1) / pieces);
        var sent = 0;
        try
        {
            while (sent < text.Length)
            {
                var piece = text.Substring(sent, Math.Min(size, text.Length - sent));
                await UpdateAsync(DemoCopilot.Message("agent_message_chunk", id, piece));
                sent += piece.Length;
                await PauseAsync(reply.Pause ?? _delay, cancellationToken);
            }
        }
        finally
        {
            Keep(DemoCopilot.Message("agent_message_chunk", id, text[..sent]));
        }
    }

    /// <summary>An update told, and kept with the session.</summary>
    private async Task ToldAsync(JsonObject update)
    {
        await UpdateAsync(update);
        Keep(update);
    }

    private void Keep(JsonObject update) => File.AppendAllText(DemoCopilot.UpdatesFile(_home, _session), update.ToJsonString() + "\n");

    private async Task PauseAsync(TimeSpan pause, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pause > TimeSpan.Zero)
        {
            await Task.Delay(pause, _time, cancellationToken);
        }
    }

    private Task UpdateAsync(JsonObject update) => WriteAsync(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["method"] = "session/update",
        ["params"] = new JsonObject { ["sessionId"] = _session, ["update"] = update.DeepClone() },
    });

    private Task RespondAsync(JsonNode id, JsonObject result) =>
        WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });

    private Task ErrorAsync(JsonNode id, int code, string message) =>
        WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

    private async Task WriteAsync(JsonObject message)
    {
        await _writeLock.WaitAsync();
        try
        {
            await _output.WriteLineAsync(message.ToJsonString());
            await _output.FlushAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
