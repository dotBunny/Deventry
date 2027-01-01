using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Agents;

/// <summary>
/// Deventry's own tools (<see cref="AgentLaunch.ClientTools"/>) as an MCP server, for an agent that takes tools only from
/// those (DESIGN.md §18, "Threads"). The agent runs Deventry's helper as the server, which passes what it's asked to the tab
/// over a pipe (<see cref="AgentPipe"/>, <see cref="AgentPipeRelay"/>), so the server itself is here, in the tab. It speaks
/// JSON-RPC, a message a line, and does what MCP's tools need: <c>initialize</c>, <c>tools/list</c>, <c>tools/call</c>,
/// and calls that are called off.
/// </summary>
/// <param name="name">The server's name, which the agent puts before its tools'.</param>
/// <param name="tools">Each tool, by the name the server gives it.</param>
/// <param name="budget">How long the agent waits for a call's answer, less a margin: what a tool is told it has.</param>
public sealed class ClientToolServer(string name, string version, IReadOnlyDictionary<string, ClientTool> tools, TimeSpan? budget = null)
{
    private const int MethodNotFound = -32601;
    private const int InvalidParameters = -32602;

    private volatile bool _isListed;

    /// <summary>The client tools the agent has, by their own names: none until it has asked what the server's are.</summary>
    public IReadOnlyList<string> ListedTools => _isListed ? [.. tools.Values.Select(tool => tool.Name)] : [];

    /// <summary>Answers what comes on <paramref name="connection"/> until it closes; calls still under way then are called off.</summary>
    public async Task ServeAsync(Stream connection, CancellationToken cancellationToken)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var writing = new SemaphoreSlim(1, 1);
        var calls = new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
        var running = new ConcurrentDictionary<Task, bool>();
        using var reader = new StreamReader(connection, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        try
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (Parse(line) is not { } message || message.GetString("method") is not { } method)
                {
                    continue;
                }
                var parameters = message.GetObject("params") ?? [];
                if (message["id"] is not { } id)
                {
                    if (method == "notifications/cancelled" && parameters["requestId"]?.ToJsonString() is { } called && calls.TryGetValue(called, out var call))
                    {
                        await call.CancelAsync().ConfigureAwait(false);
                    }
                    continue;
                }
                if (method == "tools/call")
                {
                    // Beside the others: one can wait on the user for minutes, and be called off meanwhile. Known before the next line is read.
                    var source = CancellationTokenSource.CreateLinkedTokenSource(ended.Token);
                    var key = id.ToJsonString();
                    calls[key] = source;
                    var task = Task.Run(() => CallAsync(id, key, parameters, source), CancellationToken.None);
                    running[task] = true;
                    _ = task.ContinueWith(done => running.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    continue;
                }
                await WriteAsync(Answer(id, method, parameters)).ConfigureAwait(false);
            }
        }
        finally
        {
            await ended.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(running.Keys).ConfigureAwait(false);
        }

        async Task CallAsync(JsonNode id, string key, JsonObject parameters, CancellationTokenSource source)
        {
            try
            {
                var answer = await RunAsync(parameters, source.Token).ConfigureAwait(false);
                // An agent that called it off reads no answer.
                if (!source.IsCancellationRequested)
                {
                    await WriteAsync(answer is null
                        ? Error(id, InvalidParameters, $"Deventry has no tool named {parameters.GetString("name")}.")
                        : Result(id, new JsonObject
                        {
                            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = answer.Text }),
                            ["isError"] = !answer.Success,
                        })).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // Called off, or its agent went.
            }
            finally
            {
                calls.TryRemove(key, out _);
                source.Dispose();
            }
        }

        async Task WriteAsync(JsonObject message)
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
            await writing.WaitAsync(ended.Token).ConfigureAwait(false);
            try
            {
                await connection.WriteAsync(bytes, ended.Token).ConfigureAwait(false);
                await connection.FlushAsync(ended.Token).ConfigureAwait(false);
            }
            finally
            {
                writing.Release();
            }
        }
    }

    private async Task<ClientToolAnswer?> RunAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        if (!tools.TryGetValue(parameters.GetString("name") ?? "", out var tool))
        {
            return null;
        }
        try
        {
            return await tool.Run(new ClientToolCall(parameters.GetObject("arguments") ?? [], budget), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new($"Deventry couldn't do this: {ex.Message}", false);
        }
    }

    private JsonObject Answer(JsonNode id, string method, JsonObject parameters)
    {
        switch (method)
        {
            case "initialize":
                return Result(id, new JsonObject
                {
                    // Tools have been the same in every version so far: the agent's own.
                    ["protocolVersion"] = parameters.GetString("protocolVersion") ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = name, ["title"] = "Deventry", ["version"] = version },
                });
            case "ping":
                return Result(id, []);
            case "tools/list":
                _isListed = true;
                return Result(id, new JsonObject
                {
                    ["tools"] = new JsonArray([.. tools.Select(tool => (JsonNode)new JsonObject
                    {
                        ["name"] = tool.Key,
                        ["description"] = tool.Value.Description,
                        ["inputSchema"] = tool.Value.Parameters.DeepClone(),
                    })]),
                });
            default:
                return Error(id, MethodNotFound, $"Deventry's server doesn't do {method}.");
        }
    }

    private static JsonObject Result(JsonNode id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };

    private static JsonObject Error(JsonNode id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private static JsonObject? Parse(string line)
    {
        try
        {
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
