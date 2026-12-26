using Deventry.Agents.Codex;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Codex (DESIGN.md §18, "Codex, a second agent"), in the sections every agent's page shares
/// (<see cref="AgentSettingsPage"/>): the Codex Deventry found and its updates, or installing it; its own sign-in and its
/// accounts besides it (<c>CodexPage.Accounts.cs</c>); how a new Codex tab starts; and its sessions. What applies to every
/// agent is All agents' (<see cref="AllAgentsPage"/>). Dispose it with the window.
/// </summary>
public sealed partial class CodexPage : AgentSettingsPage
{
    public CodexPage(SettingsContext context, AgentUpdateViewModel? updates) : base(context, CodexAgent.Instance, updates)
    {
        InstalledSection("OpenAI's coding agent. Deventry runs it through codex app-server, a tab at a time.", ["install codex", "openai"]);
        Section("accounts", "Accounts",
        [
            Info("agents.codex.account", "Default", "Your own sign-in, as codex login does in a terminal: with your ChatGPT account in the browser.",
                keywords: ["sign in", "sign out", "login", "logout", "chatgpt", "openai"]),
        ], description: "What Codex tabs run under. A folder remembers its own; each tab's Account menu changes it.");
        Section("addAccount", "Add an account",
        [
            Info("agents.codex.accounts", "Add an account", "An OpenAI API key, or another ChatGPT sign-in, for a folder's or a tab's Codex tabs to run under, from their Account menu.",
                "Each is a Codex folder of Deventry's own, which runs your own Codex configuration and keeps its sign-in in your credential store. Its tabs' sessions are kept there.",
                ["api key", "openai", "accounts", "chatgpt", "work account", "second account"]),
        ]);
        NewTabsSection("Mode", "What Codex may do without asking. Each tab can change it.", ["sandbox", "approval", "read only", "full access", "plan"],
            modelKeywords: ["gpt"]);
        SessionsSection([]);
        SkillsSection();
        Setup = new CodexSetupViewModel(Services);
        LoadAccounts();
    }

    public override string IconKey => "IconAgentCodex";

    public override string Description => "Codex, the second agent: finding, installing and updating it, its sign-in, and how its tabs start.";

    public override string ProgramName => "codex";

    public override string ExtraArgumentsExample => "for example -c model_reasoning_summary=detailed";

    protected override string PathDescription => "Empty finds Codex by itself: on your PATH, or where its installer puts it. Check now looks again after a change.";

    /// <summary>Finding or installing Codex, and its sign-in, as the setup and sign-in screens offer them.</summary>
    public CodexSetupViewModel Setup { get; }

    public override IAgentSignIn SignIn => Setup;

    /// <summary>While Codex isn't found: its install panel, with <b>Install Codex</b>.</summary>
    public override object NotFound => Setup;

    /// <summary>Until Deventry has looked for Codex, it says so rather than that Codex wasn't found.</summary>
    public override string InstalledText => IsFound || Setup.HasLooked ? base.InstalledText : "Looking for Codex…";

    public override void Dispose()
    {
        base.Dispose();
        DisposeAccounts();
        Setup.Dispose();
    }
}