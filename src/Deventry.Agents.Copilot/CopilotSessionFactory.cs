using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Agents.Copilot;

/// <summary>How a tab's <c>copilot</c> starts: its session, and its command line and environment.</summary>
public sealed record CopilotLaunchOptions
{
    public required CopilotStartOptions Start { get; init; }

    /// <summary>Over the clean environment it starts in; a null value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> EnvironmentOverrides { get; init; } = new Dictionary<string, string?>();

    /// <summary>A folder of Deventry's notes for the session (<see cref="CopilotInstructions"/>), read before the user's own; null for none.</summary>
    public string? InstructionsFolder { get; init; }

    /// <summary>A tab whose subagents are turned off: Copilot without its tools for them (DESIGN.md §18, "Subagents").</summary>
    public bool NoSubagents { get; init; }

    public string? ProtocolLogPath { get; init; }

    /// <summary>What the user added in Settings (DESIGN.md §14): after Deventry's own arguments.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];
}

/// <summary>The arguments <c>copilot</c> runs with. Tracked in compat/copilot-surface.yaml.</summary>
public static class CopilotArguments
{
    /// <summary>Its ACP endpoint on standard input and output, which never updates itself under a running tab.</summary>
    public static IReadOnlyList<string> Acp { get; } = ["--acp", "--stdio", "--no-auto-update"];

    /// <summary>
    /// Copilot CLI's tools that start subagents, which <c>--excluded-tools</c> takes away: its task tool, and its
    /// workflows, which start several at once.
    /// </summary>
    public static IReadOnlyList<string> SubagentTools { get; } = ["task", "run_dynamic_workflow"];

    /// <summary>What every <c>copilot</c> Deventry starts has in its environment: no update of its own while Deventry runs it.</summary>
    public const string NoAutoUpdate = "COPILOT_AUTO_UPDATE";
}

/// <summary>Starts Copilot tabs' sessions; tests give their own.</summary>
public interface ICopilotSessionFactory
{
    Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default);
}

/// <summary>Starts the installed Copilot CLI's ACP endpoint for one tab.</summary>
public sealed class CopilotSessionFactory(
    string copilotPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    ILoggerFactory? loggerFactory = null,
    UserEnvironment? environment = null,
    Func<SkillQuery, CancellationToken, Task<SkillCatalog>>? readSkills = null) : ICopilotSessionFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;

    public string CopilotPath => copilotPath;

    public async Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var overrides = options.EnvironmentOverrides.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        overrides[CopilotArguments.NoAutoUpdate] = "false";
        if (options.InstructionsFolder is { } folder)
        {
            var users = overrides.GetValueOrDefault(CopilotInstructions.Variable)
                ?? (userEnvironment is null ? Environment.GetEnvironmentVariable(CopilotInstructions.Variable) : userEnvironment.GetValueOrDefault(CopilotInstructions.Variable));
            overrides[CopilotInstructions.Variable] = CopilotInstructions.Folders(folder, users);
        }
        var args = new List<string>(CopilotArguments.Acp);
        CopilotSkillFiles.Attach(options.Start.Skills, options.ExtraArguments, args, overrides, userEnvironment);
        if (options.Start.Effort is { Length: > 0 } effort)
        {
            // Auto (Fusion) takes a tier, and refuses a reasoning effort: starting it with one fails.
            if (!CopilotModels.IsFusion(options.Start.Model))
            {
                args.AddRange(["--reasoning-effort", effort]);
            }
            else if (CopilotModels.FusionTiers.Contains(effort))
            {
                args.AddRange(["--fusion-tier", effort]);
            }
        }
        if (options.NoSubagents)
        {
            args.AddRange(["--excluded-tools", .. CopilotArguments.SubagentTools]);
        }
        // The user's own, from Settings, after Deventry's (DESIGN.md §14).
        args.AddRange(options.ExtraArguments);
        var spec = new ProcessStartSpec(copilotPath, args)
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
        var session = new CopilotSession(transport, timeProvider, _loggerFactory.CreateLogger<CopilotSession>());
        try
        {
            var start = options.Start;
            // A tab can point at a profile other than Settings'. Never use the default profile as evidence for it.
            if (options.EnvironmentOverrides.ContainsKey("COPILOT_HOME")
                || options.ExtraArguments.Any(arg => arg == "--config-dir" || arg.StartsWith("--config-dir=", StringComparison.Ordinal)))
            {
                var original = start;
                start = start with
                {
                    ReadSkillCatalog = token => Task.FromResult(CopilotSkillFiles.Read(original.WorkingDirectory, original.Skills, null, token)),
                };
            }
            else if (readSkills is not null)
            {
                var query = new SkillQuery(copilotPath, start.WorkingDirectory, start.Skills, Profile: start.CopilotHome);
                start = start with { ReadSkillCatalog = token => readSkills(query, token) };
            }
            await session.StartAsync(start, cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
