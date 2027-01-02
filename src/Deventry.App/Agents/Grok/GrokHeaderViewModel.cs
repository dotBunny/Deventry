using Deventry.Agents.Grok;

namespace Deventry.App.ViewModels;

/// <summary>
/// Grok Build in the header's agents (DESIGN.md §6, "The header's agents"): whether it's signed in, as its
/// <c>initialize</c> answer says, and how, since it doesn't say as whom. It says no limits to Deventry yet. It signs in, from
/// its details, with its panel from the start screen.
/// </summary>
public sealed class GrokHeaderViewModel(MainWindowViewModel window) : AgentHeaderViewModel(window, GrokAgent.Instance)
{
    private GrokRuntime Grok => (GrokRuntime)Runtime;

    public override bool? SignedIn => Grok.Install is null ? null : Grok.SignedIn;

    /// <summary>None: it doesn't say as whom.</summary>
    public override string? AccountName => null;

    public override string? PlanText => null;

    /// <summary>How it's signed in, in its own words: with a login, or an API key.</summary>
    public override string? AccountDetail => Grok.Account?.TokenSource;

    public override string NoLimitsText => "Grok Build doesn't say its limits to Deventry yet.";

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{Agent.Name}#accounts")] : Array.Empty<AgentHeaderAction>(),
    ];
}
