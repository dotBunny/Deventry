using Deventry.App.Services;
using Deventry.Core.Agents;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Deventry.App.ViewModels;

/// <summary>
/// The header's Status button (DESIGN.md §18, "Service status"): the selected agent's status on the button, or all
/// agents' statuses in its menu under All agents; and the banner, for the selected tab's agent alone.
/// </summary>
public sealed partial class ServiceStatusesViewModel : ObservableObject, IDisposable
{
    private string _agentKind = AgentKinds.ClaudeCode;

    public ServiceStatusesViewModel(AppServices services)
    {
        Agents = [.. services.ServiceStatuses.Select(status => new ServiceStatusViewModel(services, status))];
        foreach (var agent in Agents)
        {
            agent.PropertyChanged += OnAgentChanged;
        }
        Current = Choose();
        Others = OthersOf(Current);
        VisibleAgents = [.. Agents.Where(a => a.IsVisible)];
    }

    /// <summary>Each agent's status, in the order of <see cref="Core.Status.StatusPage.All"/>.</summary>
    public IReadOnlyList<ServiceStatusViewModel> Agents { get; }

    /// <summary>The button shows while an agent that's on is watched: Settings → General → Show service status.</summary>
    public bool IsVisible => Agents.Any(a => a.IsVisible);

    /// <summary>The selected tab's agent's, or the first agent shown when that one is off.</summary>
    [ObservableProperty]
    public partial ServiceStatusViewModel Current { get; private set; }

    /// <summary>The other agents shown, for the button's menu.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOthers))]
    public partial IReadOnlyList<ServiceStatusViewModel> Others { get; private set; }

    public bool HasOthers => !IsAllAgents && Others.Count > 0;

    /// <summary>The sidebar is set to All agents, so the button has no single agent's status to represent.</summary>
    public bool IsAllAgents { get; private set; }

    /// <summary>The agents shown in the All agents button's menu.</summary>
    public IReadOnlyList<ServiceStatusViewModel> VisibleAgents { get; private set; }

    /// <summary>The banner is the selected tab's agent's alone: another agent's trouble is in the menu.</summary>
    public bool ShowBanner => Current.IsVisible && Current.ShowBanner;

    /// <summary>The selected tab's agent changed (<see cref="AgentKinds"/>).</summary>
    public void ShowAgent(string agentKind, bool allAgents = false)
    {
        _agentKind = agentKind;
        if (IsAllAgents != allAgents)
        {
            IsAllAgents = allAgents;
            OnPropertyChanged(nameof(IsAllAgents));
            OnPropertyChanged(nameof(HasOthers));
        }
        Refresh();
    }

    private ServiceStatusViewModel Choose() =>
        Agents.FirstOrDefault(a => a.AgentKind == _agentKind && a.IsVisible)
        ?? Agents.FirstOrDefault(a => a.IsVisible)
        ?? Agents.FirstOrDefault(a => a.AgentKind == _agentKind)
        ?? Agents[0];

    private IReadOnlyList<ServiceStatusViewModel> OthersOf(ServiceStatusViewModel current) =>
        [.. Agents.Where(a => a.IsVisible && a != current)];

    private void OnAgentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        Current = Choose();
        var others = OthersOf(Current);
        // The same agents keep the menu's entries: each refreshes its own.
        if (!others.SequenceEqual(Others))
        {
            Others = others;
        }
        var visible = Agents.Where(a => a.IsVisible).ToArray();
        if (!visible.SequenceEqual(VisibleAgents))
        {
            VisibleAgents = visible;
            OnPropertyChanged(nameof(VisibleAgents));
        }
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(ShowBanner));
    }

    public void Dispose()
    {
        foreach (var agent in Agents)
        {
            agent.PropertyChanged -= OnAgentChanged;
            agent.Dispose();
        }
    }
}
