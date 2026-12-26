using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;

namespace Deventry.Agents.ClaudeCode;

/// <summary>Settings reads local headers and Claude Code's installed list, never a conversation. Only an update check reads a catalog.</summary>
internal sealed class ClaudeSkills(AgentContext context, ClaudeCodeRuntime runtime) : IAgentSkills
{
    private const string ConfigVariable = "CLAUDE_CONFIG_DIR";
    private const int MaxPluginFolders = 64;

    public bool SupportsFolders => false;
    public bool SupportsPlugins => true;
    public string? Profile => runtime.Variables?.Invoke().GetValueOrDefault(ConfigVariable)
        ?? context.Environment?.Current?.GetValueOrDefault(ConfigVariable)
        ?? Environment.GetEnvironmentVariable(ConfigVariable) ?? runtime.Auth?.ConfigDirectory;
    public string SourceHint => $"{ClaudeSkillSources.Layout} Disable hides a personal skill in future tabs. Enable restores Claude Code's own choice.";

    public string? ValidateSource(string path, bool plugin)
    {
        if (!plugin || ClaudeSkillSources.Manifest(path) is not { } manifest)
        {
            return ClaudeSkillSources.Layout;
        }
        return context.Settings().ClaudeCode().Skills.Plugins.Any(p =>
            string.Equals(ClaudeSkillSources.Manifest(p)?.Name, manifest.Name, StringComparison.OrdinalIgnoreCase))
            ? $"A Claude Code plugin named {manifest.Name} is already attached." : null;
    }

    public async Task<SkillCatalog> ListAsync(SkillQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.IsDemo)
        {
            return new([], Notice: "The demo doesn't use your Claude Code profile.");
        }
        var skills = new List<SkillEntry>();
        var plugins = new List<PluginEntry>();
        var disabled = query.Preferences.Disabled.ToHashSet(StringComparer.Ordinal);
        var notes = new List<string> { "Partial: direct skill folders only. Project settings, precedence and policy can change what a session loads." };
        var environment = await (context.Environment ?? UserEnvironment.Inherited).GetAsync(cancellationToken).ConfigureAwait(false);
        var config = ClaudeEnvironment.From(environment, runtime.Variables?.Invoke()).GetValueOrDefault(ConfigVariable) ?? runtime.Auth?.ConfigDirectory;
        if (config is { Length: > 0 })
        {
            Read(config, "Personal", local: true);
        }
        else
        {
            notes.Add("Claude Code hasn't reported its personal folder.");
        }
        if (query.Folder is { } project)
        {
            // How the user reached the project is their own choice: only links inside it are skipped.
            Read(Path.Combine(RealPath.Resolve(project), ".claude"), "Claude Code", project: true);
        }
        foreach (var folder in query.Preferences.Plugins.Distinct(ChangedFiles.PlatformPathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ClaudeSkillSources.Manifest(folder) is not { } manifest)
            {
                notes.Add($"Can't load {folder}. Check the plugin folder or detach it.");
                continue;
            }
            var id = $"{manifest.Name}@inline";
            plugins.Add(new(id, "Attached in Deventry", Version: manifest.Version));
            // skillOverrides doesn't reach a plugin's skills, an attached one's included: detaching it is what leaves them out.
            Read(folder, "Attached plugin", owner: id, prefix: manifest.Name);
        }

