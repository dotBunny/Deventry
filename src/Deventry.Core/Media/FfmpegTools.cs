using System.ComponentModel;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.ProjectTools;

namespace Deventry.Core.Media;

/// <summary>
/// What <see cref="FfmpegTools.CheckAsync"/> found: the ffmpeg Deventry runs, the ffprobe beside it and ffmpeg's version,
/// or why it can't run them.
/// </summary>
/// <param name="FfmpegPath">Where ffmpeg is: the path set, or the one found. Null when there's none.</param>
/// <param name="Version">What <c>ffmpeg -version</c> says after "ffmpeg version", such as <c>7.1-full_build-www.gyan.dev</c>.</param>
/// <param name="Problem">Why it can't be used, written for the user; null when it can.</param>
public sealed record FfmpegCheck(string? FfmpegPath, string? FfprobePath, string? Version, string? Problem)
{
    public bool IsReady => Problem is null && FfmpegPath is not null && FfprobePath is not null;
}

/// <summary>
/// How Settings → Attachments → <b>Install ffmpeg</b> installs it on this machine: a command Deventry runs (WinGet,
/// Homebrew), or one for the user to copy (a Linux package manager, which needs <c>sudo</c>).
/// </summary>
/// <param name="CommandText">The command, as Settings shows it.</param>
/// <param name="Spec">What Deventry runs; null when the user runs it themselves.</param>
public sealed record FfmpegInstall(string CommandText, ProcessStartSpec? Spec);

public sealed record FfmpegInstallResult(bool Succeeded, string Message);

/// <summary>
/// Finds the user's ffmpeg and ffprobe, says whether they can be run, and installs them (DESIGN.md §18, "Videos as
/// frames", "ffmpeg"). Deventry doesn't bundle ffmpeg. It runs the one Settings → Attachments → <b>Path to FFmpeg</b>
/// names (<see cref="ConfiguredPath"/>), or the first on the user environment's <c>PATH</c>, or one where WinGet,
/// Homebrew and the package managers put it, since Deventry's <c>PATH</c> is the one it started with and an install
/// since isn't on it. Never throws.
/// </summary>
/// <param name="environment">The user environment ffmpeg runs in and is found on (DESIGN.md §13). Null: Deventry's own.</param>
public sealed class FfmpegTools(IProcessLauncher launcher, TimeProvider timeProvider, UserEnvironment? environment = null, ToolOS? os = null, IFileProbe? probe = null)
{
    /// <summary>How long <c>ffmpeg -version</c> may take: a program that isn't ffmpeg may never finish.</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(10);

    /// <summary>A package manager can take a while to download ffmpeg and what it needs.</summary>
    public static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(30);

    /// <summary>The download page Settings links to, which lists builds for each system.</summary>
    public const string DownloadPage = "https://ffmpeg.org/download.html";

    /// <summary>The WinGet package: the Windows builds ffmpeg.org points to, from gyan.dev.</summary>
    public const string WinGetPackage = "Gyan.FFmpeg";

    private readonly ToolOS _os = os ?? ToolOSExtensions.Current;

    private IFileProbe Probe => probe ?? environment?.Probe ?? FileProbe.Instance;

    /// <summary>Settings → Attachments → <b>Path to FFmpeg</b>, read at each check; null or empty finds one.</summary>
    public Func<string?>? ConfiguredPath { get; init; }

    private string Exe(string name) => _os == ToolOS.Windows ? name + ".exe" : name;

    /// <summary>Where installers put ffmpeg on this system, looked in after the <c>PATH</c>.</summary>
    public IReadOnlyList<string> KnownLocations => _os switch
    {
        ToolOS.Windows =>
        [
            // WinGet's links to the programs of the packages it installs, Gyan.FFmpeg's among them.
            @"%LOCALAPPDATA%\Microsoft\WinGet\Links\ffmpeg.exe",
            @"%ProgramFiles%\ffmpeg\bin\ffmpeg.exe",
            @"C:\ffmpeg\bin\ffmpeg.exe",
        ],
        ToolOS.MacOS => ["/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/opt/local/bin/ffmpeg"],
        _ => ["/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/snap/bin/ffmpeg"],
    };

