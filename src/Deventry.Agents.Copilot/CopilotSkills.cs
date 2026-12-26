using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Json;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Copilot;

/// <summary>The two profile lists are local commands, not requests to an ACP session. The project contributes metadata only.</summary>
internal sealed class CopilotSkills(AgentContext context, Func<string?> home) : IAgentSkills
{
    public bool SupportsFolders => true;
    public bool SupportsPlugins => true;
    public string? Profile => home();
    public string SourceHint => "Choose a folder of skills or a Copilot plugin root. Skills change by name across projects and clients. Project skills, managed entries and plugins without a unique marketplace identity are read-only.";

    public string? ValidateSource(string path, bool plugin) => CopilotSkillFiles.Validate(path, plugin);

    public async Task<SkillCatalog> ListAsync(SkillQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.IsDemo)
        {
            return new([], Notice: "The demo doesn't use your Copilot profile.");
        }
        if (!SkillCli.IsSeparateProfile(context, query, Profile))
        {
            var preview = CopilotSkillFiles.Read(query.Folder, query.Preferences, null, cancellationToken);
            return preview with { Notice = $"Local preview only. Copilot needs a current profile outside the project. {preview.Notice}".TrimEnd() };
        }
        var notices = new List<string>();
        var skills = await ReadListAsync(query, "skill", notices, cancellationToken).ConfigureAwait(false);
        var plugins = await ReadListAsync(query, "plugin", notices, cancellationToken).ConfigureAwait(false);
        var local = CopilotSkillFiles.Read(query.Folder, query.Preferences, skills is null ? query.Profile : null, cancellationToken);
        if (local.Notice is { } notice)
        {
            notices.Add(notice);
        }

