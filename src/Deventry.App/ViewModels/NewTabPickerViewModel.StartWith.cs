using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

/// <summary>An agent in the new tab picker's <b>Start with</b> bar (DESIGN.md §4, "Opening a tab").</summary>
/// <param name="Number">Which <c>Alt</c>+number picks it.</param>
/// <param name="IsReady">It can start a tab now: found, signed in, up to date. One that can't is listed, greyed.</param>
public sealed record NewTabAgentOption(IAgentType Agent, int Number, bool IsReady)
{
    public string Name => Agent.Name;

    public string IconKey => Agent.IconKey;

    /// <summary>Why it can't be chosen, as its tip says.</summary>
    public string Tip => IsReady ? $"Alt+{Number}" : $"{Agent.Name} isn't ready to start a tab: set it up in Settings → Agents.";

    public override string ToString() => Name;
}

/// <summary>An account in the bar's <b>Account</b> list: Default, then each account, with what kind it is.</summary>
/// <param name="Id">The account's id; null for Default.</param>
/// <param name="Swatch">Its tag's color; none for Default, whose tag is muted.</param>
public sealed record NewTabAccountOption(string? Id, string Name, string Kind, IBrush? Swatch)
{
    public override string ToString() => Name;
}

/// <summary>A model in the bar's <b>Model</b> list; a null <paramref name="Value"/> is the one Settings says.</summary>
public sealed record NewTabModelOption(string? Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The <b>Start with</b> bar under the picker's folders (DESIGN.md §4, "Opening a tab"): the agent, Claude Code's account
/// and the model the new tab starts with, set to the highlighted folder's usual as the highlight moves. What's chosen there
/// becomes the folder's usual, for its next new tabs, the group's <b>+</b> among them.
/// </summary>
public sealed partial class NewTabPickerViewModel
{
    /// <summary>Every agent, in the App's order, those that can't start a tab greyed.</summary>
    public IReadOnlyList<NewTabAgentOption> AgentOptions { get; private set; } = [];

    /// <summary>The picker's keys, at its foot; the agents' are as many as there are agents.</summary>
    public string KeysHint => $"Enter opens · 1–9 picks · Alt+1–{AgentOptions.Count} the agent";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAccount))]
    public partial NewTabAgentOption? StartAgent { get; set; }

    /// <summary>Default, then each account (Claude Code's: DESIGN.md §4, "Accounts").</summary>
    public IReadOnlyList<NewTabAccountOption> AccountOptions { get; private set; } = [];

    [ObservableProperty]
    public partial NewTabAccountOption? StartAccount { get; set; }

    /// <summary>The agent chosen runs under accounts, and there's one besides Default to choose.</summary>
    public bool ShowsAccount => StartAgent?.Agent.Features.HasFlag(AgentFeatures.Accounts) == true && AccountOptions.Count > 1;

    /// <summary>The one Settings says, then each model the agent last offered on this machine.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsModel))]
    public partial IReadOnlyList<NewTabModelOption> ModelOptions { get; private set; } = [];

    [ObservableProperty]
    public partial NewTabModelOption? StartModel { get; set; }

    /// <summary>The agent has offered models on this machine to choose from.</summary>
    public bool ShowsModel => ModelOptions.Count > 1;

    /// <summary>Whose usual the bar shows, or that it's been changed from it: "starfall's usual".</summary>
    [ObservableProperty]
    public partial string UsualText { get; private set; } = "";

    /// <summary>Set while the bar takes a folder's usual, so taking it isn't a change.</summary>
    private bool _taking;

    private void ReadStartWithChoices()
    {
        var number = 1;
        AgentOptions = [.. AgentsService.AllTypes.Select(agent => new NewTabAgentOption(agent, number++, AgentsService.CanStart(_services, agent)))];
        AccountOptions =
        [
            new(null, AccountsService.DefaultName, "Your sign-in", null),
            .. _services.Accounts.All.Select(a => new NewTabAccountOption(a.Id, a.Name, a.KindName, new ImmutableSolidColorBrush(AccountsService.ColorOf(a)))),
        ];
        OnPropertyChanged(nameof(AgentOptions));
        OnPropertyChanged(nameof(KeysHint));
        OnPropertyChanged(nameof(AccountOptions));
    }

    partial void OnSelectedChanged(FolderEntry? value) => TakeUsual(value?.Path);

    /// <summary>The highlighted folder's usual (the one new folders start with, for none): its agent, account and model.</summary>
    private void TakeUsual(string? folder)
    {
        _taking = true;
        try
        {
            var usual = UsualAgent(folder);
            StartAgent = AgentOptions.FirstOrDefault(o => o.Agent.Kind == usual.Kind && o.IsReady) ?? AgentOptions.FirstOrDefault(o => o.IsReady);
            var account = folder is null ? _services.Accounts.NewFolderAccount : _services.Accounts.ForFolder(folder);
            StartAccount = AccountOptions.FirstOrDefault(o => o.Id == account) ?? AccountOptions.FirstOrDefault();
            TakeModels(folder);
        }
        finally
        {
            _taking = false;
        }
        ShowUsual();
    }

    private IAgentType UsualAgent(string? folder) =>
        folder is null ? _services.NewTabAgent : AgentsService.ForFolder(_services.State, folder, _services.NewTabAgent);

    private void TakeModels(string? folder)
    {
        if (StartAgent?.Agent is not { } agent)
        {
            ModelOptions = [];
            StartModel = null;
            return;
        }
        var setting = agent.SettingsIn(_services.Settings.Agents).NewTabs.Model;
        var known = _services.KnownModels(agent).Where(m => m.Value != "default").ToList();
        var settingName = setting is null ? null : known.FirstOrDefault(m => m.Value == setting)?.DisplayName ?? setting;
        ModelOptions =
        [
            new(null, settingName is null ? "Default model" : $"Default ({settingName})"),
            .. known.Select(m => new NewTabModelOption(m.Value, m.DisplayName)),
        ];
        var remembered = folder is null ? null : AgentsService.ModelForFolder(_services.State, folder, agent);
        // One the agent hasn't offered since is still the folder's: it's listed by its id rather than lost.
        if (remembered is not null && ModelOptions.All(o => o.Value != remembered))
        {
            ModelOptions = [.. ModelOptions, new(remembered, remembered)];
        }
        StartModel = ModelOptions.FirstOrDefault(o => o.Value == remembered) ?? ModelOptions[0];
    }

    partial void OnStartAgentChanged(NewTabAgentOption? value)
    {
        if (!_taking)
        {
            TakeModels(Selected?.Path);
            ShowUsual();
        }
    }

    partial void OnStartAccountChanged(NewTabAccountOption? value)
    {
        if (!_taking)
        {
            ShowUsual();
        }
    }

    partial void OnStartModelChanged(NewTabModelOption? value)
    {
        if (!_taking)
        {
            ShowUsual();
        }
    }

    /// <summary>Says whether the bar is the folder's usual, so a choice that moving the highlight would undo is plain.</summary>
    private void ShowUsual()
    {
        if (Selected is not { } folder)
        {
            UsualText = "What new folders start with";
            return;
        }
        var agent = UsualAgent(folder.Path);
        var account = _services.Accounts.ForFolder(folder.Path);
        var model = AgentsService.ModelForFolder(_services.State, folder.Path, agent);
        var usual = StartAgent?.Agent.Kind == agent.Kind
            && (!ShowsAccount || StartAccount?.Id == account)
            && StartModel?.Value == model;
        UsualText = usual ? $"{folder.Name}'s usual" : $"Changed from {folder.Name}'s usual";
    }

    /// <summary><c>Alt</c>+<paramref name="number"/>: the agent with that number, when it's ready.</summary>
    public void PickAgent(int number)
    {
        if (AgentOptions.FirstOrDefault(o => o.Number == number) is { IsReady: true } option)
        {
            StartAgent = option;
        }
    }

    /// <summary>
    /// Opens a tab in <paramref name="folder"/> with what the bar says, which becomes the folder's usual: its agent, its
    /// account for the agents that have them, and its model.
    /// </summary>
    private Task StartAsync(string folder)
    {
        var normalized = FolderHistory.Normalize(folder);
        var agent = StartAgent?.Agent ?? UsualAgent(normalized);
        if (agent.Features.HasFlag(AgentFeatures.Accounts) && StartAccount is { } account && account.Id != _services.Accounts.ForFolder(normalized))
        {
            _services.Accounts.SetForFolder(normalized, account.Id);
        }
        AgentsService.RememberModel(_services.State, normalized, agent, StartModel?.Value);
        _shell.ClosePicker();
        return _shell.OpenFolderAsync(folder, agent: agent);
    }
}
