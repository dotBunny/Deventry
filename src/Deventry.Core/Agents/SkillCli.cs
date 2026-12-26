using System.Text.RegularExpressions;
using Deventry.Core.Claude;
using Deventry.Core.Files;
using Deventry.Core.Processes;

namespace Deventry.Core.Agents;

/// <summary>Profile commands never run in a project's working directory or inherit a tab's extra arguments.</summary>
public static partial class SkillCli
{
    public static string ProjectRoot(string folder)
    {
        var start = new DirectoryInfo(folder);
        for (var dir = start; dir is not null; dir = dir.Parent)
        {
            if (Path.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
        }
        return start.FullName;
    }

    public static bool Contains(string root, string candidate)
    {
        var relative = Path.GetRelativePath(root, candidate);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    public static bool IsSeparateProfile(AgentContext context, SkillQuery query, string? profile)
    {
        if (context.IsDemo || profile is null || !Path.IsPathFullyQualified(profile) || query.Profile != profile)
        {
            return false;
        }
        if (query.Folder is not { } folder)
        {
            return true;
        }
        var project = RealPath.Resolve(ProjectRoot(folder));
        return !Contains(project, RealPath.Resolve(context.Paths.UtilityDirectory))
            && !Contains(project, RealPath.Resolve(profile));
    }

    public static async Task<string> RunAsync(AgentContext context, string program, IReadOnlyList<string> arguments,
        CancellationToken cancellationToken, IReadOnlyDictionary<string, string?>? overrides = null)
    {
        if (context.IsDemo)
        {
            throw new InvalidOperationException("The demo doesn't use your agent's profile.");
        }
        var environment = await (context.Environment ?? UserEnvironment.Inherited).GetAsync(cancellationToken).ConfigureAwait(false);
        var spec = new ProcessStartSpec(program, arguments)
        {
            Environment = ClaudeEnvironment.From(environment, overrides),
            WorkingDirectory = Directory.CreateDirectory(context.Paths.UtilityDirectory).FullName,
        };
        cancellationToken.ThrowIfCancellationRequested();
        var result = await ProcessRunner.RunAsync(context.Launcher, spec, TimeSpan.FromMinutes(2), context.Time, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileNameWithoutExtension(program)} {arguments[0]} {arguments[1]} failed: "
                + (Reason(result) ?? $"exit code {result.ExitCode}. Check the installed CLI and its profile."));
        }
        return result.StandardOutput;
    }

    /// <summary>What the program said last, which is why it failed: "Plugin "lint" not found in marketplace "tools".".</summary>
    private static string? Reason(ProcessResult result)
    {
        var line = LastLine(result.StandardError) ?? LastLine(result.StandardOutput);
        return line is null || line[0] is '{' or '[' ? null : line.Length <= MostReason ? line : $"{line[..MostReason]}…";

        static string? LastLine(string text) => Escapes().Replace(text, "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.TrimStart('✘', '✗', '×', ' ')).LastOrDefault(line => line.Length > 0);
    }

    private const int MostReason = 400;

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex Escapes();

    public static bool IsId(string value) => value.Length is > 0 and <= 200 && char.IsAsciiLetterOrDigit(value[0])
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') && !value.Contains("..", StringComparison.Ordinal);

    public static bool IsMarketplaceId(string value) => value.Split('@') is [var plugin, var market] && IsId(plugin) && IsId(market);
}
