using System.Text.Json.Nodes;
using Deventry.Core.Claude;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// What a folder's own files make Google Antigravity CLI run, for the trust card (DESIGN.md §7, "Folder trust"): its hooks
/// in <c>.agents/hooks.json</c>, which are shell commands, and the servers in <c>.agents/mcp_config.json</c>. <c>agy</c>
/// runs both without asking, in a folder it hasn't been told to trust too, and has no way to start without them: so
/// Deventry lists them, and the card doesn't offer to start without them.
/// </summary>
internal static class AntigravityFolderConfiguration
{
    private static readonly string HooksFile = Path.Combine(".agents", "hooks.json");
    private static readonly string ServersFile = Path.Combine(".agents", "mcp_config.json");

    public static IReadOnlyList<ProjectSetting> WhatRuns(string folder)
    {
        var found = new List<ProjectSetting>();
        // {"<a name>": {"PreToolUse": [{"matcher": …, "hooks": [{"type": "command", "command": …}]}]}}
        foreach (var (_, named) in Read(Path.Combine(folder, HooksFile)) ?? [])
        {
            if (named is not JsonObject events || events.GetBool("enabled") == false)
            {
                continue;
            }
            foreach (var (hookEvent, list) in events)
            {
                foreach (var entry in (list as JsonArray ?? []).OfType<JsonObject>())
                {
                    // An event without a matcher can list its hooks themselves.
                    foreach (var hook in entry.GetArray("hooks")?.OfType<JsonObject>() ?? [entry])
                    {
                        found.Add(new ProjectSetting(ProjectSettingKind.Hook, HooksFile, $"{hookEvent}: {hook.GetString("command") ?? "a command"}"));
                    }
                }
            }
        }
        foreach (var (name, server) in Read(Path.Combine(folder, ServersFile))?.GetObject("mcpServers") ?? [])
        {
            if (server is JsonObject definition)
            {
                found.Add(new ProjectSetting(ProjectSettingKind.McpServer, ServersFile, $"{name}: {Describe(definition)}"));
            }
        }
        return found;
    }

    /// <summary>The names of the folder's own MCP servers.</summary>
    public static IEnumerable<string> ServerNames(string folder) => NamesIn(Path.Combine(folder, ServersFile));

    /// <summary>The names of the user's MCP servers, in <c>.gemini/config</c>, beside the CLI's own folder (<see cref="AntigravityLocator.DataFolderFor"/>).</summary>
    public static IEnumerable<string> UserServerNames(string dataFolder) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataFolder)) is { } gemini ? NamesIn(Path.Combine(gemini, "config", "mcp_config.json")) : [];

    private static IEnumerable<string> NamesIn(string file) => (Read(file)?.GetObject("mcpServers") ?? []).Select(server => server.Key);

    private static string Describe(JsonObject server) =>
        server.GetString("command") is { } command
            ? string.Join(' ', [command, .. server.GetStringList("args")])
            : (server.GetString("serverUrl") ?? server.GetString("url")) is { } url ? $"connects to {url}" : "a server";

    /// <summary>A file's object; null for one that isn't there or can't be read.</summary>
    private static JsonObject? Read(string file)
    {
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }
            using var reader = new StreamReader(SharedFile.OpenRead(file));
            return JsonTree.ParseObject(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
