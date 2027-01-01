using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Deventry.Core.Agents;

/// <summary>
/// The tab's end of the pipe an agent's hook reaches it through (DESIGN.md §13, "Agents as plugins"), for an agent whose
/// hooks are commands: it runs Deventry's own executable in hook mode, which passes what the agent gave it to the tab whose
/// agent ran it (<see cref="AgentHookRelay"/>), over the pipe that tab's environment names. Each connection is one hook
/// call, a line of input, answered with a line. Dispose it as the tab's agent stops.
/// </summary>
public sealed class AgentHookPipe : IAsyncDisposable
{
    private readonly Func<JsonObject, CancellationToken, Task<JsonObject>> _answer;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;

    /// <param name="agent">A few letters of the agent's name, for the pipe's.</param>
    /// <param name="answer">The tab's answer to a hook call; called off the UI thread.</param>
    public AgentHookPipe(string agent, Func<JsonObject, CancellationToken, Task<JsonObject>> answer)
    {
        _answer = answer;
        Name = $"deventry-{agent}-{Guid.NewGuid().ToString("N")[..16]}";
        _listening = Task.Run(ListenAsync);
    }

    /// <summary>
    /// The pipe's name, for the tab's environment. On macOS and Linux the pipe is a socket at
    /// <c>$TMPDIR/CoreFxPipe_&lt;name&gt;</c>, whose path macOS keeps to 104 characters, and its <c>TMPDIR</c> takes 49.
    /// </summary>
    public string Name { get; }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                // The next call can connect while this one is answered.
                _ = AnswerAsync(server);
                server = null;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // A helper that went away: listen again.
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                using var reader = new StreamReader(server, new UTF8Encoding(false), leaveOpen: true);
                var line = await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false);
                var answer = line is { Length: > 0 } && JsonNode.Parse(line) is JsonObject input
                    ? await _answer(input, _stop.Token).ConfigureAwait(false)
                    : [];
                await using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
                await writer.WriteLineAsync(answer.ToJsonString().AsMemory(), _stop.Token).ConfigureAwait(false);
                await writer.FlushAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or ObjectDisposedException)
            {
                // The helper goes by having no answer.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _listening.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        _stop.Dispose();
    }
}

/// <summary>The helper's end: Deventry started by an agent as its hook.</summary>
public static class AgentHookRelay
{
    /// <summary>
    /// Passes the hook's input to the tab whose agent ran it, over the pipe <paramref name="pipeName"/>, and returns the
    /// tab's answer. Null with no tab to ask, or none answering within <paramref name="wait"/>: the agent's hook says what
    /// happens to the call then.
    /// </summary>
    public static async Task<string?> AskAsync(string input, string? pipeName, TimeSpan wait, TimeProvider time, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(pipeName))
        {
            return null;
        }
        try
        {
            // One line each way: the input as the agent wrote it may run over several.
            var line = (JsonNode.Parse(input) ?? new JsonObject()).ToJsonString();
            using var deadline = new CancellationTokenSource(wait, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(linked.Token).ConfigureAwait(false);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
            await writer.WriteLineAsync(line.AsMemory(), linked.Token).ConfigureAwait(false);
            await writer.FlushAsync(linked.Token).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
            return await reader.ReadLineAsync(linked.Token).ConfigureAwait(false) is { Length: > 0 } answer ? answer : null;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or UnauthorizedAccessException or TimeoutException)
        {
            return null;
        }
    }
}
