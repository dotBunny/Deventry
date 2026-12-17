using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.ClaudeCode;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Claude Code (DESIGN.md §14): the installed version and its updates, the path to it, the accounts
/// its tabs run under (<c>ClaudeCodePage.Accounts.cs</c>), what a new Claude Code tab starts with
/// (<c>ClaudeCodePage.NewTabs.cs</c>), how a session starts (its name, folder trust, the login shell's environment,
/// checkpoints, the task list, the fallback model, extra arguments), and the Claude app. Dispose it with the window.
/// </summary>
public sealed partial class ClaudeCodePage : SettingsPage, IDisposable
{
    public ClaudeCodePage(SettingsContext context, string? accountText, ClaudeUpdateViewModel? updates) : base(context, SettingsCategory.ClaudeCode)
    {
        AccountText = accountText ?? "Not signed in";
        Updates = updates;
        Section("installed", "Claude Code",
        [
            Info("agents.claude-code.version", "Installed version", keywords: ["installed with", "update now", "claude doctor", "what's new"]),
            Setting("agents.claude-code.checkForUpdates", "Check for Claude Code updates automatically", s => s.Agents.ClaudeCode().CheckForUpdates, (s, v) => s.Agents.ClaudeCode().CheckForUpdates = v,
                "At launch and every few hours. Open tabs keep the version they started with.", keywords: ["update claude code", "version"]),
            Setting("agents.claude-code.path", "Path to claude", s => s.Agents.ClaudeCode().Path, (s, v) => s.Agents.ClaudeCode().Path = v,
                "Empty finds Claude Code by itself. A change takes effect the next time Deventry starts.", keywords: ["executable", "binary", "location"]),
        ]);
        Editors = [.. Accounts.All.Select(NewEditor)];
        KindChoices = [new AccountKindChoice("Anthropic API key", null), .. CloudProviders.All.Select(p => new AccountKindChoice(p.Name, p)),
            .. LocalServers.All.Select(k => new AccountKindChoice(k.Name, null, k))];
        NewKind = KindChoices[0];
        NewFolderChoices = AccountChoice.All(Accounts, Accounts.NewFolderAccount);
        Section("accounts", "Accounts",
        [
            Info("agents.claude-code.account", "Default", "Your own sign-in to Claude Code.",
                keywords: ["signed-in account", "default account", "sign in", "sign out", "login", "logout", "email", "plan"]),
            Info("state.accounts", "Your accounts", keywords: ["spend warning", "change key", "remove account", "tag color", "estimated spend", "region", "model pins"]),
            // The accounts themselves are the user's, like Perforce's per-folder overrides: only this goes back to Default.
            Setting("state.newFolderAccount", "New folders use", () => Accounts.NewFolderAccount is null, () => Accounts.NewFolderAccount = null,
                "Which account a folder opened for the first time runs under.", keywords: ["default account", "api key"]),
            Setting("accounts.warnBeforeOtherAccount", "Warn before continuing a session under another account", s => s.Accounts.WarnBeforeOtherAccount,
                (s, v) => s.Accounts.WarnBeforeOtherAccount = v,
                "Ask first when a session started under one account is about to carry on under another.",
                "Claude Code sends the whole earlier conversation with its requests, so it goes to the account the session continues under, and that account's organization may be able to see it. Claude can't use its earlier thinking from another organization, so its replies may be slower and use more tokens. It can only warn about sessions Deventry saw begin.",
                ["other account", "organization", "work account", "personal account", "resume", "privacy"]),
        ], description: "Tabs run under Default, your own sign-in, unless their folder group's Account menu, or the tab's own, picks another.");
        Section("addAccount", "Add an account",
        [
            Info("state.addAccount", "Add an account",
                keywords: ["new account", "api key account", "console", "cloud provider", "amazon bedrock", "aws", "claude platform on aws", "google cloud", "vertex ai",
                    "agent platform", "microsoft foundry", "azure", "third-party"]),
        ]);
        Section("newTabs", "New Claude Code tabs",
        [
            Setting("agents.claude-code.newTabs.model", "Model", s => s.Agents.ClaudeCode().NewTabs.Model, (s, v) => s.Agents.ClaudeCode().NewTabs.Model = v,
                keywords: ["default model", "opus", "sonnet", "haiku"], overrideKey: TabOverrideKeys.Model),
            Setting("agents.claude-code.newTabs.effort", "Effort", s => s.Agents.ClaudeCode().NewTabs.Effort, (s, v) => s.Agents.ClaudeCode().NewTabs.Effort = v,
                "How hard the model thinks before it answers.", keywords: ["default effort", "thinking"], overrideKey: TabOverrideKeys.Effort),
            Setting("agents.claude-code.newTabs.mode", "Permission mode", s => s.Agents.ClaudeCode().NewTabs.Mode, (s, v) => s.Agents.ClaudeCode().NewTabs.Mode = v,
                "What Claude may do without asking first.",
                "Claude Code's default is what your settings and your organization's make it, usually Auto. A project's own settings can still change it for its tabs.",
                ["default permission mode", "auto", "plan", "accept edits", "bypass"], TabOverrideKeys.PermissionMode),
        ], description: "Each tab can change these for itself, from Tab settings… in its menu.");
        Section("chats", "Chats",
        [
            Setting("agents.claude-code.newChatTools", "A new chat can use", s => s.Agents.ClaudeCode().NewChatTools, (s, v) => s.Agents.ClaudeCode().NewChatTools = v,
                "Chat and web search costs a few hundred tokens a message; Full Claude Code adds your skills, MCP servers and CLAUDE.md.",
                keywords: ["plain chat", "new chat", "skills", "web search", "tokens"]),
        ], description: "Chats are the tabs under New chat, at the top of the sidebar. Each one can change this from its menu.");
        Section("sessions", "Starting a session",
        [
            Setting("general.renameInClaudeCode", "Name each tab's session in Claude Code after the tab", s => s.General.RenameInClaudeCode, (s, v) => s.General.RenameInClaudeCode = v,
                "So other sessions, and claude --resume <name> in a terminal, find it by name.",
                "Otherwise Claude Code names it after its folder, such as deventry-3f.", ["session name", "resume"]),
            .. ShowLoginShellSetting
                ? [Setting("agents.useLoginShellEnvironment", "Use my login shell's environment", s => s.Agents.UseLoginShellEnvironment, (s, v) => s.Agents.UseLoginShellEnvironment = v,
                    "Claude and the tools Deventry runs get the PATH your shell profile sets up, as in a terminal.",
                    "And the other variables it sets. Not needed when Deventry is started from a terminal.", ["path", "zshrc", "bashrc", "environment variables"])]
                : Array.Empty<SettingItem>(),
            Setting("agents.claude-code.keepFileCheckpoints", "Keep copies of files Claude changes, so prompts can be rewound", s => s.Agents.ClaudeCode().KeepFileCheckpoints,
                (s, v) => s.Agents.ClaudeCode().KeepFileCheckpoints = v,
                "Restore files to before this… and Edit and resend… can put files back as they were before a prompt.",
                "Claude Code keeps the copies with the session, as its terminal does.", ["checkpoints", "rewind", "undo"]),
            Setting("agents.claude-code.giveClaudeTaskList", "Give Claude a task list", s => s.Agents.ClaudeCode().GiveClaudeTaskList, (s, v) => s.Agents.ClaudeCode().GiveClaudeTaskList = v,
                "Claude writes down its steps and ticks them off, so you can see how far it's got.",
                "On the to-do list over the conversation, the status line and the tab's row. Claude Code leaves the list out for newer models, to save room in the context.",
                ["todo", "tasks", "plan"]),
            Setting("agents.claude-code.subagentProgressSummaries", "Summarize subagents' progress", s => s.Agents.ClaudeCode().SubagentProgressSummaries,
                (s, v) => s.Agents.ClaudeCode().SubagentProgressSummaries = v,
                "A line about what each subagent has got to, for the Agents page.",
                "Each summary is a small extra model call, which counts toward your usage.", ["agents", "agent map"]),
            Setting("agents.claude-code.fallbackModel", "Fallback model", s => s.Agents.ClaudeCode().FallbackModel, (s, v) => s.Agents.ClaudeCode().FallbackModel = v,
                "When a tab's model is overloaded, Claude Code switches to this one rather than wait.", keywords: ["overloaded", "529"]),
            Setting("advanced.extraArguments", "Extra arguments for every claude process", s => s.Advanced.ExtraArguments, (s, v) => s.Advanced.ExtraArguments = v,
                "Split on spaces and added after Deventry's own.", keywords: ["command line", "flags", "cli"]),
        ], description: "These apply to tabs started after a change.");
        Section("claudeApp", "Claude app",
        [
            Setting("agents.claude-code.connectNewTabsToClaudeApp", "Connect new tabs to the Claude app", s => s.Agents.ClaudeCode().ConnectNewTabsToClaudeApp,
                (s, v) => s.Agents.ClaudeCode().ConnectNewTabsToClaudeApp = v,
                "Continue a tab from your phone or claude.ai/code while it runs here.",
                "Each tab has Connect to the Claude app in its menu; this sets it for tabs opened from now on. While a tab is connected, its transcript is stored on Anthropic's servers. Needs a claude.ai subscription sign-in. Settings → General can keep the computer awake while tabs are connected.",
                ["remote control", "phone", "mobile"]),
            Info("agents.claude-code.pushNotifications", "Push notifications on your phone",
                "Turn them on in Claude Code's /config: none arrive while Deventry is in front.",
                "Push when actions required sends one when a tab needs an answer; Push when Claude decides adds the ones Claude chooses to send.",
                ["mobile", "remote control"]),
        ], description: "Remote Control: a tab here, continued from the Claude app.");
        Section("organizationRules", "What an organization has turned off",
        [
            Info("state.organizationRules", "Turned off for an account", keywords: ["remote control", "claude app", "policy", "organization", "admin", "rule", "disabled", "remove"]),
        ], description: "When an account's organization turns a feature off, Deventry stops trying it for that account. Remove a rule if that has changed.");
        OrganizationRules = [.. RemoteControl.Rules.Select(r => new OrganizationRuleRow(RemoteControl, r))];
        Accounts.Changed += OnAccountsChanged;
        RemoteControl.RulesChanged += OnRulesChanged;
        // Signing in from this window can make the Claude app available, or not (DESIGN.md §18).
        RemoteControl.AvailabilityChanged += OnRemoteControlAvailabilityChanged;
    }

