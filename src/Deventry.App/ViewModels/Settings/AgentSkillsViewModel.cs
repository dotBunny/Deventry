using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.Updates;

namespace Deventry.App.ViewModels.Settings;

public sealed record SkillSourceRow(string Path, string Kind, IRelayCommand Detach);

/// <summary>Update is what the last check found. The Update action is there for a newer version, and where the check couldn't tell.</summary>
public sealed record InstalledPluginRow(string Name, string Detail, IReadOnlyList<SkillButton> Actions, string? Update = null,
    bool UpdateAvailable = false, string? UpdateTip = null);
public sealed record SkillConfirmation(string Text, Func<Task> Apply);

/// <summary>The inventory is read on demand. A row's actions belong to the exact installation and folder that produced it.</summary>
public sealed partial class AgentSkillsViewModel(SettingsContext context, IAgentRuntime runtime, IAgentSkills provider) : ViewModelBase
{
    private AgentSettings Settings => runtime.Type.SettingsIn(context.Settings.Agents);
    private TabViewModel? _tab;
    private CancellationTokenSource? _read;
    private SkillQuery? _catalogQuery;
    // The one being read, until it's the catalog's.
    private SkillQuery? _readQuery;
    private IReadOnlyList<PluginEntry> _plugins = [];
    private Func<SkillAction, SkillButton>? _button;
    private object? _check;
    private Task _checkRun = Task.CompletedTask;
    private IReadOnlyDictionary<string, string?>? _latest;
    private (string Program, string? Profile, Version? Version)? _latestFor;
    // The version each plugin had once the agent said it was the latest, which is all that's known of one no check can tell.
    private readonly Dictionary<((string Program, string? Profile, Version? Version) Installation, string Id), string?> _current = [];
    private bool IsDemo => context.Services.Demo is not null;
    private SkillQuery? Query => runtime.Installation.Current is { } install
        ? new(install.Path, context.Host?.SkillFolder, Settings.Skills, MatchingTab?.State.AccountId is not null, provider.Profile, install.Version)
        : null;
    private TabViewModel? MatchingTab => _tab?.Agent.Kind == runtime.Type.Kind ? _tab : null;

    public SessionSkillsViewModel? Session => MatchingTab?.Skills;
    public SkillListViewModel List { get; } = new();
    public InlineConfirmation<SkillConfirmation> Confirmation { get; } = new(change => change.Apply());
    public bool CanAttachFolder => !IsDemo && provider.SupportsFolders;
    public bool CanAttachPlugin => !IsDemo && provider.SupportsPlugins;
    public string Hint => provider.SourceHint;
    public string Project => context.Host?.SkillFolder is { } folder ? $"Project (read-only): {folder}" : "No project selected.";
    public string Profile => MatchingTab is { State.AccountId: not null } tab
        ? $"Selected account: {tab.AccountName}. This previews default sources, not this account's session. Shared changes are unavailable."
        : $"{runtime.Type.Name} · Default profile";

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool HasResult { get; private set; }

    [ObservableProperty]
    public partial bool CanInstall { get; private set; }

    [ObservableProperty]
    public partial bool IsWriting { get; private set; }

    [ObservableProperty]
    public partial bool IsCheckingUpdates { get; private set; }

