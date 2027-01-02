// fake-grok: Grok Build as Deventry's tests see it, with no account and no network. It has no demo's stand-in beside it
// (Grok has no demo yet, DESIGN.md §18, "xAI Grok Build, a fifth agent"), so it's all here, and never reads a file of the
// user's or signs anything in.
//
//   fake-grok [--no-auto-update] [--no-subagents] agent --no-leader stdio   a tab's session, over the Agent Client Protocol
//   fake-grok login | logout                                                 sign in or out, in GROK_HOME's fake-auth file
//   fake-grok update                                                         says it's up to date
//   fake-grok --version
//
// Signed in is the fake-auth file's word in GROK_HOME, else FAKE_GROK_LOGGED_IN (0 starts it signed out). XAI_API_KEY in its
// environment offers the API key method, as Grok does. FAKE_GROK_ARGS_LOG names a file each start appends its arguments
// to. Its replies are "pong: <message>"; SLOW pauses after its first piece until the turn is stopped; MODE says its mode;
// RUN_BASH <command> asks for permission, with the option that stops Grok asking first, as Grok's own clients are offered it,
// and says which option it was answered with; WRITE_FILE <path> writes nothing, and reports a diff.
using System.Text.Json.Nodes;

const string Version = "2.0.31";

if (args.Contains("--version") || args.Contains("-V"))
{
    Console.WriteLine($"grok {Version}");
    return 0;
}
if (Environment.GetEnvironmentVariable("FAKE_GROK_ARGS_LOG") is { Length: > 0 } log)
{
    File.AppendAllText(log, string.Join(' ', args) + Environment.NewLine);
}

var home = Environment.GetEnvironmentVariable("GROK_HOME") is { Length: > 0 } folder ? folder : null;
var authFile = home is null ? null : Path.Combine(home, "fake-auth");
bool SignedIn() => authFile is not null && File.Exists(authFile)
    ? File.ReadAllText(authFile).Trim() == "in"
    : Environment.GetEnvironmentVariable("FAKE_GROK_LOGGED_IN") != "0";
void Remember(string state)
{
    if (authFile is not null)
    {
        Directory.CreateDirectory(home!);
        File.WriteAllText(authFile, state);
    }
}

switch (args.FirstOrDefault(a => !a.StartsWith('-')))
{
    case "login":
        Remember("in");
        Console.WriteLine("Signed in to Grok.");
        return 0;
    case "logout":
        Remember("out");
        Console.WriteLine("Signed out of Grok.");
        return 0;
    case "update":
        Console.WriteLine($"Grok Build {Version} is up to date.");
        return 0;
    case "agent" when args.Contains("stdio"):
        return await new FakeGrok(SignedIn(), Console.OpenStandardInput(), Console.OpenStandardOutput()).RunAsync();
    default:
        Console.Error.WriteLine("fake-grok: unknown command " + string.Join(' ', args));
        return 2;
}

internal sealed class FakeGrok(bool signedIn, Stream input, Stream output)
{
    private const int AuthRequired = -32000;
    private readonly StreamWriter _writer = new(output) { AutoFlush = true };
    private readonly object _writeLock = new();
    private readonly Dictionary<long, TaskCompletionSource<JsonObject>> _replies = [];
    private readonly object _replyLock = new();
    private bool _authenticated;
    private string _model = "grok-build";
    private string _effort = "medium";
    private string _mode = "default";
    private long _nextId = 1000;
    private CancellationTokenSource? _turn;

