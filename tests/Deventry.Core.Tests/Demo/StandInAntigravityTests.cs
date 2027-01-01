using System.IO.Pipelines;
using System.Text;
using System.Threading.Channels;
using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Demo;

/// <summary>
/// Deventry standing in for Google Antigravity in its demo (DESIGN.md §11, "Demo mode"; §18, "Google Antigravity CLI, a
/// fourth agent"), driven by a real <see cref="AntigravitySession"/>: it replays the demo tab's conversation, answers a
/// message with an example turn, running nothing, carries a session on as a copy, and says it's signed in.
/// </summary>
public sealed class StandInAntigravityTests : IDisposable
{
    private readonly TempFolder _root = new("deventry-stand-in-antigravity");

    public void Dispose() => _root.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Home => _root.Combine("agy-home");

    /// <summary>A session's connection to a stand-in running in the test, through two pipes.</summary>
    private sealed class InProcess : IClaudeTransport
    {
        private readonly Pipe _toStandIn = new();
        private readonly Pipe _fromStandIn = new();
        private readonly Channel<string> _output = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<TransportExit> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public InProcess(string home, string folder, Func<string, StandInReply>? reply, bool signedIn)
        {
            var standIn = new StandInAntigravity(_toStandIn.Reader.AsStream(), _fromStandIn.Writer.AsStream(), TimeProvider.System, home, folder, TimeSpan.Zero, reply, signedIn);
            _ = Task.Run(async () =>
            {
                var code = await standIn.RunAsync(["acp", "--add-dir", "/somewhere"]);
                await _fromStandIn.Writer.CompleteAsync();
                _exit.TrySetResult(new TransportExit(code, ""));
            });
            _ = Task.Run(async () =>
            {
                using var reader = new StreamReader(_fromStandIn.Reader.AsStream(), Encoding.UTF8);
                while (await reader.ReadLineAsync() is { } line)
                {
                    _output.Writer.TryWrite(line);
                }
                _output.Writer.TryComplete();
            });
        }

        public ChannelReader<string> Output => _output.Reader;

        public Task<TransportExit> Completion => _exit.Task;

