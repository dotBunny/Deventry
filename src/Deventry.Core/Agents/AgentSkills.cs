using System.Text.Json.Serialization;

namespace Deventry.Core.Agents;

/// <summary>Only Deventry's choices, never a copy of the agent's own configuration or the contents of a skill.</summary>
public sealed record SkillPreferences
{
    public IReadOnlyList<string> Folders { get; init => field = Entries(value); } = [];
    public IReadOnlyList<string> Plugins { get; init => field = Entries(value); } = [];
    public IReadOnlyList<string> Disabled { get; init => field = Entries(value); } = [];

    private static IReadOnlyList<string> Entries(IReadOnlyList<string>? entries) =>
        entries is null ? [] : Array.AsReadOnly(entries.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray());

    [JsonIgnore]
    public bool IsEmpty => Folders.Count == 0 && Plugins.Count == 0 && Disabled.Count == 0;

    public bool Matches(SkillPreferences other) => Folders.SequenceEqual(other.Folders) && Plugins.SequenceEqual(other.Plugins)
        && Disabled.SequenceEqual(other.Disabled);
}

public enum SkillOperation
{
    DisableSkill,
    EnableSkill,
    DisablePlugin,
    EnablePlugin,
    UpdatePlugin,
    RemovePlugin,
    InstallPlugin,
}

/// <summary>
/// What the agent said a confirmed change did. Only an update says more than Done: whether it installed something, which can have
/// the version the plugin had, or found nothing newer.
/// </summary>
public enum SkillOutcome
{
    Done,
    Updated,
    UpToDate,
}

/// <summary>Target is the native identifier, which need not be the display name. Local actions change only SkillPreferences.</summary>
public sealed record SkillAction(SkillOperation Operation, string Target, bool Local = false);

public sealed record SkillEntry(string Name, string Description, string Source, string? Path = null, string? Plugin = null,
    bool? Enabled = null, bool Project = false, IReadOnlyList<SkillAction>? Actions = null);

/// <summary>InPlace: sessions load the plugin from its source folder, so what they load is always its current version.</summary>
public sealed record PluginEntry(string Id, string Source, bool? Enabled = null, string? Version = null,
    IReadOnlyList<SkillAction>? Actions = null, bool InPlace = false)
{
    public bool Offers(SkillOperation operation) => Actions?.Any(action => action.Operation == operation) == true;
}

/// <summary>What one read can establish. A notice explains limits of the evidence, including incomplete results.</summary>
public sealed record SkillCatalog(IReadOnlyList<SkillEntry> Skills, IReadOnlyList<PluginEntry>? Plugins = null, string? Notice = null,
    bool CanInstall = false, bool Reported = true);

public sealed record SkillQuery(string Program, string? Folder, SkillPreferences Preferences, bool AlternateAccount = false,
    string? Profile = null, Version? Version = null);

/// <summary>The configured inventory. The project is for read-only discovery, never the working directory for writes.</summary>
public interface IAgentSkills
{
    bool SupportsFolders { get; }
    bool SupportsPlugins { get; }
    string? Profile => null;
    string SourceHint { get; }
    string? ValidateSource(string path, bool plugin);
    Task<SkillCatalog> ListAsync(SkillQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Makes one confirmed change. An update looks at what the plugin's marketplace offers now, never at an old copy of its catalog,
    /// so UpToDate can be believed.
    /// </summary>
    Task<SkillOutcome> ApplyAsync(SkillQuery query, SkillAction action, CancellationToken cancellationToken);

    /// <summary>Without a check, whether an offered update would change anything can't be told in advance.</summary>
    bool ChecksUpdates => false;

    /// <summary>
    /// The version the marketplace of each plugin given that offers an update has now, by plugin ID, as the agent would install it,
    /// or null where the agent can't tell. May refresh the agent's copy of a catalog, but never installs or changes a plugin.
    /// </summary>
    Task<IReadOnlyDictionary<string, string?>> LatestVersionsAsync(SkillQuery query, IReadOnlyList<PluginEntry> plugins,
        CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Evidence from this particular agent process, not the inventory for a future launch.</summary>
public interface IHasSkills
{
    event Action? SkillsChanged;
    Task<SkillCatalog> ReadSkillsAsync(CancellationToken cancellationToken);
    bool CanReloadSkills => false;
    Task ReloadSkillsAsync(SkillPreferences preferences, CancellationToken cancellationToken) => throw new NotSupportedException();
}
