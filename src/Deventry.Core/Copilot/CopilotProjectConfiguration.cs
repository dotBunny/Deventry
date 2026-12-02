using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Deventry.Core.Protocol;

namespace Deventry.Core.Copilot;

/// <summary>A project-local Copilot setting that can affect a session or code it runs.</summary>
public sealed record CopilotProjectConfigurationItem(string Kind, string Text, string File);

/// <summary>Summarizes project-local Copilot hooks, MCP servers and instruction sources before ACP starts.</summary>
public static partial class CopilotProjectConfiguration
{
    public static IReadOnlyList<CopilotProjectConfigurationItem> Review(string workingDirectory)
    {
        var directories = DirectoriesToRepositoryRoot(workingDirectory);
        if (directories.Count == 0)
        {
            return [];
        }
        var items = new List<CopilotProjectConfigurationItem>();
        foreach (var directory in directories)
        {
            foreach (var hookFile in EnumerateHookFiles(Path.Combine(directory, ".github", "hooks"), items))
            {
                ReadHooks(hookFile, items);
            }
            foreach (var path in new[]
            {
                Path.Combine(directory, ".mcp.json"),
                Path.Combine(directory, ".github", "mcp.json"),
            })
            {
                ReadMcpServers(path, items);
            }

            foreach (var path in new[]
            {
                Path.Combine(directory, ".github", "copilot", "settings.json"),
                Path.Combine(directory, ".github", "copilot", "settings.local.json"),
                Path.Combine(directory, ".claude", "settings.json"),
                Path.Combine(directory, ".claude", "settings.local.json"),
            })
            {
                ReadHooks(path, items);
            }
        }

        foreach (var directory in directories)
        {
            AddIfPresent(items, "Project instructions", Path.Combine(directory, "AGENTS.md"));
        }
        var repositoryRoot = directories[0];
        AddIfPresent(items, "Copilot instructions", Path.Combine(repositoryRoot, ".github", "copilot-instructions.md"));
        AddFiles(items, "Copilot instructions", Path.Combine(repositoryRoot, ".github", "instructions"), "*.instructions.md");
        AddFiles(items, "Copilot agent", Path.Combine(repositoryRoot, ".github", "agents"), "*.agent.md");
        AddFiles(items, "Copilot skill", Path.Combine(repositoryRoot, ".github", "skills"), "SKILL.md", SearchOption.AllDirectories);
        AddFiles(items, "Claude-compatible project skill", Path.Combine(repositoryRoot, ".claude", "skills"), "SKILL.md", SearchOption.AllDirectories);
        return items;
    }

