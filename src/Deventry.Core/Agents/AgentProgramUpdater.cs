using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>
/// An agent whose program says its version with <c>--version</c> (DESIGN.md §12, "Each agent's updates").
/// </summary>
/// <param name="Name">The agent's name, for messages: "Codex".</param>
/// <param name="Latest">Asks what's out when a package manager can't say: its package on npm's <c>latest</c>, or its maker's own list.</param>
/// <param name="ParseVersion">Its version from what <c>--version</c> printed; null when it can't be read.</param>
/// <param name="PlanFor">
/// How the program at the given path updates, given the file behind it when it's a link and a probe for package managers.
/// </param>
public sealed record AgentProgram(
    string Name,
    Func<AgentReleaseFeed, CancellationToken, Task<Version?>> Latest,
    Func<string, Version?> ParseVersion,
    Func<string, string?, IFileProbe, AgentUpdatePlan> PlanFor);

/// <summary>
/// Checks for and installs the updates of an <see cref="AgentProgram"/>: <c>--version</c> for what's installed, the
/// package manager or release feed for what's out, and the plan's command (DESIGN.md §12). Every command goes through
/// <see cref="IProcessLauncher"/>, in a folder of Deventry's, with the cleaned environment (DESIGN.md §13).
/// </summary>
/// <param name="environmentOverrides">Applied on top of the cleaned environment of every command, as the agent's tabs have.</param>
/// <param name="releases">Where it learns what's out. Null: it isn't asked.</param>
public sealed class AgentProgramUpdater(
    AgentProgram agent,
    string program,
    string workingDirectory,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? environmentOverrides = null,
    AgentReleaseFeed? releases = null) : IAgentUpdater
{
    public IFileProbe Files { get; init; } = userEnvironment?.Probe ?? FileProbe.Instance;

    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(15);

    public async Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var installed = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        var error = installed is null ? $"Couldn't read the version from '{program} --version'." : null;
        var plan = agent.PlanFor(program, ResolveLink(program), Files);
        Version? latest = null;
        if (plan.Check is { } check)
        {
            try
            {
                var result = await RunAsync(check, CheckTimeout, cancellationToken).ConfigureAwait(false);
                latest = PackageManagers.ReadCheck(plan, result, installed);
            }
            catch (Exception ex) when (IsRunFailure(ex))
            {
                // The package manager's check is a bonus; the installed version is still worth reporting.
            }
        }
        else if (releases is not null)
        {
            // Also for a copy Deventry can't update: a newer version is worth saying, with how to get it.
            latest = await agent.Latest(releases, cancellationToken).ConfigureAwait(false);
        }
        return new AgentUpdateCheck(installed, plan, latest, timeProvider.GetUtcNow(), error);
    }

    public async Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        if (plan.Command is not { } command)
        {
            return new AgentUpdateResult(false, null, plan.Note ?? (plan.ManualCommand is { } manual ? $"Run this to update {agent.Name}: {manual}" : "Deventry can't run this update."));
        }
        ProcessResult result;
        try
        {
            result = await RunAsync(command, UpdateTimeout, cancellationToken, onOutput).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            return new AgentUpdateResult(false, null, $"Couldn't run '{plan.CommandText}': {ex.Message}");
        }
        var version = await GetInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var lines = (result.StandardError + "\n" + result.StandardOutput).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new AgentUpdateResult(false, version, $"'{plan.CommandText}' failed (exit code {result.ExitCode}). {string.Join(" ", lines.TakeLast(3))}".Trim());
        }
        return new AgentUpdateResult(true, version, version is null ? "The update finished." : $"{agent.Name} {version} is installed.");
    }

    private async Task<Version?> GetInstalledVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunAsync(new ProcessStartSpec(program, ["--version"]), VersionTimeout, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? agent.ParseVersion(result.StandardOutput + "\n" + result.StandardError) : null;
        }
        catch (Exception ex) when (IsRunFailure(ex))
        {
            return null;
        }
    }

    private async Task<ProcessResult> RunAsync(ProcessStartSpec spec, TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        Directory.CreateDirectory(workingDirectory);
        var baseEnvironment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
        var ready = spec with { WorkingDirectory = workingDirectory, Environment = ClaudeEnvironment.From(baseEnvironment, environmentOverrides) };
        return await ProcessRunner.RunAsync(launcher, ready, timeout, timeProvider, cancellationToken, onLine).ConfigureAwait(false);
    }

    private static bool IsRunFailure(Exception ex) =>
        ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException;

    /// <summary>The file a linked launcher points at, such as a Homebrew cask's.</summary>
    private static string? ResolveLink(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
