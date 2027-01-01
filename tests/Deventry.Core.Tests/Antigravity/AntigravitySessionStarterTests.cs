using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>An Antigravity tab's start from its launch: its session's folder, with Deventry's notes and hook, and <c>agy</c>'s command line.</summary>
public sealed class AntigravitySessionStarterTests : IDisposable
{
    private readonly TempFolder _data = new("deventry-agy-starter");
    private readonly FakeTransport _transport = new();

    public AntigravitySessionStarterTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["agentCapabilities"] = new JsonObject { ["loadSession"] = true } };
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject { ["sessionId"] = "session-1" };
    }

    public void Dispose() => _data.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Capturing(FakeTransport transport) : IAntigravitySessionFactory
    {
        public AntigravityLaunchOptions? Options { get; private set; }

        public Exception? Fails { get; init; }

        public async Task<AntigravitySession> StartAsync(AntigravityLaunchOptions options, CancellationToken cancellationToken = default)
        {
            Options = options;
            if (Fails is { } failure)
            {
                throw failure;
            }
            var session = new AntigravitySession(transport, new FakeTimeProvider());
            await session.StartAsync(options.Start, cancellationToken);
            return session;
        }
    }

    private AntigravitySessionStarter Starter(IAntigravitySessionFactory factory) =>
        new(factory, _data.Path, () => _data.Combine("agy"), new Dictionary<string, string?> { ["FROM_RUNTIME"] = "1", ["BOTH"] = "runtime" });

    private AgentLaunch Launch() => new()
    {
        WorkingDirectory = _data.Path,
        Model = "gemini-4-neon",
        Mode = "bypassPermissions",
        Environment = new Dictionary<string, string?> { ["BOTH"] = "launch" },
        Gates = [new ToolGate(ToolGateKind.FileChange, (_, _) => Task.FromResult(GateDecision.Deny("It's checked out elsewhere.")))],
    };

    [Fact]
    public async Task Its_notes_and_hook_are_in_a_folder_of_the_sessions_that_goes_with_it()
    {
        var factory = new Capturing(_transport);
        var launch = Launch().WithInstructions("Deventry's notes.") with { Extensions = [new AntigravityHookCommand("/opt/deventry/Deventry")] };

        var session = (AntigravitySession)await Starter(factory).StartAsync(launch, Token);

        var options = factory.Options!;
        // It has no mode that asks nothing: the nearest.
        Assert.Equal((AntigravityModes.AcceptEdits, "gemini-4-neon", _data.Combine("agy")), (options.Start.Mode, options.Start.Model, options.Start.DataFolder));
        Assert.Equal(("1", "launch"), (options.EnvironmentOverrides["FROM_RUNTIME"], options.EnvironmentOverrides["BOTH"]));
        var folder = options.SessionFolder!;
        Assert.StartsWith(_data.Combine("antigravity-sessions"), folder, StringComparison.Ordinal);
        Assert.Equal("Deventry's notes.", await File.ReadAllTextAsync(Path.Combine(folder, "AGENTS.md"), Token));
        Assert.Contains("--antigravity-hook", await File.ReadAllTextAsync(Path.Combine(folder, ".agents", "hooks.json"), Token), StringComparison.Ordinal);
        Assert.True(session.Gates(ToolGateKind.FileChange));
        Assert.False(session.Gates(ToolGateKind.Command));

        // The pipe its environment names answers with the launch's gates.
        var call = new JsonObject { ["toolCall"] = new JsonObject { ["id"] = "call-1", ["name"] = "write_file", ["args"] = new JsonObject { ["Path"] = "a.cs" } }, ["cwd"] = _data.Path };
        var answer = await AntigravityHooks.RelayAsync(call.ToJsonString(), options.EnvironmentOverrides[AntigravityHooks.PipeVariable], TimeSpan.FromSeconds(27), TimeProvider.System, Token);
        Assert.Equal("It's checked out elsewhere.", JsonNode.Parse(answer)!["reason"]!.GetValue<string>());

        await session.DisposeAsync();
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Without_notes_or_a_hook_it_has_no_folder_and_holds_nothing()
    {
        var factory = new Capturing(_transport);

        await using var session = (AntigravitySession)await Starter(factory).StartAsync(Launch(), Token);

        Assert.Null(factory.Options!.SessionFolder);
        Assert.False(session.Gates(ToolGateKind.FileChange));
    }

    [Fact]
    public async Task A_start_that_fails_leaves_no_folder_and_a_later_start_deletes_ones_left_behind()
    {
        var launch = Launch().WithInstructions("Notes.");

        await Assert.ThrowsAsync<IOException>(() => Starter(new Capturing(_transport) { Fails = new IOException("gone") }).StartAsync(launch, Token));

        Assert.Empty(Directory.EnumerateDirectories(_data.Combine("antigravity-sessions")));
        _data.Write("antigravity-sessions/crashed/AGENTS.md", "Notes.");
        AntigravitySessionFolder.DeleteAll(_data.Path);
        Assert.False(Directory.Exists(_data.Combine("antigravity-sessions")));
    }

    [Fact]
    public async Task A_copy_goes_on_from_its_point_and_a_point_that_isnt_one_of_its_steps_is_refused()
    {
        var factory = new Capturing(_transport) { Fails = new IOException("enough") };
        var launch = Launch() with { Resume = "s1", Fork = true, ResumeAt = "step-4" };

        await Assert.ThrowsAsync<IOException>(() => Starter(factory).StartAsync(launch, Token));
        Assert.Equal(("s1", true, "step-4"), (factory.Options!.Start.Resume, factory.Options.Start.Fork, factory.Options.Start.ForkAt));

        await Assert.ThrowsAsync<NotSupportedException>(() => Starter(factory).StartAsync(launch with { ResumeAt = "msg_01" }, Token));
    }

    [Fact]
    public async Task Agy_runs_its_ACP_endpoint_with_the_folder_and_the_users_arguments_and_never_updates_itself()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(1, "", "stopped here") };
        var factory = new AntigravitySessionFactory("agy", launcher, TimeProvider.System);

        await Assert.ThrowsAnyAsync<Exception>(() => factory.StartAsync(new AntigravityLaunchOptions
        {
            Start = new AntigravityStartOptions { WorkingDirectory = _data.Path },
            SessionFolder = "/data/session",
            ExtraArguments = ["--sandbox"],
            EnvironmentOverrides = new Dictionary<string, string?> { ["AGY_CLI_DISABLE_AUTO_UPDATE"] = "false", ["ANTIGRAVITY_AGENT"] = null },
        }, Token));

        var started = Assert.Single(launcher.Started);
        Assert.Equal(["acp", "--add-dir", "/data/session", "--sandbox"], started.Arguments);
        Assert.Equal((_data.Path, "true"), (started.WorkingDirectory, started.Environment!["AGY_CLI_DISABLE_AUTO_UPDATE"]));
    }
}
