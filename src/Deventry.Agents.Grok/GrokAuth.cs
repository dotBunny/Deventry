using System.Text.Json.Nodes;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Grok;

/// <summary>What signing in or out said.</summary>
public sealed record GrokSignInResult(bool Succeeded, string Text);

/// <summary>
/// Whether Grok is signed in, as its <c>initialize</c> answer says, by the methods it offers: a cached sign-in
/// (<c>cached_token</c>) or an API key in its environment (<c>xai.api_key</c>). It says no more: not who, not the plan.
/// </summary>
public sealed record GrokAccountStatus(bool SignedIn, string Text)
{
    /// <summary>The account as the header shows it: how it's signed in, for Grok doesn't say as whom.</summary>
    public AccountInfo? Account => SignedIn ? new AccountInfo(null, null, null, Text, null) : null;
}

/// <summary>
/// Grok Build's own sign-in (DESIGN.md §18, "xAI Grok Build, a fifth agent"), through its commands: <c>grok login</c>, which
/// opens the browser, and <c>grok logout</c>. Whether it's signed in comes from a short ACP <c>initialize</c> that
/// <c>grok agent stdio</c> answers with the sign-in methods it has, without signing anything in. There's one sign-in on a
/// computer, which a terminal's <c>grok</c> shares. Deventry never reads or keeps its credentials, which are in its own
/// folder.
/// </summary>
/// <param name="grokPath">Grok's program.</param>
/// <param name="workingDirectory">A folder of Deventry's own to ask from, so no project's configuration is read.</param>
/// <param name="variables">What each command has in its environment besides (<see cref="GrokRuntime.Variables"/>).</param>
public sealed class GrokAuth(
    string grokPath,
    string workingDirectory,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? variables = null)
{
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private readonly GrokCommand _command = new(grokPath, launcher, timeProvider, userEnvironment, variables);

    /// <summary>Grok's own sign-in in the browser, which ends once the user has signed in or the time runs out.</summary>
    public async Task<GrokSignInResult> SignInAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _command.RunAsync([GrokArguments.Login], SignInTimeout, cancellationToken).ConfigureAwait(false);
            // Its output can have the sign-in's address: never shown or logged, even when it fails.
            return result.ExitCode == 0 ? new(true, "Signed in")
                : new(false, $"Grok couldn't sign in (exit {result.ExitCode}). Try again, or run grok login in a terminal (grok login --device-auth where there's no browser).");
        }
        catch (Exception ex) when (GrokCommand.IsRunFailure(ex))
        {
            return new(false, $"Couldn't run Grok's sign-in: {ex.Message}");
        }
    }

    /// <summary>Signs <c>grok</c> out on this computer, in a terminal too. One that uses <c>XAI_API_KEY</c> stays signed in with it.</summary>
    public async Task<GrokSignInResult> SignOutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _command.RunAsync([GrokArguments.Logout], GrokCommand.Timeout, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? new(true, "Signed out") : new(false, $"Grok couldn't sign out (exit {result.ExitCode}).");
        }
        catch (Exception ex) when (GrokCommand.IsRunFailure(ex))
        {
            return new(false, $"Couldn't run Grok's sign-out: {ex.Message}");
        }
    }

    /// <summary>
    /// Whether Grok is signed in, from the sign-in methods its <c>initialize</c> answer offers. It never sends
    /// <c>authenticate</c>, which can open a browser.
    /// </summary>
    /// <exception cref="InvalidDataException">It didn't say.</exception>
    public async Task<GrokAccountStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var spec = await _command.SpecAsync([GrokArguments.Agent, GrokArguments.NoLeader, GrokArguments.Stdio], workingDirectory, cancellationToken).ConfigureAwait(false);
        using var timeout = new CancellationTokenSource(GrokCommand.Timeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        await using var process = launcher.Start(spec);
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "deventry", ["title"] = "Deventry", ["version"] = "0.0.0" } },
        };
        try
        {
            await process.WriteLineAsync(request.ToJsonString(), linked.Token).ConfigureAwait(false);
            await foreach (var line in process.StandardOutput.ReadAllAsync(linked.Token).ConfigureAwait(false))
            {
                if (JsonNode.Parse(line) is JsonObject reply && reply.GetLong("id") == 1)
                {
                    return StatusIn(reply.GetObject("result") ?? throw new InvalidDataException("Grok refused to say whether it's signed in."));
                }
            }
            throw new EndOfStreamException("Grok ended before it said whether it's signed in.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Grok didn't say whether it's signed in in time.");
        }
    }

    /// <summary>The sign-in <paramref name="initialized"/>'s methods say: a cached one, or an API key.</summary>
    internal static GrokAccountStatus StatusIn(JsonObject initialized)
    {
        var methods = initialized.GetArray("authMethods")?.OfType<JsonObject>().Select(method => method.GetString("id")).OfType<string>().ToArray() ?? [];
        return methods.Contains("cached_token", StringComparer.Ordinal) ? new GrokAccountStatus(true, "Signed in")
            : methods.Contains("xai.api_key", StringComparer.Ordinal) ? new GrokAccountStatus(true, "Signed in with an API key (XAI_API_KEY)")
            : new GrokAccountStatus(false, "Not signed in");
    }
}
