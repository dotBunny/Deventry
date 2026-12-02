using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Copilot;

internal sealed class CopilotRequestException(string method, int code, string message)
    : Exception($"GitHub Copilot rejected '{method}': {message}")
{
    public string Method { get; } = method;

    public int Code { get; } = code;
}

internal sealed class CopilotRpc(Func<string, CancellationToken, ValueTask> sendLine, TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<long, Pending> _pending = new();
    private long _nextId;
    private Exception? _failure;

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

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
            try
            {
                return await pending.Completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                if (unsent is not null)
                {
                    throw new IOException($"Couldn't send '{method}' to GitHub Copilot: {unsent.Message}", unsent);
                }
                throw new TimeoutException($"GitHub Copilot didn't answer '{method}' within {timeout}.");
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
            pending.Completion.TrySetException(new CopilotRequestException(pending.Method, code, error.GetString("message") ?? "unknown error"));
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
