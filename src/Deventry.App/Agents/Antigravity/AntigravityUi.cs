using Deventry.Agents.Antigravity;
using Deventry.App.Services;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Antigravity;

/// <summary>
/// Google Antigravity's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "Google Antigravity CLI, a fourth
/// agent"): its folder, its panels and its Settings page, and for a tab's start, Deventry's hook and the point a copy goes
/// back to.
/// </summary>
public sealed class AntigravityUi : IAgentUi
{
    public IAgentType Type => AntigravityAgent.Instance;

    /// <summary>
    /// Its folder, which History reads its conversations from: the one in the user's profile, as <c>agy</c> has no variable
    /// for another, or a demo's own.
    /// </summary>
    public void Prepare(AppServices services) =>
        services.Agents.Antigravity().Home = Environment.GetEnvironmentVariable(AntigravityDemo.Home) is { Length: > 0 } demo
            ? demo
            : AntigravityLocator.DataFolderFor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window) => new AntigravityHeaderViewModel(window);

    /// <summary>A line of its own, as its limits are read only now and then: who it's signed in as, and its limits as it last said them.</summary>
    public ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab) => window.HeaderAgents?.For(Type);

    /// <summary><c>agy login --status</c>, once Antigravity is found.</summary>
    public Task CheckSignInAsync(AppServices services) => services.Agents.Antigravity().CheckSignInAsync();

    /// <summary>Its tab in starfall, which Deventry answers as Antigravity (<c>StandInAntigravityLaunch</c>), and its past session.</summary>
    public AgentDemoChoice? Demo(string app) => new(AntigravityDemo.Instance, app);

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new AntigravitySetupViewModel(window.Services);

    public Avalonia.Controls.Control CreateSetupView() => new Views.AntigravitySetupView();

    public ViewModels.Settings.AgentSettingsPage CreateSettingsPage(ViewModels.Settings.SettingsContext context, AgentUpdateViewModel? updates) =>
        new ViewModels.Settings.AntigravityPage(context, updates);

    public Avalonia.Controls.Control CreateSettingsPageView() => new Views.Settings.AntigravityPageView();

    /// <summary>
    /// Deventry's hook, which holds a call until the tab's gates have answered (Perforce's check-out, subagents turned
    /// off), and the point a rewind or branch goes back to.
    /// </summary>
    public Task<AgentLaunch> ExtendLaunchAsync(TabViewModel tab, AgentLaunch launch, AgentStart start) => Task.FromResult(tab.AntigravityLaunch(launch, start));

    /// <summary>Saying so when Deventry's hook couldn't be given.</summary>
    public Task StartedAsync(TabViewModel tab, IAgentSession session, AgentLaunch launch, AgentStart start)
    {
        tab.AntigravityStarted(launch, session);
        return Task.CompletedTask;
    }

    /// <summary>The header reads its plan's limits then, unless it did a few minutes ago (<see cref="AntigravityHeaderViewModel"/>).</summary>
    public void UserTurnEnded(AppServices services) => services.Agents.Antigravity().OnUserTurnEnded();

    /// <summary>None: Antigravity doesn't say its plan's limits over ACP, but when it's asked (<see cref="AntigravityHeaderViewModel"/>).</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;

    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;
}
