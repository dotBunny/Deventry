using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Agents.Grok;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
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

/// <summary>xAI's Grok Build session, against <c>fake-grok</c>, in a Grok folder of its own.</summary>
public sealed class GrokSessionContract : AgentSessionContract
{
    private readonly TempFolder _home = new();

    protected override IAgentType Agent => GrokAgent.Instance;

    protected override IAgentSessionFactory Factory => Starter();

    protected override IReadOnlyDictionary<string, string?> Environment => EnvironmentWith();

    public override void Dispose()
    {
        base.Dispose();
        _home.Dispose();
    }

    private GrokSessionStarter Starter() => new(new GrokSessionFactory(FakeGrok.Path, new ProcessLauncher(), TimeProvider.System));

    /// <summary>Its folder, and no key or sign-in from the user's own environment, with what a test says over them.</summary>
    private Dictionary<string, string?> EnvironmentWith(params (string Name, string? Value)[] more)
    {
        var environment = new Dictionary<string, string?> { ["GROK_HOME"] = _home.Path, ["XAI_API_KEY"] = null, ["FAKE_GROK_LOGGED_IN"] = "1" };
        foreach (var (name, value) in more)
        {
            environment[name] = value;
        }
        return environment;
    }

    private Task<IAgentSession> StartAsync(AgentLaunch launch) => Starter().StartAsync(launch, TestContext.Current.CancellationToken);

    private AgentLaunch LaunchWith(Dictionary<string, string?> environment) => new() { WorkingDirectory = _home.Path, Environment = environment };

    [Fact]
    public async Task Its_found_by_its_version_and_says_its_signed_in()
    {
        var ct = TestContext.Current.CancellationToken;
        var located = await new GrokLocator(new ProcessLauncher(), TimeProvider.System).LocateAsync(FakeGrok.Path, ct);

        var status = await new GrokAuth(FakeGrok.Path, _home.Path, new ProcessLauncher(), TimeProvider.System, variables: Environment).GetStatusAsync(ct);

        Assert.True(located.IsUsable, located.Detail);
        Assert.Equal(new Version(2, 0, 31), located.Install!.Version);
        Assert.Equal((true, "Signed in"), (status.SignedIn, status.Text));
    }

    [Fact]
    public async Task Its_models_and_their_efforts_are_asked_for_without_a_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var auth = new GrokAuth(FakeGrok.Path, _home.Path, new ProcessLauncher(), TimeProvider.System, variables: Environment);

        var models = await auth.GetModelsAsync(ct);

        Assert.Equal([("grok-build", true, "low,medium,high", "medium"), ("grok-build-fast", false, "", null)],
            models.Select(m => (m.Value, m.IsDefault, string.Join(',', m.SupportedEffortLevels), m.DefaultEffort)));
    }

    [Fact]
    public async Task Signing_out_and_in_is_what_its_own_commands_do()
    {
        var ct = TestContext.Current.CancellationToken;
        var auth = new GrokAuth(FakeGrok.Path, _home.Path, new ProcessLauncher(), TimeProvider.System, variables: Environment);

        Assert.True((await auth.SignOutAsync(ct)).Succeeded);
        Assert.False((await auth.GetStatusAsync(ct)).SignedIn);
        await Assert.ThrowsAsync<GrokSignInRequiredException>(() => StartAsync(LaunchWith(EnvironmentWith(("FAKE_GROK_LOGGED_IN", null)))));

        Assert.True((await auth.SignInAsync(ct)).Succeeded);
        Assert.True((await auth.GetStatusAsync(ct)).SignedIn);
        await using var session = await StartAsync(LaunchWith(EnvironmentWith(("FAKE_GROK_LOGGED_IN", null))));
        Assert.NotEqual(SessionState.Exited, session.State);
    }

    [Fact]
    public async Task A_key_in_its_environment_signs_a_session_in_without_a_sign_in()
    {
        var environment = EnvironmentWith(("FAKE_GROK_LOGGED_IN", "0"));
        await Assert.ThrowsAsync<GrokSignInRequiredException>(() => StartAsync(LaunchWith(environment)));

        environment["XAI_API_KEY"] = "xai-not-a-key";
        await using var session = await StartAsync(LaunchWith(environment));

        Assert.NotEqual(SessionState.Exited, session.State);
    }

    [Theory]
    [InlineData(true, "allow")]
    [InlineData(false, "reject")]
    public async Task What_it_asks_is_answered_with_allow_or_reject_and_never_with_allow_always(bool allow, string chosen)
    {
        await using var session = await StartAsync(LaunchWith(EnvironmentWith()));

        await session.SendUserMessageAsync("RUN_BASH ls", [], null, null, TestContext.Current.CancellationToken);
        var (asked, _) = await session.ReadUntilAsync<PermissionRequested>();
        Assert.Equal("ls", asked.Request.Call.Command);
        if (allow)
        {
            asked.Request.Allow();
        }
        else
        {
            asked.Request.Deny("No.");
        }
        var (done, seen) = await session.ReadUntilAsync<TurnCompleted>();

        Assert.Equal(TurnOutcome.Completed, done.Result.Outcome);
        Assert.Equal($"chose: {chosen}", string.Concat(seen.OfType<TextDelta>().Select(d => d.Text)));
    }

    [Fact]
    public async Task A_file_it_writes_is_a_write_in_the_conversation()
    {
        await using var session = await StartAsync(LaunchWith(EnvironmentWith()));

        await session.SendUserMessageAsync("WRITE_FILE notes.md", [], null, null, TestContext.Current.CancellationToken);
        var (_, seen) = await session.ReadUntilAsync<TurnCompleted>();

        var call = Assert.Single(seen.OfType<AssistantMessageReceived>().SelectMany(m => m.Message.Content.OfType<ToolUseBlock>()));
        Assert.Equal("Write file", call.Name);
    }

    [Theory]
    [InlineData(SubagentUse.ClaudeDecides, "--no-auto-update agent --no-leader stdio")]
    [InlineData(SubagentUse.DontAllow, "--no-auto-update --no-subagents agent --no-leader stdio")]
    public async Task It_starts_with_its_own_update_off_and_its_own_agent(SubagentUse subagents, string expected)
    {
        var log = _home.Combine("args.log");

        await using var session = await StartAsync(LaunchWith(EnvironmentWith(("FAKE_GROK_ARGS_LOG", log))) with { Subagents = subagents });

        Assert.Equal(expected, (await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken)).Trim());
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
