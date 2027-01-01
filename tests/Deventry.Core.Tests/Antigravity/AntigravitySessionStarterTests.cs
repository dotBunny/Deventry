using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Deventry.Core.Threads;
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

    // ---- Deventry's own tools (DESIGN.md §18, "Threads") -----------------------------------------------------------------

    private static readonly ClientTool Tool = new(ThreadMessages.ToolName, ThreadMessages.ToolDescription, ThreadMessages.ToolParameters(),
        (call, _) => Task.FromResult(new ClientToolAnswer($"To {call.Arguments["to"]}, within {call.Budget?.TotalSeconds:0} s.", true)));

    private AgentLaunch LaunchWithTool(bool inUse = true) =>
        Launch() with { ClientTools = [Tool with { IsInUse = inUse }], Extensions = [new AntigravityHookCommand("/opt/deventry/Deventry")] };

    private JsonObject Started(string method) => _transport.Sent.Single(m => m["method"]?.GetValue<string>() == method)["params"]!.AsObject();

    [Fact]
    public async Task A_tool_in_use_is_a_server_of_Deventrys_that_answers_in_the_tab()
    {
        var factory = new Capturing(_transport);

        var session = (AntigravitySession)await Starter(factory).StartAsync(LaunchWithTool(), Token);

        var started = Started("session/new");
        var server = Assert.Single(started["mcpServers"]!.AsArray())!;
        Assert.Equal(("deventry", "/opt/deventry/Deventry", "--antigravity-tools"), (server["name"]!.GetValue<string>(), server["command"]!.GetValue<string>(), server["args"]!.AsArray().Single()!.GetValue<string>()));
        // Its environment is kept with the conversation, so the pipe's name goes in agy's own instead.
        Assert.Empty(server["env"]!.AsArray());
        Assert.Equal(["deventry"], started["_meta"]!["antigravity"]!["eagerMcpServers"]!.AsArray().Select(s => s!.GetValue<string>()));
        Assert.Equal(("/opt/deventry/Deventry", "--antigravity-tools"), (session.ToolServerLaunch!.Command, session.ToolServerLaunch.Arguments.Single()));

        // The session has the tool once agy has asked for it.
        Assert.Empty(session.ClientToolNames);
        var pipe = factory.Options!.EnvironmentOverrides[AntigravityTools.PipeVariable]!;
        await using var agy = await ToolServerClient.ConnectAsync(pipe, Token);
        Assert.Equal("send_message", Assert.Single(await agy.ListToolsAsync())["name"]!.GetValue<string>());
        Assert.Equal([ThreadMessages.ToolName], session.ClientToolNames);
        var answer = (await agy.Call("send_message", new JsonObject { ["to"] = "Art" }).Answer)["result"]!;
        Assert.Equal("To Art, within 150 s.", answer["content"]![0]!["text"]!.GetValue<string>());

        await session.DisposeAsync();
    }

    [Fact]
    public async Task A_loaded_session_and_a_copy_get_the_server_as_they_load()
    {
        _transport.AutoRespondRpc["initialize"] = _ => new JsonObject { ["agentCapabilities"] = new JsonObject { ["loadSession"] = true, ["sessionCapabilities"] = new JsonObject { ["fork"] = new JsonObject() } } };
        _transport.AutoRespondRpc["session/fork"] = _ => new JsonObject { ["sessionId"] = "copy-1" };
        _transport.AutoRespondRpc["session/load"] = _ => [];

        await using var session = await Starter(new Capturing(_transport)).StartAsync(LaunchWithTool() with { Resume = "s1", Fork = true, ResumeAt = "step-4" }, Token);

        // Started for the copy alone.
        var fork = Started("session/fork");
        Assert.Empty(fork["mcpServers"]!.AsArray());
        Assert.Null(fork["_meta"]!["antigravity"]);
        var load = Started("session/load");
        Assert.Equal(("copy-1", "deventry"), (load["sessionId"]!.GetValue<string>(), load["mcpServers"]![0]!["name"]!.GetValue<string>()));
        Assert.NotNull(load["_meta"]!["antigravity"]!["eagerMcpServers"]);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "work/.agents/mcp_config.json")]
    [InlineData(true, "config/mcp_config.json")]
    public async Task It_has_no_server_without_a_use_for_it_or_where_its_name_is_taken(bool inUse, string? config)
    {
        if (config is not null)
        {
            _data.Write(config, """{"mcpServers": {"Deventry": {"command": "someone-elses"}}}""");
        }
        Directory.CreateDirectory(_data.Combine("work"));
        var factory = new Capturing(_transport);

        // agy's own folder is the data's "agy": the user's servers are in "config", beside it.
        await using var session = (AntigravitySession)await Starter(factory).StartAsync(LaunchWithTool(inUse) with { WorkingDirectory = _data.Combine("work") }, Token);

        Assert.Empty(Started("session/new")["mcpServers"]!.AsArray());
        Assert.Null(Started("session/new")["_meta"]);
        Assert.False(factory.Options!.EnvironmentOverrides.ContainsKey(AntigravityTools.PipeVariable));
        Assert.Empty(session.ClientToolNames);
        Assert.Null(session.ToolServerLaunch);
        Assert.Equal(config is not null, session.IsToolServerNameTaken);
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
