using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Acp;

/// <summary>A request that an agent answered with an error.</summary>
/// <param name="agent">The agent's name, for the message.</param>
public sealed class AcpRequestException(string agent, string method, int code, string message)
    : Exception($"{agent} rejected '{method}': {message}")
{
    /// <summary>ACP's error for a request that needs the user to sign in first.</summary>
    public const int AuthRequired = -32000;

    /// <summary>ACP's error for something the request names that isn't there, such as a session to load.</summary>
    public const int ResourceNotFound = -32002;

    /// <summary>JSON-RPC's error for parameters it can't take.</summary>
    public const int InvalidParameters = -32602;

    /// <summary>JSON-RPC's error for one the program hit itself.</summary>
    public const int InternalError = -32603;

    public string Method { get; } = method;

    public int Code { get; } = code;
}

/// <summary>
/// The JSON-RPC side of an agent's Agent Client Protocol endpoint (DESIGN.md §18, "How it's built: Antigravity"): sends
/// requests and matches the agent's responses to them by <c>id</c>, as Codex's <c>CodexRpc</c> does for Codex. Ids are
/// 1, 2, … in send order.
/// </summary>
/// <param name="agent">The agent's name, for what an error says.</param>
internal sealed class AcpRpc(string agent, Func<string, CancellationToken, ValueTask> sendLine, TimeProvider timeProvider)
{
    /// <summary>How long a request without a time limit that couldn't be written waits for the exit that says why.</summary>
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<long, Pending> _pending = new();
    private long _nextId;
    private Exception? _failure;

    /// <param name="timeout">How long to wait for the answer: <see cref="Timeout.InfiniteTimeSpan"/> for a turn, which takes as long as it takes.</param>
    public async Task<JsonObject> RequestAsync(string method, JsonObject? parameters, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var pending = new Pending(method);
        _pending[id] = pending;
        using var timeoutSource = new CancellationTokenSource(timeout, timeProvider);
        try
        {
            IOException? unsent = null;
            if (Volatile.Read(ref _failure) is { } failure)
            {
                pending.Completion.TrySetException(failure);
            }
            else
            {
                var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
                if (parameters is not null)
                {
                    request["params"] = parameters;
                }
                try
                {
                    await sendLine(request.ToJsonString(), cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    // Its input closed because it's exiting: its exit fails the request with why, which a broken pipe doesn't say.
                    unsent = ex;
                }
            }

            using var exitSource = unsent is not null && timeout == Timeout.InfiniteTimeSpan ? new CancellationTokenSource(ExitWait, timeProvider) : null;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token, exitSource?.Token ?? CancellationToken.None);
            try
            {
                return await pending.Completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (unsent is not null)
                {
                    throw new IOException($"Couldn't send '{method}' to {agent}: {unsent.Message}", unsent);
                }
                throw new TimeoutException($"{agent} didn't answer '{method}' within {timeout}.");
            }
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public ValueTask NotifyAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        var notification = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
        {
            notification["params"] = parameters;
        }
        return sendLine(notification.ToJsonString(), cancellationToken);
    }

    public ValueTask RespondAsync(JsonNode id, JsonObject result, CancellationToken cancellationToken) =>
        sendLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString(), cancellationToken);

    public ValueTask RespondErrorAsync(JsonNode id, int code, string message, CancellationToken cancellationToken) =>
        sendLine(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        }.ToJsonString(), cancellationToken);

    public bool TryComplete(JsonObject response)
    {
        if (response["id"] is not JsonValue idValue || !idValue.TryGetValue<long>(out var id) || !_pending.TryRemove(id, out var pending))
        {
            return false;
        }
        if (response["error"] is JsonObject error)
        {
            var code = error["code"] is JsonValue codeValue && codeValue.TryGetValue<int>(out var parsed) ? parsed : 0;
            pending.Completion.TrySetException(new AcpRequestException(agent, pending.Method, code, error.GetString("message") ?? "unknown error"));
        }
        else
        {
            pending.Completion.TrySetResult(response.GetObject("result") ?? []);
        }
        return true;
    }

    public void FailAll(Exception exception)
    {
        Volatile.Write(ref _failure, exception);
        foreach (var id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out var pending))
            {
                pending.Completion.TrySetException(exception);
            }
        }
    }

    private sealed class Pending(string method)
    {
        public string Method { get; } = method;

        public TaskCompletionSource<JsonObject> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