    public void Dispose()
    {
        Accounts.Changed -= OnAccountsChanged;
        RemoteControl.RulesChanged -= OnRulesChanged;
        RemoteControl.AvailabilityChanged -= OnRemoteControlAvailabilityChanged;
    }

    public override string IconKey => "IconCardClaude";

    public override string Description => "The Claude Code Deventry runs, the accounts its tabs run under, and how each session starts.";

    // ---- The installed version and the account ----------------------------------------------------------------------

    public string AccountText { get; }

    /// <summary>Default's sign-in, with <b>Sign in</b> and <b>Sign out</b> wired to the header's (DESIGN.md §11). Null in some tests.</summary>
    public AccountViewModel? Account { get; internal set; }

    public bool HasAccount => Account is not null;

    /// <summary>Version, install method, update checks and <b>Update now</b> (DESIGN.md §12, §14). Null before Claude Code is found.</summary>
    public ClaudeUpdateViewModel? Updates { get; }

    public bool HasUpdates => Updates is not null;

    public bool CheckForUpdates
    {
        get => Settings.Agents.ClaudeCode().CheckForUpdates;
        set => Set(value, v => Settings.Agents.ClaudeCode().CheckForUpdates = v);
    }

    public string InstalledText => Services.Install is { } install
        ? $"Claude Code {install.Version} at {install.Path}. Last tested with {ClaudeLocator.LastTestedVersion}"
            + (install.Version > ClaudeLocator.LastTestedVersion ? " (this version is newer)."
                : install.Version < ClaudeLocator.LastTestedVersion ? " (this version is older; updating is recommended)."
                : ".")
        : "Claude Code wasn't found.";

