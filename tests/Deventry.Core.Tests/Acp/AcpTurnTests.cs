using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.Core.Acp;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Acp;

/// <summary>
/// What every agent's session over the Agent Client Protocol does with turns (<see cref="AcpSession"/>), driven through
/// GitHub Copilot's, which takes one prompt at a time.
/// </summary>
public sealed class AcpTurnTests : IAsyncDisposable
{
    private const string SessionId = "session-1";
    private readonly FakeTransport _transport = new();
    private readonly FakeTimeProvider _time = new();
    private readonly CopilotSession _session;

    public AcpTurnTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["agentCapabilities"] = new JsonObject() };
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject { ["sessionId"] = SessionId, ["models"] = new JsonObject { ["currentModelId"] = "second" } };
        _session = new CopilotSession(_transport, _time);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _session.DisposeAsync();

    private Task StartAsync() => _session.StartAsync(new CopilotStartOptions { WorkingDirectory = @"C:\Demo\starfall" }, Token);

    private ValueTask SendAsync(string text) => _session.SendUserMessageAsync(text, [], null, new MessageStamp($"id-{text}", true), Token);

    private Task<JsonObject> PromptAsync(string text) =>
        _transport.WaitForSentAsync(s => s.GetString("method") == "session/prompt" && s["params"]!["prompt"]![0]!["text"]!.GetValue<string>() == text);

    private int Prompts => _transport.Sent.Count(s => s.GetString("method") == "session/prompt");

    private void Finish(JsonObject prompt, string stopReason = "end_turn") => _transport.EmitJson(new JsonObject
    {
        ["jsonrpc"] = "2.0", ["id"] = prompt["id"]!.DeepClone(), ["result"] = new JsonObject { ["stopReason"] = stopReason },
    });

    private void Say(string text) => _transport.EmitJson(new JsonObject
    {
        ["jsonrpc"] = "2.0", ["method"] = "session/update",
        ["params"] = new JsonObject
        {
            ["sessionId"] = SessionId,
            ["update"] = new JsonObject { ["sessionUpdate"] = "agent_message_chunk", ["content"] = new JsonObject { ["type"] = "text", ["text"] = text } },
        },
    });

    /// <summary>The session's events up to the first of <typeparamref name="T"/>, which is the last of them.</summary>
    private async Task<List<SessionEvent>> UntilAsync<T>() where T : SessionEvent
    {
        var seen = new List<SessionEvent>();
        await foreach (var item in _session.Events.ReadAllAsync(Token))
        {
            seen.Add(item);
            if (item is T)
            {
                break;
            }
        }
        return seen;
    }

    [Fact]
    public async Task A_message_sent_during_a_turn_waits_for_its_end_and_then_goes()
    {
        await StartAsync();
        await SendAsync("first");
        var first = await PromptAsync("first");

        await SendAsync("second");
        Assert.Equal(1, Prompts);
        Finish(first);

        var second = await PromptAsync("second");
        var seen = await UntilAsync<TurnCompleted>();
        Assert.Equal(["id-first"], seen.OfType<PromptReplayed>().Select(p => p.Message.Uuid));
        Finish(second);
        seen = await UntilAsync<TurnCompleted>();
        // Its card learns it went only as it does.
        Assert.Equal(["id-second"], seen.OfType<PromptReplayed>().Select(p => p.Message.Uuid));
        Assert.Single(seen.OfType<TurnStarted>());
    }

    [Fact]
    public async Task A_message_waiting_for_the_turns_end_can_be_taken_back()
    {
        await StartAsync();
        await SendAsync("first");
        var first = await PromptAsync("first");
        await SendAsync("second");
        await SendAsync("third");

        Assert.True(await _session.CancelQueuedMessageAsync("id-second", Token));
        Assert.False(await _session.CancelQueuedMessageAsync("id-second", Token));
        Assert.False(await _session.CancelQueuedMessageAsync("id-first", Token));
        Finish(first);

        await PromptAsync("third");
        Assert.Equal(2, Prompts);
    }

    [Fact]
    public async Task Stopping_a_turn_gives_back_what_waited_behind_it()
    {
        await StartAsync();
        await SendAsync("first");
        var first = await PromptAsync("first");
        await SendAsync("second");

        var receipt = await _session.InterruptAsync(cancelQueued: true, Token);

        Assert.Equal(["id-second"], receipt.Cancelled);
        Assert.Empty(receipt.StillQueued);
        Finish(first, "cancelled");
        await UntilAsync<TurnCompleted>();
        Assert.Equal(SessionState.Idle, _session.State);
        Assert.Equal(1, Prompts);
    }

    [Fact]
    public async Task A_turn_takes_as_long_as_it_takes()
    {
        await StartAsync();
        await SendAsync("first");
        var first = await PromptAsync("first");

        _time.Advance(TimeSpan.FromHours(3));
        Say("done");
        Finish(first);

        var completed = Assert.IsType<TurnCompleted>((await UntilAsync<TurnCompleted>())[^1]);
        Assert.Equal((false, "done"), (completed.Result.IsError, completed.Result.Result));
    }

    [Fact]
    public async Task What_the_agent_says_between_calls_is_a_message_of_its_own_and_the_last_is_the_turns_reply()
    {
        await StartAsync();
        await SendAsync("first");
        var first = await PromptAsync("first");

        Say("Looking ");
        Say("at it.");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["method"] = "session/update",
            ["params"] = new JsonObject
            {
                ["sessionId"] = SessionId,
                ["update"] = new JsonObject { ["sessionUpdate"] = "tool_call", ["toolCallId"] = "c1", ["title"] = "Viewing README.md", ["kind"] = "read", ["rawInput"] = new JsonObject { ["path"] = "README.md" } },
            },
        });
        Say("Fixed.");
        Finish(first);

        var seen = await UntilAsync<TurnCompleted>();
        Assert.Equal(["Looking at it.", "Fixed."], seen.OfType<AssistantMessageReceived>().SelectMany(m => m.Message.Content).OfType<TextBlock>().Select(t => t.Text));
        Assert.Equal("Fixed.", Assert.IsType<TurnCompleted>(seen[^1]).Result.Result);
    }

    [Fact]
    public async Task What_the_agent_says_with_no_turn_open_is_whole_once_its_quiet()
    {
        await StartAsync();

        Say("The server ");
        Say("stopped.");
        await UntilAsync<TextDelta>();
        await UntilAsync<TextDelta>();
        _time.Advance(AcpSession.QuietAfterTurn);

        var message = Assert.IsType<AssistantMessageReceived>((await UntilAsync<AssistantMessageReceived>())[^1]).Message;
        Assert.Equal("The server stopped.", Assert.IsType<TextBlock>(Assert.Single(message.Content)).Text);
        Assert.Equal(SessionState.Idle, _session.State);
    }

    [Fact]
    public async Task An_exit_during_a_turn_fails_it_and_sends_nothing_that_waited()
    {
        await StartAsync();
        await SendAsync("first");
        await PromptAsync("first");
        await SendAsync("second");

        _transport.Exit(1, "crashed");

        await UntilAsync<SessionExited>();
        Assert.Equal(1, Prompts);
        Assert.Equal(SessionState.Exited, _session.State);
    }
}
