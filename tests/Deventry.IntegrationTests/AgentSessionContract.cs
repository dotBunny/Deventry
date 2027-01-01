using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.IntegrationTests.Support;

namespace Deventry.IntegrationTests;

/// <summary>
/// What every agent's session does, whichever its agent (DESIGN.md §13, "Agents as plugins"): each agent's tests run these
/// against its fake CLI through its own <see cref="IAgentSessionFactory"/>, as a tab starts it. A new agent adds a class
/// here for its fake.
/// </summary>
public abstract class AgentSessionContract : IDisposable
{
    private readonly TempFolder _work = new();

    protected abstract IAgentType Agent { get; }

    protected abstract IAgentSessionFactory Factory { get; }

    /// <summary>What its fake needs in its environment, such as its own folder.</summary>
    protected virtual IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?>();

    public virtual void Dispose()
    {
        _work.Dispose();
        GC.SuppressFinalize(this);
    }

    private Task<IAgentSession> StartAsync() =>
        Factory.StartAsync(new AgentLaunch { WorkingDirectory = _work.Path, Environment = Environment }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task It_starts_as_its_agent_with_its_models()
    {
        await using var session = await StartAsync();

        Assert.Equal(Agent.Kind, session.Agent.Kind);
        Assert.NotEqual(SessionState.Exited, session.State);
        Assert.NotEmpty(session.Initialization!.Models);
    }

    [Fact]
    public async Task A_message_gets_a_reply_and_its_turn_completes()
    {
        await using var session = await StartAsync();

        await session.SendUserMessageAsync("hello", [], null, null, TestContext.Current.CancellationToken);
        var (done, seen) = await session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(TurnOutcome.Completed, done.Result.Outcome);
        Assert.Equal("pong: hello", string.Concat(seen.OfType<TextDelta>().Select(d => d.Text)));
        Assert.Contains(seen.OfType<AssistantMessageReceived>(), m => m.Message.Content.OfType<TextBlock>().Any(t => t.Text == "pong: hello"));
        Assert.NotNull(session.SessionId);
    }

    [Fact]
    public async Task A_turn_the_user_stops_ends_stopped()
    {
        await using var session = await StartAsync();

        await session.SendUserMessageAsync("SLOW", [], null, null, TestContext.Current.CancellationToken);
        await session.ReadUntilAsync<TextDelta>();
        await session.InterruptAsync(TestContext.Current.CancellationToken);
        var (done, _) = await session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(TurnOutcome.Stopped, done.Result.Outcome);
    }

    [Fact]
    public async Task Stopping_it_ends_its_process_and_says_so()
    {
        var session = await StartAsync();

        await session.StopAsync(TimeSpan.FromSeconds(10));
        var (exited, _) = await session.ReadUntilAsync<SessionExited>();

        Assert.NotNull(exited.Exit);
        await session.Completion.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Exited, session.State);
        await session.DisposeAsync();
    }
}

/// <summary>Claude Code's session, against <c>fake-claude</c>.</summary>
public sealed class ClaudeCodeSessionContract : AgentSessionContract
{
    protected override IAgentType Agent => ClaudeCodeAgent.Instance;

    protected override IAgentSessionFactory Factory { get; } =
        new ClaudeCodeSessionStarter(new ClaudeSessionFactory(FakeClaude.Path, new ProcessLauncher(), TimeProvider.System));
}

/// <summary>Codex's session, against <c>fake-codex</c>, in a Codex folder of its own.</summary>
public sealed class CodexSessionContract : AgentSessionContract
{
    private readonly TempFolder _home = new();

    protected override IAgentType Agent => CodexAgent.Instance;

    protected override IAgentSessionFactory Factory { get; } =
        new CodexSessionStarter(new CodexSessionFactory(FakeCodex.Path, new ProcessLauncher(), TimeProvider.System), new Dictionary<string, string?>());

    protected override IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?> { ["CODEX_HOME"] = _home.Path };

    public override void Dispose()
    {
        base.Dispose();
        _home.Dispose();
    }
}

/// <summary>GitHub Copilot's session, against <c>fake-copilot</c>, in a Copilot folder of its own.</summary>
public sealed class CopilotSessionContract : AgentSessionContract
{
    private readonly TempFolder _home = new();

