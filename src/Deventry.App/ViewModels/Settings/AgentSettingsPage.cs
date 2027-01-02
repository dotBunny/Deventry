using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → an agent's page (DESIGN.md §14, "Each agent's page"): the same sections on every agent's page, in
/// the same order, with the same keys, so links, search and the look are alike, and an agent added later fits by
/// declaring them. The page calls the helpers in order, with its own sections between and after:
/// <list type="number">
/// <item><see cref="InstalledSection"/> (<c>installed</c>): its version and updates, checking for them, and its path;</item>
/// <item>its accounts (<c>accounts</c>), with <b>Default</b> first, and <c>addAccount</c> for an agent with others;</item>
/// <item><see cref="NewTabsSection"/> (<c>newTabs</c>): the model, effort and mode a new tab starts with;</item>
/// <item><see cref="SessionsSection"/> (<c>sessions</c>): how its sessions start, ending with its extra arguments;</item>
/// <item><see cref="SkillsSection"/> (<c>skills</c>): local sources and the agent's native inventory, where supported.</item>
/// </list>
/// The shared views draw the installed, new tabs, extra arguments and skills controls (<c>Views/Settings/Agents/</c>), and the <b>Default</b> row of an
/// agent that signs in by itself (<see cref="IAgentSignIn"/>). Dispose it with the window.
/// </summary>
public abstract partial class AgentSettingsPage : SettingsPage, IDisposable
{
    private IReadOnlyList<Choice>? _modelChoices;

    /// <param name="updates">The agent's version and updates, as the sidebar's badge shows them; null in some tests.</param>
    protected AgentSettingsPage(SettingsContext context, IAgentType agent, AgentUpdateViewModel? updates)
        : base(context, agent.Name)
    {
        Agent = agent;
        Updates = updates;
        Runtime.Changed += OnRuntimeChanged;
    }

    public IAgentType Agent { get; }

    protected IAgentRuntime Runtime => Services.Agents.For(Agent);

    protected AgentSettings AgentSettings => Agent.SettingsIn(Settings.Agents);

    private AgentNewTabSettings NewTabs => AgentSettings.NewTabs;

    private NewTabModelChoices Models => field ??= new NewTabModelChoices(Runtime.Models, ModelsName, BuiltInModels);

    /// <summary>What the model dropdown calls the agent: "Copilot's default".</summary>
    protected virtual string ModelsName => Agent.ShortName;

    /// <summary>The models offered until the agent has listed its own; none for an agent that lists them as it signs in.</summary>
    protected virtual IReadOnlyList<ModelInfo>? BuiltInModels => null;

    /// <summary>The program a tab starts, as its path's row names it: <c>claude</c>, <c>codex</c>, <c>copilot</c>.</summary>
    public abstract string ProgramName { get; }

    /// <summary>An example of the program's own options, for the extra arguments' placeholder.</summary>
    public abstract string ExtraArgumentsExample { get; }

    public virtual void Dispose()
    {
        Runtime.Changed -= OnRuntimeChanged;
        Skills?.Hide();
    }

    /// <summary>The agent was found, found again or lost, or listed its models: what the page says of it follows.</summary>
    protected virtual void OnRuntimeChanged()
    {
        OnPropertyChanged(nameof(InstalledText));
        OnPropertyChanged(nameof(IsFound));
        OnPropertyChanged(nameof(FoundAtPath));
        Skills?.ContextChanged();
        ReadModelsAgain();
    }

    /// <summary>A tab's start lists the agent's models too, which can be while the window is open: the page reads them again as it's shown.</summary>
    public override void OnShown() => ReadModelsAgain();

    private string Kind => Agent.Kind;

    // ---- 1. The agent: its version and updates, and its path (DESIGN.md §12) -------------------------------------------

