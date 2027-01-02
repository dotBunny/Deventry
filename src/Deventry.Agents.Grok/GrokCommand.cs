using Deventry.Core.Claude;
using Deventry.Core.Processes;

namespace Deventry.Agents.Grok;

/// <summary>
/// Runs a <c>grok</c> command that ends by itself, its sign-in's (<see cref="GrokAuth"/>), in the user's environment and
/// without letting it update itself.
/// </summary>
/// <param name="variables">What each command has in its environment besides (<see cref="GrokRuntime.Variables"/>).</param>
internal sealed class GrokCommand(
    string grokPath,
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

    /// <summary>The command's own arguments, after the one that has <c>grok</c> leave its update alone.</summary>
    public static IReadOnlyList<string> Arguments(IEnumerable<string> args) => [GrokArguments.NoAutoUpdate, .. args];

    public async Task<ProcessResult> RunAsync(string[] args, TimeSpan timeout, CancellationToken cancellationToken, string? workingDirectory = null)
    {
        var spec = await SpecAsync(args, workingDirectory, cancellationToken).ConfigureAwait(false);
        return await ProcessRunner.RunAsync(launcher, spec, timeout, timeProvider, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A command that doesn't end by itself, for the caller to run.</summary>
    public async Task<ProcessStartSpec> SpecAsync(IEnumerable<string> args, string? workingDirectory, CancellationToken cancellationToken)
    {
        var environment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
        return new ProcessStartSpec(grokPath, Arguments(args))
        {
            Environment = ClaudeEnvironment.From(environment, variables ?? new Dictionary<string, string?>()),
            WorkingDirectory = workingDirectory,
        };
    }
}
