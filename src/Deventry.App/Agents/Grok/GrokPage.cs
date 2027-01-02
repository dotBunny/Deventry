using Deventry.Agents.Grok;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Grok Build (DESIGN.md §18, "xAI Grok Build, a fifth agent"), in the sections every agent's page
/// shares (<see cref="AgentSettingsPage"/>): the <c>grok</c> Deventry found and its updates, or installing it; its own
/// sign-in; how a new Grok tab starts; and its sessions, which stay on this machine. What applies to every agent is All
/// agents' (<see cref="AllAgentsPage"/>). Dispose it with the window.
/// </summary>
public sealed class GrokPage : AgentSettingsPage
{
    private GrokAuth? _auth;

    public GrokPage(SettingsContext context, AgentUpdateViewModel? updates) : base(context, GrokAgent.Instance, updates)
    {
        InstalledSection("SpaceXSI's coding agent. Deventry runs it through grok agent stdio, its Agent Client Protocol endpoint, a tab at a time.",
            ["grok build", "grok", "xai", "spacexsi", "install grok"]);
        Section("accounts", "Accounts",
        [
            Info("agents.grok.account", "Default", "Grok signs itself in, as grok login does in a terminal: with your Grok account in the browser. An XAI_API_KEY in your environment signs it in too.",
                keywords: ["sign in", "sign out", "login", "logout", "api key", "xai_api_key"]),
        ], description: "What Grok tabs run under: your own sign-in.");
        NewTabsSection("Mode", "What Grok may do without asking. Each tab can change it.", ["agent", "plan", "approval"],
            modelKeywords: ["grok"]);
        SessionsSection([]);
        Setup = new GrokSetupViewModel(Services);
        _auth = Services.Agents.Grok().Auth;
    }

    /// <summary>Another <c>grok</c> was found: whether it's signed in is asked again.</summary>
    protected override void OnRuntimeChanged()
    {
        base.OnRuntimeChanged();
        var auth = Services.Agents.Grok().Auth;
        if (!ReferenceEquals(_auth, auth))
        {
            _auth = auth;
            _ = Setup.CheckSignInAsync();
        }
    }

    public override string IconKey => Agent.IconKey;

    public override string Description => "Grok Build: finding, installing and updating it, its sign-in, and how its tabs start.";

    public override string ProgramName => "grok";

    public override string ExtraArgumentsExample => "for example --debug";

    protected override string PathDescription => "Empty finds Grok Build by itself: on your PATH, or where its installer puts it. Check now looks again after a change.";

    /// <summary>Deventry doesn't read Grok's past sessions yet (DESIGN.md §18, "What's built").</summary>
    protected override bool ListedInHistory => false;

    /// <summary>Finding, installing and signing in to Grok, as its panel on the start screen offers them.</summary>
    public GrokSetupViewModel Setup { get; }

    public override IAgentSignIn SignIn => Setup;

    /// <summary>While Grok isn't found: why, and <b>Install Grok Build</b>, which runs its own installer.</summary>
    public override object NotFound => Setup;

    /// <summary>Until Deventry has looked for Grok, it says so rather than that Grok wasn't found.</summary>
    public override string InstalledText => IsFound || Setup.HasLooked ? base.InstalledText : "Looking for Grok Build…";

    public override void Dispose()
    {
        base.Dispose();
        Setup.Dispose();
    }
}