    /// <summary>
    /// The ffmpeg a video is made into frames with, the ffprobe beside it, and ffmpeg's version, for the composer and
    /// Settings → Attachments → <b>Path to FFmpeg</b>. A path to nothing, to a folder, to a program that doesn't answer
    /// as ffmpeg does, or without ffprobe beside it has a problem instead.
    /// </summary>
    public async Task<FfmpegCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var configured = ConfiguredPath?.Invoke() is { } set && !string.IsNullOrWhiteSpace(set) ? set.Trim() : null;
        string ffmpeg;
        if (configured is null)
        {
            if (Find() is not { } found)
            {
                return new FfmpegCheck(null, null, null, "No ffmpeg was found on your PATH or where installers put it. Install it, or set where it is.");
            }
            ffmpeg = found;
        }
        else if (Directory.Exists(configured))
        {
            return new FfmpegCheck(configured, null, null, "That's a folder. Choose the ffmpeg program in it.");
        }
        else if (!Probe.FileExists(configured))
        {
            return new FfmpegCheck(configured, null, null, "There's no file at that path.");
        }
        else
        {
            ffmpeg = configured;
        }
        // Beside it, written as its path is, whichever system reads it.
        var ffprobe = ffmpeg[..(ffmpeg.LastIndexOfAny(['/', '\\']) + 1)] + Exe("ffprobe");
        if (!Probe.FileExists(ffprobe))
        {
            return new FfmpegCheck(ffmpeg, null, null, "There's no ffprobe beside it. Deventry needs both, which ffmpeg's downloads have together.");
        }
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(launcher, await SpecAsync(ffmpeg, ["-hide_banner", "-version"], cancellationToken).ConfigureAwait(false), CheckTimeout,
                timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new FfmpegCheck(ffmpeg, ffprobe, null, ex is TimeoutException ? "It isn't ffmpeg: it didn't answer as ffmpeg does." : $"It couldn't be run: {ex.Message}");
        }
        return result.ExitCode == 0 && ParseVersion(result.StandardOutput) is { } version
            ? new FfmpegCheck(ffmpeg, ffprobe, version, null)
            : new FfmpegCheck(ffmpeg, ffprobe, null, "It isn't ffmpeg: it didn't answer as ffmpeg does.");
    }

    /// <summary>The first ffmpeg on the user environment's <c>PATH</c>, then where installers put it; null when there's none.</summary>
    private string? Find() =>
        Probe.FindOnPath(Exe("ffmpeg"))
        ?? KnownLocations.Select(Probe.ExpandEnvironmentVariables).FirstOrDefault(path => !path.Contains('%', StringComparison.Ordinal) && Probe.FileExists(path));

    /// <summary>The version in <c>ffmpeg -version</c>'s output, <c>ffmpeg version 7.1 Copyright (c) …</c>; null for anything else.</summary>
    public static string? ParseVersion(string output)
    {
        const string prefix = "ffmpeg version ";
        var line = output.TrimStart().Split('\n', 2)[0].Trim();
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }
        var version = line[prefix.Length..].Split(' ', 2)[0];
        return version.Length > 0 ? version : null;
    }

    /// <summary>
    /// A local file as ffmpeg and ffprobe take it: its full path after <c>file:</c>, so a name that starts with a dash or
    /// has a colon in it is never read as an option or another protocol.
    /// </summary>
    public static string Input(string path) => "file:" + Path.GetFullPath(path);

    /// <summary>ffmpeg or ffprobe at <paramref name="program"/>, with the user environment.</summary>
    internal async Task<ProcessStartSpec> SpecAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var spec = new ProcessStartSpec(program, arguments);
        return environment is null ? spec : await environment.ApplyAsync(spec, cancellationToken).ConfigureAwait(false);
    }

    // ---- Installing it (Settings → Attachments → Install ffmpeg) ---------------------------------------------------

    /// <summary>
    /// How <b>Install ffmpeg</b> installs it here: WinGet on Windows, Homebrew on macOS, each where it's installed; on
    /// Linux the command for the package manager found, for the user to run, since it needs <c>sudo</c>. Null when
    /// there's no way Deventry knows, and the user goes to ffmpeg's download page.
    /// </summary>
    public FfmpegInstall? InstallPlan()
    {
        switch (_os)
        {
            case ToolOS.Windows:
                {
                    var winget = Probe.FindOnPath("winget.exe") ?? Known(@"%LOCALAPPDATA%\Microsoft\WindowsApps\winget.exe");
                    string[] arguments = ["install", "--id", WinGetPackage, "--exact", "--source", "winget", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"];
                    return winget is null ? null : new FfmpegInstall("winget " + string.Join(' ', arguments), new ProcessStartSpec(winget, arguments));
                }
            case ToolOS.MacOS:
                {
                    var brew = Probe.FindOnPath("brew") ?? Known("/opt/homebrew/bin/brew") ?? Known("/usr/local/bin/brew");
                    return brew is null ? null : new FfmpegInstall("brew install ffmpeg", new ProcessStartSpec(brew, ["install", "ffmpeg"]));
                }
            default:
                return Probe.FindOnPath("apt") is not null || Probe.FindOnPath("apt-get") is not null ? new FfmpegInstall("sudo apt install ffmpeg", null)
                    : Probe.FindOnPath("dnf") is not null ? new FfmpegInstall("sudo dnf install ffmpeg-free", null)
                    : Probe.FindOnPath("pacman") is not null ? new FfmpegInstall("sudo pacman -S ffmpeg", null)
                    : null;
        }
    }

    private string? Known(string path) =>
        Probe.ExpandEnvironmentVariables(path) is var expanded && !expanded.Contains('%', StringComparison.Ordinal) && Probe.FileExists(expanded) ? expanded : null;

    /// <summary>Runs <paramref name="plan"/>'s command, passing on each line it prints; says how it went, in words for Settings.</summary>
    public async Task<FfmpegInstallResult> InstallAsync(FfmpegInstall plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        if (plan.Spec is not { } spec)
        {
            return new FfmpegInstallResult(false, $"Run '{plan.CommandText}' in a terminal, then look again.");
        }
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(launcher, await SpecAsync(spec.FileName, spec.Arguments, cancellationToken).ConfigureAwait(false), InstallTimeout,
                timeProvider, cancellationToken, onOutput).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new FfmpegInstallResult(false, $"Couldn't run '{plan.CommandText}': {ex.Message}");
        }
        if (result.ExitCode != 0)
        {
            var lines = (result.StandardError + "\n" + result.StandardOutput).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new FfmpegInstallResult(false, $"'{plan.CommandText}' failed (exit code {result.ExitCode}). {string.Join(" ", lines.TakeLast(3))}".Trim());
        }
        return new FfmpegInstallResult(true, "ffmpeg is installed.");
    }
}
