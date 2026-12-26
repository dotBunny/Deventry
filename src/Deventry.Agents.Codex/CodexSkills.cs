using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Claude;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Agents.Codex;

/// <summary>
/// A local preview for Settings. Even <c>codex plugin list --json</c> can contact the remote marketplace; only
/// a confirmed change starts Codex. A tab's authoritative list comes from its own <see cref="CodexSession"/>.
/// </summary>
internal sealed class CodexSkills(AgentContext context, Func<string?> home, string userProfile) : IAgentSkills
{
    private const string Personal = "Personal";
    private const string Preview = "Local preview only. Check Skills in a running tab for enabled status and the full list. "
        + "Cached plugins are checked with Codex before removal.";

    public bool SupportsFolders => true;
    public bool SupportsPlugins => false;
    public string? Profile => home();
    public string SourceHint => "Choose a folder containing skill folders, each with a SKILL.md. Codex can rescan them in an idle tab.";

    public string? ValidateSource(string path, bool plugin)
    {
        if (plugin)
        {
            return "Codex takes standalone skill folders, not local plugin directories.";
        }
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            return "Choose an existing absolute folder.";
        }
        var read = SkillFiles.Read(path, "Deventry", false, CancellationToken.None);
        return read.Skills.Count > 0 ? null : read.Notice ?? "Choose the folder containing the skill folders, each with a SKILL.md.";
    }

    public Task<SkillCatalog> ListAsync(SkillQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.IsDemo)
        {
            return Task.FromResult(new SkillCatalog([], Notice: "The demo doesn't use your Codex profile."));
        }

        var rows = new Dictionary<string, SkillEntry>(ChangedFiles.PlatformPathComparer);
        var plugins = new List<PluginEntry>();
        var notices = new List<string> { Preview };
        var profile = WritableProfile(query);
        if (query.Folder is { } folder && Path.IsPathFullyQualified(folder))
        {
            // How the user reached the project is their own choice: only links inside it are skipped.
            folder = RealPath.Resolve(folder);
            var root = SkillCli.ProjectRoot(folder);
            for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
            {
                ReadAgents(dir.FullName, project: true);
                if (ChangedFiles.PlatformPathComparer.Equals(dir.FullName, root))
                {
                    break;
                }
            }
        }
        if (Path.IsPathFullyQualified(userProfile))
        {
            ReadAgents(userProfile, project: false);
        }
        if (profile is not null)
        {
            Read(Path.Combine(profile, "skills"), Personal);
            try
            {
                foreach (var (id, version) in CachedPlugins(profile, cancellationToken))
                {
                    plugins.Add(new(id, "Codex cache (not confirmed)", Version: version?.Name,
                        Actions: [new(SkillOperation.RemovePlugin, id)]));
                    if (version is not null)
                    {
                        Read(Path.Combine(version.FullName, "skills"), "Plugin cache", plugin: id);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notices.Add($"Couldn't read the plugin cache: {ex.Message}");
            }
        }
        else
        {
            notices.Add("The default Codex profile isn't available for changes here. Check this tab's Skills instead.");
        }
        foreach (var path in query.Preferences.Folders)
        {
            if (Path.IsPathFullyQualified(path) && Directory.Exists(path))
            {
                Read(path, "Deventry");
            }
            else
            {
                notices.Add($"Skill folder not found: {path}. Reconnect it or detach it.");
            }
        }
        return Task.FromResult(new SkillCatalog([.. rows.Values], plugins, string.Join(Environment.NewLine, notices), CanInstall: profile is not null));

        void ReadAgents(string parent, bool project)
        {
            var agents = Path.Combine(parent, ".agents");
            if (Directory.Exists(agents) && (!project || !SkillFiles.IsLink(agents)))
            {
                Read(Path.Combine(agents, "skills"), project ? ".agents" : Personal, project);
            }
        }

        void Read(string path, string source, bool project = false, string? plugin = null)
        {
            var catalog = SkillFiles.Read(path, source, project, cancellationToken, followLinks: source == Personal);
            if (catalog.Notice is not null)
            {
                notices.Add(catalog.Notice);
            }
            foreach (var row in catalog.Skills)
            {
                var file = row.Path!;
                rows.TryAdd(file, row with
                {
                    Plugin = plugin,
                    Actions = source == Personal && profile is not null
                        ? [new(SkillOperation.DisableSkill, file), new(SkillOperation.EnableSkill, file)] : null,
                });
            }
        }
    }

    public async Task<SkillOutcome> ApplyAsync(SkillQuery query, SkillAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.IsDemo || action.Local || WritableProfile(query) is not { } profile)
        {
            throw new InvalidOperationException("Choose the default Codex profile to make shared changes.");
        }
        var variables = new Dictionary<string, string?> { ["CODEX_HOME"] = profile };
        switch (action.Operation)
        {
            case SkillOperation.EnableSkill or SkillOperation.DisableSkill:
                var current = await ListAsync(query, cancellationToken).ConfigureAwait(false);
                if (!current.Skills.Any(row => row.Actions?.Contains(action) == true))
                {
                    throw new InvalidOperationException("This isn't a personal skill in the selected profile.");
                }
                await WriteSkillAsync(query.Program, profile, variables, action, cancellationToken).ConfigureAwait(false);
                return SkillOutcome.Done;
            case SkillOperation.InstallPlugin or SkillOperation.RemovePlugin when ValidPlugin(action.Target):
                await ChangePluginAsync(query.Program, variables, action, cancellationToken).ConfigureAwait(false);
                return SkillOutcome.Done;
            default:
                throw new NotSupportedException("Codex can install or remove a plugin by plugin@marketplace.");
        }
    }

    // Account homes are regenerated. Never write to one, to a project-local CODEX_HOME, or through a linked config.
    private string? WritableProfile(SkillQuery query)
    {
        if (query.AlternateAccount || home() is not { } path || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            return null;
        }
        var profile = RealPath.Resolve(path);
        var accounts = RealPath.Resolve(Path.Combine(context.Paths.DataDirectory, "codex-accounts"));
        if (SkillCli.Contains(accounts, profile) || new FileInfo(Path.Combine(profile, "config.toml")).LinkTarget is not null
            || !SkillCli.IsSeparateProfile(context, query, path))
        {
            return null;
        }
        return profile;
    }

    private static bool ValidPlugin(string id) => SkillCli.IsMarketplaceId(id) && !id.Contains(".@", StringComparison.Ordinal)
        && !id.AsSpan(id.IndexOf('@') + 1).Contains('.');

    private static IEnumerable<(string Id, DirectoryInfo? Version)> CachedPlugins(string profile, CancellationToken cancellationToken)
    {
        var plugins = new DirectoryInfo(Path.Combine(profile, "plugins"));
        var cache = new DirectoryInfo(Path.Combine(plugins.FullName, "cache"));
        if (!plugins.Exists || plugins.LinkTarget is not null || !cache.Exists || cache.LinkTarget is not null)
        {
            yield break;
        }
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        var count = 0;
        foreach (var market in cache.EnumerateDirectories("*", options).Take(64))
        {
            foreach (var plugin in market.EnumerateDirectories("*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count > 256)
                {
                    yield break;
                }
                var id = $"{plugin.Name}@{market.Name}";
                if (ValidPlugin(id) && plugin.EnumerateDirectories("*", options).Take(2).ToArray() is { Length: > 0 } versions)
                {
                    yield return (id, versions.Length == 1 ? versions[0] : null);
                }
            }
        }
    }

    private async Task ChangePluginAsync(string program, IReadOnlyDictionary<string, string?> variables, SkillAction action,
        CancellationToken cancellationToken)
    {
        var id = action.Target;
        var remove = action.Operation == SkillOperation.RemovePlugin;
        if (remove)
        {
            var market = id[(id.IndexOf('@') + 1)..];
            var list = await SkillCli.RunAsync(context, program, ["plugin", "list", "--json", "--marketplace", market],
                cancellationToken, variables).ConfigureAwait(false);
            var matches = (JsonNode.Parse(list) as JsonObject)?.GetArray("installed")?.OfType<JsonObject>()
                .Where(p => p.GetString("pluginId") == id).ToArray();
            if (matches is not [var plugin] || plugin.GetBool("installed") != true || plugin.GetString("installPolicy") != "AVAILABLE")
            {
                throw new InvalidOperationException("Codex couldn't confirm a single removable installation of this plugin.");
            }
        }
        var result = await SkillCli.RunAsync(context, program, ["plugin", remove ? "remove" : "add", id, "--json"],
            cancellationToken, variables).ConfigureAwait(false);
        if ((JsonNode.Parse(result) as JsonObject)?.GetString("pluginId") != id)
        {
            throw new InvalidOperationException("Codex didn't confirm this plugin ID.");
        }
    }

    private async Task WriteSkillAsync(string program, string profile, IReadOnlyDictionary<string, string?> variables,
        SkillAction action, CancellationToken cancellationToken)
    {
        var environment = await (context.Environment ?? UserEnvironment.Inherited).GetAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var folder = Directory.CreateDirectory(context.Paths.UtilityDirectory).FullName;
        var spec = new ProcessStartSpec(program, ["app-server"])
        {
            WorkingDirectory = folder,
            Environment = ClaudeEnvironment.From(environment, variables),
            TrackProcessTree = true,
        };
        cancellationToken.ThrowIfCancellationRequested();
        var transport = new ProcessClaudeTransport(context.Launcher.Start(spec), NullLogger.Instance);
        await using var server = new CodexSession(transport, context.Time);
        await server.WritePersonalSkillAsync(profile, folder, action.Target, action.Operation == SkillOperation.EnableSkill, cancellationToken).ConfigureAwait(false);
    }
}
