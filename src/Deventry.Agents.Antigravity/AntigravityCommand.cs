using Deventry.Core.Claude;
using Deventry.Core.Processes;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Runs an <c>agy</c> command that ends by itself, its sign-in's (<see cref="AntigravityAuth"/>) or its usage
/// (<see cref="AntigravityUsage"/>), in the user's environment and without letting it update itself.
/// </summary>
/// <param name="variables">What each command has in its environment besides (<see cref="AntigravityRuntime.Variables"/>).</param>
internal sealed class AntigravityCommand(
    string agyPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment,
    IReadOnlyDictionary<string, string?>? variables)
{
    /// <summary>For a command that only asks something.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>It couldn't be run, or didn't end in time: <paramref name="ex"/> says why.</summary>
    public static bool IsRunFailure(Exception ex) =>
        ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException or InvalidDataException;

    public async Task<ProcessResult> RunAsync(string[] args, TimeSpan timeout, CancellationToken cancellationToken, string? workingDirectory = null)
    {
        var environment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
        var overrides = new Dictionary<string, string?>(variables ?? new Dictionary<string, string?>()) { [AntigravityArguments.NoAutoUpdate] = "true" };
        var spec = new ProcessStartSpec(agyPath, args) { Environment = ClaudeEnvironment.From(environment, overrides), WorkingDirectory = workingDirectory };
        return await ProcessRunner.RunAsync(launcher, spec, timeout, timeProvider, cancellationToken).ConfigureAwait(false);
    }
}
