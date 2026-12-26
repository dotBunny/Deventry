using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.ClaudeCode;

public sealed partial class ClaudeSession
{
    private readonly Lock _skillLock = new();
    private int _skillRevision;
    private IReadOnlyList<string>? _reportedSkills;
    private IReadOnlyList<PluginEntry>? _reportedPlugins;
    private IReadOnlyList<SlashCommandInfo>? _changedCommands;
    private ContextSkills? _contextSkills;

    public event Action? SkillsChanged;

    private void RecordSkills(SystemInitMessage init)
    {
        var names = init.Raw.GetArray("skills") is null ? null : init.Raw.GetStringList("skills");
        var plugins = init.Raw.GetArray("plugins")?.OfType<JsonObject>()
            .Where(p => p.GetString("name") is { Length: > 0 })
            .Select(p => new PluginEntry(p.GetString("name")!, p.GetString("path") ?? "Session", Enabled: true)).ToArray();
        lock (_skillLock)
        {
            Interlocked.Increment(ref _skillRevision);
            _reportedSkills = names;
            _reportedPlugins = plugins;
            _contextSkills = null;
        }
        SkillsChanged?.Invoke();
    }

    private void RecordCommands(IReadOnlyList<SlashCommandInfo> commands)
    {
        lock (_skillLock)
        {
            Interlocked.Increment(ref _skillRevision);
            _changedCommands = commands;
            _contextSkills = null;
        }
        SkillsChanged?.Invoke();
    }

    // Reuse the Context panel's result. Opening Skills must not itself ask the token-counting service.
    private void RecordContextSkills(ContextSkills? skills, int revision)
    {
        lock (_skillLock)
        {
            if (skills is null || revision != Volatile.Read(ref _skillRevision))
            {
                return;
            }
            _contextSkills = skills;
        }
        SkillsChanged?.Invoke();
    }

    public Task<SkillCatalog> ReadSkillsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<string>? names;
        IReadOnlyList<PluginEntry>? plugins;
        IReadOnlyList<SlashCommandInfo> commands;
        ContextSkills? context;
        lock (_skillLock)
        {
            names = _reportedSkills;
            plugins = _reportedPlugins;
            commands = _changedCommands ?? Initialization?.Commands ?? [];
            context = _contextSkills;
        }

        // Commands can describe a reported skill but can't prove one exists. Some skills have no slash command.
        var descriptions = commands.ToLookup(c => c.Name, StringComparer.Ordinal);
        var listed = (context?.Listed ?? []).ToLookup(s => s.Name, StringComparer.Ordinal);
        var owners = (plugins ?? []).ToLookup(p => p.Id, StringComparer.Ordinal);
        var rows = new List<SkillEntry>();
        foreach (var name in (names ?? []).Concat(listed.Select(group => group.Key)).Distinct(StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }
            var colon = name.IndexOf(':');
            var owner = colon > 0 && owners[name[..colon]].Count() == 1 ? name[..colon] : null;
            var source = listed[name].Count() == 1 ? listed[name].First().Source : null;
            var description = descriptions[name].Count() == 1 ? descriptions[name].First().Description : null;
            rows.Add(new(name, description ?? "", source ?? "Session", Plugin: owner, Enabled: true, Project: source is "project" or "projectSettings"));
        }
        var notice = names is null && context is null ? "Not reported yet. Claude Code reports skills when a turn starts."
            : rows.Count == 0 && (context?.Total ?? 0) == 0 ? null
            : "Partial: skills last reported by this session. Claude Code may watch files; plugin changes apply on the next launch.";
        return Task.FromResult(new SkillCatalog(rows, plugins, notice, Reported: names is not null || context is not null));
    }
}
