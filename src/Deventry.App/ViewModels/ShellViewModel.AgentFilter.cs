using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

public sealed record SessionAgentFilter(IAgentType? Agent)
{
    public static IReadOnlyList<SessionAgentFilter> Choices { get; } =
        [new(Agent: null), .. AgentsService.AllTypes.Select(a => new SessionAgentFilter(a))];

    public static SessionAgentFilter For(string? kind) => Choices.FirstOrDefault(c => c.Agent?.Kind == kind) ?? Choices[0];

    public bool Includes(string? kind, AppSettings? settings = null) =>
        (settings is null || AgentsService.IsEnabled(settings, kind)) && (Agent is null || Agent.Kind == (kind ?? AgentKinds.ClaudeCode));

    public override string ToString() => Agent?.Name ?? "All agents";
}

public sealed partial class ShellViewModel
{
    private readonly Dictionary<string, string> _lastTabByAgent = [];
    private SessionAgentFilter _agentFilter;

    public IReadOnlyList<IAgentType> EnabledAgents => AgentsService.Enabled(_services.Settings);

    /// <summary>The enabled agents a new tab can start: Codex and GitHub Copilot once Deventry has found them.</summary>
    public IReadOnlyList<IAgentType> AvailableAgents => [.. EnabledAgents.Where(a => a.Kind switch
    {
        AgentKinds.Codex => IsCodexAvailable,
        AgentKinds.Copilot => IsCopilotAvailable,
        _ => IsClaudeCodeAvailable,
    })];

    public IReadOnlyList<SessionAgentFilter> AgentChoices =>
        [.. SessionAgentFilter.Choices.Where(c => c.Agent is null || AgentsService.IsEnabled(_services.Settings, c.Agent.Kind))];

    public SessionAgentFilter AgentFilter
    {
        get => _agentFilter;
        set
        {
            if (value is null || !AgentChoices.Contains(value) || !SetProperty(ref _agentFilter, value))
            {
                return;
            }
            _services.State.SidebarAgent = value.Agent?.Kind;
            foreach (var group in Groups)
            {
                group.FilterTabs(value, _services.Settings);
            }
            ApplyClaudeProjects();
            _panes.RemoveAll(t => !InAgentFilter(t));
            if (Selected is null || !InAgentFilter(Selected))
            {
                var previous = value.Agent is { } agent ? _lastTabByAgent.GetValueOrDefault(agent.Kind) : null;
                Selected = VisibleTabs.FirstOrDefault(t => t.Id == previous) ?? _panes.FirstOrDefault()
                    ?? VisibleTabs.FirstOrDefault() ?? OpenTabs.FirstOrDefault(InAgentFilter);
            }
            UpdatePanes();
            History?.AgentFilterChanged();
            Picker?.Refresh();
            NewSubThreadInWorktreeCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedAgent));
            OnPropertyChanged(nameof(ProjectTab));
            _services.SaveState();
        }
    }

    internal IEnumerable<TabViewModel> VisibleTabs => Groups.SelectMany(g => g.SidebarTabs);

    private string _enabledAgentKinds = "";

    private void RefreshEnabledAgents()
    {
        var kinds = string.Join(",", EnabledAgents.Select(a => a.Kind));
        if (_enabledAgentKinds == kinds)
        {
            return;
        }
        _enabledAgentKinds = kinds;
        OnPropertyChanged(nameof(EnabledAgents));
        OnPropertyChanged(nameof(AgentChoices));
        OnAvailableAgentsChanged();
        if (!AgentChoices.Contains(AgentFilter))
        {
            AgentFilter = SessionAgentFilter.For(null);
        }
        foreach (var group in Groups)
        {
            group.FilterTabs(AgentFilter, _services.Settings);
        }
        _panes.RemoveAll(t => !InAgentFilter(t));
        if (Selected is not null && !InAgentFilter(Selected))
        {
            Selected = VisibleTabs.FirstOrDefault() ?? OpenTabs.FirstOrDefault(InAgentFilter);
        }
        UpdatePanes();
        ApplyClaudeProjects();
        RefreshClaudeProjects();
        History?.RefreshCommand.Execute(null);
        Picker?.Refresh();
        OnPropertyChanged(nameof(SelectedAgent));
    }

    private TabViewModel? SessionOf(IShellTab? tab) => tab is LogTabViewModel log ? TabOf(log) : tab as TabViewModel;

    /// <summary>An agent was enabled or turned off, or Codex or GitHub Copilot was found or lost.</summary>
    private void OnAvailableAgentsChanged()
    {
        OnPropertyChanged(nameof(IsClaudeCodeAvailable));
        OnPropertyChanged(nameof(IsCodexAvailable));
        OnPropertyChanged(nameof(IsCopilotAvailable));
        OnPropertyChanged(nameof(IsOtherAgentAvailable));
        OnPropertyChanged(nameof(AvailableAgents));
        OnPropertyChanged(nameof(SelectedAgent));
    }

    private bool InAgentFilter(IShellTab tab) => SessionOf(tab) is not { } session || AgentFilter.Includes(session.Agent.Kind, _services.Settings);
}
