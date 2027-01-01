using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Processes;

namespace Deventry.Agents.Antigravity;

public sealed record AntigravityInstall(string Path, Version Version);

public enum AntigravityInstallProblem
{
    NotFound,
    VersionUnreadable,

    /// <summary>Older than <see cref="AntigravityLocator.Oldest"/>.</summary>
    TooOld,
}

/// <summary>What looking for <c>agy</c> found: one it can use, or why not.</summary>
public sealed record AntigravityLocateResult(AntigravityInstall? Install, AntigravityInstallProblem? Problem, string? Detail, string? FoundPath = null)
{
    public bool IsUsable => Install is not null && Problem is null;
}

/// <summary>
/// Finds the Antigravity CLI, <c>agy</c>, that Settings → Agents → Google Antigravity names, or on the user's <c>PATH</c>
/// and where its installer puts it, and reads its version.
/// </summary>
public sealed class AntigravityLocator(IProcessLauncher launcher, TimeProvider timeProvider, UserEnvironment? environment = null)
{
    /// <summary>The oldest Deventry uses: an earlier one lets a second <c>agy</c> take over a conversation that's running.</summary>
    public static readonly Version Oldest = new(1, 5, 28);

    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Antigravity CLI's own folder, which its conversations are in.</summary>
    public static string DataFolderFor(string userProfile) => Path.Combine(userProfile, ".gemini", "antigravity-cli");

    /// <summary>The command that installs it, as Google gives it, which Deventry shows and doesn't run.</summary>
    public static string InstallCommand => OperatingSystem.IsWindows()
        ? "irm https://antigravity.google/cli/install.ps1 | iex"
        : "curl -fsSL https://antigravity.google/cli/install.sh | bash";

    public async Task<AntigravityLocateResult> LocateAsync(string? configuredPath, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var searchPath = userEnvironment?.GetValueOrDefault("PATH") ?? Environment.GetEnvironmentVariable("PATH");
        var path = string.IsNullOrWhiteSpace(configuredPath) ? Find(searchPath) : configuredPath;
        if (path is null)
        {
            return new AntigravityLocateResult(null, AntigravityInstallProblem.NotFound, "Google Antigravity CLI (agy) wasn't found on PATH.");
        }
        if (!File.Exists(path))
        {
            return new AntigravityLocateResult(null, AntigravityInstallProblem.NotFound, $"'{path}' doesn't exist.", path);
        }
        ProcessResult result;
        try
        {
            var spec = new ProcessStartSpec(path, ["--version"])
            {
                Environment = ClaudeEnvironment.From(userEnvironment, AntigravityUpdates.Variables),
            };
            result = await ProcessRunner.RunAsync(launcher, spec, VersionTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new AntigravityLocateResult(null, AntigravityInstallProblem.VersionUnreadable, $"Running '{path} --version' failed: {ex.Message}", path);
        }
        var output = result.StandardOutput + "\n" + result.StandardError;
        if (!AgentReleaseFeed.TryParseVersion(output, out var version))
        {
            return new AntigravityLocateResult(null, AntigravityInstallProblem.VersionUnreadable,
                output.Trim() is { Length: > 0 } printed ? $"Couldn't read the version from '{printed}'." : $"'{path} --version' printed no version.", path);
        }
        var install = new AntigravityInstall(path, version);
        return version < Oldest
            ? new AntigravityLocateResult(install, AntigravityInstallProblem.TooOld, $"Google Antigravity CLI {version} is too old: Deventry needs {Oldest} or later.", path)
            : new AntigravityLocateResult(install, null, null, path);
    }

    private static string? Find(string? searchPath)
    {
        var executable = OperatingSystem.IsWindows() ? "agy.exe" : "agy";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // Its installer's folder first of these, for a Deventry started before the PATH had it.
        string[] known = OperatingSystem.IsWindows()
            ? [Path.Combine(local, "agy", "bin", executable)]
            : [Path.Combine(home, ".local", "bin", executable), "/opt/homebrew/bin/agy", "/usr/local/bin/agy", "/usr/bin/agy"];
        return OnPath(searchPath, executable).Concat(known).FirstOrDefault(File.Exists);
    }

    private static IEnumerable<string> OnPath(string? searchPath, string name)
    {
        foreach (var directory in (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory.Trim().Trim('"'), name);
            }
            catch (ArgumentException)
            {
                continue;
            }
            yield return candidate;
        }
    }
}
