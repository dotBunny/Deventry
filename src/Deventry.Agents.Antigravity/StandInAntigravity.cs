using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Antigravity;

/// <summary>A stand-in's reply to a message, streamed in a few pieces with <paramref name="Pause"/> between them; null for the stand-in's own.</summary>
public sealed record StandInReply(string Text, TimeSpan? Pause = null);

/// <summary>
/// Deventry standing in for its demo's <c>agy</c> (DESIGN.md §11, "Demo mode"; §18, "Google Antigravity CLI, a fourth
/// agent"), as <c>StandInCopilot</c> stands in for Copilot: it speaks the Agent Client Protocol (<c>agy acp</c>), replays a
/// session's conversation from its folder (<see cref="DemoAntigravity.UpdatesFile"/>), carries one on as a copy, answers
/// each message with the next of a few example turns, and says it's signed in (<c>agy login --status</c>) and what its plan's
/// limits are (<c>agy usage --json</c>). It reads no project and runs nothing. The screenshots' <c>fake-agy</c> is it too, with replies of its own.
/// </summary>
public sealed class StandInAntigravity
{
    /// <summary>In the environment of the demo's <c>agy</c>: Deventry, started so, stands in for it.</summary>
    public const string Variable = "DEVENTRY_STAND_IN_ANTIGRAVITY";

    /// <summary>The Antigravity CLI it says it is: one Deventry supports.</summary>
    public const string Version = "1.6.7";

    /// <summary>ACP's error for a request that needs the user to sign in first.</summary>
    private const int AuthRequired = -32000;

    /// <summary>ACP's error for something the request names that isn't there.</summary>
    private const int ResourceNotFound = -32002;

    private const int InvalidParams = -32602;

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
    private string _model = DemoAntigravity.Model;
    private string _effort = DemoAntigravity.Effort;
    private string _mode = AntigravityModes.Ask;
    private CancellationTokenSource? _turn;
    private int _turns;
    private int _steps;

    /// <param name="home">Antigravity's folder, the demo's, where the sessions are kept.</param>
    /// <param name="folder">The folder it runs in, the tab's.</param>
    /// <param name="delay">How long it pauses between the pieces of a reply as it streams; none in tests.</param>
    /// <param name="reply">Its reply to a message, in place of the demo's example turns.</param>
    /// <param name="signedIn">Whether it's signed in, as the demo's always is.</param>
    public StandInAntigravity(Stream input, Stream output, TimeProvider time, string home, string folder, TimeSpan? delay = null,
        Func<string, StandInReply>? reply = null, bool signedIn = true)
    {
        _input = input;
        _output = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { NewLine = "\n" };
        _time = time;
        _home = home;
        _folder = folder;
        _delay = delay ?? TimeSpan.FromMilliseconds(60);
        _reply = reply;
        _signedIn = signedIn;
    }

    /// <summary>Does what <c>agy</c> with <paramref name="args"/> would; returns its exit code.</summary>
    public async Task<int> RunAsync(string[] args)
    {
        if (args is [AntigravityArguments.Acp, ..])
        {
            await ServeAsync();
            return 0;
        }
        var (text, exit) = args switch
        {
            ["--version"] => (Version, 0),
            ["login", "--status"] => _signedIn ? (DemoAntigravity.SignedInAs, 0) : ("Not signed in.", 1),
            _ when _signedIn && args.SequenceEqual(AntigravityArguments.Usage) => (DemoAntigravity.Usage(_time.GetUtcNow()).ToJsonString(), 0),
            ["login", ..] => ("This is Deventry's demo: its Antigravity is always signed in.", 0),
            _ => ($"Deventry's demo stands in for agy acp, not agy {string.Join(' ', args)}.", 2),
        };
        await _output.WriteLineAsync(text);
        await _output.FlushAsync();
        return exit;
    }