    /// <summary>The agent's first section, <c>installed</c>, titled with its name.</summary>
    /// <param name="description">What the agent is, and how Deventry runs it.</param>
    /// <param name="keywords">Other words its version row is found by.</param>
    protected SettingsGroup InstalledSection(string description, IReadOnlyList<string>? keywords = null) => Section("installed", Agent.Name,
    [
        Info($"agents.{Kind}.version", "Installed version",
            keywords: ["installed with", "version", "check now", "update now", "what's new", "look again", "install", .. keywords ?? []]),
        .. HasUpdateChecks
            ? [Setting(UpdatesKey, "Updates", s => Agent.SettingsIn(s.Agents).Updates, (s, v) => Agent.SettingsIn(s.Agents).Updates = v,
                AgentUpdateChoice.Description, keywords: [.. AgentUpdateChoice.Keywords, $"update {Agent.Name}"])]
            : Array.Empty<SettingItem>(),
        Setting($"agents.{Kind}.path", $"Path to {Agent.ShortName}", s => Agent.SettingsIn(s.Agents).Path, (s, v) => Agent.SettingsIn(s.Agents).Path = v,
            PathDescription, keywords: ["executable", "binary", "location", ProgramName]),
    ], description);

    /// <summary>Deventry can check for and install the agent's updates: its page has <b>Updates</b>.</summary>
    protected virtual bool HasUpdateChecks => true;

    /// <summary>What an empty path does, and when a change takes effect.</summary>
    protected virtual string PathDescription => $"Empty finds {Agent.Name} by itself. Check now looks again after a change.";

    public string VersionKey => $"agents.{Kind}.version";

    public string UpdatesKey => $"agents.{Kind}.updates";

    public string PathKey => $"agents.{Kind}.path";

    /// <summary>Version, install method, update checks and <b>Update now</b> (DESIGN.md §12, §14). Null in some tests.</summary>
    public AgentUpdateViewModel? Updates { get; }

    public bool HasUpdates => Updates is not null;

    public bool ShowsCheckForUpdates => HasUpdateChecks;

    public bool IsFound => Runtime.Installation.Current is not null;

    /// <summary>
    /// The version row without <see cref="Updates"/>: the version found, or that it wasn't. The path isn't in it: the page
    /// shows where the agent was found under its path's box, hidden until Show (DESIGN.md §14, "Private text").
    /// </summary>
    public virtual string InstalledText => Runtime.Installation.Current is { } install
        ? $"{Agent.Name} {install.Version}"
        : $"{Agent.Name} wasn't found.";

    /// <summary>
    /// What the version row shows while the agent isn't found: its own install panel (the command, <b>Install</b>, the
    /// instructions), which its page's view draws with a template; null for none.
    /// </summary>
    public virtual object? NotFound => null;

    public IReadOnlyList<AgentUpdateChoice> UpdateChoices => AgentUpdateChoice.All;

    public AgentUpdateChoice UpdatesChoice
    {
        get => AgentUpdateChoice.Of(AgentSettings.Updates);
        set
        {
            if (value is not null)
            {
                Set(value.Mode, v => AgentSettings.Updates = v);
            }
        }
    }

    /// <summary>Empty finds the agent by itself.</summary>
    public string ProgramPath
    {
        get => AgentSettings.Path ?? "";
        set
        {
            Set(value, v => AgentSettings.Path = string.IsNullOrWhiteSpace(v) ? null : v.Trim());
            OnPropertyChanged(nameof(FoundAtPath));
        }
    }

    /// <summary>
    /// Where the program new tabs start is, when the path's box doesn't say: found by itself, or before another path was
    /// typed, which <b>Check now</b> looks at. Null when the box says it, or none was found. The page says <c>Found at</c>
    /// and then this, hidden until its <b>Show</b> is pressed (DESIGN.md §14, "Private text").
    /// </summary>
    public string? FoundAtPath => Runtime.Installation.Current is { } install && install.Path != ProgramPath ? install.Path : null;

    public string ProgramPathLabel => $"Path to {Agent.ShortName}";

    [RelayCommand]
    private async Task BrowseProgramPathAsync()
    {
        if (await Services.Platform.PickFileAsync($"Choose the {ProgramName} executable") is { } path)
        {
            ProgramPath = path;
        }
    }

    // ---- 2. Accounts: Default, the agent's own sign-in (DESIGN.md §11) ------------------------------------------------------

    public string AccountKey => $"agents.{Kind}.account";

    /// <summary>The agent's own sign-in, for the shared <b>Default</b> row; null for one whose page draws its own (Claude Code's).</summary>
    public virtual IAgentSignIn? SignIn => null;

    public bool HasSignIn => SignIn is not null;

    public string SignOutTitle => $"Sign out of {Agent.Name}?";

