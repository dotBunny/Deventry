using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;

namespace Deventry.Core.Tests.Agents;

/// <summary>
/// Deventry's own tools as an MCP server (DESIGN.md §18, "Threads"), over the pipe an agent's helper reaches its tab by, and
/// the helper's part, which only passes on what it's given.
/// </summary>
public sealed class ClientToolServerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ClientToolServer Server(Func<ClientToolCall, CancellationToken, Task<ClientToolAnswer>> run, TimeSpan? budget = null) => new(
        "deventry",
        "1.3.0",
        new Dictionary<string, ClientTool> { ["send"] = new("deventry_send", "Sends it.", new JsonObject { ["type"] = "object" }, run) },
        budget);

    [Fact]
    public async Task An_agent_lists_the_tools_and_calls_one()
    {
        ClientToolCall? called = null;
        var server = Server((call, _) =>
        {
            called = call;
            return Task.FromResult(new ClientToolAnswer("Sent to Été.", true));
        }, TimeSpan.FromSeconds(150));
        await using var pipe = new AgentPipe("test", server.ServeAsync);
        await using var agent = await ToolServerClient.ConnectAsync(pipe.Name, Token);
        Assert.Empty(server.ListedTools);

        var started = (await agent.Request("initialize", new JsonObject { ["protocolVersion"] = "2025-11-25" }).Answer)["result"]!;
        Assert.Equal(("2025-11-25", "deventry"), (started["protocolVersion"]!.GetValue<string>(), started["serverInfo"]!["name"]!.GetValue<string>()));
        var tool = Assert.Single(await agent.ListToolsAsync());
        Assert.Equal(("send", "Sends it.", "object"), (tool["name"]!.GetValue<string>(), tool["description"]!.GetValue<string>(), tool["inputSchema"]!["type"]!.GetValue<string>()));
        Assert.Equal(["deventry_send"], server.ListedTools);

        var result = (await agent.Call("send", new JsonObject { ["to"] = "Été" }).Answer)["result"]!;

        Assert.Equal(("Sent to Été.", false), (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]!.GetValue<bool>()));
        Assert.Equal(("Été", TimeSpan.FromSeconds(150)), (called!.Arguments["to"]!.GetValue<string>(), called.Budget));
    }

    [Fact]
    public async Task A_call_that_waits_holds_up_nothing_else_and_can_be_called_off()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calledOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pipe = new AgentPipe("test", Server(async (_, token) =>
        {
            await using var registration = token.Register(() => calledOff.TrySetResult());
            waiting.TrySetResult();
            await calledOff.Task;
            token.ThrowIfCancellationRequested();
            return new ClientToolAnswer("Never.", true);
        }).ServeAsync);
        await using var agent = await ToolServerClient.ConnectAsync(pipe.Name, Token);

        var (id, answer) = agent.Call("send", []);
        await waiting.Task.WaitAsync(Waiting.Timeout, Token);
        Assert.NotNull((await agent.Request("ping", []).Answer)["result"]);
        await agent.NotifyAsync("notifications/cancelled", new JsonObject { ["requestId"] = id });

        await calledOff.Task.WaitAsync(Waiting.Timeout, Token);
        // What comes after it is still answered, and it isn't.
        Assert.NotNull((await agent.Request("ping", []).Answer)["result"]);
        Assert.False(answer.IsCompleted);
    }

    [Fact]
    public async Task A_call_under_way_is_called_off_when_the_agent_goes()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calledOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pipe = new AgentPipe("test", Server(async (_, token) =>
        {
            await using var registration = token.Register(() => calledOff.TrySetResult());
            waiting.TrySetResult();
            await calledOff.Task;
            throw new OperationCanceledException(token);
        }).ServeAsync);

        await using (var agent = await ToolServerClient.ConnectAsync(pipe.Name, Token))
        {
            _ = agent.Call("send", []);
            await waiting.Task.WaitAsync(Waiting.Timeout, Token);
        }

        await calledOff.Task.WaitAsync(Waiting.Timeout, Token);
    }

    [Fact]
    public async Task What_it_doesnt_know_or_cant_do_is_an_error_and_the_next_call_still_works()
    {
        var fails = true;
        await using var pipe = new AgentPipe("test", Server((_, _) => fails ? throw new InvalidOperationException("No tab.") : Task.FromResult(new ClientToolAnswer("Not sent.", false))).ServeAsync);
        await using var agent = await ToolServerClient.ConnectAsync(pipe.Name, Token);

        Assert.Equal(-32601, (await agent.Request("server/discover", []).Answer)["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await agent.Call("other", []).Answer)["error"]!["code"]!.GetValue<int>());
        var failed = (await agent.Call("send", []).Answer)["result"]!;
        Assert.Equal(("Deventry couldn't do this: No tab.", true), (failed["content"]![0]!["text"]!.GetValue<string>(), failed["isError"]!.GetValue<bool>()));
        fails = false;
        Assert.True((await agent.Call("send", []).Answer)["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task The_helper_passes_both_ways_until_the_tab_goes()
    {
        await using var fromAgent = new BlockingInput("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n");
        using var toAgent = new MemoryStream();
        var pipe = new AgentPipe("test", Server((_, _) => Task.FromResult(new ClientToolAnswer("", true))).ServeAsync);

        var relay = AgentPipeRelay.RunAsync(fromAgent, toAgent, pipe.Name, Waiting.Timeout, TimeProvider.System, Token);
        await Waiting.UntilAsync(() => Encoding.UTF8.GetString(toAgent.ToArray()).EndsWith('\n'), "the tab's answer");
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}\n", Encoding.UTF8.GetString(toAgent.ToArray()));

        // The agent's end stays open, as standard input does: the tab going ends it.
        await pipe.DisposeAsync();
        Assert.True(await relay.WaitAsync(Waiting.Timeout, Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("deventry-test-nobody-is-here")]
    public async Task The_helper_gives_up_with_no_tab_to_reach(string? pipeName)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();

        Assert.False(await AgentPipeRelay.RunAsync(input, output, pipeName, TimeSpan.FromMilliseconds(200), TimeProvider.System, Token));
    }

    /// <summary>Gives its text, then waits for more that never comes, as an agent's pipe does while it has nothing to ask.</summary>
    private sealed class BlockingInput(string text) : Stream
    {
        private readonly MemoryStream _text = new(Encoding.UTF8.GetBytes(text));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (await _text.ReadAsync(buffer, cancellationToken) is > 0 and var count)
            {
                return count;
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, cancellationToken);
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