    public async Task<int> RunAsync()
    {
        using var reader = new StreamReader(input);
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.Length == 0 || JsonNode.Parse(line) is not JsonObject message)
            {
                continue;
            }
            var method = message["method"]?.GetValue<string>();
            var id = message["id"];
            if (method is null)
            {
                // The client's answer to something asked of it.
                if (id is not null && message["result"] is JsonObject result)
                {
                    TakeReply(id.GetValue<long>(), result);
                }
                continue;
            }
            var parameters = message["params"] as JsonObject ?? [];
            if (id is null)
            {
                if (method == "session/cancel")
                {
                    _turn?.Cancel();
                }
                continue;
            }
            HandleRequest(id, method, parameters);
        }
        return 0;
    }

    private void HandleRequest(JsonNode id, string method, JsonObject parameters)
    {
        switch (method)
        {
            case "initialize":
                Respond(id, Initialized());
                break;
            case "authenticate":
                if (QuietMethods().Contains(parameters["methodId"]?.GetValue<string>()))
                {
                    _authenticated = true;
                    Respond(id, []);
                }
                else
                {
                    Fail(id, AuthRequired, "authentication required");
                }
                break;
            case "_x.ai/models/list":
                // Grok's extension for its models, which answers with no session and no sign-in step.
                Respond(id, new JsonObject { ["result"] = Models() });
                break;
            case "session/new":
                if (!_authenticated)
                {
                    Fail(id, AuthRequired, "authentication required");
                    break;
                }
                Respond(id, new JsonObject
                {
                    ["sessionId"] = $"fake-grok-{Guid.NewGuid():N}",
                    ["models"] = Models(),
                    ["configOptions"] = ConfigOptions(),
                });
                break;
            case "session/set_config_option":
                if (parameters["configId"]?.GetValue<string>() == "model")
                {
                    _model = parameters["value"]!.GetValue<string>();
                }
                else if (parameters["configId"]?.GetValue<string>() == "reasoning_effort")
                {
                    _effort = parameters["value"]!.GetValue<string>();
                }
                Respond(id, new JsonObject { ["configOptions"] = ConfigOptions() });
                break;
            case "session/set_mode":
                if (parameters["modeId"]?.GetValue<string>() is "default" or "plan" or "ask")
                {
                    _mode = parameters["modeId"]!.GetValue<string>();
                    Respond(id, []);
                }
                else
                {
                    Fail(id, -32602, "unknown mode");
                }
                break;
            case "session/prompt":
                _ = Task.Run(() => PromptAsync(id, parameters));
                break;
            default:
                Fail(id, -32601, $"fake-grok doesn't answer '{method}'.");
                break;
        }
    }

    private IEnumerable<string> QuietMethods()
    {
        if (signedIn)
        {
            yield return "cached_token";
        }
        if (Environment.GetEnvironmentVariable("XAI_API_KEY") is { Length: > 0 })
        {
            yield return "xai.api_key";
        }
    }

    private JsonObject Initialized()
    {
        var methods = new JsonArray();
        foreach (var method in QuietMethods().OrderBy(m => m == "cached_token" ? 1 : 0))
        {
            methods.Add(new JsonObject { ["id"] = method, ["name"] = method });
        }
        methods.Add(new JsonObject { ["id"] = "grok.com", ["name"] = "Sign in with Grok" });
        methods.Add(new JsonObject { ["id"] = "oidc", ["name"] = "Sign in with OIDC" });
        return new JsonObject
        {
            ["protocolVersion"] = 1,
            ["agentInfo"] = new JsonObject { ["name"] = "grok-build" },
            ["agentCapabilities"] = new JsonObject
            {
                ["loadSession"] = true,
                ["sessionCapabilities"] = new JsonObject { ["close"] = new JsonObject(), ["list"] = new JsonObject(), ["resume"] = new JsonObject() },
            },
            ["authMethods"] = methods,
            ["_meta"] = new JsonObject { ["agentVersion"] = "2.0.31", ["defaultAuthMethodId"] = QuietMethods().FirstOrDefault() },
        };
    }

    private static JsonObject Models() => new()
    {
        ["currentModelId"] = "grok-build",
        ["availableModels"] = new JsonArray
        {
            new JsonObject
            {
                ["modelId"] = "grok-build", ["name"] = "Grok Build", ["description"] = "The default coding model.",
                ["_meta"] = new JsonObject
                {
                    ["supportsReasoningEffort"] = true,
                    ["reasoningEfforts"] = new JsonArray("low", new JsonObject { ["value"] = "medium", ["default"] = true }, "high"),
                },
            },
            new JsonObject { ["modelId"] = "grok-build-fast", ["name"] = "Grok Build Fast", ["description"] = "Quicker, for small changes." },
        },
    };

    private JsonArray ConfigOptions() =>
    [
        new JsonObject
        {
            ["id"] = "model", ["name"] = "Model", ["type"] = "select", ["currentValue"] = _model,
            ["options"] = new JsonArray
            {
                new JsonObject { ["value"] = "grok-build", ["name"] = "Grok Build" },
                new JsonObject { ["value"] = "grok-build-fast", ["name"] = "Grok Build Fast" },
            },
        },
        new JsonObject
        {
            ["id"] = "reasoning_effort", ["name"] = "Reasoning effort", ["type"] = "select", ["currentValue"] = _effort,
            ["options"] = new JsonArray
            {
                new JsonObject { ["value"] = "low", ["name"] = "Low" },
                new JsonObject { ["value"] = "medium", ["name"] = "Medium" },
                new JsonObject { ["value"] = "high", ["name"] = "High" },
            },
        },
    ];

    private async Task PromptAsync(JsonNode id, JsonObject parameters)
    {
        var sessionId = parameters["sessionId"]!.GetValue<string>();
        var text = string.Concat((parameters["prompt"] as JsonArray ?? []).OfType<JsonObject>().Select(block => block["text"]?.GetValue<string>()));
        using var turn = _turn = new CancellationTokenSource();
        try
        {
            if (text == "SLOW")
            {
                Say(sessionId, "This reply takes its time, so there's a turn to stop.");
                await Task.Delay(TimeSpan.FromMinutes(10), turn.Token);
            }
            else if (text == "MODE")
            {
                Say(sessionId, $"mode: {_mode}");
            }
            else if (text.StartsWith("RUN_BASH ", StringComparison.Ordinal))
            {
                await RunBashAsync(sessionId, text["RUN_BASH ".Length..], turn.Token);
            }
            else if (text.StartsWith("WRITE_FILE ", StringComparison.Ordinal))
            {
                WriteFile(sessionId, text["WRITE_FILE ".Length..]);
            }
            else
            {
                Say(sessionId, $"pong: {text}");
            }
            Respond(id, new JsonObject { ["stopReason"] = "end_turn" });
        }
        catch (OperationCanceledException)
        {
            Respond(id, new JsonObject { ["stopReason"] = "cancelled" });
        }
    }

    private async Task RunBashAsync(string sessionId, string command, CancellationToken cancellationToken)
    {
        var callId = $"call-{Guid.NewGuid():N}";
        Update(sessionId, new JsonObject
        {
            ["sessionUpdate"] = "tool_call", ["toolCallId"] = callId, ["title"] = "bash", ["kind"] = "other", ["status"] = "pending",
            ["rawInput"] = new JsonObject { ["command"] = command },
            ["_meta"] = Tool("bash", "execute", new JsonObject { ["command"] = command, ["description"] = "Run a command" }),
        });
        var answer = await AskAsync("session/request_permission", new JsonObject
        {
            ["sessionId"] = sessionId,
            ["toolCall"] = new JsonObject { ["toolCallId"] = callId, ["title"] = "bash", ["rawInput"] = new JsonObject { ["command"] = command } },
            ["options"] = new JsonArray
            {
                new JsonObject { ["optionId"] = "enable-always-approve", ["name"] = "Allow always", ["kind"] = "allow_once" },
                new JsonObject { ["optionId"] = "allow", ["name"] = "Allow", ["kind"] = "allow_once" },
                new JsonObject { ["optionId"] = "reject", ["name"] = "Reject", ["kind"] = "reject_once" },
            },
        }, cancellationToken);
        var outcome = answer["outcome"] as JsonObject;
        var chosen = outcome?["optionId"]?.GetValue<string>() ?? outcome?["outcome"]?.GetValue<string>() ?? "none";
        var allowed = chosen == "allow";
        Update(sessionId, new JsonObject
        {
            ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = callId, ["status"] = allowed ? "completed" : "failed", ["kind"] = "execute",
            ["title"] = command,
            ["content"] = new JsonArray { new JsonObject { ["type"] = "content", ["content"] = new JsonObject { ["type"] = "text", ["text"] = allowed ? "ran" : "rejected" } } },
        });
        Say(sessionId, $"chose: {chosen}");
    }

    private void WriteFile(string sessionId, string path)
    {
        var callId = $"call-{Guid.NewGuid():N}";
        Update(sessionId, new JsonObject
        {
            ["sessionUpdate"] = "tool_call", ["toolCallId"] = callId, ["title"] = "write_file", ["kind"] = "other", ["status"] = "pending",
            ["rawInput"] = new JsonObject { ["file_path"] = path },
            ["_meta"] = Tool("write_file", "write", new JsonObject { ["path"] = path }),
        });
        Update(sessionId, new JsonObject
        {
            ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = callId, ["status"] = "completed", ["kind"] = "edit", ["title"] = $"Write {path}",
            ["locations"] = new JsonArray { new JsonObject { ["path"] = path } },
            ["content"] = new JsonArray { new JsonObject { ["type"] = "diff", ["path"] = path, ["oldText"] = "", ["newText"] = "hello\n" } },
        });
        Say(sessionId, $"wrote {path}");
    }

    private static JsonObject Tool(string name, string kind, JsonObject input) => new()
    {
        ["x.ai/tool"] = new JsonObject { ["version"] = 1, ["name"] = name, ["kind"] = kind, ["label"] = name, ["read_only"] = false, ["input"] = input },
    };

    private void Say(string sessionId, string text) => Update(sessionId, new JsonObject
    {
        ["sessionUpdate"] = "agent_message_chunk",
        ["content"] = new JsonObject { ["type"] = "text", ["text"] = text },
    });

    private void Update(string sessionId, JsonObject update) =>
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "session/update", ["params"] = new JsonObject { ["sessionId"] = sessionId, ["update"] = update } });

    private async Task<JsonObject> AskAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var reply = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_replyLock)
        {
            _replies[id] = reply;
        }
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
        return await reply.Task.WaitAsync(cancellationToken);
    }

    private void TakeReply(long id, JsonObject result)
    {
        TaskCompletionSource<JsonObject>? reply;
        lock (_replyLock)
        {
            _replies.Remove(id, out reply);
        }
        reply?.TrySetResult(result);
    }

    private void Respond(JsonNode id, JsonObject result) =>
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });

    private void Fail(JsonNode id, int code, string message) =>
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

    private void Send(JsonObject message)
    {
        lock (_writeLock)
        {
            _writer.WriteLine(message.ToJsonString());
        }
    }
}
