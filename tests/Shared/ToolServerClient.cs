using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace Deventry.Tests;

/// <summary>
/// An agent's end of Deventry's own MCP server (DESIGN.md §18, "Threads"), as the agent reaches it through the helper it
/// runs: JSON-RPC, a message a line, over the tab's pipe.
/// </summary>
internal sealed class ToolServerClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Task _reading;
    private long _nextId;

    private ToolServerClient(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _reading = Task.Run(ReadAsync);
    }

    public static async Task<ToolServerClient> ConnectAsync(string pipeName, CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(cancellationToken);
        return new ToolServerClient(pipe);
    }

    /// <summary>What an agent asks before it says its session has started: the server's tools.</summary>
    public async Task<IReadOnlyList<JsonObject>> ListToolsAsync()
    {
        await Request("initialize", new JsonObject { ["protocolVersion"] = "2025-11-25" }).Answer;
        await NotifyAsync("notifications/initialized", []);
        return [.. (await Request("tools/list", []).Answer)["result"]!["tools"]!.AsArray().Select(t => t!.AsObject())];
    }

    /// <summary>Calls a tool: the call's id, and the answer once it comes.</summary>
    public (long Id, Task<JsonObject> Answer) Call(string tool, JsonObject arguments) =>
        Request("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments });

    /// <summary>Sends a request: its id, and the whole answer once it comes.</summary>
    public (long Id, Task<JsonObject> Answer) Request(string method, JsonObject parameters)
    {
        var id = Interlocked.Increment(ref _nextId);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        return (id, SendAsync());

        async Task<JsonObject> SendAsync()
        {
            await WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
            return await answer.Task;
        }
    }

    public Task NotifyAsync(string method, JsonObject parameters) =>
        WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    private async Task WriteAsync(JsonObject message)
    {
        var line = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
        await _writing.WaitAsync();
        try
        {
            await _pipe.WriteAsync(line);
            await _pipe.FlushAsync();
        }
        finally
        {
            _writing.Release();
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            using var reader = new StreamReader(_pipe, new UTF8Encoding(false), leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line)
            {
                var message = JsonNode.Parse(line)!.AsObject();
                if (_pending.TryRemove(message["id"]!.GetValue<long>(), out var answer))
                {
                    answer.TrySetResult(message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed.
        }
    }

    /// <summary>The agent's helper goes: the tab's end sees the pipe close.</summary>
    public async ValueTask DisposeAsync()
    {
        await _pipe.DisposeAsync();
        await _reading;
        _writing.Dispose();
    }
}
