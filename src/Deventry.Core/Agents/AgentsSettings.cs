using System.Text.Json;
using System.Text.Json.Serialization;
using Deventry.Core.Settings;

namespace Deventry.Core.Agents;

/// <summary>
/// Settings → Agents (DESIGN.md §13, "Agents as plugins"), under <c>agents</c> in <c>settings.json</c>: what every agent's
/// tabs share, then each agent's own under its kind (<c>agents.claude-code</c>, <c>agents.codex</c>). Core keeps an agent's
/// own as JSON and hands it over as the agent's own type (<see cref="Get{T}"/>), so it never names one; a kind this
/// Deventry doesn't know keeps what's there.
/// </summary>
public sealed class AgentsSettings : IJsonOnSerializing
{
    private readonly Lock _lock = new();

    // Each agent's settings, once it has asked for them: what's saved, from then on.
    private readonly Dictionary<string, AgentSettings> _agents = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the agent may hand work to subagents (DESIGN.md §5, "Subagents"): as it decides, discouraged, or not at all.
    /// Each tab can override it.
    /// </summary>
    public SubagentUse Subagents { get; set; } = SubagentUse.ClaudeDecides;

    /// <summary>
    /// At a usage limit, offer to carry the work on in another agent (DESIGN.md §18, "Continuing in the other agent").
    /// Off by default.
    /// </summary>
    public bool OfferOtherAgentAtLimit { get; set; }

    /// <summary>
    /// Before any agent's tab first starts in a folder that isn't trusted, ask about what the folder's own configuration
    /// would make the agents run (DESIGN.md §7, "Folder trust"). On by default.
    /// </summary>
    public bool AskBeforeUsingFolderSettings { get; set; } = true;

    /// <summary>
    /// On macOS and Linux, give the agents and the tools Deventry runs the login shell's environment when Deventry wasn't
    /// started from a terminal (DESIGN.md §13, "Login shell environment").
    /// </summary>
    public bool UseLoginShellEnvironment { get; set; } = true;

    /// <summary>Each agent's own settings, by its kind, as they're saved: <see cref="Get{T}"/> reads them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Saved { get; set; }

    /// <summary>
    /// The settings of the agent of <paramref name="kind"/>, as its own type: what's saved, or its defaults. The same
    /// object every time, so a change to it is kept.
    /// </summary>
    public T Get<T>(string kind) where T : AgentSettings, new()
    {
        lock (_lock)
        {
            if (_agents.TryGetValue(kind, out var known) && known is T typed)
            {
                return typed;
            }
            T read;
            try
            {
                read = Saved?.TryGetValue(kind, out var saved) == true
                    ? saved.Deserialize<T>(JsonFileStore<AppSettings>.Options) ?? new T()
                    : new T();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // Settings it can't read start at their defaults, as a settings file that can't be read does.
                read = new T();
            }
            _agents[kind] = read;
            return read;
        }
    }

    void IJsonOnSerializing.OnSerializing()
    {
        lock (_lock)
        {
            if (_agents.Count == 0)
            {
                return;
            }
            Saved ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (kind, settings) in _agents)
            {
                Saved[kind] = JsonSerializer.SerializeToElement(settings, settings.GetType(), JsonFileStore<AppSettings>.Options);
            }
        }
    }
}

/// <summary>
/// An agent's own settings (<c>agents.&lt;kind&gt;</c>), which its type reads with <see cref="AgentsSettings.Get{T}"/>: where
/// its program is, and how its new tabs start, as every agent has; its own after them.
/// </summary>
public abstract class AgentSettings
{
    /// <summary>Its program; null finds it automatically.</summary>
    public string? Path { get; set; }

    /// <summary>
    /// Whether Deventry checks for its updates, tells the user, or installs them too (DESIGN.md §12). This computer's.
    /// </summary>
    public AgentUpdateMode Updates { get; set; } = AgentUpdateMode.Tell;

    /// <summary>The older update switch, read once and never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CheckForUpdates
    {
        get => null;
        set
        {
            if (value == false)
            {
                Updates = AgentUpdateMode.Off;
            }
        }
    }

    /// <summary>
    /// Command-line arguments the user adds to the program each tab of it starts, after Deventry's own (DESIGN.md §14):
    /// split on spaces, keeping text in double quotes together (<see cref="Processes.CommandLineArguments.Split"/>). Never
    /// to its background processes or its sign-in. Applies to tabs started after a change; stays on this machine.
    /// </summary>
    public string ExtraArguments { get; set; } = "";

    public SkillPreferences Skills { get; set => field = value ?? new(); } = new();

    /// <summary>How its new tabs start. Synced through the session library with the new tabs' other settings.</summary>
    public AgentNewTabSettings NewTabs { get; set; } = new();
}

/// <summary>How an agent's new tabs start (<c>agents.&lt;kind&gt;.newTabs</c>): each null for the agent's own default.</summary>
public sealed class AgentNewTabSettings
{
    public string? Model { get; set; }

    public string? Effort { get; set; }

    /// <summary>The mode, in the agent's own words (<see cref="IAgentType.Modes"/>).</summary>
    public string? Mode { get; set; }
}