    /// <summary>Null (empty) finds Claude Code automatically. Takes effect the next time Deventry starts.</summary>
    public string ClaudePath
    {
        get => Settings.Agents.ClaudeCode().Path ?? "";
        set => Set(value, v => Settings.Agents.ClaudeCode().Path = string.IsNullOrWhiteSpace(v) ? null : v.Trim());
    }

    [RelayCommand]
    private async Task BrowseClaudePathAsync()
    {
        if (await Services.Platform.PickFileAsync("Choose the claude executable") is { } path)
        {
            ClaudePath = path;
            OnPropertyChanged(nameof(ClaudePath));
        }
    }

    // ---- Starting a session (DESIGN.md §5, "Rewind and branch"; §7, "Folder trust"; §13) ---------------------------

    public bool RenameInClaudeCode
    {
        get => Settings.General.RenameInClaudeCode;
        set => Set(value, v => Settings.General.RenameInClaudeCode = v);
    }

    /// <summary><b>Fallback model</b>: none, or one of the models a new tab can start with.</summary>
    public IReadOnlyList<Choice> FallbackModelChoices => field ??=
        [new(null, "None"), .. ModelChoices.Where(c => c.Value is not null)];

    public Choice FallbackModel
    {
        get => FallbackModelChoices.FirstOrDefault(c => c.Value == Settings.Agents.ClaudeCode().FallbackModel)
            ?? (Settings.Agents.ClaudeCode().FallbackModel is { } custom ? new Choice(custom, custom) : FallbackModelChoices[0]);
        set => Set(value?.Value, v => Settings.Agents.ClaudeCode().FallbackModel = v);
    }

