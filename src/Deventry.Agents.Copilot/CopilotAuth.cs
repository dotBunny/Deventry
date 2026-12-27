using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Claude;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>What signing in or out said.</summary>
public sealed record CopilotSignInResult(bool Succeeded, string Text);

/// <summary>Whether Copilot is signed in, as whom, and the models the account offers.</summary>
public sealed record CopilotAccountStatus(bool SignedIn, IReadOnlyList<ModelInfo> Models)
{
    /// <summary>The GitHub login Copilot is signed in as, when it says.</summary>
    public string? Login { get; init; }

    /// <summary>The GitHub host Copilot is signed in to, when it says.</summary>
    public string? Host { get; init; }

    /// <summary>
    /// Where the sign-in comes from, as <c>auth.getStatus</c>'s <c>authType</c> says: <c>user</c> for Copilot's own,
    /// <c>env</c> for a token in an environment variable such as <c>GH_TOKEN</c>, <c>gh-cli</c> for GitHub CLI's.
    /// </summary>
    public string? AuthType { get; init; }

    /// <summary>The account as the header shows it: its login as its name, and its host.</summary>
    public AccountInfo? Account => SignedIn ? new AccountInfo(Login, Host, null, AuthType, null) : null;
}

/// <summary>
/// GitHub Copilot CLI's own sign-in (DESIGN.md §18, "GitHub Copilot CLI, a third agent"): its <c>login</c> command, and
/// its headless endpoint (<c>--headless --stdio</c>) for the account and to sign out. Deventry never reads or keeps its
/// credentials. Adapted from GitHub Copilot CLI support by Nick Helish (pull request #152).
/// </summary>
/// <param name="host">The GitHub host Settings names, or null for github.com, read as each command starts.</param>
/// <param name="variables">What each command has in its environment besides (<see cref="CopilotRuntime.Variables"/>).</param>
public sealed class CopilotAuth(
    string copilotPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    Func<string?> host,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? variables = null)
{
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Copilot's own sign-in in the browser, which ends once the user has signed in or the time runs out.</summary>
    public async Task<CopilotSignInResult> SignInAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            string[] args = CopilotHost.Normalize(host()) is { } enterprise ? ["login", "--web-flow", "--host", enterprise] : ["login", "--web-flow"];
            var spec = await CommandAsync(args, cancellationToken).ConfigureAwait(false);
            var result = await ProcessRunner.RunAsync(launcher, spec, SignInTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
            // Its output has the sign-in's address: never shown or logged, even when it fails.
            return result.ExitCode == 0 ? new(true, "Signed in")
                : new(false, $"Copilot couldn't sign in (exit {result.ExitCode}). Try again, or run copilot login in a terminal.");
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new(false, $"Couldn't run Copilot's sign-in: {ex.Message}");
        }
    }

    /// <summary>Whether Copilot is signed in, and as whom, with the account's models when <paramref name="includeModels"/> says.</summary>
    public async Task<CopilotAccountStatus> GetAccountAsync(string workingDirectory, bool includeModels, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
        try
        {
            var status = Result(await endpoint.RequestAsync("auth.getStatus").ConfigureAwait(false), "auth.getStatus");
            var account = new CopilotAccountStatus(status.GetBool("isAuthenticated") ?? throw new InvalidDataException("Copilot didn't say whether it's signed in."), [])
            {
                Login = status.GetString("login"),
                Host = status.GetString("host"),
                AuthType = status.GetString("authType"),
            };
            if (!account.SignedIn || !includeModels)
            {
                return account;
            }
            try
            {
                var models = Result(await endpoint.RequestAsync("models.list").ConfigureAwait(false), "models.list").GetArray("models");
                return models is null ? account : account with { Models = CopilotModels.FromList(models) };
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException
                || ex is OperationCanceledException && endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
            {
                // Signed in all the same; the models are the next session's to say.
                return account;
            }
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Copilot didn't say whether it's signed in in time.");
        }
    }

    /// <summary>
    /// The current account's quota, as Copilot's headless endpoint says it (<c>account.getQuota</c>, which Copilot's SDK
    /// calls; experimental): its snapshots keyed by kind, <c>premium_interactions</c> among them (DESIGN.md §18, "Agents
    /// side by side", step 7). Null when Copilot doesn't answer it: one without the request, or not signed in.
    /// </summary>
    public async Task<JsonObject?> GetQuotaAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
        try
        {
            return (await endpoint.RequestAsync("account.getQuota").ConfigureAwait(false)).GetObject("result");
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// Signs out the account Copilot signed in itself. Copilot refuses one that comes from GitHub CLI or an environment
    /// variable such as <c>GH_TOKEN</c>, which only that can sign out.
    /// </summary>
    public async Task<CopilotSignInResult> SignOutAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
        try
        {
            var reply = await endpoint.RequestAsync("account.logoutCurrent").ConfigureAwait(false);
            if (reply.GetObject("error") is { } error)
            {
                var message = error.GetString("message") ?? "";
                return new(false, message.Contains("not managed by Copilot", StringComparison.OrdinalIgnoreCase)
                    ? "This sign-in comes from GitHub CLI or an environment variable such as GH_TOKEN. Sign out there instead."
                    : $"Copilot couldn't sign out: {Reason(message)}");
            }
            return reply["result"]?.GetValueKind() == JsonValueKind.True ? new(true, "Signed out") : new(true, "Copilot wasn't signed in.");
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            return new(false, "Copilot didn't sign out in time.");
        }
    }

    /// <summary>What Copilot's error says after its own <c>Request … failed with message: </c>.</summary>
    private static string Reason(string message) =>
        message[(message.IndexOf("with message: ", StringComparison.Ordinal) is var at and >= 0 ? at + 14 : 0)..];

    private static JsonObject Result(JsonObject reply, string method) =>
        reply.GetObject("result") ?? throw new InvalidDataException($"Copilot refused {method} (code {reply.GetObject("error")?.GetLong("code")}).");

    private async Task<ProcessStartSpec> CommandAsync(string[] args, CancellationToken cancellationToken)
    {
        var environment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
        var overrides = new Dictionary<string, string?>(variables ?? new Dictionary<string, string?>()) { [CopilotArguments.NoAutoUpdate] = "false" };
        CopilotHost.Apply(overrides, host());
        return new ProcessStartSpec(copilotPath, args) { Environment = ClaudeEnvironment.From(environment, overrides) };
    }

    private async Task<Endpoint> StartAsync(string workingDirectory, CancellationToken cancellationToken)
    {
        var spec = await CommandAsync(["--headless", "--stdio", "--no-auto-update"], cancellationToken).ConfigureAwait(false);
        return new Endpoint(launcher.Start(spec with { WorkingDirectory = workingDirectory, ContentLengthFraming = true }), timeProvider, cancellationToken);
    }

    /// <summary>One <c>--headless --stdio</c> process for a few requests, bounded by <see cref="RequestTimeout"/> together.</summary>
    private sealed class Endpoint : IAsyncDisposable
    {
        private readonly IRunningProcess _process;
        private readonly CancellationTokenSource _timeout;
        private readonly CancellationTokenSource _linked;
        private int _nextId;

        public Endpoint(IRunningProcess process, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            _process = process;
            _timeout = new CancellationTokenSource(RequestTimeout, timeProvider);
            _linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _timeout.Token);
        }

        public bool TimedOut => _timeout.IsCancellationRequested;

        public async Task<JsonObject> RequestAsync(string method)
        {
            var id = ++_nextId;
            var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = new JsonObject() };
            await _process.WriteLineAsync(request.ToJsonString(), _linked.Token).ConfigureAwait(false);
            await foreach (var message in _process.StandardOutput.ReadAllAsync(_linked.Token).ConfigureAwait(false))
            {
                if (JsonNode.Parse(message) is JsonObject reply && reply.GetLong("id") == id)
                {
                    return reply;
                }
            }
            throw new EndOfStreamException($"Copilot ended before it answered {method}.");
        }

        public async ValueTask DisposeAsync()
        {
            await _process.DisposeAsync().ConfigureAwait(false);
            _timeout.Dispose();
            _linked.Dispose();
        }
    }
}