    /// <summary>Under Plugins: the check under way, or why it couldn't run.</summary>
    [ObservableProperty]
    public partial string? UpdateNotice { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>What the update just confirmed did, until the next change or read.</summary>
    [ObservableProperty]
    public partial string? Result { get; private set; }

    [ObservableProperty]
    public partial string MarketplaceId { get; set; } = "";

    partial void OnMarketplaceIdChanged(string value) => Confirmation.Cancel();

    [ObservableProperty]
    public partial IReadOnlyList<SkillSourceRow> Sources { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<InstalledPluginRow> Plugins { get; private set; } = [];

    // Opened again while a check it was hidden from still runs, which can take minutes: the button waits for neither.
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task OpenAsync()
    {
        if (IsOpen)
        {
            return;
        }
        IsOpen = true;
        context.Services.SkillProfileChanged += OnProfileChanged;
        context.AllPagesChanged += SettingsChanged;
        if (context.Host is { } host)
        {
            host.SkillFocusChanged += FocusChanged;
        }
        // Only opening the list may contact a marketplace. Ordinary reads reuse this opening's results.
        if (await ReadAsync() is { } query)
        {
            await CheckUpdatesAsync(query);
        }
    }

    [RelayCommand]
    internal void Hide()
    {
        IsOpen = false;
        context.Services.SkillProfileChanged -= OnProfileChanged;
        context.AllPagesChanged -= SettingsChanged;
        if (context.Host is { } host)
        {
            host.SkillFocusChanged -= FocusChanged;
        }
        Watch(null);
        CancelRead();
        Confirmation.Cancel();
        List.Show(new([]));
        _check = null;
        _latest = null;
        _latestFor = null;
        _current.Clear();
        _plugins = [];
        _button = null;
        IsCheckingUpdates = false;
        UpdateNotice = null;
        Result = null;
        Plugins = [];
        HasResult = false;
        CanInstall = false;
        _catalogQuery = null;
    }

    private void OnProfileChanged(IAgentSkills changed)
    {
        if (provider == changed && !IsWriting)
        {
            ContextChanged();
        }
    }

    private void SettingsChanged()
    {
        if (_catalogQuery != Query)
        {
            ContextChanged();
        }
    }

    /// <summary>Another tab of the same project and account has the same list, so there's nothing to read, and no question to drop.</summary>
    private void FocusChanged()
    {
        Watch(context.Host?.SkillTab);
        if (IsDemo || (_catalogQuery ?? _readQuery) is not { } query || query != Query)
        {
            ContextChanged();
        }
    }

    private void Watch(TabViewModel? tab)
    {
        if (_tab is not null)
        {
            _tab.PropertyChanged -= TabChanged;
        }
        _tab = tab;
        if (_tab is not null)
        {
            _tab.PropertyChanged += TabChanged;
        }
        OnPropertyChanged(nameof(Session));
        OnPropertyChanged(nameof(Project));
        OnPropertyChanged(nameof(Profile));
    }

    private void TabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TabViewModel.Folder) or nameof(TabViewModel.AccountName))
        {
            ContextChanged();
        }
    }

    internal void ContextChanged()
    {
        if (IsOpen)
        {
            _ = RefreshAsync();
        }
    }

    private void CancelRead()
    {
        var previous = _read;
        _read = null;
        _readQuery = null;
        previous?.Cancel();
    }

    [RelayCommand]
    public Task RefreshAsync() => ReadAsync();

    private async Task<SkillQuery?> ReadAsync()
    {
        CancelRead();
        Confirmation.Cancel();
        HasResult = false;
        CanInstall = false;
        Error = null;
        Notice = null;
        Result = null;
        Watch(context.Host?.SkillTab);
        _catalogQuery = null;
        var preferences = Settings.Skills;
        Sources = [.. preferences.Folders.Select(p => Source(p, false)), .. preferences.Plugins.Select(p => Source(p, true))];
        if (Query is not { } query)
        {
            Error = $"{runtime.Type.Name} wasn't found. Check its path above.";
            return null;
        }
        using var read = new CancellationTokenSource();
        _read = read;
        _readQuery = query;
        Notice = "Reading skills and plugins…";
        try
        {
            var catalog = IsDemo ? await ReadDemoAsync(read.Token) : await context.Services.SkillCatalogs.ReadAsync(provider, query, read.Token);
            if (_read != read)
            {
                return null;
            }
            if (query != Query)
            {
                Notice = "The agent or project changed. Refresh to read its skills.";
                return null;
            }

            SkillButton Button(SkillAction action) => new(Label(action.Operation), new RelayCommand(() => Ask(query, action)));
            var skills = catalog.Skills.Select(s => query.AlternateAccount
                ? s with { Actions = s.Actions?.Where(a => a.Local).ToArray() } : s);
            List.Show(catalog with { Skills = [.. skills] }, Button);
            _plugins = catalog.Plugins ?? [];
            _button = Button;
            Notice = catalog.Notice;
            _catalogQuery = query;
            ShowPlugins();
            CanInstall = !IsDemo && !query.AlternateAccount && catalog.CanInstall;
            HasResult = true;
            return query;
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            if (_read == read)
            {
                Notice = null;
                Error = $"Couldn't read skills and plugins: {ex.Message}";
            }
            return null;
        }
        finally
        {
            if (_read == read)
            {
                _read = null;
                _readQuery = null;
            }
        }
    }

    private static (string, string?, Version?) Installation(SkillQuery query) => (query.Program, query.Profile, query.Version);

    private async Task CheckUpdatesAsync(SkillQuery query)
    {
        var plugins = _plugins;
        if (IsDemo || query.AlternateAccount || !provider.ChecksUpdates || !plugins.Any(p => p.Offers(SkillOperation.UpdatePlugin)))
        {
            return;
        }
        var check = new object();
        _check = check;
        IsCheckingUpdates = true;
        UpdateNotice = "Checking for updates…";
        ShowPlugins();
        try
        {
            // A check that was hidden or overtaken still holds the profile until it ends.
            await Task.WhenAny(_checkRun);
            if (_check != check)
            {
                return;
            }
            var run = context.Services.CheckSkillUpdatesAsync(provider, query, plugins);
            _checkRun = run;
            var latest = await run;
            if (_check == check)
            {
                _latest = latest;
                _latestFor = Installation(query);
                UpdateNotice = null;
            }
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            if (_check == check)
            {
                _latest = null;
                _latestFor = Installation(query);
                UpdateNotice = $"Couldn't check for updates: {ex.Message}";
            }
        }
        finally
        {
            if (_check == check)
            {
                _check = null;
                IsCheckingUpdates = false;
                ShowPlugins();
            }
        }
    }

    private void ShowPlugins()
    {
        if (_catalogQuery is not { } query || _button is not { } button)
        {
            Plugins = [];
            return;
        }
        Plugins = [.. _plugins.Select(p => Row(p, query, button))];
    }

    private InstalledPluginRow Row(PluginEntry plugin, SkillQuery query, Func<SkillAction, SkillButton> button)
    {
        var actions = query.AlternateAccount || plugin.Actions is null ? [] : plugin.Actions;
        var status = UpdateStatus(plugin, query);
        var detail = string.Join(" · ", new[] { plugin.Source, plugin.Version, plugin.Enabled switch { true => "Enabled", false => "Disabled", null => null } }
            .OfType<string>());
        return new(plugin.Id, detail, [.. actions.Where(a => status.Available || status.Unknown || a.Operation != SkillOperation.UpdatePlugin).Select(button)],
            status.Text, status.Available, status.Tip);
    }

    /// <summary>Unknown: the check couldn't tell, so only the agent's own update can.</summary>
    private readonly record struct UpdateState(string? Text, bool Available = false, bool Unknown = false, string? Tip = null);

    private UpdateState UpdateStatus(PluginEntry plugin, SkillQuery query)
    {
        if (plugin.InPlace)
        {
            return new("Up to date", Tip: "Loads from its folder, so it's always current.");
        }
        if (query.AlternateAccount || !plugin.Offers(SkillOperation.UpdatePlugin) || IsCheckingUpdates)
        {
            return default;
        }
        if (_current.TryGetValue((Installation(query), plugin.Id), out var current) && current == plugin.Version)
        {
            return new("Up to date");
        }
        if (!provider.ChecksUpdates)
        {
            return Unknown($"{runtime.Type.Name} doesn't report available plugin versions.");
        }
        if (_latestFor != Installation(query) || _latest is not null && !_latest.ContainsKey(plugin.Id))
        {
            return new("Not checked", Tip: "Hide and reopen the list to check for updates.");
        }
        var latest = _latest?.GetValueOrDefault(plugin.Id);
        if (!string.IsNullOrWhiteSpace(latest) && latest == plugin.Version)
        {
            return new("Up to date");
        }
        if (AppVersion.TryParse(latest) is not { } offered || AppVersion.TryParse(plugin.Version) is not { } installed)
        {
            return Unknown("The installed and available versions couldn't be compared.");
        }
        return offered > installed ? new($"Update available: {latest}", Available: true) : new("Up to date");

        static UpdateState Unknown(string why) => new("Can't check for updates", Unknown: true, Tip: $"{why} Update gets the latest one, if it's newer.");
    }

    private async Task<SkillCatalog> ReadDemoAsync(CancellationToken cancellationToken)
    {
        var skills = Session is { } session ? await session.DemoSkillsAsync(cancellationToken) : [];
        return new(skills, Notice: "The demo shows skills from the selected tab. Your agent's profile isn't used.");
    }

    private SkillSourceRow Source(string path, bool plugin) => new(path, plugin ? "Plugin" : "Skills", new RelayCommand(() =>
    {
        var p = Settings.Skills;
        Save(plugin ? p with { Plugins = p.Plugins.Where(s => s != path).ToArray() }
            : p with { Folders = p.Folders.Where(s => s != path).ToArray() });
    }));

    private void Save(SkillPreferences preferences)
    {
        Settings.Skills = preferences;
        context.Save();
        ContextChanged();
    }

    [RelayCommand]
    private Task AttachFolderAsync() => PickAsync(false);

    [RelayCommand]
    private Task AttachPluginAsync() => PickAsync(true);

    private async Task PickAsync(bool plugin)
    {
        Confirmation.Cancel();
        Error = null;
        if (IsDemo || IsWriting || !(plugin ? provider.SupportsPlugins : provider.SupportsFolders))
        {
            return;
        }
        var preferences = Settings.Skills;
        string path;
        string? problem;
        try
        {
            var picked = await context.Services.Platform.PickFolderAsync(plugin ? "Choose a local plugin" : "Choose a folder of skills");
            if (picked is null || !IsOpen)
            {
                return;
            }
            if (!Path.IsPathFullyQualified(picked))
            {
                Error = "Choose an absolute folder path.";
                return;
            }
            path = RealPath.Resolve(picked);
            problem = await Task.Run(() => provider.ValidateSource(path, plugin)
                ?? (preferences.Folders.Concat(preferences.Plugins).Any(p => RealPath.Same(p, path)) ? "That folder is already attached." : null));
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            Error = $"Couldn't check this folder: {ex.Message}";
            return;
        }
        if (!IsOpen || preferences != Settings.Skills)
        {
            return;
        }
        if (problem is not null)
        {
            Error = problem;
            return;
        }
        var risk = plugin ? "Plugins can run hooks, start MCP servers and add agents." : "Skills may include instructions and scripts.";
        Confirmation.Ask(new($"Trust and attach {path} to future {runtime.Type.Name} tabs in Deventry? {risk} Only attach sources you trust.", () =>
        {
            if (preferences == Settings.Skills)
            {
                Save(plugin ? preferences with { Plugins = [.. preferences.Plugins, path] }
                    : preferences with { Folders = [.. preferences.Folders, path] });
            }
            return Task.CompletedTask;
        }));
    }

    [RelayCommand]
    private void Install()
    {
        Confirmation.Cancel();
        if (!SkillCli.IsMarketplaceId(MarketplaceId.Trim()))
        {
            Error = "Enter plugin@marketplace from a marketplace already configured in this CLI.";
            return;
        }
        if (CanInstall && _catalogQuery is { } query)
        {
            Ask(query, new(SkillOperation.InstallPlugin, MarketplaceId.Trim()));
        }
    }

    private static string Label(SkillOperation operation) => operation switch
    {
        SkillOperation.DisableSkill or SkillOperation.DisablePlugin => "Disable",
        SkillOperation.EnableSkill or SkillOperation.EnablePlugin => "Enable",
        SkillOperation.InstallPlugin => "Install",
        SkillOperation.UpdatePlugin => "Update",
        SkillOperation.RemovePlugin => "Uninstall",
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    private void Ask(SkillQuery query, SkillAction action)
    {
        if (!HasResult || !IsOpen || IsWriting || IsDemo)
        {
            return;
        }
        if (query != Query || !ReferenceEquals(query, _catalogQuery))
        {
            Confirmation.Cancel();
            Error = "The agent or project changed. Refresh before trying again.";
            return;
        }
        Error = null;
        Result = null;
        if (action.Local)
        {
            var preferences = query.Preferences;
            Save(preferences with
            {
                Disabled = action.Operation == SkillOperation.DisableSkill ? [.. preferences.Disabled, action.Target]
                    : preferences.Disabled.Where(s => s != action.Target).ToArray(),
            });
            return;
        }
        if (query.AlternateAccount)
        {
            return;
        }
        if (!_checkRun.IsCompleted)
        {
            Confirmation.Cancel();
            Error = "Wait for the update check to finish.";
            return;
        }
        var impact = action.Operation switch
        {
            SkillOperation.RemovePlugin => "The plugin's skills and hooks will be removed. The CLI may also remove plugin data, options and saved credentials.",
            SkillOperation.DisableSkill or SkillOperation.EnableSkill => "This affects matching skills in other sessions too.",
            _ => "This affects the entire plugin, including any agents, hooks and MCP servers. Plugins may run code.",
        };
        var unknown = action.Operation == SkillOperation.UpdatePlugin
            && _plugins.Any(p => p.Id == action.Target && UpdateStatus(p, query).Unknown)
            ? " Deventry can't tell whether there's a newer version, or which one you'd get." : "";
        var profile = query.Profile is { Length: > 0 } path ? $" ({path})" : "";
        Confirmation.Ask(new($"{Label(action.Operation)} {action.Target} in {runtime.Type.Name}'s shared user profile{profile}?{unknown} "
            + $"This changes the CLI outside Deventry. {impact}", () => ApplyAsync(query, action)));
    }

    private async Task ApplyAsync(SkillQuery query, SkillAction action)
    {
        if (query != Query || !ReferenceEquals(query, _catalogQuery) || !IsOpen || IsWriting)
        {
            Error = "The agent or project changed. Refresh before trying again.";
            return;
        }
        IsWriting = true;
        try
        {
            var outcome = await context.Services.ChangeSkillsAsync(provider, query, action);
            if (action.Operation == SkillOperation.InstallPlugin)
            {
                MarketplaceId = "";
            }
            if (IsOpen && await ReadAsync() is { } read && action.Operation == SkillOperation.UpdatePlugin)
            {
                ShowUpdated(read, action.Target, outcome);
            }
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            Error = $"Couldn't confirm the change to {action.Target}: {ex.Message} Refresh to check the result.";
        }
        finally
        {
            IsWriting = false;
        }
    }

    /// <summary>Says no more than the agent did: new contents can have the old version, and an agent may only say it's done.</summary>
    private void ShowUpdated(SkillQuery query, string id, SkillOutcome outcome)
    {
        var version = _plugins.FirstOrDefault(p => p.Id == id)?.Version;
        if (outcome != SkillOutcome.Done)
        {
            _current[(Installation(query), id)] = version;
            ShowPlugins();
        }
        Result = outcome switch
        {
            SkillOutcome.UpToDate => $"{id} is already up to date.",
            SkillOutcome.Updated => version is null ? $"Updated {id}." : $"Updated {id} to {version}.",
            _ => $"{runtime.Type.Name} finished updating {id}.",
        };
    }
}
