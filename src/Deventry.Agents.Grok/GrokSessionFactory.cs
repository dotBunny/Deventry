using Deventry.Core.Claude;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Agents.Grok;

/// <summary>How a tab's <c>grok</c> starts: its session, and its command line and environment.</summary>
public sealed record GrokLaunchOptions
{
    public required GrokStartOptions Start { get; init; }

    /// <summary>Over the clean environment it starts in; a null value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> EnvironmentOverrides { get; init; } = new Dictionary<string, string?>();

    /// <summary>Refuse it subagents: <c>--no-subagents</c>. Where it applies over ACP hasn't been seen (DESIGN.md §18).</summary>
    public SubagentUse Subagents { get; init; }

    public string? ProtocolLogPath { get; init; }

    /// <summary>What the user added in Settings (DESIGN.md §14): before <c>agent</c>, where Grok's own options go.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];
}

/// <summary>The arguments <c>grok</c> runs with. Tracked in compat/grok-surface.yaml.</summary>
public static class GrokArguments
{
    /// <summary>Its own update, off for every <c>grok</c> Deventry starts. A top-level option, so before <c>agent</c>.</summary>
    public const string NoAutoUpdate = "--no-auto-update";

    public const string Agent = "agent";

    /// <summary>Not the shared background process that other <c>grok</c>s attach to: this tab's agent is its own.</summary>
    public const string NoLeader = "--no-leader";

    /// <summary>Its ACP endpoint, on standard input and output. Nothing follows it.</summary>
    public const string Stdio = "stdio";

    public const string NoSubagents = "--no-subagents";

    /// <summary>Signs in, in the browser.</summary>
    public const string Login = "login";

    public const string Logout = "logout";

    /// <summary>The command line of a tab's agent.</summary>
    public static IReadOnlyList<string> ForSession(IEnumerable<string> extra, SubagentUse subagents) =>
    [
        NoAutoUpdate,
        .. subagents == SubagentUse.DontAllow ? [NoSubagents] : Array.Empty<string>(),
        .. extra,
        Agent,
        NoLeader,
        Stdio,
    ];
}

/// <summary>Starts Grok tabs' sessions; tests give their own.</summary>
public interface IGrokSessionFactory
{
    Task<GrokSession> StartAsync(GrokLaunchOptions options, CancellationToken cancellationToken = default);
}

/// <summary>Starts the installed Grok Build's ACP endpoint for one tab.</summary>
public sealed class GrokSessionFactory(
    string grokPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    ILoggerFactory? loggerFactory = null,
    UserEnvironment? environment = null) : IGrokSessionFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;

    public string GrokPath => grokPath;

    public async Task<GrokSession> StartAsync(GrokLaunchOptions options, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var spec = new ProcessStartSpec(grokPath, GrokArguments.ForSession(options.ExtraArguments, options.Subagents))
        {
            WorkingDirectory = options.Start.WorkingDirectory,
            Environment = ClaudeEnvironment.From(userEnvironment, options.EnvironmentOverrides),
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
        var session = new GrokSession(transport, timeProvider, _loggerFactory.CreateLogger<GrokSession>());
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
