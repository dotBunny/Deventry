using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// An agent in a group's tray, which hovering its <b>+</b> shows (DESIGN.md §4, "Opening a tab"): a click opens a tab of it
/// in the group's folder, and for an agent with accounts, a right-click lists them.
/// </summary>
/// <param name="IsUsual">The agent the folder's next new tab starts anyway: the plain <b>+</b>'s.</param>
/// <param name="Accounts">Default and each account, the folder's ticked, for an agent with accounts while there's one besides Default; empty otherwise.</param>
public sealed record NewTabTrayItem(TabGroupViewModel Group, IAgentType Agent, bool IsUsual, string Tip, IReadOnlyList<AccountChoice> Accounts)
{
    public string IconKey => Agent.IconKey;

    public bool HasAccounts => Accounts.Count > 0;

    public string AccessibleName => $"New {Agent.Name} tab in {Group.ShownLabel}";
}

/// <summary>An agent in a group's menu, <b>New Codex tab here</b> (DESIGN.md §18, "A tab's agent").</summary>
/// <param name="Command">Opens a tab of it in the group it's given, which the folder's next new tabs start too.</param>
public sealed record NewAgentTabEntry(IAgentType Agent, IAsyncRelayCommand<TabGroupViewModel?> Command)
{
    public string Header => $"New {Agent.Name} tab here";

    public string IconKey => Agent.IconKey;
}

public sealed partial class ShellViewModel
{
    /// <summary>
    /// The agents a group's menu lists, in the App's order: each that was found, once there's one besides Claude Code,
    /// which is the one <b>New tab here</b> starts while it's alone.
    /// </summary>
    public IReadOnlyList<NewAgentTabEntry> NewAgentTabEntries => ReadyAgents() is var ready && ready.Any(agent => agent.Kind != AgentsService.Default.Kind)
        ? [.. ready.Select(agent => new NewAgentTabEntry(agent, new AsyncRelayCommand<TabGroupViewModel?>(
            group => group is null ? Task.CompletedTask : OpenFolderAsync(group.Folder, agent: agent))))]
        : [];

    /// <summary>
    /// The agents a group's tray offers (DESIGN.md §4, "Opening a tab"): each that can start a tab, the folder's usual first,
    /// then the rest in the App's order. Empty while only one can, as the <b>+</b> then has nothing else to offer.
    /// </summary>
    public IReadOnlyList<NewTabTrayItem> NewTabTray(TabGroupViewModel group)
    {
        var ready = ReadyAgents();
        if (ready.Count < 2)
        {
            return [];
        }
        var usual = AgentsService.ForFolder(_services.State, group.Folder, _services.NewTabAgent);
        var account = _services.Accounts.ForFolder(group.Folder);
        return
        [
            .. ready.OrderBy(agent => agent.Kind == usual.Kind ? 0 : 1).Select(agent =>
            {
                var hasAccounts = agent.Features.HasFlag(AgentFeatures.Accounts) && _services.Accounts.HasAccounts;
                var under = hasAccounts ? $" · {_services.Accounts.NameOf(account)}" : "";
                var tip = $"New {agent.Name} tab in {group.ShownLabel}{under}{(agent.Kind == usual.Kind ? " · its usual" : "")}"
                    + (hasAccounts ? "\nRight-click for another account" : "");
                return new NewTabTrayItem(group, agent, agent.Kind == usual.Kind, tip, hasAccounts ? AccountChoice.All(_services.Accounts, account) : []);
            }),
        ];
    }

    /// <summary>Each agent that can start a tab, in the App's order.</summary>
    internal IReadOnlyList<IAgentType> ReadyAgents() => [.. AgentsService.AllTypes.Where(agent => AgentsService.CanStart(_services, agent))];

    /// <summary>The agent <paramref name="folder"/>'s next new tab starts: the one its last new tab used.</summary>
    internal IAgentType UsualAgentFor(string folder) => AgentsService.ForFolder(_services.State, folder, _services.NewTabAgent);

    /// <summary>An agent in a group's tray: a tab of it in the folder, which the folder's next new tabs start too.</summary>
    [RelayCommand]
    private Task OpenTrayAgentAsync(NewTabTrayItem? item) =>
        item is null ? Task.CompletedTask : OpenFolderAsync(item.Group.Folder, agent: item.Agent);

    /// <summary>An account from a tray agent's right-click: the group's new tabs run under it from now, this one first.</summary>
    public Task OpenTrayAgentUnderAsync(NewTabTrayItem item, string? accountId)
    {
        if (accountId != _services.Accounts.ForFolder(item.Group.Folder))
        {
            _services.Accounts.SetForFolder(item.Group.Folder, accountId);
        }
        return OpenFolderAsync(item.Group.Folder, agent: item.Agent);
    }
}
