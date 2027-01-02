using System.Text.Json.Nodes;
using Deventry.Agents.Grok;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Grok;

/// <summary>
/// What's Grok's own in its session over ACP (DESIGN.md §18, "xAI Grok Build, a fifth agent"): signing in before it takes a
/// session, its version, its modes, and the permission option Deventry never takes. What every ACP agent's session does is
/// in <c>AcpTurnTests</c>. Its messages are as its open-source ACP endpoint sends them.
/// </summary>
public sealed class GrokSessionTests : IAsyncDisposable
{
    private const string SessionId = "grok-session-1";
    private const string Folder = @"C:\Demo\starfall";
    private readonly FakeTransport _transport = new();
    private readonly FakeTimeProvider _time = new();
    private readonly GrokSession _session;

    public GrokSessionTests()
    {
        _transport.AutoRespondRpc["initialize"] = _ => Initialized("cached_token", "grok.com", "oidc");
        _transport.AutoRespondRpc["authenticate"] = _ => [];
        _transport.AutoRespondRpc["session/new"] = _ => new JsonObject
        {
            ["sessionId"] = SessionId,
            ["models"] = new JsonObject
            {
                ["currentModelId"] = "grok-build",
                ["availableModels"] = new JsonArray(
                    new JsonObject { ["modelId"] = "grok-build", ["name"] = "Grok Build" },
                    new JsonObject { ["modelId"] = "grok-build-fast", ["name"] = "Grok Build Fast" }),
            },
        };
        _transport.AutoRespondRpc["session/set_mode"] = _ => [];
        _session = new GrokSession(_transport, _time);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _session.DisposeAsync();

    private static JsonObject Initialized(params string[] methods) => new()
    {
        ["protocolVersion"] = 1,
        ["agentInfo"] = new JsonObject { ["name"] = "grok-build" },
        ["agentCapabilities"] = new JsonObject { ["loadSession"] = true },
        ["authMethods"] = new JsonArray([.. methods.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["name"] = id })]),
        ["_meta"] = new JsonObject { ["agentVersion"] = "2.0.31", ["defaultAuthMethodId"] = methods.FirstOrDefault() },
    };

    private static GrokStartOptions Options { get; } = new() { WorkingDirectory = Folder };

    private int IndexOfSent(string method) => _transport.Sent.ToList().FindIndex(s => s.GetString("method") == method);

    private void Request(string id, string method, JsonObject parameters)
    {
        parameters["sessionId"] = SessionId;
        _transport.EmitJson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
    }

    private void Update(JsonObject update) => _transport.EmitJson(new JsonObject
    {
        ["jsonrpc"] = "2.0", ["method"] = "session/update",
        ["params"] = new JsonObject { ["sessionId"] = SessionId, ["update"] = update },
    });

    // ---- Starting it -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task It_signs_in_with_what_the_user_signed_in_with_before_it_takes_a_session()
    {
        await _session.StartAsync(Options, Token);

        var authenticate = Assert.Single(_transport.Sent, s => s.GetString("method") == "authenticate");
        Assert.Equal("cached_token", authenticate["params"]!["methodId"]!.GetValue<string>());
        Assert.True(IndexOfSent("authenticate") < IndexOfSent("session/new"));
        Assert.Equal(SessionId, _session.SessionId);
    }

    [Fact]
    public async Task Its_version_is_in_its_meta_and_its_models_are_its_own()
    {
        await _session.StartAsync(Options, Token);

        Assert.Equal("2.0.31", _session.Version);
        Assert.Equal(["grok-build", "grok-build-fast"], _session.Initialization!.Models.Select(m => m.Value));
        Assert.Equal(["Grok Build", "Grok Build Fast"], _session.Initialization.Models.Select(m => m.DisplayName));
        Assert.True(_session.Initialization.Models[0].IsDefault);
    }

    [Fact]
    public async Task It_starts_in_its_own_mode_and_knows_plan_though_it_doesnt_list_it()
    {
        await _session.StartAsync(Options, Token);

        Assert.Equal("default", _session.Initialization!.CurrentPermissionMode);
        Assert.Equal([GrokModes.Agent, GrokModes.Plan], _session.AvailableModes);
    }

    [Fact]
    public async Task A_tab_started_in_plan_is_put_in_it()
    {
        await _session.StartAsync(Options with { Mode = GrokModes.Plan }, Token);

        var set = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/set_mode");
        Assert.Equal("plan", set["params"]!["modeId"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(new[] { "xai.api_key", "cached_token", "grok.com" }, "xai.api_key", "xai.api_key")]
    [InlineData(new[] { "grok.com", "xai.api_key" }, "grok.com", "xai.api_key")]
    [InlineData(new[] { "grok.com", "oidc" }, "grok.com", null)]
    [InlineData(new string[0], null, null)]
    public void The_method_is_its_own_choice_unless_that_needs_a_browser(string[] offered, string? preferred, string? expected)
    {
        var initialized = Initialized(offered);
        initialized["_meta"]!["defaultAuthMethodId"] = preferred;

        Assert.Equal(expected, GrokSession.QuietMethodIn(initialized));
    }

    [Fact]
    public async Task Without_a_sign_in_it_can_use_the_user_is_asked_and_nothing_else_is_sent()
    {
        _transport.AutoRespondRpc["initialize"] = _ => Initialized("grok.com", "oidc");

        await Assert.ThrowsAsync<GrokSignInRequiredException>(() => _session.StartAsync(Options, Token));

        Assert.Equal(-1, IndexOfSent("authenticate"));
        Assert.Equal(-1, IndexOfSent("session/new"));
    }

    [Fact]
    public async Task A_sign_in_that_falls_through_to_the_browser_and_never_answers_is_a_sign_in_to_do()
    {
        _transport.AutoRespondRpc["authenticate"] = _ => null;

        var start = _session.StartAsync(Options, Token);
        await _transport.WaitForSentAsync(s => s.GetString("method") == "authenticate");
        _time.Advance(TimeSpan.FromSeconds(31));

        await Assert.ThrowsAsync<GrokSignInRequiredException>(() => start);
        Assert.Equal(-1, IndexOfSent("session/new"));
    }

    [Fact]
    public async Task A_sign_in_it_refuses_is_a_sign_in_to_do()
    {
        _transport.AutoRespondRpc["authenticate"] = _ => null;

        var start = _session.StartAsync(Options, Token);
        var authenticate = await _transport.WaitForSentAsync(s => s.GetString("method") == "authenticate");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = authenticate["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32000, ["message"] = "authentication required" },
        });

        await Assert.ThrowsAsync<GrokSignInRequiredException>(() => start);
    }

    [Fact]
    public async Task A_session_it_refuses_for_want_of_a_sign_in_says_so()
    {
        _transport.AutoRespondRpc["session/new"] = _ => null;

        var start = _session.StartAsync(Options, Token);
        var open = await _transport.WaitForSentAsync(s => s.GetString("method") == "session/new");
        _transport.EmitJson(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = open["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32000, ["message"] = "authentication required" },
        });

        var thrown = await Assert.ThrowsAsync<GrokSignInRequiredException>(() => start);
        Assert.Equal("Grok Build needs you to sign in.", thrown.Message);
    }

    // ---- Asking ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_option_that_stops_it_asking_is_never_taken()
    {
        await _session.StartAsync(Options, Token);
        await _session.SendUserMessageAsync("run it", [], null, new MessageStamp("id-run", true), Token);
        var call = new JsonObject
        {
            ["toolCallId"] = "call-1", ["title"] = "bash", ["kind"] = "other", ["rawInput"] = new JsonObject { ["command"] = "ls" },
            ["_meta"] = new JsonObject { ["x.ai/tool"] = new JsonObject { ["name"] = "bash", ["kind"] = "execute", ["input"] = new JsonObject { ["command"] = "ls" } } },
        };
        Update(new JsonObject { ["sessionUpdate"] = "tool_call" }.Also(call));

        Request("ask-1", "session/request_permission", new JsonObject
        {
            ["toolCall"] = call.DeepClone(),
            ["options"] = new JsonArray(
                new JsonObject { ["optionId"] = GrokSession.AlwaysApproveOption, ["name"] = "Allow always", ["kind"] = "allow_once" },
                new JsonObject { ["optionId"] = "allow", ["name"] = "Allow", ["kind"] = "allow_once" },
                new JsonObject { ["optionId"] = "reject", ["name"] = "Reject", ["kind"] = "reject_once" }),
        });
        PermissionRequest? card = null;
        await foreach (var e in _session.Events.ReadAllAsync(Token))
        {
            if (e is PermissionRequested asked)
            {
                card = asked.Request;
                break;
            }
        }
        Assert.Equal((ToolKind.Command, "ls"), (card!.Call.Kind, card.Call.Command));
        card.Allow();

        var answer = await _transport.WaitForSentAsync(s => s.GetString("id") == "ask-1" && s["result"] is not null);
        Assert.Equal("allow", answer["result"]!["outcome"]!["optionId"]!.GetValue<string>());
    }
}

internal static class JsonObjectExtensions
{
    /// <summary>The members of <paramref name="other"/> added to <paramref name="target"/>, as a tool call's update says its call's.</summary>
    public static JsonObject Also(this JsonObject target, JsonObject other)
    {
        foreach (var (name, value) in other)
        {
            target[name] = value?.DeepClone();
        }
        return target;
    }
}
