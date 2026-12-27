using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Demo;

/// <summary>
/// Deventry standing in for GitHub Copilot in its demo (DESIGN.md §11, "Demo mode"; §18, "GitHub Copilot CLI, a third
/// agent"), driven by a real <see cref="CopilotSession"/>: it says it's Copilot, replays the demo tab's conversation,
/// answers a message with an example turn, running nothing, and says who it's signed in as.
/// </summary>
public sealed class StandInCopilotTests : IDisposable
{
    private readonly TempFolder _root = new("deventry-stand-in-copilot");

    public void Dispose() => _root.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A <see cref="CopilotSession"/>'s connection to a stand-in running in the test, through two pipes.</summary>
    private sealed class InProcess : IClaudeTransport
    {
        private readonly Pipe _toStandIn = new();
        private readonly Pipe _fromStandIn = new();
        private readonly Channel<string> _output = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<TransportExit> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public InProcess(string copilotHome, string folder, Func<string, StandInReply>? reply, bool signedIn = true)
        {
            var standIn = new StandInCopilot(_toStandIn.Reader.AsStream(), _fromStandIn.Writer.AsStream(), TimeProvider.System, copilotHome, folder, TimeSpan.Zero, reply, signedIn);
            _ = Task.Run(async () =>
            {
                var code = await standIn.RunAsync(["--acp", "--stdio", "--no-auto-update"]);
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

    private static CopilotSession Session(string home, string folder, Func<string, StandInReply>? reply = null) =>
        new(new InProcess(home, folder, reply), TimeProvider.System);

    [Fact]
    public async Task It_says_its_version()
    {
        var output = new MemoryStream();

        Assert.Equal(0, await new StandInCopilot(new MemoryStream(), output, TimeProvider.System, _root.Path, _root.Path).RunAsync(["--version"]));

        Assert.Equal(Version.Parse(StandInCopilot.Version), CopilotLocator.ParseVersion(Encoding.UTF8.GetString(output.ToArray())));
    }

    [Fact]
    public async Task Its_account_endpoint_says_who_its_signed_in_as_the_models_and_the_quota()
    {
        var requests = new MemoryStream();
        string[] methods = ["auth.getStatus", "models.list", "account.getQuota", "account.logoutCurrent"];
        for (var i = 0; i < methods.Length; i++)
        {
            await ContentLengthMessages.WriteAsync(requests, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = i, ["method"] = methods[i], ["params"] = new JsonObject() }.ToJsonString(), Token);
        }
        requests.Position = 0;
        var output = new MemoryStream();

        Assert.Equal(0, await new StandInCopilot(requests, output, TimeProvider.System, _root.Path, _root.Path).RunAsync(["--headless", "--stdio", "--no-auto-update"]));

        output.Position = 0;
        var answers = methods.Select(_ => JsonNode.Parse(ContentLengthMessages.Read(output)!)!.AsObject()).ToList();
        Assert.Equal((true, DemoCopilot.Login), (answers[0]["result"]!["isAuthenticated"]!.GetValue<bool>(), answers[0]["result"]!["login"]!.GetValue<string>()));
        Assert.Equal(DemoCopilot.Offered.Select(m => m.Value), CopilotModels.FromList(answers[1]["result"]!["models"]!.AsArray()).Select(m => m.Value));
        var premium = answers[2]["result"]!["quotaSnapshots"]!["premium_interactions"]!;
        Assert.Equal((DemoCopilot.PremiumRequests, DemoCopilot.PremiumRequestsUsed), (premium["entitlementRequests"]!.GetValue<int>(), premium["usedRequests"]!.GetValue<int>()));
        // The demo's account stays signed in.
        Assert.NotNull(answers[3]["error"]);
    }

    [Fact]
    public async Task The_demo_tab_loads_its_conversation_and_gets_an_example_turn_that_is_kept()
    {
        var folder = _root.CreateFolder("orbit-game");
        var home = _root.Combine("copilot-home");
        var tab = DemoCopilot.Write(home, folder, DateTimeOffset.Now);
        await using (var session = Session(home, folder))
        {
            await session.StartAsync(new CopilotStartOptions { WorkingDirectory = folder, Resume = tab.SessionId, Model = tab.Overrides.Model, Effort = tab.Overrides.Effort }, Token);
            var turns = await session.ReadTurnsAsync(Token);

            Assert.Equal((DemoCopilot.Session, DemoCopilot.Model, DemoCopilot.Tier), (session.SessionId, session.Model, session.Effort));
            Assert.Equal(StandInCopilot.Version, session.Version);
            Assert.Equal(["Auto (Fusion)", "GPT-5.5", "Claude Opus 5.5", "Claude Sonnet 5.5"], session.Initialization!.Models.Select(m => m.DisplayName));
            Assert.Equal(2, turns.Count(t => t.Event is PromptReplayed));
            var calls = turns.Select(t => t.Event).OfType<AssistantMessageReceived>().SelectMany(a => a.Message.Content.OfType<ToolUseBlock>()).Select(u => u.Call.Kind).ToList();
            Assert.Equal([ToolKind.Search, ToolKind.Read, ToolKind.Write, ToolKind.Command], calls);

            await session.SendUserMessageAsync("Show me the demo", [], null, null, Token);
            var (done, _) = await session.ReadUntilAsync<TurnCompleted>();

            Assert.StartsWith("This is **Deventry's demo**, and I'm a stand-in for GitHub Copilot", done.Result.Result, StringComparison.Ordinal);
        }

        // Kept with the session, as Copilot keeps its conversations.
        await using var again = Session(home, folder);
        await again.StartAsync(new CopilotStartOptions { WorkingDirectory = folder, Resume = tab.SessionId }, Token);
        Assert.Equal(3, (await again.ReadTurnsAsync(Token)).Count(t => t.Event is PromptReplayed));
    }

    [Fact]
    public async Task A_new_session_offers_its_modes_and_a_models_efforts_and_can_be_picked_up_again()
    {
        var home = _root.Combine("copilot-home");
        string id;
        await using (var session = Session(home, _root.Path))
        {
            await session.StartAsync(new CopilotStartOptions { WorkingDirectory = _root.Path, Model = "gpt-5.5", Effort = "high", Mode = CopilotModes.Plan }, Token);

            Assert.Equal(("gpt-5.5", "high", CopilotModes.Plan), (session.Model, session.Effort, session.PermissionMode));
            Assert.Equal([CopilotModes.Agent, CopilotModes.Plan, CopilotModes.Autopilot], session.AvailableModes);
            id = session.SessionId!;
        }
        await using var again = Session(home, _root.Path);
        await again.StartAsync(new CopilotStartOptions { WorkingDirectory = _root.Path, Resume = id }, Token);
        Assert.Equal(id, again.SessionId);

        await using var gone = Session(home, _root.Path);
        await Assert.ThrowsAsync<AgentSessionMissingException>(() => gone.StartAsync(new CopilotStartOptions { WorkingDirectory = _root.Path, Resume = "not-there" }, Token));
    }

    [Fact]
    public async Task Signed_out_it_says_so_and_starts_no_session()
    {
        var requests = new MemoryStream();
        await ContentLengthMessages.WriteAsync(requests, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "auth.getStatus" }.ToJsonString(), Token);
        requests.Position = 0;
        var output = new MemoryStream();
        await new StandInCopilot(requests, output, TimeProvider.System, _root.Path, _root.Path, signedIn: false).RunAsync(["--headless", "--stdio"]);
        output.Position = 0;
        Assert.False(JsonNode.Parse(ContentLengthMessages.Read(output)!)!["result"]!["isAuthenticated"]!.GetValue<bool>());

        await using var session = new CopilotSession(new InProcess(_root.Combine("copilot-home"), _root.Path, null, signedIn: false), TimeProvider.System);
        await Assert.ThrowsAsync<CopilotSignInRequiredException>(() => session.StartAsync(new CopilotStartOptions { WorkingDirectory = _root.Path }, Token));
    }

    [Fact]
    public async Task Stopping_a_turn_ends_it_stopped()
    {
        await using var session = Session(_root.Combine("copilot-home"), _root.Path, _ => new("A reply that waits for Stop.", TimeSpan.FromMinutes(10)));
        await session.StartAsync(new CopilotStartOptions { WorkingDirectory = _root.Path }, Token);

        await session.SendUserMessageAsync("Hello", [], null, null, Token);
        await session.ReadUntilAsync<TextDelta>();
        await session.InterruptAsync(Token);
        var (done, _) = await session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(TurnOutcome.Stopped, done.Result.Outcome);
    }
}
