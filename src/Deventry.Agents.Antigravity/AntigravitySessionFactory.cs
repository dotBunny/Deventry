using Deventry.Core.Claude;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Agents.Antigravity;

/// <summary>How a tab's <c>agy</c> starts: its session, and its command line and environment.</summary>
public sealed record AntigravityLaunchOptions
{
    public required AntigravityStartOptions Start { get; init; }

    /// <summary>Over the clean environment it starts in; a null value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> EnvironmentOverrides { get; init; } = new Dictionary<string, string?>();

    /// <summary>Deventry's folder for the session (<see cref="AntigravitySessionFolder"/>), besides the project's; null for none.</summary>
    public string? SessionFolder { get; init; }

    public string? ProtocolLogPath { get; init; }

    /// <summary>What the user added in Settings (DESIGN.md §14): after Deventry's own arguments.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];
}

/// <summary>The arguments <c>agy</c> runs with. Tracked in compat/antigravity-surface.yaml.</summary>
public static class AntigravityArguments
{
    /// <summary>Its ACP endpoint, on standard input and output.</summary>
    public const string Acp = "acp";

    /// <summary>Another folder besides the one it works in, whose notes and hooks it reads too.</summary>
    public const string AddFolder = "--add-dir";

    /// <summary>Its plan's limits, as JSON (<see cref="AntigravityUsage"/>).</summary>
    public static IReadOnlyList<string> Usage { get; } = ["usage", "--json"];

    /// <summary>What every <c>agy</c> Deventry starts has in its environment: no update of its own while Deventry runs it.</summary>
    public const string NoAutoUpdate = "AGY_CLI_DISABLE_AUTO_UPDATE";
}

/// <summary>Starts Antigravity tabs' sessions; tests give their own.</summary>
public interface IAntigravitySessionFactory
{
    Task<AntigravitySession> StartAsync(AntigravityLaunchOptions options, CancellationToken cancellationToken = default);
}

/// <summary>Starts the installed Antigravity CLI's ACP endpoint for one tab.</summary>
public sealed class AntigravitySessionFactory(
    string agyPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    ILoggerFactory? loggerFactory = null,
    UserEnvironment? environment = null) : IAntigravitySessionFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;

    public string AgyPath => agyPath;

    public async Task<AntigravitySession> StartAsync(AntigravityLaunchOptions options, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var overrides = options.EnvironmentOverrides.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        overrides[AntigravityArguments.NoAutoUpdate] = "true";
        var args = new List<string> { AntigravityArguments.Acp };
        if (options.SessionFolder is { } folder)
        {
            args.AddRange([AntigravityArguments.AddFolder, folder]);
        }
        // The user's own, from Settings, after Deventry's (DESIGN.md §14).
        args.AddRange(options.ExtraArguments);
        var spec = new ProcessStartSpec(agyPath, args)
        {
            WorkingDirectory = options.Start.WorkingDirectory,
            Environment = ClaudeEnvironment.From(userEnvironment, overrides),
            TrackProcessTree = true,
        };
        var log = options.ProtocolLogPath is { } logPath ? new ProtocolLog(logPath, timeProvider) : null;
        IClaudeTransport transport;
        try
        {
            transport = new ProcessClaudeTransport(launcher.Start(spec), _loggerFactory.CreateLogger<ProcessClaudeTransport>());
        }
        catch
        {
            log?.Dispose();
            throw;
        }
        if (log is not null)
        {
            transport = new LoggingTransport(transport, log);
        }
        var session = new AntigravitySession(transport, timeProvider, _loggerFactory.CreateLogger<AntigravitySession>());
        try
        {
            await session.StartAsync(options.Start, cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
