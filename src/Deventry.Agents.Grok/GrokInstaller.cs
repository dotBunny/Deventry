using System.Text.RegularExpressions;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;

namespace Deventry.Agents.Grok;

public sealed record GrokInstallResult(bool Succeeded, string Message);

public interface IGrokInstaller
{
    /// <summary>The command, as the setup screen and Settings show it before it runs.</summary>
    string CommandText { get; }

    Task<GrokInstallResult> InstallAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Installs Grok Build with the command SpaceXSI's documentation gives (DESIGN.md §18, "xAI Grok Build, a fifth agent",
/// "Installing it"): <c>irm https://x.ai/cli/unified/install.ps1 | iex</c> in Windows PowerShell, <c>curl -fsSL
/// https://x.ai/cli/unified/install.sh | bash</c> elsewhere, into the user's own <c>~/.grok</c> with no admin rights, as
/// <c>CodexInstaller</c> installs Codex. It runs only when the user clicks, and is never run by a test.
/// </summary>
public sealed partial class GrokInstaller(
    ToolOS os,
    string workingDirectory,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    IFileProbe? probe = null,
    UserEnvironment? userEnvironment = null) : IGrokInstaller
{
    public const string WindowsCommand = "irm https://x.ai/cli/unified/install.ps1 | iex";

    public const string UnixCommand = "curl -fsSL https://x.ai/cli/unified/install.sh | bash";

    /// <summary>Where the same files are, for a network that blocks <c>x.ai</c>.</summary>
    public const string FallbackHost = "storage.googleapis.com/grok-build-public-artifacts/cli/unified/";

    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(15);

    private readonly IFileProbe _probe = probe ?? FileProbe.Instance;

    public string CommandText => os == ToolOS.Windows ? WindowsCommand : UnixCommand;

    public ProcessStartSpec Command => os == ToolOS.Windows
        ? new ProcessStartSpec(PowerShell(), ["-NoProfile", "-NonInteractive", "-Command", $"[Console]::OutputEncoding = [Text.Encoding]::UTF8; {WindowsCommand}"])
        : new ProcessStartSpec(_probe.FindOnPath("bash") ?? "/bin/bash", ["-c", $"set -o pipefail; {UnixCommand}"]);

    public async Task<GrokInstallResult> InstallAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        ProcessResult result;
        try
        {
            Directory.CreateDirectory(workingDirectory);
            var baseEnvironment = userEnvironment is null ? null : await userEnvironment.GetAsync(cancellationToken).ConfigureAwait(false);
            var spec = Command with
            {
                WorkingDirectory = workingDirectory,
                Environment = ClaudeEnvironment.From(baseEnvironment),
            };
            result = await ProcessRunner.RunAsync(launcher, spec, InstallTimeout, timeProvider, cancellationToken,
                onOutput is null ? null : line => onOutput(Plain(line))).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new GrokInstallResult(false, "The install was cancelled before it finished. Install again to retry.");
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new GrokInstallResult(false, $"Couldn't run '{CommandText}': {ex.Message}");
        }
        if (result.ExitCode != 0)
        {
            var lines = Plain(result.StandardError + "\n" + result.StandardOutput).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new GrokInstallResult(false, Failure(result.ExitCode, lines));
        }
        return new GrokInstallResult(true, "Grok Build is installed.");
    }

    /// <summary>What a failed run says: what the script printed, and what the script's own documentation says of where it can't run.</summary>
    private string Failure(int exitCode, string[] lines)
    {
        var printed = string.Join(" ", lines.TakeLast(3));
        var hints = new List<string>();
        if (os != ToolOS.Windows && lines.Any(line => line.Contains("musl", StringComparison.OrdinalIgnoreCase) || line.Contains("alpine", StringComparison.OrdinalIgnoreCase)))
        {
            hints.Add("Grok Build doesn't run on Alpine or another musl system: it needs macOS, or Linux with glibc 2.28 or later.");
        }
        if (lines.Any(line => line.Contains("could not", StringComparison.OrdinalIgnoreCase) || line.Contains("resolve", StringComparison.OrdinalIgnoreCase)
            || line.Contains("connect", StringComparison.OrdinalIgnoreCase) || line.Contains("timed out", StringComparison.OrdinalIgnoreCase)))
        {
            hints.Add($"If x.ai is blocked on this network, the script's files are also at {FallbackHost}");
        }
        return $"'{CommandText}' failed (exit code {exitCode}). {printed} {string.Join(" ", hints)}".Trim();
    }

    private string PowerShell() =>
        _probe.FindOnPath("powershell.exe")
        ?? (_probe.ExpandEnvironmentVariables(@"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe") is var known && !known.Contains('%', StringComparison.Ordinal) && _probe.FileExists(known)
            ? known
            : "powershell.exe");

    private static string Plain(string line) => AnsiEscape().Replace(line, "");

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiEscape();
}