        var installed = new List<PluginEntry>();
        var roots = new List<(string Path, PluginEntry Plugin)>();
        var pluginNames = (plugins ?? []).Select(Name).Concat((local.Plugins ?? []).Select(plugin => plugin.Id))
            .CountBy(name => name, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        foreach (var row in plugins ?? [])
        {
            var name = Name(row);
            var id = row.GetString("marketplace") is { Length: > 0 } marketplace ? $"{name}@{marketplace}" : name;
            var enabled = row.GetBool("enabled");
            var live = Source(row).Equals("live", StringComparison.OrdinalIgnoreCase);
            var plugin = new PluginEntry(id, Source(row), enabled, row.GetString("version"), InPlace: live);
            if (!query.AlternateAccount && SkillCli.IsId(name) && SkillCli.IsMarketplaceId(id) && pluginNames[name] == 1 && enabled is { } on && !Restricted(row))
            {
                // A live plugin loads from its marketplace folder, so there's never anything for update to fetch.
                SkillAction[] update = live ? [] : [new(SkillOperation.UpdatePlugin, id)];
                plugin = plugin with
                {
                    Actions = [new(on ? SkillOperation.DisablePlugin : SkillOperation.EnablePlugin, id), .. update, new(SkillOperation.RemovePlugin, id)],
                };
            }
            installed.Add(plugin);
            if (row.GetString("rootPath") is { Length: > 0 } root)
            {
                roots.Add((root, plugin));
            }
        }
        installed.AddRange(local.Plugins ?? []);

        var entries = new List<SkillEntry>();
        var names = (skills ?? []).Select(Name).Concat(local.Skills.Select(skill => skill.Name))
            .CountBy(name => name, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        foreach (var row in skills ?? [])
        {
            var name = Name(row);
            var path = row.GetString("path");
            var owners = path is null ? [] : roots.Where(pair => InPlugin(path, pair.Path)).Take(2).ToArray();
            var owner = owners.Length == 1 ? owners[0].Plugin : null;
            var enabled = row.GetBool("enabled");
            var entry = new SkillEntry(name, row.GetString("description") ?? "", Source(row), path, owner?.Id, enabled);
            if (!query.AlternateAccount && enabled is { } on && names[name] == 1 && owners.Length < 2 && !Restricted(row) && IsSkillName(name, owner)
                && (!entry.Source.Equals("plugin", StringComparison.OrdinalIgnoreCase) || owner is not null)
                && (owner is null || owner is { Enabled: true, Actions.Count: > 0 }))
            {
                entry = entry with { Actions = [new(on ? SkillOperation.DisableSkill : SkillOperation.EnableSkill, name)] };
            }
            entries.Add(entry);
        }
        entries.AddRange(local.Skills);
        if (names.Values.Any(count => count > 1) || pluginNames.Values.Any(count => count > 1))
        {
            notices.Add("Copilot changes entries by name. Names shared by more than one source are read-only.");
        }
        return new(entries, installed, notices.Count == 0 ? null : string.Join(' ', notices), CanInstall: plugins is not null && !query.AlternateAccount);
    }

    private async Task<JsonObject[]?> ReadListAsync(SkillQuery query, string kind, List<string> notices, CancellationToken cancellationToken)
    {
        try
        {
            var output = await RunAsync(query, [kind, "list", "--json"], cancellationToken).ConfigureAwait(false);
            if (JsonTree.Parse(output) is JsonArray rows)
            {
                var named = rows.OfType<JsonObject>().Where(row => !string.IsNullOrWhiteSpace(Name(row))).ToArray();
                if (named.Length != rows.Count)
                {
                    notices.Add($"Skipped unreadable entries in Copilot's {kind} list.");
                }
                return named;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or TimeoutException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException or InvalidOperationException)
        {
            // One unsupported list still leaves the other and any local metadata.
        }
        notices.Add($"Copilot's {kind} list is unavailable. Check the installed CLI and its profile.");
        return null;
    }

    public async Task<SkillOutcome> ApplyAsync(SkillQuery query, SkillAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (action.Local || query.AlternateAccount || !SkillCli.IsSeparateProfile(context, query, Profile))
        {
            throw new InvalidOperationException("This isn't a Copilot profile change.");
        }
        if (action.Operation == SkillOperation.InstallPlugin)
        {
            if (!SkillCli.IsMarketplaceId(action.Target))
            {
                throw new InvalidOperationException("Use plugin@marketplace from a registered Copilot marketplace.");
            }
            var notices = new List<string>();
            var installed = await ReadListAsync(query, "plugin", notices, cancellationToken).ConfigureAwait(false);
            if (installed is null || notices.Count > 0)
            {
                throw new InvalidOperationException("Couldn't check the installed plugins. Refresh and try again.");
            }
            var name = action.Target.Split('@')[0];
            if (installed.Any(row => Name(row).Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Copilot already lists a plugin named {name}.");
            }
            await RunAsync(query, ["plugin", "install", action.Target], cancellationToken).ConfigureAwait(false);
            return SkillOutcome.Done;
        }

        // The CLI takes a name for these operations. Recheck the confirmed identity, scope, state and uniqueness.
        var catalog = await ListAsync(query, cancellationToken).ConfigureAwait(false);
        var skill = action.Operation is SkillOperation.EnableSkill or SkillOperation.DisableSkill;
        var available = skill ? catalog.Skills.Any(row => row.Actions?.Contains(action) == true)
            : catalog.Plugins?.Any(row => row.Actions?.Contains(action) == true) == true;
        if (!available)
        {
            throw new InvalidOperationException("Copilot no longer lists this change for a unique name. Refresh and check the source.");
        }
        var verb = action.Operation switch
        {
            SkillOperation.EnableSkill or SkillOperation.EnablePlugin => "enable",
            SkillOperation.DisableSkill or SkillOperation.DisablePlugin => "disable",
            SkillOperation.UpdatePlugin => "update",
            SkillOperation.RemovePlugin => "uninstall",
            _ => throw new NotSupportedException(),
        };
        var target = skill ? action.Target : action.Target.Split('@')[0];
        var output = await RunAsync(query, [skill ? "skill" : "plugin", verb, target], cancellationToken).ConfigureAwait(false);
        // An update fetches the marketplace itself. What it did is only in its sentence: it can install new contents under the same
        // version, so the version can't tell, and a plugin needn't have one.
        return action.Operation != SkillOperation.UpdatePlugin ? SkillOutcome.Done
            : output.Contains("already up to date", StringComparison.OrdinalIgnoreCase) ? SkillOutcome.UpToDate
            : output.Contains("updated successfully", StringComparison.OrdinalIgnoreCase) ? SkillOutcome.Updated : SkillOutcome.Done;
    }

    private Task<string> RunAsync(SkillQuery query, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!SkillCli.IsSeparateProfile(context, query, Profile))
        {
            throw new InvalidOperationException("Copilot's profile changed. Refresh before trying again.");
        }
        var overrides = new Dictionary<string, string?> { [CopilotArguments.NoAutoUpdate] = "false", ["COPILOT_HOME"] = query.Profile };
        CopilotHost.Apply(overrides, context.Settings().Copilot().Host);
        return SkillCli.RunAsync(context, query.Program, arguments, cancellationToken, overrides);
    }

    private static string Name(JsonObject row) => row.GetString("name") ?? "";

    private static string Source(JsonObject row) => row.GetString("source") is { } source && SkillCli.IsId(source) ? source : "Copilot";

    private static bool Restricted(JsonObject row) => row.GetBool("managed") == true
        || Source(row).ToLowerInvariant() is "project" or "inherited" or "managed" or "policy" or "remote" or "organization" or "enterprise";

    private static bool InPlugin(string path, string root)
    {
        var skills = Path.Combine(root, "skills");
        return AgentFolders.IsDirectlyIn(path, skills, 2) || AgentFolders.IsDirectlyIn(path, skills, 1);
    }

    private static bool IsSkillName(string name, PluginEntry? owner) => SkillCli.IsId(name)
        || name.Split('/') is [var plugin, var skill] && SkillCli.IsId(plugin) && SkillCli.IsId(skill) && owner?.Id.Split('@')[0] == plugin;

    /// <summary>ACP advertises commands, not skill identities. Omit built-ins, unknown commands and ambiguous matches.</summary>
    public static SkillCatalog Reported(IReadOnlyList<SlashCommandInfo> commands, SkillCatalog catalog)
    {
        var available = commands.Select(command => command.Name).ToHashSet(StringComparer.Ordinal);
        available.ExceptWith(["compact", "context", "usage", "env", "model", "mcp", "plan", "review", "research", "session", "rename"]);
        var matches = new Dictionary<string, SkillEntry?>(StringComparer.Ordinal);
        foreach (var entry in catalog.Skills)
        {
            Match(entry.Name, entry);
            if (entry.Plugin is { } plugin && SkillCli.IsId(entry.Name))
            {
                Match($"{plugin.Split('@')[0]}/{entry.Name}", entry);
            }
        }
        var entries = matches.Values.OfType<SkillEntry>().Where(entry => entry.Enabled != false).Distinct()
            .Select(entry => entry with { Enabled = true, Actions = null }).ToArray();
        var notice = "Partial: only Copilot's advertised commands matching known skills are shown. Other skills may still be available.";
        return new(entries, Notice: catalog.Notice is null ? notice : $"{notice} {catalog.Notice}");

        void Match(string name, SkillEntry entry)
        {
            if (available.Contains(name) && !matches.TryAdd(name, entry))
            {
                matches[name] = null;
            }
        }
    }
}
