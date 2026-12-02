using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Claude;
using Deventry.Core.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Core.Auth;

public sealed record CopilotLoginResult(bool Succeeded, string Text);

public sealed record CopilotModelDefaults(string? Model, string? Tier);

/// <summary>An Auto routing preference Copilot advertises for the account, such as Copilot Fusion's High.</summary>
public sealed record CopilotAutoTier(string Id, string Name, string? FusionTier, string? Description);

public sealed record CopilotAccountStatus(bool SignedIn, IReadOnlyList<ModelInfo> Models, string? ModelError = null)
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

    public IReadOnlyList<CopilotAutoTier> AutoTiers { get; init; } = [];

    public string? DefaultTier { get; init; }

    public CopilotModelDefaults? Preferences { get; init; }
}

/// <summary>
/// Runs Copilot CLI's own login command, and asks its SDK endpoint about the account and to sign out; Deventry never
/// reads or stores its credentials. <c>host</c> is a GitHub Enterprise Cloud host, or null for Copilot's default.
/// </summary>
public sealed class CopilotAuth(
    string copilotPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null)
{
    public static readonly TimeSpan LoginTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private async Task<ProcessStartSpec> CommandAsync(string[] args, string? host, CancellationToken token)
    {
        var environment = userEnvironment is null ? null : await userEnvironment.GetAsync(token).ConfigureAwait(false);
        var overrides = new Dictionary<string, string?> { ["COPILOT_AUTO_UPDATE"] = "false" };
        CopilotAccountTypes.Apply(overrides, host);
        return new ProcessStartSpec(copilotPath, args) { Environment = ClaudeEnvironment.From(environment, overrides) };
    }

    public async Task<CopilotLoginResult> LoginAsync(string? host = null, CancellationToken cancellationToken = default)
    {
        try
        {
            string[] args = host is null ? ["login", "--web-flow"] : ["login", "--web-flow", "--host", host];
            var spec = await CommandAsync(args, host, cancellationToken).ConfigureAwait(false);
            var result = await ProcessRunner.RunAsync(launcher, spec, LoginTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
            // Login output includes the OAuth URL. Never put it in Settings or a log, including on failure.
            return result.ExitCode == 0 ? new(true, "Signed in")
                : new(false, $"Copilot CLI sign-in failed (exit {result.ExitCode}). Try again, or run copilot login in a terminal.");
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new CopilotLoginResult(false, $"Couldn't run Copilot CLI sign-in: {ex.Message}");
        }
    }

    /// <summary>Ask the CLI about the current account and its model choices without creating a session or sending a prompt.</summary>
    public async Task<CopilotAccountStatus> GetAccountAsync(string workingDirectory, bool includeModels, string? host = null, CancellationToken cancellationToken = default)
    {
        var account = await ReadAccountAsync(workingDirectory, includeModels, host, cancellationToken).ConfigureAwait(false);
        if (account.Models.Count == 0)
        {
            return account;
        }
        // Ask only for model preferences, never for a dump of the user's CLI configuration.
        try
        {
            var model = await PreferenceAsync("model", host, cancellationToken).ConfigureAwait(false);
            var fusion = await PreferenceAsync("fusionTier", host, cancellationToken).ConfigureAwait(false);
            var tier = fusion is null ? await PreferenceAsync("autoTier", host, cancellationToken).ConfigureAwait(false)
                : account.AutoTiers.FirstOrDefault(t => t.FusionTier == fusion)?.Id ?? fusion;
            return account with { Preferences = new(model, tier) };
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            return account with { ModelError = $"{account.ModelError} Couldn't check Copilot's model preferences: {ex.Message}".TrimStart() };
        }
    }

    private async Task<string?> PreferenceAsync(string key, string? host, CancellationToken token)
    {
        var spec = await CommandAsync(["config", key], host, token).ConfigureAwait(false);
        var result = await ProcessRunner.RunAsync(launcher, spec, RequestTimeout, timeProvider, token).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 when result.StandardOutput.Trim() is { Length: > 0 } value => value,
            1 when string.IsNullOrWhiteSpace(result.StandardError) && string.IsNullOrWhiteSpace(result.StandardOutput) => null,
            _ => throw new InvalidDataException($"Copilot CLI couldn't read {key} (exit {result.ExitCode})."),
        };
    }

    /// <summary>Read the current account's quotas without creating a session, sending a prompt or reading credentials.</summary>
    public async Task<IReadOnlyList<CopilotQuota>> GetQuotaAsync(string workingDirectory, string? host = null, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, host, cancellationToken).ConfigureAwait(false);
        try
        {
            return CopilotQuota.Read(Result(await endpoint.RequestAsync("account.getQuota").ConfigureAwait(false), "account.getQuota"));
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Copilot timed out checking account usage.");
        }
    }

    private async Task<CopilotAccountStatus> ReadAccountAsync(string workingDirectory, bool includeModels, string? host, CancellationToken cancellationToken)
    {
        await using var endpoint = await StartAsync(workingDirectory, host, cancellationToken).ConfigureAwait(false);
        CopilotAccountStatus? signedIn = null;
        try
        {
            var status = Result(await endpoint.RequestAsync("auth.getStatus").ConfigureAwait(false), "auth.getStatus");
            var account = new CopilotAccountStatus(
                status.GetBool("isAuthenticated") ?? throw new InvalidDataException("Copilot didn't report its sign-in status."), [])
            {
                Login = status.GetString("login"),
                Host = status.GetString("host"),
                AuthType = status.GetString("authType"),
            };
            if (!account.SignedIn || !includeModels)
            {
                return account;
            }
            signedIn = account;
            var response = Result(await endpoint.RequestAsync("models.list").ConfigureAwait(false), "models.list");
            var models = response.GetArray("models") ?? throw new InvalidDataException("Copilot didn't return a model list.");
            var auto = response.GetObject("auto");
            signedIn = account with
            {
                Models = CopilotModelCatalog.Read(models, null),
                AutoTiers = AutoTiers(auto),
                DefaultTier = auto?.GetString("defaultTier"),
            };
            if (models.OfType<JsonObject>().Any(m => m.GetObject("billing")?.GetObject("tokenPrices") is not null))
            {
                var units = Result(await endpoint.RequestAsync("models.listTokenPriceUnits").ConfigureAwait(false), "models.listTokenPriceUnits");
                signedIn = signedIn with { Models = CopilotModelCatalog.Read(models, units.GetArray("units")) };
            }
            return signedIn;
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            return signedIn is not null ? signedIn with { ModelError = signedIn.Models.Count > 0 ? "Copilot timed out checking model prices." : "Copilot timed out listing this account's models." }
                : throw new TimeoutException("Copilot timed out checking sign-in.");
        }
        catch (Exception ex) when (signedIn is not null && ex is InvalidDataException or IOException or JsonException)
        {
            return signedIn with { ModelError = signedIn.Models.Count > 0 ? $"Couldn't check Copilot model prices: {ex.Message}" : $"Couldn't list Copilot models: {ex.Message}" };
        }
    }

    /// <summary>
    /// Signs out the account Copilot signed in itself. Copilot refuses one that comes from GitHub CLI or an environment
    /// variable such as <c>GH_TOKEN</c>, which only that source can sign out.
    /// </summary>
    public async Task<CopilotLoginResult> LogoutAsync(string workingDirectory, string? host = null, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, host, cancellationToken).ConfigureAwait(false);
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
            return new(false, "Copilot timed out signing out.");
        }
    }

    /// <summary>
    /// Has Copilot delete a past session from this computer: its conversation, plan, checkpoints and files, and its
    /// entries in the session store (DESIGN.md §9, "Deleting a session"). Needs no sign-in. Copilot refuses a session
    /// another process has open; a copy synced to GitHub stays.
    /// </summary>
    public async Task<CopilotLoginResult> DeleteSessionAsync(string workingDirectory, string sessionId, string? host = null, CancellationToken cancellationToken = default)
    {
        await using var endpoint = await StartAsync(workingDirectory, host, cancellationToken).ConfigureAwait(false);
        try
        {
            var reply = await endpoint.RequestAsync("session.delete", new JsonObject { ["sessionId"] = sessionId }).ConfigureAwait(false);
            if (reply.GetObject("error") is { } error)
            {
                var message = error.GetString("message") ?? $"code {error.GetLong("code")}";
                // A tab that never sent a message has an id but nothing stored: there's nothing to delete.
                return message.Contains("Session file not found", StringComparison.OrdinalIgnoreCase)
                    ? new(true, "Nothing to delete")
                    : new(false, $"Copilot couldn't delete it: {Reason(message)}");
            }
            return reply.GetObject("result")?.GetBool("success") == false ? new(false, "Copilot didn't delete it.") : new(true, "Deleted");
        }
        catch (OperationCanceledException) when (endpoint.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            return new(false, "Copilot timed out deleting it.");
        }
    }

    /// <summary>What Copilot's error says after its own <c>Request … failed with message: </c>.</summary>
    private static string Reason(string message) =>
        message[(message.IndexOf("with message: ", StringComparison.Ordinal) is var at and >= 0 ? at + 14 : 0)..];

    private static IReadOnlyList<CopilotAutoTier> AutoTiers(JsonObject? auto) =>
        auto?.GetArray("tiers") is { } tiers
            ? [.. tiers.OfType<JsonObject>()
                .Where(t => t.GetString("id") is { Length: > 0 } && t.GetObject("status") is { } status
                    && status.GetBool("enabled") == true && status.GetBool("pickerVisible") != false)
                .Select(t => new CopilotAutoTier(t.GetString("id")!, t.GetString("displayName") ?? t.GetString("id")!, t.GetString("fusionTier"), t.GetString("description")))
                .DistinctBy(t => t.Id)]
            : [];

    private static JsonObject Result(JsonObject reply, string method) =>
        reply.GetObject("result") ?? throw new InvalidDataException($"Copilot rejected {method} (code {reply.GetObject("error")?.GetLong("code")}).");

    private async Task<Endpoint> StartAsync(string workingDirectory, string? host, CancellationToken cancellationToken)
    {
        var spec = await CommandAsync(["--headless", "--stdio", "--no-auto-update"], host, cancellationToken).ConfigureAwait(false);
        return new Endpoint(launcher.Start(spec with { WorkingDirectory = workingDirectory, ContentLengthFraming = true }), timeProvider, cancellationToken);
    }

    /// <summary>One <c>--headless --stdio</c> process for a few requests, each bounded by <see cref="RequestTimeout"/> together.</summary>
    private sealed class Endpoint : IAsyncDisposable
    {
        private readonly IRunningProcess _process;
        private readonly CancellationTokenSource _timeout;
        private readonly CancellationTokenSource _linked;
        private int _nextId;

        public Endpoint(IRunningProcess process, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            _process = process;
            _timeout = new(RequestTimeout, timeProvider);
            _linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _timeout.Token);
        }

        public bool TimedOut => _timeout.IsCancellationRequested;

        public async Task<JsonObject> RequestAsync(string method, JsonObject? parameters = null)
        {
            var id = ++_nextId;
            var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
            await _process.WriteLineAsync(request.ToJsonString(), _linked.Token).ConfigureAwait(false);
            await foreach (var message in _process.StandardOutput.ReadAllAsync(_linked.Token).ConfigureAwait(false))
            {
                if (JsonNode.Parse(message) is JsonObject reply && reply.GetLong("id") == id)
                {
                    return reply;
                }
            }
            throw new EndOfStreamException($"Copilot closed before answering {method}.");
        }

        public async ValueTask DisposeAsync()
        {
            await _process.DisposeAsync().ConfigureAwait(false);
            _timeout.Dispose();
            _linked.Dispose();
        }
    }
}