    protected override IAgentType Agent => CopilotAgent.Instance;

    protected override IAgentSessionFactory Factory =>
        new CopilotSessionStarter(new CopilotSessionFactory(FakeCopilot.Path, new ProcessLauncher(), TimeProvider.System), () => null, _home.Combine("data"), () => _home.Path);

    protected override IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?> { ["COPILOT_HOME"] = _home.Path };

    public override void Dispose()
    {
        base.Dispose();
        _home.Dispose();
    }

    [Fact]
    public async Task Its_found_by_its_version_and_says_who_its_signed_in_as()
    {
        var ct = TestContext.Current.CancellationToken;
        var located = await new CopilotLocator(new ProcessLauncher(), TimeProvider.System).LocateAsync(FakeCopilot.Path, ct);
        var auth = new CopilotAuth(FakeCopilot.Path, new ProcessLauncher(), TimeProvider.System, () => null, variables: Environment);

        var account = await auth.GetAccountAsync(_home.Path, includeModels: true, ct);

        Assert.Equal(Version.Parse(StandInCopilot.Version), located.Install?.Version);
        Assert.Equal((true, DemoCopilot.Login, DemoCopilot.Offered.Count), (account.SignedIn, account.Login, account.Models.Count));
        Assert.NotNull(await auth.GetQuotaAsync(_home.Path, ct));
    }
}

/// <summary>Google Antigravity's session, against <c>fake-agy</c>, in an Antigravity folder of its own.</summary>
public sealed class AntigravitySessionContract : AgentSessionContract
{
    private readonly TempFolder _home = new();

    protected override IAgentType Agent => AntigravityAgent.Instance;

    protected override IAgentSessionFactory Factory =>
        new AntigravitySessionStarter(new AntigravitySessionFactory(FakeAntigravity.Path, new ProcessLauncher(), TimeProvider.System), _home.Combine("data"), () => _home.Path);

    protected override IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?> { [AntigravityDemo.Home] = _home.Path };

    public override void Dispose()
    {
        base.Dispose();
        _home.Dispose();
    }

    [Fact]
    public async Task Its_found_by_its_version_and_says_its_signed_in()
    {
        var ct = TestContext.Current.CancellationToken;
        var located = await new AntigravityLocator(new ProcessLauncher(), TimeProvider.System).LocateAsync(FakeAntigravity.Path, ct);

        var status = await new AntigravityAuth(FakeAntigravity.Path, new ProcessLauncher(), TimeProvider.System, variables: Environment).GetStatusAsync(ct);

        Assert.True(located.IsUsable, located.Detail);
        Assert.Equal(Version.Parse(StandInAntigravity.Version), located.Install!.Version);
        Assert.Equal((true, Core.Demo.DemoHome.Email), (status.SignedIn, status.Account?.Email));
    }

    [Fact]
    public async Task A_copy_from_an_earlier_reply_leaves_the_conversation_as_it_was()
    {
        var ct = TestContext.Current.CancellationToken;
        string id, point;
        await using (var session = await Factory.StartAsync(new AgentLaunch { WorkingDirectory = _home.Path, Environment = Environment }, ct))
        {
            await session.SendUserMessageAsync("first", [], null, null, ct);
            var (_, seen) = await session.ReadUntilAsync<TurnCompleted>();
            point = Assert.Single(seen.OfType<AssistantMessageReceived>()).Message.Uuid!;
            await session.SendUserMessageAsync("second", [], null, null, ct);
            await session.ReadUntilAsync<TurnCompleted>();
            id = session.SessionId!;
        }

        Assert.Equal((2, 1), (await PromptsAsync(false, null), await PromptsAsync(true, point)));
        Assert.Equal(2, await PromptsAsync(false, null));

        async Task<int> PromptsAsync(bool fork, string? at)
        {
            await using var session = await Factory.StartAsync(new AgentLaunch { WorkingDirectory = _home.Path, Environment = Environment, Resume = id, Fork = fork, ResumeAt = at }, ct);
            Assert.Equal(fork, session.SessionId != id);
            return (await ((IReplaysConversation)session).ReadTurnsAsync(ct)).Count(t => t.Event is PromptReplayed);
        }
    }
}