    /// <summary>What signing out does, as Claude Code's says it.</summary>
    public string SignOutWarning => $"Its tabs stop working until you sign in again. This signs {Agent.Name} out on this computer, in a terminal too.";

    // ---- 3. New tabs (DESIGN.md §14, "Per-tab overrides") ----------------------------------------------------------------

    /// <summary>The agent's <c>newTabs</c> section: <b>Model</b>, <b>Effort</b> and <b>Mode</b>.</summary>
    protected SettingsGroup NewTabsSection(string modeTitle, string modeDescription, IReadOnlyList<string> modeKeywords, string? modeMore = null,
        IReadOnlyList<string>? modelKeywords = null, string description = "These apply to tabs started after a change.", bool tabsOverride = false)
    {
        ModeTitle = modeTitle;
        return Section("newTabs", $"New {Agent.Name} tabs",
        [
            Setting($"agents.{Kind}.newTabs.model", "Model", s => Agent.SettingsIn(s.Agents).NewTabs.Model, (s, v) => Agent.SettingsIn(s.Agents).NewTabs.Model = v,
                $"Which model new {Agent.Name} tabs start with. {ModelsName}'s default leaves the choice to {ModelsName}.",
                keywords: ["default model", .. modelKeywords ?? []], overrideKey: tabsOverride ? TabOverrideKeys.Model : null),
            Setting($"agents.{Kind}.newTabs.effort", "Effort", s => Agent.SettingsIn(s.Agents).NewTabs.Effort, (s, v) => Agent.SettingsIn(s.Agents).NewTabs.Effort = v,
                "How hard the model thinks before it answers.", keywords: ["default effort", "thinking", "reasoning"],
                overrideKey: tabsOverride ? TabOverrideKeys.Effort : null),
            Setting($"agents.{Kind}.newTabs.mode", modeTitle, s => Agent.SettingsIn(s.Agents).NewTabs.Mode, (s, v) => Agent.SettingsIn(s.Agents).NewTabs.Mode = v,
                modeDescription, modeMore, modeKeywords, tabsOverride ? TabOverrideKeys.PermissionMode : null),
        ], description);
    }

    /// <summary>What the agent calls its mode: <b>Mode</b>, or Claude Code's <b>Permission mode</b>.</summary>
    public string ModeTitle { get; private set; } = "Mode";

    public string ModelKey => $"agents.{Kind}.newTabs.model";

    public string EffortKey => $"agents.{Kind}.newTabs.effort";

    public string ModeKey => $"agents.{Kind}.newTabs.mode";

    /// <summary>
    /// The Model dropdown's choices: the agent's own default, then the models it last offered on this machine. They're kept
    /// until the models change or the page is shown again, as swapping them while a choice is being made would upset the
    /// dropdown, so a saved model that isn't offered stays in the list for as long as the page is shown.
    /// </summary>
    public IReadOnlyList<Choice> ModelChoices => _modelChoices ??= Models.ModelChoices(NewTabs.Model);

    public Choice DefaultModel
    {
        get => ModelChoices.FirstOrDefault(c => c.Value == NewTabs.Model) ?? new Choice(NewTabs.Model, NewTabs.Model ?? "");
        set
        {
            if (value is not null)
            {
                ChooseModel(value.Value);
            }
        }
    }

    private void ChooseModel(string? id)
    {
        if (id != NewTabs.Model)
        {
            // An effort the new model doesn't offer goes back to its default.
            var effort = Models.EffortKept(id, NewTabs.Effort);
            Set(id, v =>
            {
                NewTabs.Model = v;
                NewTabs.Effort = effort;
            }, nameof(DefaultModel));
        }
        OnModelChanged();
    }

    /// <summary>What the model, the effort and the lines under them show, read again.</summary>
    private void OnModelChanged()
    {
        OnPropertyChanged(nameof(DefaultModel));
        OnPropertyChanged(nameof(ModelNote));
        OnPropertyChanged(nameof(EffortChoices));
        OnPropertyChanged(nameof(DefaultEffort));
        OnPropertyChanged(nameof(EffortNote));
    }

    private void ReadModelsAgain()
    {
        _modelChoices = null;
        OnPropertyChanged(nameof(ModelChoices));
        OnModelChanged();
    }

    public string? ModelNote => Models.ModelNote(NewTabs.Model);

    public IReadOnlyList<Choice> EffortChoices => Models.EffortChoices(NewTabs.Model, NewTabs.Effort);

