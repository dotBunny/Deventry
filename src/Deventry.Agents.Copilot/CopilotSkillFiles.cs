using System.Text.Json;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Copilot;

/// <summary>Copilot's local sources. Only a tab gets the extra roots, never a profile command.</summary>
internal static class CopilotSkillFiles
{
    private const string Variable = "COPILOT_SKILLS_DIRS";
    private const string PluginFlag = "--plugin-dir";
    private static readonly StringComparer Paths = ChangedFiles.PlatformPathComparer;

    public static string? Validate(string path, bool plugin)
    {
        if (!plugin && path.Contains(','))
        {
            return "Copilot separates skills folders with commas. Choose a folder without a comma in its path.";
        }
        if (!PlainDirectory(path))
        {
            return "Choose an existing folder, not a link.";
        }
        if (plugin)
        {
            return PluginName(path) is null ? "Choose a Copilot plugin folder with a named plugin.json manifest." : null;
        }
        return SkillFiles.Read(path, "", false, CancellationToken.None).Skills.Count == 0
            ? "Choose a folder containing a subfolder with SKILL.md." : null;
    }

    public static void Attach(SkillPreferences preferences, IReadOnlyList<string> extraArguments, List<string> arguments,
        Dictionary<string, string?> overrides, IReadOnlyDictionary<string, string>? environment)
    {
        if (preferences.Folders.Count > 0)
        {
            var inherited = overrides.TryGetValue(Variable, out var value) ? value
                : environment is null ? Environment.GetEnvironmentVariable(Variable) : environment.GetValueOrDefault(Variable);
            var seen = new HashSet<string>((inherited ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Paths);
            var added = preferences.Folders.Where(path => !path.Contains(',') && PlainDirectory(path) && seen.Add(path)).ToList();
            if (added.Count > 0)
            {
                overrides[Variable] = (string.IsNullOrEmpty(inherited) ? "" : inherited + ",") + string.Join(',', added);
            }
        }
        foreach (var plugin in preferences.Plugins.Distinct(Paths))
        {
            if (PluginName(plugin) is null)
            {
                continue;
            }
            // --plugin-dir is additive. Preserve a folder the user already passed, without loading it twice.
            if (!extraArguments.Index().Any(arg => Paths.Equals(arg.Item, PluginFlag + "=" + plugin)
                || arg.Item == PluginFlag && arg.Index + 1 < extraArguments.Count && Paths.Equals(extraArguments[arg.Index + 1], plugin)))
            {
                arguments.AddRange([PluginFlag, plugin]);
            }
        }
    }

    public static SkillCatalog Read(string? project, SkillPreferences preferences, string? fallbackHome, CancellationToken cancellationToken)
    {
        var entries = new List<SkillEntry>();
        var plugins = new List<PluginEntry>();
        var notices = new List<string>();
        // How the user reached the project is their own choice: only links inside it are skipped.
        project = project is null ? null : RealPath.Resolve(project);
        if (project is not null && PlainDirectory(project))
        {
            // The immediate folder has three roots. Only .github/skills is inherited from the repository's parents.
            foreach (var folder in CopilotMcpServers.FoldersFromRoot(project).Reverse())
            {
                if (!PlainDirectory(folder))
                {
                    break;
                }
                var direct = Paths.Equals(folder, Path.TrimEndingDirectorySeparator(project));
                foreach (var parent in direct ? new[] { ".github", ".agents", ".claude" } : [".github"])
                {
                    var configuration = Path.Combine(folder, parent);
                    if (PlainDirectory(configuration))
                    {
                        Add(Path.Combine(configuration, "skills"), Path.Combine(parent, "skills"), project: true);
                    }
                }
            }
        }
        if (fallbackHome is not null && Directory.Exists(fallbackHome))
        {
            Add(Path.Combine(fallbackHome, "skills"), "Personal", followLinks: true);
        }
        foreach (var root in preferences.Folders.Distinct(Paths))
        {
            if (PlainDirectory(root) && !root.Contains(','))
            {
                Add(root, "Attached folder");
            }
            else
            {
                notices.Add($"Check or detach the skills folder {root}.");
            }
        }
        foreach (var root in preferences.Plugins.Distinct(Paths))
        {
            if (PluginName(root) is not { } name)
            {
                notices.Add($"Check or detach the plugin folder {root}.");
                continue;
            }
            plugins.Add(new(name, "Attached plugin"));
            Add(Path.Combine(root, "skills"), "Attached plugin", plugin: name);
        }
        return new(entries, plugins, notices.Count == 0 ? null : string.Join(' ', notices));

        void Add(string path, string source, bool project = false, string? plugin = null, bool followLinks = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = SkillFiles.Read(path, source, project, cancellationToken, followLinks);
            entries.AddRange(read.Skills.Select(skill => skill with { Plugin = plugin }));
            if (read.Notice is { } notice)
            {
                notices.Add(notice);
            }
        }
    }

    private static bool PlainDirectory(string path) => Directory.Exists(path) && SkillFiles.Unlinked(path);

    private static string? PluginName(string root)
    {
        if (!PlainDirectory(root))
        {
            return null;
        }
        try
        {
            foreach (var directory in ManifestDirectories(root))
            {
                if (!PlainDirectory(directory))
                {
                    continue;
                }
                var file = new FileInfo(Path.Combine(directory, "plugin.json"));
                if (!file.Exists)
                {
                    continue;
                }
                if (file.LinkTarget is not null || file.Length > 65536)
                {
                    return null;
                }
                var name = JsonTree.ParseObject(File.ReadAllText(file.FullName))?.GetString("name");
                return name is not null && SkillCli.IsId(name) ? name : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
        return null;
    }

    private static IEnumerable<string> ManifestDirectories(string root)
    {
        yield return Path.Combine(root, ".plugin");
        yield return root;
        var github = Path.Combine(root, ".github");
        if (PlainDirectory(github))
        {
            yield return Path.Combine(github, "plugin");
        }
        yield return Path.Combine(root, ".claude-plugin");
    }
}
