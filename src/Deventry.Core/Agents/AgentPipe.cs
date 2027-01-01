using System.IO.Pipes;

namespace Deventry.Core.Agents;

/// <summary>
/// The tab's end of a pipe that Deventry's helpers reach it through (DESIGN.md §13, "Agents as plugins"): an agent can only
/// run a command, so it runs Deventry's own executable, which connects to the tab whose agent ran it, over the pipe that
/// tab's environment names. Each connection is served on its own. Dispose it as the tab's agent stops.
/// </summary>
public sealed class AgentPipe : IAsyncDisposable
{
    private readonly Func<Stream, CancellationToken, Task> _serve;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;

    /// <param name="agent">A few letters of the agent's name, for the pipe's.</param>
    /// <param name="serve">Serves one connection, off the UI thread, until it's done with it or the token is cancelled.</param>
    public AgentPipe(string agent, Func<Stream, CancellationToken, Task> serve)
    {
        _serve = serve;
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
                // The next helper can connect while this one is served.
                _ = ServeAsync(server);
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

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                await _serve(server, _stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The helper went, or the tab's agent is stopping.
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

/// <summary>The helper's end of a pipe it only passes on: what the agent writes to it goes to the tab, and back.</summary>
public static class AgentPipeRelay
{
    /// <summary>
    /// Passes <paramref name="input"/> on to the tab behind the pipe <paramref name="pipeName"/>, and what the tab says to
    /// <paramref name="output"/>, until either end closes. False with no tab to reach within <paramref name="wait"/>.
    /// </summary>
    public static async Task<bool> RunAsync(Stream input, Stream output, string? pipeName, TimeSpan wait, TimeProvider time, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(pipeName))
        {
            return false;
        }
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var deadline = new CancellationTokenSource(wait, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            await pipe.ConnectAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or TimeoutException)
        {
            return false;
        }
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // A read of standard input can't be called off, so it's left to end with the process.
        await Task.WhenAny(PassAsync(input, pipe, ended.Token), PassAsync(pipe, output, ended.Token)).ConfigureAwait(false);
        await ended.CancelAsync().ConfigureAwait(false);
        return true;
    }

    private static async Task PassAsync(Stream from, Stream to, CancellationToken cancellationToken)
    {
        // Off the caller: reading standard input holds its thread, on Windows, however it's asked.
        await Task.Yield();
        var buffer = new byte[16 * 1024];
        try
        {
            while (await from.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var count)
            {
                await to.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                await to.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // An end that closed.
        }
    }
}