        public async ValueTask SendAsync(string line, CancellationToken cancellationToken = default) =>
            await _toStandIn.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), cancellationToken);

        public void CloseInput() => _toStandIn.Writer.Complete();

        public void Terminate() => CloseInput();

        public ValueTask DisposeAsync()
        {
            CloseInput();
            return ValueTask.CompletedTask;
        }
    }

    private AntigravitySession Session(Func<string, StandInReply>? reply = null, bool signedIn = true) =>
        new(new InProcess(Home, _root.Path, reply, signedIn), TimeProvider.System);

    private AntigravityStartOptions Options => new() { WorkingDirectory = _root.Path };

    [Theory]
    [InlineData("--version", true, 0, StandInAntigravity.Version)]
    [InlineData("login --status", true, 0, DemoAntigravity.SignedInAs)]
    [InlineData("login --status", false, 1, "Not signed in.")]
    public async Task It_says_its_version_and_whether_its_signed_in(string args, bool signedIn, int exitCode, string expected)
    {
        var output = new MemoryStream();

        Assert.Equal(exitCode, await new StandInAntigravity(new MemoryStream(), output, TimeProvider.System, Home, _root.Path, signedIn: signedIn).RunAsync(args.Split(' ')));

        Assert.Equal(expected, Encoding.UTF8.GetString(output.ToArray()).Trim());
    }

    /// <summary>Its limits are in Antigravity's own form, and the same windows each time it's asked.</summary>
    [Fact]
    public async Task It_says_its_plans_limits()
    {
        var now = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

        var (first, later) = (await AskAsync(now), await AskAsync(now.AddMinutes(20)));

        Assert.Equal([("Session", 22), ("Weekly", 31), ("Claude/GPT", 5), ("Claude/GPT", 14)], first.Limits.Select(l => (l.Label, l.Percent)));
        Assert.All(first.Limits, l => Assert.True(l.ResetsAt > now));
        Assert.Equal(first.Limits, later.Limits);

        async Task<Usage.UsageSnapshot> AskAsync(DateTimeOffset at)
        {
            var output = new MemoryStream();
            var standIn = new StandInAntigravity(new MemoryStream(), output, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(at), Home, _root.Path);
            Assert.Equal(0, await standIn.RunAsync([.. AntigravityArguments.Usage]));
            return AntigravityUsage.From(Core.Json.JsonTree.ParseObject(Encoding.UTF8.GetString(output.ToArray()))!, at)!;
        }
    }

    [Fact]
    public async Task The_demo_tab_loads_its_conversation_and_gets_an_example_turn_that_is_kept()
    {
        var folder = _root.CreateFolder("starfall");
        var tab = DemoAntigravity.Write(Home, folder, DateTimeOffset.Now);
        await using (var session = Session())
        {
            await session.StartAsync(Options with { Resume = tab.SessionId, Model = tab.Overrides.Model, Effort = tab.Overrides.Effort }, Token);
            var turns = await session.ReadTurnsAsync(Token);

            Assert.Equal((DemoAntigravity.Session, DemoAntigravity.Model, DemoAntigravity.Effort), (session.SessionId, session.Model, session.Effort));
            Assert.Equal(2, turns.Count(t => t.Event is PromptReplayed));
            var calls = turns.Select(t => t.Event).OfType<AssistantMessageReceived>().SelectMany(a => a.Message.Content.OfType<ToolUseBlock>()).Select(u => u.Call.Kind);
            Assert.Equal([ToolKind.Command, ToolKind.Read, ToolKind.Todo, ToolKind.Write, ToolKind.Write, ToolKind.Todo, ToolKind.Command, ToolKind.Todo], calls);

            foreach (var expected in new[] { "This is **Deventry's demo**, and I'm a stand-in for Google Antigravity", "That was a tool call" })
            {
                await session.SendUserMessageAsync("Show me the demo", [], null, null, Token);
                Assert.StartsWith(expected, (await session.ReadUntilAsync<TurnCompleted>()).Match.Result.Result, StringComparison.Ordinal);
            }
        }

        await using var again = Session();
        await again.StartAsync(Options with { Resume = tab.SessionId }, Token);
        Assert.Equal(4, (await again.ReadTurnsAsync(Token)).Count(t => t.Event is PromptReplayed));
    }

    [Fact]
    public async Task A_copy_from_any_step_of_a_turn_has_that_turn_and_none_after_it()
    {
        var tab = DemoAntigravity.Write(Home, _root.CreateFolder("starfall"), DateTimeOffset.Now);

        foreach (var (point, prompts) in new[] { ("step-4", 1), ("step-2", 1), (null, 2), ("step-8", 2) })
        {
            await using var copy = Session();
            await copy.StartAsync(Options with { Resume = tab.SessionId, Fork = true, ForkAt = point }, Token);
            Assert.NotEqual(tab.SessionId, copy.SessionId);
            Assert.Equal(prompts, (await copy.ReadTurnsAsync(Token)).Count(t => t.Event is PromptReplayed));
        }
        await using var beyond = Session();
        await Assert.ThrowsAnyAsync<Exception>(() => beyond.StartAsync(Options with { Resume = tab.SessionId, Fork = true, ForkAt = "step-999" }, Token));
    }

    [Fact]
    public async Task One_thats_gone_or_signed_out_says_so()
    {
        await using var gone = Session();
        await Assert.ThrowsAsync<AgentSessionMissingException>(() => gone.StartAsync(Options with { Resume = Guid.NewGuid().ToString() }, Token));

        await using var signedOut = Session(signedIn: false);
        await Assert.ThrowsAsync<AntigravitySignInRequiredException>(() => signedOut.StartAsync(Options, Token));
    }

    [Fact]
    public async Task Stopping_a_turn_ends_it_stopped()
    {
        await using var session = Session(_ => new("A reply that waits for Stop.", TimeSpan.FromMinutes(10)));
        await session.StartAsync(Options, Token);

        await session.SendUserMessageAsync("Hello", [], null, null, Token);
        await session.ReadUntilAsync<TextDelta>();
        await session.InterruptAsync(Token);

        Assert.Equal(TurnOutcome.Stopped, (await session.ReadUntilAsync<TurnCompleted>()).Match.Result.Outcome);
    }
}
