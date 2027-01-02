using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.Grok;

public sealed record GrokInstall(string Path, Version Version);

public enum GrokInstallProblem
{
    NotFound,
    VersionUnreadable,
}

/// <summary>What looking for <c>grok</c> found: one it can use, or why not.</summary>
public sealed record GrokLocateResult(GrokInstall? Install, GrokInstallProblem? Problem, string? Detail, string? FoundPath = null)
{
    public bool IsUsable => Install is not null && Problem is null;
}

/// <summary>
/// Finds Grok Build's <c>grok</c>, as Settings → Agents → Grok Build names it, or on the user's <c>PATH</c> and where its
/// installer puts it, and reads its version tolerantly: what <c>grok --version</c> prints hasn't been seen.
/// </summary>
public sealed class GrokLocator(IProcessLauncher launcher, TimeProvider timeProvider, UserEnvironment? environment = null, IFileProbe? probe = null)
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);

    private readonly IFileProbe _probe = probe ?? FileProbe.Instance;

    /// <summary>Grok's home, where its installer puts <c>bin</c>: <c>GROK_HOME</c>, else <c>~/.grok</c>.</summary>
    public static string HomeFor(string userProfile, string? grokHome) =>
        !string.IsNullOrWhiteSpace(grokHome) ? grokHome : Path.Combine(userProfile, ".grok");

    public async Task<GrokLocateResult> LocateAsync(string? configuredPath, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var searchPath = userEnvironment?.GetValueOrDefault("PATH") ?? Environment.GetEnvironmentVariable("PATH");
        var grokHome = userEnvironment?.GetValueOrDefault("GROK_HOME") ?? Environment.GetEnvironmentVariable("GROK_HOME");
        var path = string.IsNullOrWhiteSpace(configuredPath) ? Find(searchPath, grokHome) : configuredPath;
        if (path is null)
        {
            return new GrokLocateResult(null, GrokInstallProblem.NotFound, "Grok Build (grok) wasn't found on PATH.");
        }
        if (!_probe.FileExists(path))
        {
            return new GrokLocateResult(null, GrokInstallProblem.NotFound, $"'{path}' doesn't exist.", path);
        }
        ProcessResult result;
        try
        {
            var spec = new ProcessStartSpec(path, ["--version"]) { Environment = ClaudeEnvironment.From(userEnvironment) };
            result = await ProcessRunner.RunAsync(launcher, spec, VersionTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new GrokLocateResult(null, GrokInstallProblem.VersionUnreadable, $"Running '{path} --version' failed: {ex.Message}", path);
        }
        var output = result.StandardOutput + "\n" + result.StandardError;
        return ParseVersion(output) is { } version
            ? new GrokLocateResult(new GrokInstall(path, version), null, null, path)
            : new GrokLocateResult(null, GrokInstallProblem.VersionUnreadable,
                output.Trim() is { Length: > 0 } printed ? $"Couldn't read the version from '{printed}'." : $"'{path} --version' printed no version.", path);
    }

    /// <summary>The version in what <c>grok --version</c> printed; null when there's none.</summary>
    public static Version? ParseVersion(string? output) => AgentReleaseFeed.TryParseVersion(output, out var version) ? version : null;

    private string? Find(string? searchPath, string? grokHome)
    {
        var executable = OperatingSystem.IsWindows() ? "grok.exe" : "grok";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // Its installer's folders after the PATH, for a Deventry started before the install put them on it.
        var known = new List<string> { Path.Combine(HomeFor(home, grokHome), "bin", executable) };
        if (OperatingSystem.IsWindows())
        {
            known.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", executable));
        }
        else
        {
            known.AddRange([Path.Combine(home, ".local", "bin", executable), "/opt/homebrew/bin/grok", "/usr/local/bin/grok", "/usr/bin/grok"]);
        }
        return OnPath(searchPath, executable).Concat(known).FirstOrDefault(_probe.FileExists);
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