        var canInstall = false;
        try
        {
            var installed = await InstalledAsync(query, cancellationToken).ConfigureAwait(false);
            var folders = 0;
            foreach (var item in installed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                plugins.Add(item.Entry);
                if (item.Folder is { Length: > 0 } path && ++folders <= MaxPluginFolders)
                {
                    var prefix = ClaudeSkillSources.Manifest(path)?.Name ?? item.Entry.Id.Split('@')[0];
                    Read(path, item.Entry.Source, project: item.Project, owner: item.Entry.Id, prefix: prefix, pluginOff: item.Entry.Enabled == false);
                }
            }
            if (folders > MaxPluginFolders)
            {
                notes.Add($"Only the first {MaxPluginFolders} installed plugin folders were checked for skills.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            canInstall = !query.AlternateAccount;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception or TimeoutException or JsonException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            notes.Add(SkillCli.IsSeparateProfile(context, query, Profile)
                ? "Installed plugins unavailable. Check that Claude Code supports plugin list --json."
                : "Installed plugins need a current Claude Code profile outside the project.");
        }
        // A name applies across projects. Never offer a switch on one of two indistinguishable targets.
        var duplicates = skills.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (duplicates.Count > 0)
        {
            notes.Add("Skills with the same name can't be changed separately.");
        }
        return new([.. skills.Select(s => duplicates.Contains(s.Name) ? s with { Actions = null } : s)], plugins, string.Join(' ', notes), canInstall);

        void Read(string parent, string source, bool local = false, bool project = false, string? owner = null, string? prefix = null, bool pluginOff = false)
        {
            var root = Path.Combine(parent, "skills");
            if (!Path.IsPathFullyQualified(root))
            {
                return;
            }
            var found = SkillFiles.Read(root, source, project, cancellationToken, followLinks: local);
            if (found.Notice is { } notice)
            {
                notes.Add(notice);
            }
            foreach (var entry in found.Skills)
            {
                // Claude Code names a skill by its folder, whatever its header says, and a plugin's by its header.
                var name = prefix is null ? Path.GetFileName(Path.GetDirectoryName(entry.Path))!
                    : entry.Name.StartsWith($"{prefix}:", StringComparison.Ordinal) ? entry.Name : $"{prefix}:{entry.Name}";
                var skill = entry with { Name = name, Plugin = owner, Enabled = pluginOff ? false : null };
                if (local && SkillCli.IsId(name))
                {
                    var off = disabled.Contains(name);
                    skill = skill with
                    {
                        Enabled = off ? false : null,
                        Actions = [new(off ? SkillOperation.EnableSkill : SkillOperation.DisableSkill, name, Local: true)],
                    };
                }
                skills.Add(skill);
            }
        }
    }

    private sealed record Installed(PluginEntry Entry, string? Folder, bool Project);

    private async Task<IReadOnlyList<Installed>> InstalledAsync(SkillQuery query, CancellationToken cancellationToken)
    {
        var json = await RunAsync(query, ["plugin", "list", "--json"], cancellationToken).ConfigureAwait(false);
        if (JsonTree.Parse(json) is not JsonArray items || items.Any(item => item is not JsonObject p
            || p.GetString("id") is not { Length: > 0 } || p.GetString("scope") is not { Length: > 0 }))
        {
            throw new InvalidOperationException("Claude Code didn't return an installed plugin list.");
        }
        var result = new List<Installed>();
        foreach (var group in items.OfType<JsonObject>().GroupBy(p => p.GetString("id"), StringComparer.OrdinalIgnoreCase))
        {
            foreach (var item in group)
            {
                var id = item.GetString("id")!;
                if (id.EndsWith("@builtin", StringComparison.OrdinalIgnoreCase))
                {
                    // A part of Claude Code itself, which it lists among the user's plugins. Nobody installed it.
                    continue;
                }
                var scope = item.GetString("scope")!;
                var project = scope is "project" or "local";
                if (project && (query.Folder is null || !ChangedFiles.PlatformPathComparer.Equals(query.Folder, item.GetString("projectPath"))))
                {
                    continue;
                }
                var enabled = item.GetBool("enabled");
                var error = item["errors"] is not (null or JsonArray { Count: 0 })
                    || item["errorDetails"] is not (null or JsonArray { Count: 0 });
                var source = $"{scope} plugin" + (error ? " (load error)" : "");
                var inPlace = item.GetString("readFromFolder") is { Length: > 0 };
                var entry = new PluginEntry(id, source, enabled, item.GetString("folderVersion") ?? item.GetString("version"), InPlace: inPlace);
                if (!query.AlternateAccount && scope == "user" && IsMarketplace(id) && group.Count() == 1
                    && !error && item["projectPath"] is null && item["requiredByOrganization"] is null && enabled is { } on)
                {
                    // Sessions read an in-place plugin's folder as it is, so an update would change only Claude Code's record of it.
                    SkillAction[] update = inPlace ? [] : [new(SkillOperation.UpdatePlugin, id)];
                    entry = entry with
                    {
                        Actions = [new(on ? SkillOperation.DisablePlugin : SkillOperation.EnablePlugin, id), .. update, new(SkillOperation.RemovePlugin, id)],
                    };
                }
                result.Add(new(entry, item.GetString("readFromFolder") ?? item.GetString("installPath"), project));
            }
        }
        return result;
    }