    public Choice DefaultEffort
    {
        get => EffortChoices.First(c => c.Value == NewTabs.Effort);
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => NewTabs.Effort = v);
            }
        }
    }

    /// <summary>A model whose effort is something else, as Copilot's Auto (Fusion)'s is its tier: a line says so while it's chosen.</summary>
    public string? EffortNote => Models.EffortNote(NewTabs.Model);

    /// <summary>The agent's modes, each with what it does as its tooltip; the first is the one a new tab starts in when none is set.</summary>
    public virtual IReadOnlyList<Choice> ModeChoices => field ??=
        [.. Agent.Modes.Choices.Select(m => new Choice(m.Value, m.Label) { Description = m.Description })];

    public virtual Choice DefaultMode
    {
        get => ModeChoices.FirstOrDefault(c => c.Value == Agent.Modes.NormalizeMode(NewTabs.Mode)) ?? ModeChoices[0];
        set
        {
            if (value is not null)
            {
                // The agent's own default is kept as none, so it follows the agent if that changes.
                Set(value.Value == Agent.Modes.NormalizeMode(null) ? null : value.Value, v => NewTabs.Mode = v);
            }
        }
    }

    // ---- 4. Sessions (DESIGN.md §13, "Launch") ------------------------------------------------------------------------

    /// <summary>
    /// The agent's <c>sessions</c> section: its own rows, the <b>Syncing</b> line for an agent whose sessions stay on this
    /// machine, then <b>Extra arguments when a tab starts …</b>.
    /// </summary>
    protected SettingsGroup SessionsSection(IReadOnlyList<SettingItem> own, string description = "These apply to tabs started after a change.") => Section("sessions", "Sessions",
    [
        .. own,
        .. Agent.SupportsSessionSync
            ? Array.Empty<SettingItem>()
            : [Info($"agents.{Kind}.sessions", "Syncing",
                $"{Agent.Name} keeps its sessions itself, on this machine. {(ListedInHistory ? "History lists them here, but they" : "They")} don't sync to your other machines through the session library, and a {Agent.Name} tab has no Sync to other machines.",
                keywords: ["sync", "session library", "other machines", "history"])],
        Setting($"agents.{Kind}.extraArguments", ExtraArgumentsTitle, s => Agent.SettingsIn(s.Agents).ExtraArguments, (s, v) => Agent.SettingsIn(s.Agents).ExtraArguments = v,
            "Added after Deventry's own. Spaces separate them, except inside double quotes.",
            $"Only the {ProgramName} each tab starts gets them, not the ones Deventry runs to sign in or check for updates.",
            ["command line", "flags", "cli", "options"]),
    ], description);

    public string SyncingKey => $"agents.{Kind}.sessions";

    /// <summary>History lists the agent's sessions, which the <b>Syncing</b> line says; false for an agent it doesn't read yet.</summary>
    protected virtual bool ListedInHistory => true;

    /// <summary>The agent's sessions stay on this machine: the <b>Syncing</b> line says so.</summary>
    public bool ShowsSyncing => !Agent.SupportsSessionSync;

    public string ExtraArgumentsKey => $"agents.{Kind}.extraArguments";

    public string ExtraArgumentsTitle => $"Extra arguments when a tab starts {ProgramName}";

    public string ExtraArguments
    {
        get => AgentSettings.ExtraArguments;
        set => Set(value, v => AgentSettings.ExtraArguments = v ?? "");
    }

    public AgentSkillsViewModel? Skills { get; private set; }
    public string SkillsKey => $"agents.{Kind}.skills";

    protected void SkillsSection()
    {
        if (Runtime.Skills is not { } provider)
        {
            return;
        }
        Skills = new AgentSkillsViewModel(Context, Runtime, provider);
        Section("skills", "Skills & plugins",
        [
            Setting(SkillsKey, "Local sources", () => AgentSettings.Skills.IsEmpty, () =>
            {
                AgentSettings.Skills = new();
                Skills.ContextChanged();
            },
                "Attach local folders for future tabs on this computer. Project skills are read-only.",
                keywords: ["attach", "marketplace", "install", "reload", "project skills", "disable"]),
        ], confirm: "Detach local sources and clear Deventry's skill choices? Files and shared settings won't change.");
    }
}