    /// <summary>
    /// The names of the MCP servers Copilot can start in <paramref name="workingDirectory"/>, besides its own: the
    /// user's, in <c>mcp-config.json</c> in <paramref name="copilotHome"/>, and the project's, in <c>.mcp.json</c> and
    /// <c>.github/mcp.json</c> from the repository's root down. A plugin's aren't among them.
    /// </summary>
    public static IReadOnlyList<string> McpServerNames(string workingDirectory, string? copilotHome)
    {
        IEnumerable<string> files = DirectoriesToRepositoryRoot(workingDirectory)
            .SelectMany(directory => new[] { Path.Combine(directory, ".mcp.json"), Path.Combine(directory, ".github", "mcp.json") });
        if (copilotHome is { Length: > 0 })
        {
            files = files.Prepend(Path.Combine(copilotHome, "mcp-config.json"));
        }
        var unread = new List<CopilotProjectConfigurationItem>();
        return [.. files
            .Where(File.Exists)
            .Select(path => ReadJson(path, unread))
            .OfType<JsonObject>()
            .SelectMany(root => (root.GetObject("mcpServers") ?? root).Where(server => server.Value is JsonObject).Select(server => server.Key))
            .Distinct(StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string> DirectoriesToRepositoryRoot(string workingDirectory)
    {
        if (!Directory.Exists(workingDirectory))
        {
            return [];
        }
        var chain = new List<string>();
        DirectoryInfo? current = new(workingDirectory);
        var foundRepository = false;
        while (current is not null)
        {
            chain.Add(current.FullName);
            if (File.Exists(Path.Combine(current.FullName, ".git")) || Directory.Exists(Path.Combine(current.FullName, ".git")))
            {
                foundRepository = true;
                break;
            }
            current = current.Parent;
        }
        if (!foundRepository)
        {
            return [Path.GetFullPath(workingDirectory)];
        }
        chain.Reverse();
        return chain;
    }

    private static void ReadMcpServers(string path, List<CopilotProjectConfigurationItem> items)
    {
        if (!File.Exists(path))
        {
            return;
        }
        if (ReadJson(path, items) is not { } root)
        {
            return;
        }
        foreach (var (name, server) in root.GetObject("mcpServers") ?? root)
        {
            if (server is not JsonObject definition)
            {
                continue;
            }
            var command = definition.GetString("command");
            var url = definition.GetString("url");
            if (command is null && url is null)
            {
                continue;
            }
            // A number or object among the arguments is shown as written rather than ending the review.
            var args = definition.GetArray("args")?.Select(value => value is JsonValue text && text.TryGetValue<string>(out var s) ? s : value?.ToJsonString()).OfType<string>();
            var target = command is not null ? string.Join(" ", new[] { command }.Concat(args ?? [])) : url!;
            items.Add(new CopilotProjectConfigurationItem("MCP server", $"{name}: {Redact(target)}", path));
        }
    }

    private static void ReadHooks(string path, List<CopilotProjectConfigurationItem> items)
    {
        if (!File.Exists(path) || ReadJson(path, items) is not { } root || root.GetObject("hooks") is not { } hooks)
        {
            return;
        }
        foreach (var (eventName, hooksForEvent) in hooks)
        {
            foreach (var hook in hooksForEvent as JsonArray ?? [])
            {
                if (hook is not JsonObject definition)
                {
                    continue;
                }
                var target = definition.GetString("url")
                    ?? definition.GetString("command")
                    ?? definition.GetString("exec")
                    ?? definition.GetString("bash")
                    ?? definition.GetString("powershell")
                    ?? "command details not reported";
                items.Add(new CopilotProjectConfigurationItem("Hook", $"{eventName}: {Redact(target)}", path));
            }
        }
    }

    private static JsonObject? ReadJson(string path, List<CopilotProjectConfigurationItem> items)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            items.Add(new CopilotProjectConfigurationItem("Configuration", $"Couldn't read: {ex.Message}", path));
            return null;
        }
    }

    private static void AddIfPresent(List<CopilotProjectConfigurationItem> items, string kind, string path)
    {
        if (File.Exists(path))
        {
            items.Add(new CopilotProjectConfigurationItem(kind, "Copilot can load instructions from this file.", path));
        }
    }

    private static IReadOnlyList<string> EnumerateHookFiles(string directory, List<CopilotProjectConfigurationItem> items)
    {
        try
        {
            return Directory.Exists(directory) ? [.. Directory.EnumerateFiles(directory, "*.json")] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            items.Add(new CopilotProjectConfigurationItem("Configuration", $"Couldn't list hook files: {ex.Message}", directory));
            return [];
        }
    }

    private static void AddFiles(List<CopilotProjectConfigurationItem> items, string kind, string directory, string pattern,
        SearchOption searchOption = SearchOption.TopDirectoryOnly)
    {
        try
        {
            foreach (var path in Directory.Exists(directory) ? Directory.EnumerateFiles(directory, pattern, searchOption) : [])
            {
                items.Add(new CopilotProjectConfigurationItem(kind, "Copilot can load instructions from this file.", path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            items.Add(new CopilotProjectConfigurationItem("Configuration", $"Couldn't list files: {ex.Message}", directory));
        }
    }

    private static string Redact(string value)
    {
        value = Authorization().Replace(value, "$1[redacted]");
        value = SecretArgument().Replace(value, "$1[redacted]");
        value = SecretAssignment().Replace(value, "$1[redacted]");
        return UrlCredentials().Replace(value, "$1[redacted]@");
    }

    [GeneratedRegex(@"(?i)\b(authorization\s*[:=]\s*)(?:bearer|basic)\s+\S+")]
    private static partial Regex Authorization();

    [GeneratedRegex(@"(?i)(--[\w.-]*(?:api[_-]?key|access[_-]?token|token|password|client[_-]?secret|secret|authorization|credential)s?\s+)(?:""[^""]*""|'[^']*'|[^\s,;]+)")]
    private static partial Regex SecretArgument();

    [GeneratedRegex(@"(?i)(\b[\w.-]*(?:api[_-]?key|access[_-]?token|token|password|client[_-]?secret|secret|authorization|credential)s?\b\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\s,;]+)")]
    private static partial Regex SecretAssignment();

    [GeneratedRegex(@"(?i)(https?://)[^/@\s:]+:[^/@\s]+@")]
    private static partial Regex UrlCredentials();
}
