using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Agents.ClaudeCode;

/// <summary>Deventry's additions to a tab's launch. Claude Code still decides what its policy and settings allow.</summary>
internal static class ClaudeSkillSources
{
    public const string Layout = "Choose a Claude Code plugin folder with .claude-plugin/plugin.json, not a loose skills folder.";

    public static ClaudeLaunchOptions Apply(ClaudeLaunchOptions options, SkillPreferences preferences)
    {
        if (preferences.IsEmpty || options.EnvironmentOverrides.GetValueOrDefault(StandInClaude.Variable) == "1")
        {
            return options;
        }
        foreach (var argument in options.AdditionalArguments)
        {
            var flag = argument.Split('=', 2)[0];
            if (flag is "--setting-sources" or "--safe-mode" or "--bare" or "--disable-slash-commands"
                || flag == "--settings" && (preferences.Disabled.Count > 0 || options.Settings is not null))
            {
                throw new InvalidOperationException($"Remove {flag} from Claude Code's extra arguments before using Skills & plugins.");
            }
        }

        var paths = new HashSet<string>(ChangedFiles.PlatformPathComparer);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in preferences.Plugins)
        {
            if (Manifest(path) is not { } plugin)
            {
                // Settings keeps a missing or now-linked attachment visible so it can be fixed or detached.
                continue;
            }
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (options.SettingSources == "user" && SkillCli.Contains(RealPath.Resolve(options.WorkingDirectory), RealPath.Resolve(directory)))
            {
                continue;
            }
            if (paths.Add(directory) && !names.Add(plugin.Name))
            {
                throw new InvalidOperationException($"Two attached Claude Code plugins are named {plugin.Name}. Detach one in Skills & plugins.");
            }
        }

        // Claude Code hides personal, project and bundled skills by name. A plugin's stay whatever this says.
        var disabled = preferences.Disabled.Where(SkillCli.IsId).ToArray();
        return options with
        {
            PluginDirectories = [.. options.PluginDirectories, .. paths],
            Settings = disabled.Length == 0 ? options.Settings : WithRestrictions(options.Settings, disabled),
        };
    }

    private static string WithRestrictions(string? settings, string[] disabled)
    {
        const string error = "Couldn't combine Claude Code's session settings with the disabled skills.";
        JsonObject root;
        try
        {
            root = settings is null ? [] : JsonTree.ParseObject(settings) ?? throw new InvalidOperationException(error);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(error);
        }
        if ((root["skillOverrides"] ??= new JsonObject()) is not JsonObject overrides)
        {
            throw new InvalidOperationException(error);
        }
        foreach (var name in disabled)
        {
            overrides[name] = "off";
        }
        return root.ToJsonString();
    }

    public static (string Name, string? Version)? Manifest(string folder) =>
        ReadObject(Path.Combine(folder, ".claude-plugin", "plugin.json"), 65536) is { } manifest
            && manifest.GetString("name") is { } name && SkillCli.IsId(name) ? (name, manifest.GetString("version")) : null;

    /// <summary>A JSON object from a file no link leads to, read no further than its limit.</summary>
    public static JsonObject? ReadObject(string file, int limit)
    {
        if (!SkillFiles.Unlinked(file))
        {
            return null;
        }
        try
        {
            var info = new FileInfo(Path.GetFullPath(file));
            var length = info.Length;
            if (length == 0 || length > limit)
            {
                return null;
            }
            using var reader = info.OpenText();
            var buffer = new char[length + 1];
            var count = reader.ReadBlock(buffer);
            return count < buffer.Length ? JsonTree.ParseObject(new string(buffer, 0, count)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
