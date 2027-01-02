using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.Agents.Grok;

/// <summary>How a Grok session starts, in ACP's words.</summary>
public sealed record GrokStartOptions : AcpStartOptions;

/// <summary>Grok wants the user to sign in before it starts a session.</summary>
public sealed class GrokSignInRequiredException(Exception inner)
    : AgentSignInRequiredException("Grok Build needs you to sign in.", inner);

/// <summary>
/// One tab's Grok Build (DESIGN.md §18, "xAI Grok Build, a fifth agent"), over its ACP endpoint (<see cref="AcpSession"/>).
/// It differs from the others in what ACP leaves out or does its own way: the agent has to be told how to sign in before it
/// takes a session (<c>authenticate</c>, with a method that needs no browser), its version is in <c>_meta</c>, it doesn't
/// list its modes, and its permission requests can offer to stop asking altogether, which Deventry never takes.
/// </summary>
public sealed class GrokSession(IClaudeTransport transport, TimeProvider timeProvider, ILogger<GrokSession>? logger = null)
    : AcpSession(GrokAgent.Instance, transport, timeProvider, logger)
{
    /// <summary>The option that answers a request and turns off every later one for the session: never taken.</summary>
    internal const string AlwaysApproveOption = "enable-always-approve";

    /// <summary>The sign-in methods that use what the user signed in with before: a cached token, or an API key.</summary>
    private static readonly string[] QuietMethods = ["cached_token", "xai.api_key"];

    protected override string Program => "Grok Build";

    /// <summary>Its reasoning levels, where the model takes them.</summary>
    protected override IReadOnlyList<string> EffortOptions { get; } = ["reasoning_effort"];

    /// <summary>Initializes ACP, signs in, then starts a new session or loads <see cref="AcpStartOptions.Resume"/>.</summary>
    public Task StartAsync(GrokStartOptions options, CancellationToken cancellationToken = default) => StartSessionAsync(options, cancellationToken);

    protected override AgentSignInRequiredException SignInRequired(Exception inner) => new GrokSignInRequiredException(inner);

    /// <summary>Deventry answers neither a file nor a command for the agent, and knows no question of its: it advertises nothing.</summary>
    protected override JsonObject ClientCapabilities() => [];

    protected override (string Name, ToolCall Call, JsonObject Input) Classify(JsonObject toolCall) => GrokToolCalls.From(toolCall);

    protected override IReadOnlyList<ModelInfo> ModelsFrom(JsonObject started, string? defaultModel) =>
        GrokModels.FromSession(started.GetObject("models"), defaultModel);

    /// <summary>Its version is in <c>_meta</c>, where its own clients read it: <c>agentInfo</c> has its name alone.</summary>
    protected override string? VersionIn(JsonObject initialized) =>
        initialized.GetObject("_meta")?.GetString("agentVersion") ?? base.VersionIn(initialized);

    /// <summary>It starts in its own mode, and doesn't say: a session that was in Plan when it was left isn't loaded into it.</summary>
    protected override string? StartingModeOf(JsonObject started) => GrokModes.Agent;

    protected override IReadOnlyList<string>? ModesOf(JsonObject started) => [GrokModes.Agent, GrokModes.Plan];

    /// <summary>
    /// Tells Grok how to sign in, which it needs before a session: with what the user signed in with before, a cached token
    /// or an API key in its environment. It offers those in <c>authMethods</c> when it has them, and its own choice among
    /// them in <c>_meta</c>. Without one, the user signs in (Settings, or <c>grok login</c>): Deventry never asks for a
    /// sign-in that opens a browser from a tab, which is the other thing <c>authenticate</c> can do.
    /// </summary>
    protected override async Task InitializedAsync(JsonObject initialized, AcpStartOptions options, CancellationToken cancellationToken)
    {
        if (QuietMethodIn(initialized) is not { } method)
        {
            throw SignInRequired(new InvalidOperationException("Grok Build offers no sign-in that Deventry can use: it has no cached sign-in and no API key."));
        }
        try
        {
            await RequestAsync("authenticate", new JsonObject { ["methodId"] = method }, RequestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AcpRequestException or TimeoutException)
        {
            // An expired token falls through to a sign-in in the browser on Grok's side, which never answers here.
            throw SignInRequired(ex);
        }
    }

    /// <summary>Whether the methods <paramref name="initialized"/> lists have one that needs no browser, and which: Grok's own choice, else the first.</summary>
    internal static string? QuietMethodIn(JsonObject initialized)
    {
        var offered = initialized.GetArray("authMethods")?.OfType<JsonObject>().Select(method => method.GetString("id")).OfType<string>().ToArray() ?? [];
        return initialized.GetObject("_meta")?.GetString("defaultAuthMethodId") is { } preferred && offered.Contains(preferred, StringComparer.Ordinal) && QuietMethods.Contains(preferred, StringComparer.Ordinal)
            ? preferred
            : offered.FirstOrDefault(id => QuietMethods.Contains(id, StringComparer.Ordinal));
    }

    /// <summary>
    /// Takes the option that stops Grok asking out of its permission requests before the base handling picks from them. The
    /// first kind of allow it picks is Allow once, but the one that stops the asking comes first and has that kind too, in
    /// the clients Grok offers it to.
    /// </summary>
    protected override bool HandleRequest(JsonNode id, string method, JsonObject parameters)
    {
        if (method == "session/request_permission" && parameters.GetArray("options") is { } options)
        {
            for (var index = options.Count - 1; index >= 0; index--)
            {
                if (options[index] is JsonObject option && option.GetString("optionId") == AlwaysApproveOption)
                {
                    options.RemoveAt(index);
                }
            }
        }
        return false;
    }
}
