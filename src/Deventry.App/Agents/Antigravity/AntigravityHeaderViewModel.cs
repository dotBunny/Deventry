using Deventry.Agents.Antigravity;

namespace Deventry.App.ViewModels;

/// <summary>
/// Google Antigravity in the header's agents (DESIGN.md §6, "The header's agents"): who <c>agy</c> says it's signed in as,
/// and, as Deventry doesn't read its plan's limits yet, where to see them. It signs in, from its details, with its panel
/// from the start screen.
/// </summary>
public sealed class AntigravityHeaderViewModel(MainWindowViewModel window) : AgentHeaderViewModel(window, AntigravityAgent.Instance)
{
    private AntigravityRuntime Antigravity => (AntigravityRuntime)Runtime;

    public override bool? SignedIn => Antigravity.Install is null ? null : Antigravity.SignedIn;

    /// <summary>The address of the Google account it's signed in to, when it says one.</summary>
    public override string? AccountName => Antigravity.Account?.Email;

    /// <summary>None: <c>agy</c> doesn't say its plan.</summary>
    public override string? PlanText => null;

    /// <summary>How it's signed in, in its own words, when that isn't an account with an address: through an API key, say.</summary>
    public override string? AccountDetail => Antigravity.Account is { Email: null, TokenSource: { } how } ? how : null;

    public override string NoLimitsText => "Deventry doesn't show Antigravity's limits yet: /usage in agy does.";

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{Agent.Name}#accounts")] : Array.Empty<AgentHeaderAction>(),
    ];
}
