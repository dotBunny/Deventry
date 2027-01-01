using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents;

/// <summary>
/// The App's half of an agent plugin (DESIGN.md §13, "Agents as plugins"): what only its own views and view models know,
/// beside its contracts in <c>Deventry.Core.Agents</c>. Each agent's is in its folder here (<c>Agents/&lt;Agent&gt;/</c>),
/// and <c>AgentsService</c> lists them with the agents.
/// </summary>
public interface IAgentUi
{
    IAgentType Type { get; }

    /// <summary>
    /// Readies the agent's runtime as the App starts, with what only the running App knows, such as its folder from the
    /// user's environment. Tests leave it out.
    /// </summary>
    void Prepare(Services.AppServices services);

    /// <summary>
    /// The agent in the header's right end (DESIGN.md §6, "The header's agents"): its line in the stack, its card when it's
    /// the only one, and its details. Made once the tabs are up, and disposed with the window.
    /// </summary>
    AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window);

    /// <summary>
    /// The header's left side while one of its tabs is selected (DESIGN.md §6, "The header's agents"): the window's
    /// <see cref="UsageViewModel"/> for the shared meters, its <see cref="AccountSpendViewModel"/> for an account's spend,
    /// or its <see cref="AgentHeaderViewModel"/> for a line of what it has; null leaves the header saying Deventry.
    /// </summary>
    ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab);

    /// <summary>
    /// Asks the agent whether it's signed in, in the background once the tabs are up, so the header knows whether it's in
    /// use. An agent the launch asked already does nothing.
    /// </summary>
    Task CheckSignInAsync(Services.AppServices services);

    /// <summary>
    /// Its part of <b>Try the demo</b> (DESIGN.md §11, "Demo mode"), whose tabs run <paramref name="app"/>, Deventry
    /// standing in for the agent: its folder, past sessions and tabs, with or without a stand-in. Null for the agent the
    /// demo is built around (Claude Code), and for one with nothing in it, whose path the demo points where there's none.
    /// </summary>
    AgentDemoChoice? Demo(string app) => null;

    /// <summary>
    /// Its panel on the start screen (DESIGN.md §11, "The start screen"): finding it, installing or updating it, and signing
    /// it in, until it's ready. Made as Deventry starts, and disposed with the screen.
    /// </summary>
    AgentSetupViewModel CreateSetup(MainWindowViewModel window);

    /// <summary>The view that draws <see cref="CreateSetup"/>'s panel (<see cref="AgentSetupTemplate"/>).</summary>
    Avalonia.Controls.Control CreateSetupView();

    // ---- Its part of a tab's start, which is one for every agent (TabViewModel.Start.cs) --------------------------------

    /// <summary>
    /// What the agent asks before a tab of it starts, once its earlier conversation is read or brought here, such as Claude
    /// Code's folder trust and account. False keeps the tab from starting now: it starts once that's answered.
    /// </summary>
    Task<bool> PrepareStartAsync(TabViewModel tab, AgentStart start) => Task.FromResult(true);

    /// <summary>The launch every tab says (<see cref="AgentLaunch"/>), with what only the agent sets or reads.</summary>
    Task<AgentLaunch> ExtendLaunchAsync(TabViewModel tab, AgentLaunch launch, AgentStart start) => Task.FromResult(launch);

    /// <summary>
    /// The account a new tab of it in <paramref name="folder"/> runs under, the folder's for this agent (DESIGN.md §4,
    /// "Accounts"; §18, "Agents side by side", step 8); null for Default, and for an agent without accounts.
    /// </summary>
    string? AccountForFolder(Services.AppServices services, string folder) => null;

    /// <summary>
    /// Its accounts in a folder group's <b>Account ▸</b>, Default first and the folder's checked, whose pick sets the
    /// folder's for this agent; null for an agent with none besides Default (DESIGN.md §18, "Agents side by side", step 8).
    /// </summary>
    IReadOnlyList<AccountMenuItem>? FolderAccountMenu(Services.AppServices services, string folder) => null;

    /// <summary>The tag on a folder group's label while it's the folder's usual agent: its new tabs' account; null for Default.</summary>
    AccountTag? FolderAccountTag(Services.AppServices services, string folder) => null;

    /// <summary>
    /// For an agent whose accounts aren't Claude Code's (<see cref="AgentFeatures.Accounts"/>): a tab's <b>Account ▸</b>,
    /// which moves it; null without accounts.
    /// </summary>
    IReadOnlyList<AccountMenuItem>? TabAccountMenu(TabViewModel tab) => null;

    /// <summary>Its tab's tag, while its account isn't its group's for this agent; null for none.</summary>
    AccountTag? TabAccountTag(TabViewModel tab) => null;

    /// <summary>Its tab's account's name, as the info card says it; null for its own sign-in.</summary>
    string? TabAccountName(TabViewModel tab) => null;

    /// <summary>
    /// The account a past session of it goes on under, by where its file is: an account's own folder, for an agent that
    /// keeps one an account; null for its own sign-in, or to take the folder's.
    /// </summary>
    string? AccountForSession(Services.AppServices services, string? transcript) => null;

    /// <summary>Calls <paramref name="changed"/> when its accounts, or a folder's, change.</summary>
    void WatchAccounts(Services.AppServices services, Action changed)
    {
    }

    /// <summary>What the agent does once the tab's session started, before the tab says it's ready: <paramref name="launch"/> is what it started with.</summary>
    Task StartedAsync(TabViewModel tab, IAgentSession session, AgentLaunch launch, AgentStart start) => Task.CompletedTask;

    /// <summary>A start that failed in a way only the agent can say why: true once the tab says so.</summary>
    bool ExplainStartFailure(TabViewModel tab, Exception exception) => false;

    /// <summary>
    /// Stops what Deventry runs of the agent in the background, outside its tabs, for an update that can't replace a running
    /// program (<see cref="AgentUpdatePlan.NeedsAgentStopped"/>): Claude Code's utility session. It starts again when next
    /// needed.
    /// </summary>
    Task StopBackgroundAsync(Services.AppServices services) => Task.CompletedTask;

    // ---- Its page in Settings → Agents (DESIGN.md §14, "Each agent's page") -----------------------------------------------

    /// <summary>
    /// Its page, which declares the sections every agent's page shares (<see cref="ViewModels.Settings.AgentSettingsPage"/>),
    /// with its own between and after them. Made with the Settings window, and disposed with it.
    /// </summary>
    /// <param name="updates">Its version and updates, as the sidebar's badge shows them; null in some tests.</param>
    ViewModels.Settings.AgentSettingsPage CreateSettingsPage(ViewModels.Settings.SettingsContext context, AgentUpdateViewModel? updates);

    /// <summary>The view that draws <see cref="CreateSettingsPage"/>'s page (<see cref="AgentSettingsPageTemplate"/>).</summary>
    Avalonia.Controls.Control CreateSettingsPageView();

    /// <summary>
    /// A turn that answered a message the user sent, here or from a remote client, ended in one of its tabs, however it
    /// ended: the moment to ask for limits the agent doesn't report itself and mayn't be polled for. Not told after a turn
    /// nobody was there for: a timed message's, a check-in's or another tab's.
    /// </summary>
    void UserTurnEnded(Services.AppServices services)
    {
    }

    /// <summary>The limits the agent reported itself (<see cref="Core.Sessions.AgentLimitsReported"/>), as the header shows them; null when it can't read them.</summary>
    Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);

    /// <summary>
    /// A limit the report says the agent has reached, as a rate limit event's info, which stops the turn and waits for its
    /// reset (DESIGN.md §6); null when none is.
    /// </summary>
    System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now);
}