    /// <summary><b>Keep copies of files Claude changes, so prompts can be rewound</b>.</summary>
    public bool KeepFileCheckpoints
    {
        get => Settings.Agents.ClaudeCode().KeepFileCheckpoints;
        set => Set(value, v => Settings.Agents.ClaudeCode().KeepFileCheckpoints = v);
    }

    /// <summary><b>Give Claude a task list</b> (DESIGN.md §5, "Tasks").</summary>
    public bool GiveClaudeTaskList
    {
        get => Settings.Agents.ClaudeCode().GiveClaudeTaskList;
        set => Set(value, v => Settings.Agents.ClaudeCode().GiveClaudeTaskList = v);
    }

    /// <summary><b>Summarize subagents' progress</b> (DESIGN.md §18, "Agent map").</summary>
    public bool SubagentProgressSummaries
    {
        get => Settings.Agents.ClaudeCode().SubagentProgressSummaries;
        set => Set(value, v => Settings.Agents.ClaudeCode().SubagentProgressSummaries = v);
    }

    public string ExtraArguments
    {
        get => Settings.Advanced.ExtraArguments;
        set => Set(value, v => Settings.Advanced.ExtraArguments = v ?? "");
    }

    /// <summary>
    /// <b>Use my login shell's environment</b> (DESIGN.md §13, "Login shell environment"). Turning it on reads the login
    /// shell then, if this run hasn't yet; either way it applies to processes started after.
    /// </summary>
    public bool UseLoginShellEnvironment
    {
        get => Settings.Agents.UseLoginShellEnvironment;
        set => Set(value, v => Settings.Agents.UseLoginShellEnvironment = v);
    }

    /// <summary>Only macOS and Linux have the setting: on Windows, apps get the user's full environment.</summary>
    public static bool ShowLoginShellSetting => !OperatingSystem.IsWindows();

    // ---- The Claude app (DESIGN.md §18, "Remote Control") --------------------------------------------------------

    /// <summary>The docs' steps for pushes to the phone. Deventry doesn't change Claude Code's settings for them.</summary>
    public const string PushNotificationsDocs = "https://code.claude.com/docs/en/remote-control#mobile-push-notifications";

    /// <summary>
    /// <b>Connect new tabs to the Claude app</b>: the switch new tabs start with, like <b>Sync new tabs</b>. Open tabs
    /// keep theirs; each has <b>Connect to the Claude app</b> in its menu.
    /// </summary>
    public bool ConnectNewTabsToClaudeApp
    {
        get => Settings.Agents.ClaudeCode().ConnectNewTabsToClaudeApp;
        set => Set(value, v => Settings.Agents.ClaudeCode().ConnectNewTabsToClaudeApp = v);
    }

    /// <summary>The account can use Remote Control. When it can't, the setting and the tabs' switches are disabled.</summary>
    public bool CanUseRemoteControl => Services.RemoteControl.IsAvailable;

    /// <summary>Why the account can't use Remote Control, from <c>claude auth status</c> and the environment.</summary>
    public string? RemoteControlUnavailableText => Services.RemoteControl.UnavailableReason is { } reason ? $"Not available: {reason}" : null;

    public bool HasRemoteControlUnavailableText => RemoteControlUnavailableText is not null;

    [RelayCommand]
    private Task OpenPushNotificationsDocsAsync() => Services.Platform.OpenUrlAsync(PushNotificationsDocs);

    private void OnRemoteControlAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CanUseRemoteControl));
        OnPropertyChanged(nameof(RemoteControlUnavailableText));
        OnPropertyChanged(nameof(HasRemoteControlUnavailableText));
    }
}
