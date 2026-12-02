using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Auth;
using Deventry.Core.Copilot;

namespace Deventry.App.ViewModels.Settings;

/// <summary>Settings → Agents → GitHub Copilot (DESIGN.md §18).</summary>
public sealed partial class CopilotPage : SettingsPage, IDisposable
{
    public CopilotPage(SettingsContext context) : base(context, SettingsCategory.Copilot)
    {
        Section("installed", "GitHub Copilot",
        [
            Info("copilot.found", "Installed version", keywords: ["installed", "version", "check now", "look again", "updates", "copilot cli"]),
            Setting("copilot.copilotPath", "Path to Copilot", s => s.Copilot.CopilotPath, (_, v) => CopilotPath = v,
                "Empty finds GitHub Copilot CLI automatically.", keywords: ["executable", "binary", "location", "github", "path in use"]),
            Setting("copilot.checkForUpdates", "Check for Copilot CLI updates automatically", s => s.Copilot.CheckForUpdates,
                (s, v) => s.Copilot.CheckForUpdates = v,
                "Checks at launch and every four hours. Deventry doesn't install Copilot CLI updates.", keywords: ["version", "updates", "automatic"]),
        ]);
        Section("account", "Sign-in",
        [
            Setting("copilot.accountType", "Account type", s => (s.Copilot.AccountType, s.Copilot.EnterpriseHost),
                (s, v) => (s.Copilot.AccountType, s.Copilot.EnterpriseHost) = v,
                "Copilot signs in to one GitHub at a time: github.com, or your company's GitHub Enterprise Cloud.",
                keywords: ["github enterprise", "ghe", "data residency", "host", "server", "enterprise address"]),
            Info("copilot.account", "GitHub account",
                keywords: ["sign in", "sign out", "login", "logout", "check again", "credentials", "github"]),
            Info("copilot.remoteSettings", "Copilot account and organization settings",
                keywords: ["remote", "remote access", "web", "organization policy", "account settings"]),
        ]);
        Section("newTabs", "New Copilot tabs",
        [
            Setting("copilot.defaultModel", "Model", s => s.Copilot.DefaultModel, (s, v) => s.Copilot.DefaultModel = v,
                "Choose from the models available to your signed-in account.", keywords: ["model", "auto"]),
            Setting("copilot.defaultEffort", "Reasoning effort", s => s.Copilot.DefaultEffort, (s, v) => s.Copilot.DefaultEffort = v,
                "Choose only a reasoning effort Copilot reports for the selected model.", keywords: ["effort", "reasoning", "thinking"]),
            Setting("copilot.defaultAutoTier", "Auto Routing (Fusion)", s => s.Copilot.DefaultAutoTier, (s, v) => s.Copilot.DefaultAutoTier = v,
                "Choose how Copilot Fusion picks a model when Model is set to Auto.",
                keywords: ["fusion", "auto", "tier", "standard", "high", "max", "routing"]),
            Setting("copilot.defaultMode", "Mode", s => s.Copilot.DefaultMode, (s, v) => s.Copilot.DefaultMode = v,
                "The mode a new Copilot tab starts in. Each tab can change it.", keywords: ["agent", "plan", "autopilot"]),
            Setting("copilot.renameSessions", "Name sessions after explicitly named tabs", s => s.Copilot.RenameSessions,
                (s, v) => s.Copilot.RenameSessions = v,
                "Uses Copilot's /rename command for a new session or when you explicitly rename a tab. Resuming alone never renames it.",
                keywords: ["session", "title", "rename"]),
        ], description: "These apply to tabs started after a change.");
        Setup = new CopilotSetupViewModel(Services, includeModels: true);
        Setup.PropertyChanged += OnSetupChanged;
        _host = AccountKey();
    }

    private string? _host;

    public override string IconKey => "IconAgentCopilot";

    public override string Description => "GitHub Copilot CLI, its own sign-in, and how new tabs start.";