    private async Task ServeAsync()
    {
        using var input = new StreamReader(_input, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        while (await input.ReadLineAsync() is { } line)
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
            if (message?.GetString("method") is not { } method)
            {
                continue;
            }
            if (message["id"] is { } id)
            {
                await AnswerAsync(id, method, message.GetObject("params") ?? []);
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
                    ["agentInfo"] = new JsonObject { ["name"] = "Antigravity ACP Server", ["version"] = Version },
                    ["agentCapabilities"] = new JsonObject
                    {
                        ["loadSession"] = true,
                        ["promptCapabilities"] = new JsonObject { ["image"] = true },
                        ["sessionCapabilities"] = new JsonObject { ["fork"] = new JsonObject() },
                    },
                });
                return;
            case "session/new" or "session/load" or "session/fork" when !_signedIn:
                await ErrorAsync(id, AuthRequired, "Authentication required");
                return;
            case "session/new":
                _session = Guid.NewGuid().ToString();
                AntigravityDemo.Create(_home, _session);
                await StartedAsync(id, isNew: true);
                return;
            case "session/load" or "session/fork" when !File.Exists(AntigravityHistory.DatabaseOf(_home, parameters.GetString("sessionId") ?? "")):
                await ErrorAsync(id, ResourceNotFound, $"Resource not found: {parameters.GetString("sessionId")}");
                return;
            case "session/load":
                _session = parameters.GetString("sessionId")!;
                // The conversation comes first, then the answer.
                var kept = Kept(_session);
                _steps = kept.Count;
                foreach (var update in kept)
                {
                    await UpdateAsync(update);
                }
                await StartedAsync(id, isNew: false);
                return;
            case "session/fork":
                await ForkAsync(id, parameters);
                return;
            case "session/set_mode":
                _mode = AntigravityModes.Normalize(parameters.GetString("modeId"));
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
                        _effort = value;
                    }
                }
                await RespondAsync(id, new JsonObject { ["configOptions"] = DemoAntigravity.ConfigOptions(_model, _effort) });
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
                await ErrorAsync(id, -32601, $"The demo's Antigravity doesn't do {method}.");
                return;
        }
    }

    /// <summary>The session's answer: its modes, its models and what they're set to; then its commands.</summary>
    private async Task StartedAsync(JsonNode id, bool isNew)
    {
        var started = DemoAntigravity.Started(_model, _effort, _mode);
        if (isNew)
        {
            started["sessionId"] = _session;
        }
        await RespondAsync(id, started);
        await UpdateAsync(new JsonObject
        {
            ["sessionUpdate"] = "available_commands_update",
            ["availableCommands"] = new JsonArray(
                Command("compact", "Compact the conversation now (summarize history to free up the context window)."),
                Command("plan", "Plan carefully before executing a task."),
                Command("grill-me", "Interview me to align on a plan.")),
        });
    }

    private static JsonObject Command(string name, string description) => new() { ["name"] = name, ["description"] = description };

    /// <summary>A copy of a session, all of it or through the turn a step is in. It's loaded with a request of its own.</summary>
    private async Task ForkAsync(JsonNode id, JsonObject parameters)
    {
        var kept = Kept(parameters.GetString("sessionId")!);
        if (parameters.GetObject("_meta")?.GetObject("jetbrains")?.GetObject("air")?.GetObject("fork")?.GetString("messageId") is { } point)
        {
            if (!AntigravitySession.IsPoint(point) || int.Parse(point.AsSpan("step-".Length), System.Globalization.CultureInfo.InvariantCulture) is var step && step >= kept.Count)
            {
                await ErrorAsync(id, InvalidParams, $"Invalid params: no message {point}");
                return;
            }
            var next = kept.FindIndex(step + 1, u => u.GetString("sessionUpdate") == "user_message_chunk");
            kept = next < 0 ? kept : kept[..next];
        }
        var copy = Guid.NewGuid().ToString();
        AntigravityDemo.Create(_home, copy);
        await File.WriteAllLinesAsync(DemoAntigravity.UpdatesFile(_home, copy), kept.Select(u => u.ToJsonString()));
        await RespondAsync(id, new JsonObject { ["sessionId"] = copy });
    }

    /// <summary>A message's turn: the next of the example turns, kept with the session as <c>agy</c> would keep it.</summary>
    private async Task RunTurnAsync(JsonNode id, string text, CancellationToken cancellationToken)
    {
        var turn = _turns++;
        var stop = "end_turn";
        Keep(DemoAntigravity.Message("user_message_chunk", null, text));
        try
        {
            if (_reply is not null)
            {
                await ReplyAsync(_reply(text), cancellationToken);
            }
            else if (turn % 2 == 1)
            {
                var thought = DemoAntigravity.Message("agent_thought_chunk", _steps,
                    "The demo's next turn shows a file read. Deventry shows Antigravity's tool calls as it shows every agent's, by what they do.");
                await UpdateAsync(thought);
                Keep(thought);
                var read = DemoAntigravity.Call($"call-{_steps}", "read_file", "read", "File README.md", new JsonObject { ["Path"] = Path.Combine(_folder, "README.md") });
                await UpdateAsync(read);
                await PauseAsync(_delay, cancellationToken);
                const string Nothing = "(The demo's files are made up, so there's nothing here to read.)";
                await UpdateAsync(DemoAntigravity.Finished(read, "tool_call_update", Nothing));
                Keep(DemoAntigravity.Finished(read, "tool_call", Nothing));
                await ReplyAsync(new("That was a tool call, shown by what it did: Antigravity read a file. A real Antigravity would go on from what it found; the demo's stops here."), cancellationToken);
            }
            else
            {
                await ReplyAsync(new("""
                    This is **Deventry's demo**, and I'm a stand-in for Google Antigravity: I can't read your projects or run anything, and nothing you send leaves this computer.

                    Each message gets the next of two example turns: a reply like this one, and one that reads a file. The conversation above is a whole one with Antigravity, replayed as Antigravity keeps it.
                    """), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            stop = "cancelled";
        }
        await UpdateAsync(new JsonObject { ["sessionUpdate"] = "usage_update", ["used"] = 34_000 + (5_800 * _turns), ["size"] = 1_048_576 });
        await RespondAsync(id, new JsonObject
        {
            ["stopReason"] = stop,
            ["usage"] = new JsonObject { ["inputTokens"] = 2_600, ["outputTokens"] = 240, ["cachedReadTokens"] = 31_200, ["cachedWriteTokens"] = 0, ["thoughtTokens"] = 90, ["totalTokens"] = 34_130 },
        });
    }

    /// <summary>Streams a reply in a few pieces, and keeps it whole, or as much of it as was sent.</summary>
    private async Task ReplyAsync(StandInReply reply, CancellationToken cancellationToken)
    {
        var text = reply.Text.ReplaceLineEndings("\n").Trim();
        var step = _steps;
        const int pieces = 6;
        var size = Math.Max(1, (text.Length + pieces - 1) / pieces);
        var sent = 0;
        try
        {
            while (sent < text.Length)
            {
                var piece = text.Substring(sent, Math.Min(size, text.Length - sent));
                await UpdateAsync(DemoAntigravity.Message("agent_message_chunk", step, piece));
                sent += piece.Length;
                await PauseAsync(reply.Pause ?? _delay, cancellationToken);
            }
        }
        finally
        {
            Keep(DemoAntigravity.Message("agent_message_chunk", step, text[..sent]));
        }
    }

    /// <summary>A session's conversation as it's kept, a step a line: a step's id is its line.</summary>
    private List<JsonObject> Kept(string session) =>
        DemoAntigravity.UpdatesFile(_home, session) is var file && File.Exists(file)
            ? [.. File.ReadLines(file).Select(line => JsonNode.Parse(line)).OfType<JsonObject>()]
            : [];

    private void Keep(JsonObject update)
    {
        File.AppendAllText(DemoAntigravity.UpdatesFile(_home, _session), update.ToJsonString() + "\n");
        _steps++;
    }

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