    public async Task<SkillOutcome> ApplyAsync(SkillQuery query, SkillAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (action.Local || query.AlternateAccount || !IsMarketplace(action.Target))
        {
            throw new InvalidOperationException("Choose a marketplace plugin in Claude Code's default user profile.");
        }
        var command = action.Operation switch
        {
            SkillOperation.InstallPlugin => "install",
            SkillOperation.EnablePlugin => "enable",
            SkillOperation.DisablePlugin => "disable",
            SkillOperation.UpdatePlugin => "update",
            SkillOperation.RemovePlugin => "uninstall",
            _ => throw new InvalidOperationException("Individual skill restrictions belong to Deventry, not the shared profile."),
        };
        var installed = await InstalledAsync(query, cancellationToken).ConfigureAwait(false);
        if (action.Operation == SkillOperation.InstallPlugin)
        {
            var marketplace = action.Target.Split('@')[1];
            var json = await RunAsync(query, ["plugin", "marketplace", "list", "--json"], cancellationToken).ConfigureAwait(false);
            if (JsonTree.Parse(json) is not JsonArray markets || markets.OfType<JsonObject>().Count(m => m.GetString("name") == marketplace) != 1
                || installed.Any(p => p.Entry.Id.Equals(action.Target, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Choose an uninstalled plugin from a marketplace already configured in Claude Code.");
            }
        }
        else if (!installed.Any(p => p.Entry.Actions?.Contains(action) == true))
        {
            throw new InvalidOperationException("Claude Code no longer lists this action for a unique user plugin. Refresh the list.");
        }
        if (action.Operation == SkillOperation.UpdatePlugin)
        {
            // It compares with its own copy of the catalog, and calls a plugin current when that copy is old.
            await RefreshMarketplaceAsync(query, action.Target.Split('@')[1], cancellationToken).ConfigureAwait(false);
        }

        var arguments = new List<string> { "plugin", command, action.Target, "--scope", "user", "--json" };
        if (action.Operation == SkillOperation.RemovePlugin)
        {
            arguments.Add("--keep-data");
        }
        // Only the last line is a result. Never echo earlier output, accept a command prompt or retry a write.
        var output = (await RunAsync(query, arguments, cancellationToken).ConfigureAwait(false)).TrimEnd();
        var result = JsonTree.ParseObject(output[(output.LastIndexOf('\n') + 1)..]);
        if (result is null || result.GetString("command") != command || result.GetString("outcome") != "ok"
            || result.GetString("scope") is not (null or "user") || result.GetString("pluginId") is { } id && id != action.Target)
        {
            throw new InvalidOperationException($"Claude Code didn't confirm plugin {command} for this user.");
        }
        return action.Operation != SkillOperation.UpdatePlugin ? SkillOutcome.Done : result.GetString("updateOutcome") switch
        {
            "up_to_date" => SkillOutcome.UpToDate,
            "updated" => SkillOutcome.Updated,
            _ => SkillOutcome.Done,
        };
    }

    private async Task RefreshMarketplaceAsync(SkillQuery query, string market, CancellationToken cancellationToken)
    {
        var output = (await RunAsync(query, ["plugin", "marketplace", "update", market, "--json"], cancellationToken).ConfigureAwait(false)).TrimEnd();
        if (JsonTree.ParseObject(output[(output.LastIndexOf('\n') + 1)..]) is not { } result
            || result.GetString("command") != "marketplace-update" || result.GetString("outcome") != "ok"
            || result["marketplace"] is not null && result.GetString("marketplace") != market)
        {
            throw new InvalidOperationException($"Claude Code didn't confirm refreshing the marketplace {market}.");
        }
    }

    private static bool IsMarketplace(string id) => SkillCli.IsMarketplaceId(id)
        && id.Split('@')[1].ToLowerInvariant() is not ("inline" or "synced" or "skills-dir" or "builtin");

    public bool ChecksUpdates => true;

    /// <summary>
    /// Refreshes each plugin's marketplace, since update compares against Claude Code's copy of the catalog, then reads the version
    /// it would compute from that copy: the plugin's manifest first, then its catalog entry. A plugin whose files aren't in the
    /// catalog, or that declares no version, can't be told.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string?>> LatestVersionsAsync(SkillQuery query, IReadOnlyList<PluginEntry> plugins,
        CancellationToken cancellationToken)
    {
        var targets = plugins.Where(p => p.Offers(SkillOperation.UpdatePlugin) && IsMarketplace(p.Id))
            .DistinctBy(p => p.Id, StringComparer.Ordinal).ToArray();
        var latest = targets.ToDictionary(p => p.Id, _ => (string?)null, StringComparer.Ordinal);
        if (query.AlternateAccount)
        {
            return latest;
        }
        var refreshed = new List<string>();
        foreach (var market in targets.Select(p => p.Id.Split('@')[1]).Distinct(StringComparer.Ordinal))
        {
            try
            {
                await RefreshMarketplaceAsync(query, market, cancellationToken).ConfigureAwait(false);
                refreshed.Add(market);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception
                or TimeoutException or JsonException)
            {
                // An old copy could call a plugin current when it isn't, so its plugins stay unknown.
            }
        }
        if (refreshed.Count == 0 || JsonTree.Parse(await RunAsync(query, ["plugin", "marketplace", "list", "--json"], cancellationToken)
            .ConfigureAwait(false)) is not JsonArray markets)
        {
            return latest;
        }
        foreach (var market in refreshed)
        {
            if (markets.OfType<JsonObject>().Where(m => m.GetString("name") == market).ToArray() is not [var found]
                || found.GetString("installLocation") is not { } root || !Path.IsPathFullyQualified(root)
                || ClaudeSkillSources.ReadObject(Path.Combine(root, ".claude-plugin", "marketplace.json"), 4 << 20) is not { } catalog
                || catalog.GetString("name") != market || catalog["plugins"] is not JsonArray offered)
            {
                continue;
            }
            foreach (var plugin in targets.Where(p => p.Id.Split('@')[1] == market))
            {
                var name = plugin.Id.Split('@')[0];
                if (offered.OfType<JsonObject>().Where(o => o.GetString("name") == name).ToArray() is [var item])
                {
                    latest[plugin.Id] = OfferedVersion(root, catalog, item);
                }
            }
        }
        return latest;
    }

    private static string? OfferedVersion(string root, JsonObject catalog, JsonObject item)
    {
        if (item["source"] is not JsonValue value || !value.TryGetValue<string>(out var source) || string.IsNullOrWhiteSpace(source))
        {
            // Fetched from its own repository: the manifest that comes first isn't in the catalog.
            return null;
        }
        var parent = source.StartsWith("./", StringComparison.Ordinal) ? root
            : Path.Combine(root, (catalog["metadata"] as JsonObject)?.GetString("pluginRoot") ?? ".");
        var folder = Path.GetFullPath(Path.Combine(parent, source));
        if (source.Contains("..", StringComparison.Ordinal) || !SkillCli.Contains(Path.GetFullPath(root), folder))
        {
            return null;
        }
        var manifest = Path.Combine(folder, ".claude-plugin", "plugin.json");
        if (!File.Exists(manifest))
        {
            return item.GetString("version");
        }
        return ClaudeSkillSources.ReadObject(manifest, 65536) is { } read && read.GetString("name") == item.GetString("name")
            ? read.GetString("version") ?? item.GetString("version") : null;
    }

    private bool IsCurrent(string program) => !context.IsDemo && ChangedFiles.PlatformPathComparer.Equals(runtime.Current?.Path, program);

    private Task<string> RunAsync(SkillQuery query, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!IsCurrent(query.Program) || !SkillCli.IsSeparateProfile(context, query, Profile))
        {
            throw new InvalidOperationException("Claude Code changed. Refresh the list.");
        }
        var variables = new Dictionary<string, string?>(runtime.Variables?.Invoke() ?? new Dictionary<string, string?>())
        {
            [ConfigVariable] = query.Profile,
            [AccountLaunch.NonessentialTrafficVariable] = "1",
        };
        return SkillCli.RunAsync(context, query.Program, arguments, cancellationToken, variables);
    }
}