    public CopilotSetupViewModel Setup { get; }

    public string? CopilotPath
    {
        get => Settings.Copilot.CopilotPath;
        set
        {
            var path = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (path != CopilotPath)
            {
                Set(path, v => Settings.Copilot.CopilotPath = v);
                _ = Services.LocateCopilotAsync();
            }
        }
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await Services.Platform.PickFileAsync("Choose the Copilot CLI executable") is { } path)
        {
            CopilotPath = path;
        }
    }

    // The account is checked once a window: switching pages keeps what it found, and Check again or reopening Settings asks again.
    public override void OnShown() => Setup.EnsureChecked();

    protected override void OnReset()
    {
        AccountMayHaveChanged();
        Services.CopilotUpdates?.OnSettingsChanged();
        RefreshEffortChoices();
    }

    // ---- Where Copilot is ---------------------------------------------------------------------------------------

    /// <summary>Whether the path Deventry runs Copilot from shows under Path to Copilot; hidden each time Settings opens.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPathText))]
    public partial bool ShowPath { get; set; }

    public string ShowPathText => ShowPath ? "Hide path in use" : "Show path in use";

    public string PathInUse => Services.CopilotInstall?.Path ?? "Copilot CLI hasn't been found.";

    [RelayCommand]
    private void ToggleShowPath() => ShowPath = !ShowPath;

    public bool CheckForUpdates
    {
        get => Settings.Copilot.CheckForUpdates;
        set
        {
            if (value != Settings.Copilot.CheckForUpdates)
            {
                Set(value, v => Settings.Copilot.CheckForUpdates = v);
                Services.CopilotUpdates?.OnSettingsChanged();
            }
        }
    }

    public bool RenameSessions
    {
        get => Settings.Copilot.RenameSessions;
        set => Set(value, v => Settings.Copilot.RenameSessions = v);
    }

    [RelayCommand]
    private Task OpenRemoteSettingsAsync()
    {
        var host = CopilotAccountTypes.Host(Settings.Copilot) ?? "https://github.com";
        return Services.Platform.OpenUrlAsync($"{host.TrimEnd('/')}/settings/copilot/features");
    }

    // ---- Which GitHub ------------------------------------------------------------------------------------------

    public bool IsGitHub
    {
        get => Settings.Copilot.AccountType != CopilotAccountTypes.Enterprise;
        set
        {
            if (value && !IsGitHub)
            {
                SetAccountType(null);
            }
        }
    }

    public bool IsEnterprise
    {
        get => Settings.Copilot.AccountType == CopilotAccountTypes.Enterprise;
        set
        {
            if (value && !IsEnterprise)
            {
                SetAccountType(CopilotAccountTypes.Enterprise);
            }
        }
    }

    public string? EnterpriseHost
    {
        get => Settings.Copilot.EnterpriseHost;
        set
        {
            var host = string.IsNullOrWhiteSpace(value) ? null : CopilotAccountTypes.NormalizeHost(value) ?? value.Trim();
            if (host != EnterpriseHost)
            {
                Set(host, v => Settings.Copilot.EnterpriseHost = v);
                AccountMayHaveChanged();
            }
        }
    }

    private void SetAccountType(string? type)
    {
        Settings.Copilot.AccountType = type;
        Save();
        OnPropertyChanged(nameof(IsGitHub));
        OnPropertyChanged(nameof(IsEnterprise));
        RefreshItems();
        AccountMayHaveChanged();
    }

    private void AccountMayHaveChanged()
    {
        var host = AccountKey();
        Setup.AccountChanged(recheck: host != _host);
        _host = host;
    }

    // The host Copilot signs in to, or what's wrong with the one entered: either changing checks the account again.
    private string? AccountKey() => CopilotAccountTypes.Host(Settings.Copilot) ?? Setup.HostProblem;

    // ---- New tabs ---------------------------------------------------------------------------------------------

    private string ModelDefault
    {
        get
        {
            if (Setup.Account is not { Preferences: { } preferences } account)
            {
                return DefaultCaption("Not available");
            }
            // Without a `model` preference, Copilot CLI chooses at runtime: Deventry knows which once a new tab has said.
            if (DefaultCopilotModel(preferences) is not { } id)
            {
                return DefaultCaption("Chosen by Copilot CLI", "Deventry shows which model once a Copilot tab has started.");
            }
            var model = account.Models.FirstOrDefault(m => m.Value == id);
            return DefaultCaption(model?.DisplayName ?? CopilotModelCatalog.DisplayName(id, null),
                id == "auto" ? CopilotModelCatalog.AutoDescription : model?.Description, model?.UsageDetails);
        }
    }

    // Copilot CLI's own `model` preference, else the model its last new session started on.
    private string? DefaultCopilotModel(CopilotModelDefaults preferences) =>
        preferences.Model is "fusion" ? "auto" : preferences.Model ?? Services.KnownDefaultModel(CopilotAgent.Instance);

    private static string DefaultCaption(string name, string? description = null, string? usage = null) =>
        string.Join(Environment.NewLine + Environment.NewLine,
            new[] { $"Default: {name}", description, usage }.Where(text => !string.IsNullOrWhiteSpace(text)));

    public string? ModelCaption => Settings.Copilot.DefaultModel is null ? ModelDefault : DefaultModel?.Tip;

    public ObservableCollection<Choice> ModelChoices { get; } = [new(null, "Copilot's default")];

    public bool CanChooseModel => Setup.Account is { SignedIn: true, Models.Count: > 0 };

    public Choice? DefaultModel
    {
        get => ModelChoices.FirstOrDefault(c => c.Value == Settings.Copilot.DefaultModel);
        set
        {
            if (CanChooseModel && value is not null && ModelChoices.Contains(value) && value.Value != Settings.Copilot.DefaultModel)
            {
                Set(value.Value, v => Settings.Copilot.DefaultModel = v);
                OnPropertyChanged(nameof(ModelCaption));
                OnPropertyChanged(nameof(CanChooseAutoTier));
                OnPropertyChanged(nameof(AutoTierCaption));
                RefreshEffortChoices();
            }
        }
    }

    public ObservableCollection<Choice> EffortChoices { get; } = [new(null, "The model's default")];

    public bool CanChooseEffort => Setup.Account is { SignedIn: true } && EffortChoices.Count > 1;

    public Choice? DefaultEffort
    {
        get => EffortChoices.FirstOrDefault(c => c.Value == Settings.Copilot.DefaultEffort) ?? EffortChoices[0];
        set
        {
            if (CanChooseEffort && value is not null && EffortChoices.Contains(value) && value.Value != Settings.Copilot.DefaultEffort)
            {
                Set(value.Value, v => Settings.Copilot.DefaultEffort = v);
            }
        }
    }

    private void RefreshEffortChoices()
    {
        var supported = Setup.Account is { SignedIn: true } account && Settings.Copilot.DefaultModel is { } model
            ? account.Models.FirstOrDefault(m => m.Value == model)?.SupportedEffortLevels
            : null;
        EffortChoices.Clear();
        EffortChoices.Add(new Choice(null, "The model's default"));
        foreach (var level in supported ?? [])
        {
            EffortChoices.Add(new Choice(level, Formats.Capitalize(level)));
        }
        if (supported is not null && Settings.Copilot.DefaultEffort is { } current && !supported.Contains(current, StringComparer.Ordinal))
        {
            Set<string?>(null, v => Settings.Copilot.DefaultEffort = v);
        }
        OnPropertyChanged(nameof(DefaultEffort));
        OnPropertyChanged(nameof(CanChooseEffort));
    }

    public ObservableCollection<Choice> AutoTierChoices { get; } = [new(null, "Copilot's default")];

    public string? AutoTierCaption
    {
        get
        {
            var caption = Settings.Copilot.DefaultAutoTier is null ? TierDefault : DefaultAutoTier?.Tip;
            return CanChooseAutoTier || Setup.Account is not { SignedIn: true, AutoTiers.Count: > 0 } ? caption
                : string.Join(Environment.NewLine + Environment.NewLine,
                    new[] { $"Only applies when the model is {CopilotModelCatalog.AutoName}.", caption }.OfType<string>());
        }
    }

    private string TierDefault
    {
        get
        {
            if (Setup.Account is not { Preferences: { } preferences } account || (preferences.Tier ?? account.DefaultTier) is not { Length: > 0 } id)
            {
                return DefaultCaption("Not available");
            }
            var tier = account.AutoTiers.FirstOrDefault(t => t.Id == id);
            return DefaultCaption(tier?.Name ?? id, tier?.Description);
        }
    }

    // The tier routes Auto alone: it's open while new tabs start on Auto, or on a model Deventry doesn't know yet.
    public bool CanChooseAutoTier => Setup.Account is { SignedIn: true, AutoTiers.Count: > 0 } account
        && (Settings.Copilot.DefaultModel ?? (account.Preferences is { } preferences ? DefaultCopilotModel(preferences) : null)) is null or "auto" or "fusion";

    public Choice? DefaultAutoTier
    {
        get => AutoTierChoices.FirstOrDefault(c => c.Value == Settings.Copilot.DefaultAutoTier);
        set
        {
            if (CanChooseAutoTier && value is not null && AutoTierChoices.Contains(value) && value.Value != Settings.Copilot.DefaultAutoTier)
            {
                Set(value.Value, v => Settings.Copilot.DefaultAutoTier = v);
                OnPropertyChanged(nameof(AutoTierCaption));
            }
        }
    }

    private void OnSetupChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Setup.Account):
                RefreshChoices(ModelChoices, ModelDefault, (Setup.Account?.Models ?? []).Select(Choice.ForModel));
                RefreshChoices(AutoTierChoices, TierDefault, (Setup.Account?.AutoTiers ?? []).Select(t => new Choice(t.Id, t.Name)
                {
                    Tip = string.IsNullOrWhiteSpace(t.Description) ? "Copilot didn't report a description for this tier." : t.Description,
                }));
                OnPropertyChanged(nameof(DefaultModel));
                OnPropertyChanged(nameof(CanChooseModel));
                OnPropertyChanged(nameof(ModelCaption));
                OnPropertyChanged(nameof(DefaultAutoTier));
                OnPropertyChanged(nameof(AutoTierCaption));
                OnPropertyChanged(nameof(CanChooseAutoTier));
                RefreshEffortChoices();
                break;
            case nameof(Setup.FoundText):
                OnPropertyChanged(nameof(PathInUse));
                break;
        }
    }

    private static void RefreshChoices(ObservableCollection<Choice> choices, string defaultTip, IEnumerable<Choice> available)
    {
        choices.Clear();
        choices.Add(new Choice(null, "Copilot's default") { Tip = defaultTip });
        foreach (var choice in available)
        {
            choices.Add(choice);
        }
    }

    public IReadOnlyList<SettingChoice<string>> ModeChoices { get; } =
    [
        new(CopilotModes.Agent, "Agent"),
        new(CopilotModes.Plan, "Plan"),
        new(CopilotModes.Autopilot, "Autopilot"),
    ];

    public SettingChoice<string> DefaultMode
    {
        get => ModeChoices.First(c => c.Value == CopilotModes.Normalize(Settings.Copilot.DefaultMode));
        set => Set(value.Value == CopilotModes.Agent ? null : value.Value, v => Settings.Copilot.DefaultMode = v);
    }

    public void Dispose()
    {
        Setup.PropertyChanged -= OnSetupChanged;
        Setup.Dispose();
    }
}
