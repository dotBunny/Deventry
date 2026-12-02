using Deventry.App.Conversation;
using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>Starts the tab's GitHub Copilot CLI ACP session.</summary>
public partial class TabViewModel
{
    private bool _copilotConfigurationReviewed;
    private bool _copilotRenameExplicitlyRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReviewingCopilotConfiguration))]
    public partial IReadOnlyList<TrustRow>? CopilotConfigurationRows { get; private set; }

    public bool IsReviewingCopilotConfiguration => CopilotConfigurationRows is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingCopilotAccount))]
    public partial string? CopilotAccountWarningText { get; private set; }

    public bool IsAskingCopilotAccount => CopilotAccountWarningText is not null;

    private string? _copilotAccountToConfirm;

    // ---- Auto's routing (DESIGN.md §18, "GitHub Copilot CLI, through ACP") ----------------------------------------

    /// <summary>Copilot reads Auto's tier only when it starts: the one this session started with.</summary>
    private string? _launchedAutoTier;

    /// <summary>Copilot reads its instructions only when it starts: the output style this session started with.</summary>
    private string? _launchedOutputStyle;

    /// <summary>Copilot reads its tools only when it starts: whether this session started without its subagent tools.</summary>
    private bool _launchedNoSubagents;

    /// <summary>
    /// The tier, the output style or the subagent tools changed while Copilot worked: it starts again with them once the
    /// turn ends.
    /// </summary>
    private bool _restartCopilot;

    /// <summary>What Copilot reads only when it starts has changed since it did.</summary>
    private bool CopilotStartChanged => AutoTier != _launchedAutoTier || State.OutputStyle != _launchedOutputStyle
        || NoCopilotSubagents != _launchedNoSubagents;

    /// <summary>Subagents are turned off: Copilot starts without its tools for them (DESIGN.md §18, "Subagents").</summary>
    private bool NoCopilotSubagents => SubagentUse == SubagentUse.DontAllow;

    private string? CopilotModelValue => _modelId ?? State.Overrides.Model ?? DefaultModelSetting ?? _services.KnownDefaultModel(Agent);

    /// <summary>The tab's Copilot is on Auto, which routes each request by a tier rather than reasoning at an effort.</summary>
    public bool IsRouting => IsCopilot && CopilotModelValue is "auto" or "fusion";

    /// <summary>The tier the tab chose, else Settings'; null for the account's own.</summary>
    private string? AutoTier => State.Overrides.AutoTier ?? _services.Settings.Copilot.DefaultAutoTier;

    private string? DefaultAutoTierId => _services.Settings.Copilot.DefaultAutoTier ?? _services.State.KnownCopilotDefaultTier;

    private CopilotAutoTier? FindAutoTier(string? id) => id is null ? null : _services.State.KnownCopilotTiers.FirstOrDefault(t => t.Id == id);

    private string RoutingName => (AutoTier ?? DefaultAutoTierId) is { } id ? FindAutoTier(id)?.Name ?? id : "Default";

    /// <summary>Auto's tiers, as Copilot's catalog last named them, for the composer's routing menu.</summary>
    public IReadOnlyList<EffortChoice> RoutingChoices =>
        [.. _services.State.KnownCopilotTiers.Select(t => new EffortChoice(t.Id, t.Description, t.Name))];

    /// <summary>The routing menu's first item, which goes back to Settings' tier, else the account's.</summary>
    public string RoutingDefaultLabel => FindAutoTier(DefaultAutoTierId) is { } tier ? $"Default - {tier.Name}"
        : DefaultAutoTierId is { } id ? $"Default - {id}"
        : "Default";

    public string RoutingDefaultTip => FindAutoTier(DefaultAutoTierId)?.Description is { Length: > 0 } description
        ? $"Settings' tier, else your account's. {description}"
        : "Settings' tier, else your account's.";

    /// <summary>
    /// Routes Auto by <paramref name="tier"/> (null for the default) from now on. Copilot reads it only when it starts, so a
    /// running Copilot starts again, keeping the conversation; one in the middle of a turn, once the turn ends.
    /// </summary>
    [RelayCommand]
    private async Task ChooseRoutingAsync(string? tier)
    {
        if (tier == State.Overrides.AutoTier)
        {
            return;
        }
        State.Overrides.AutoTier = tier;
        _services.SaveState();
        OnPropertyChanged(nameof(HasOverrides));
        OnRoutingChanged();
        if (_session is null || !CopilotStartChanged)
        {
            _restartCopilot = false;
            return;
        }
        if (IsWorking)
        {
            _restartCopilot = true;
            _conversation.AddNote("Routing changes once this turn ends, when Copilot starts again.");
            return;
        }
        await RestartCopilotAsync();
    }

    /// <summary>
    /// Starts Copilot again, keeping the conversation, for a tier, output style or subagent tools it reads only when it
    /// starts.
    /// </summary>
    /// <param name="afterTurn">The turn whose end asked for it: a turn started since then is running.</param>
    private async Task RestartCopilotAsync(int? afterTurn = null)
    {
        // A message sent while Copilot worked runs next: a restart now would take it with the session.
        if (afterTurn is { } turn && turn != _turnsStarted || Items.OfType<UserMessageItem>().Any(m => m.IsQueued))
        {
            _restartCopilot = true;
            return;
        }
        _restartCopilot = false;
        if (_session is null || !CopilotStartChanged)
        {
            return;
        }
        var reasons = new List<string>();
        if (AutoTier != _launchedAutoTier)
        {
            reasons.Add($"to route by {RoutingName}");
        }
        if (State.OutputStyle != _launchedOutputStyle)
        {
            reasons.Add(State.OutputStyle is { } style ? $"to reply in the {style} style" : "to reply in its own way");
        }
        if (NoCopilotSubagents != _launchedNoSubagents)
        {
            reasons.Add(_launchedNoSubagents ? "to give it its subagent tools back" : "to take its subagent tools away");
        }
        await StopSessionAsync();
        _conversation.AddNote($"Started Copilot again {string.Join(" and ", reasons)}.");
        Status = TabStatus.NotStarted;
        await EnsureStartedAsync();
    }

    // ---- Deventry's output styles (DESIGN.md §18, "GitHub Copilot CLI, through ACP") ------------------------------

    private void UpdateCopilotOutputStyles()
    {
        var current = State.OutputStyle ?? CopilotOutputStyles.Default;
        OutputStyleChoices = [.. CopilotOutputStyles.All.Select(s =>
            new OutputStyleChoice(s.Name, string.Equals(s.Name, current, StringComparison.OrdinalIgnoreCase), s.Description))];
    }

    /// <summary>
    /// Tells Copilot to reply in <paramref name="choice"/>'s style from now on, and the folder's next new Copilot tab too.
    /// Copilot reads its instructions only when it starts, so a running Copilot starts again, keeping the conversation;
    /// one in the middle of a turn, once the turn ends.
    /// </summary>
    private async Task ChooseCopilotOutputStyleAsync(OutputStyleChoice choice)
    {
        var style = CopilotOutputStyles.Find(choice.Name) is { Name: not CopilotOutputStyles.Default } found ? found.Name : null;
        State.OutputStyle = style;
        CopilotOutputStyles.Remember(_services.State, Folder, style);
        _services.SaveState();
        UpdateCopilotOutputStyles();
        var working = _session is not null && IsWorking && style != _launchedOutputStyle;
        _conversation.AddNote($"Output style: {choice.Label}, from the next reply. New Copilot tabs in this folder start with it too."
            + (working ? " Copilot starts again with it once this turn ends." : ""));
        if (_session is null || !CopilotStartChanged)
        {
            _restartCopilot = false;
            return;
        }
        if (IsWorking)
        {
            _restartCopilot = true;
            return;
        }
        await RestartCopilotAsync();
    }

    /// <summary>
    /// Settings or the tab's own turned subagents off, or back on (DESIGN.md §18, "Subagents"). Copilot reads its tools
    /// only when it starts, so a running Copilot starts again, keeping the conversation; one in the middle of a turn, once
    /// the turn ends.
    /// </summary>
    private Task OnCopilotSubagentsChangedAsync()
    {
        if (!IsCopilot || _session is null || NoCopilotSubagents == _launchedNoSubagents)
        {
            return Task.CompletedTask;
        }
        if (IsWorking)
        {
            _restartCopilot = true;
            return Task.CompletedTask;
        }
        return RestartCopilotAsync();
    }

    private void OnRoutingChanged()
    {
        OnPropertyChanged(nameof(IsRouting));
        OnPropertyChanged(nameof(RoutingChoices));
        OnPropertyChanged(nameof(RoutingDefaultLabel));
        OnPropertyChanged(nameof(RoutingDefaultTip));
        OnPropertyChanged(nameof(EffortName));
        OnPropertyChanged(nameof(ModelBadge));
        OnPropertyChanged(nameof(RowDetail));
        OnPropertyChanged(nameof(InfoRows));
    }

    /// <summary>The effort levels and routing tiers Copilot's catalog says changed: the menus follow.</summary>
    internal void OnCopilotCatalogChanged()
    {
        OnPropertyChanged(nameof(Models));
        OnPropertyChanged(nameof(ModelMenu));
        OnPropertyChanged(nameof(EffortLevels));
        OnPropertyChanged(nameof(EffortDefaultLabel));
        OnPropertyChanged(nameof(EffortDefaultTip));
        OnRoutingChanged();
    }

    /// <summary>Copilot switched the session's model or effort, itself or as asked (<c>config_option_update</c>).</summary>
    private void OnCopilotConfigChanged(CopilotConfigChanged changed)
    {
        _services.RememberModels(Agent, _session?.Initialization?.Models);
        if (changed.Model is { } model && model != _modelId)
        {
            _modelId = model;
            ModelName = ModelDisplayName(model) ?? model;
        }
        Effort = changed.Effort;
        OnCopilotCatalogChanged();
    }

    [RelayCommand]
    private async Task StartWithCopilotConfigurationAsync()
    {
        _copilotConfigurationReviewed = true;
        CopilotConfigurationRows = null;
        Status = TabStatus.NotStarted;
        await StartAndSendHeldAsync();
    }

    [RelayCommand]
    private void CancelCopilotConfiguration()
    {
        CopilotConfigurationRows = null;
        TakeBackHeldForAccount();
        Status = TabStatus.NotStarted;
    }

    [RelayCommand]
    private async Task ContinueWithCopilotAccountAsync()
    {
        if (State.SessionId is { } sessionId && _copilotAccountToConfirm is { } account)
        {
            State.ConfirmedCopilotAccount = $"{sessionId}|{account}";
            _services.SaveState();
        }
        CopilotAccountWarningText = null;
        _copilotAccountToConfirm = null;
        Status = TabStatus.NotStarted;
        await StartAndSendHeldAsync();
    }

    [RelayCommand]
    private void CancelCopilotAccount()
    {
        CopilotAccountWarningText = null;
        _copilotAccountToConfirm = null;
        TakeBackHeldForAccount();
        Status = TabStatus.NotStarted;
    }

    private async Task StartCopilotAsync()
    {
        SetSyncToLibrary(false);
        if (_services.CopilotSessions is not { } sessions)
        {
            ErrorMessage = "GitHub Copilot CLI isn't set up";
            Status = TabStatus.Error;
            _conversation.AddNote("Deventry hasn't found GitHub Copilot CLI. Install it, or point Deventry at it, in Settings → Agents → GitHub Copilot; then restart the tab.", NoteKind.Error);
            return;
        }
        if (!Directory.Exists(Folder))
        {
            MarkFolderMissing();
            return;
        }

        ErrorMessage = null;
        Status = TabStatus.Starting;
        var settings = _services.Settings.Copilot;
        var resume = State.SessionId;
        var requestedMode = State.Overrides.PermissionMode ?? (resume is null ? CopilotModes.Normalize(settings.DefaultMode) : null);
        ExpectedPermissionMode = requestedMode;
        try
        {
            if (resume is not null && await AskCopilotAccountAsync(resume, settings))
            {
                return;
            }
            if (!_copilotConfigurationReviewed && await AskCopilotConfigurationAsync())
            {
                return;
            }
            _copilotConfigurationReviewed = false;
            var notes = WithSubagentNote(await Perforce.WithPerforceAsync(
                await ProjectTools.WithNoteAsync(new ClaudeLaunchOptions { WorkingDirectory = Folder }))).AppendSystemPrompt ?? "";
            if (resume is null && State.OutputStyle is null)
            {
                State.OutputStyle = CopilotOutputStyles.ForFolder(_services.State, Folder);
            }
            var outputStyle = State.OutputStyle;
            var instructionsDirectory = await CopilotInstructions.WriteAsync(
                _services.Paths.DataDirectory, Id, CopilotOutputStyles.WithStyle(notes, outputStyle), _closing.Token);
            var environment = await _services.UserEnvironment.GetAsync(_closing.Token) ?? UserEnvironment.Snapshot();
            var customInstructionDirectories = environment.GetValueOrDefault("COPILOT_CUSTOM_INSTRUCTIONS_DIRS");
            var copilotInstructionsDirectories = customInstructionDirectories is { Length: > 0 }
                ? $"{customInstructionDirectories},{instructionsDirectory}"
                : instructionsDirectory;
            var start = new CopilotStartOptions
            {
                WorkingDirectory = Folder,
                Resume = resume,
                Model = State.Overrides.Model ?? (resume is null ? settings.DefaultModel : null),
                Effort = State.Overrides.Effort ?? (resume is null && State.Overrides.Model is null ? settings.DefaultEffort : null),
                Mode = requestedMode,
                CopilotHome = environment.GetValueOrDefault("COPILOT_HOME") is { Length: > 0 } home ? home : _services.CopilotHome,
                ClientVersion = _services.AppVersion.ToString(),
            };
            var environmentOverrides = new Dictionary<string, string?> { ["COPILOT_CUSTOM_INSTRUCTIONS_DIRS"] = copilotInstructionsDirectories };
            var host = CopilotAccountTypes.Host(settings);
            if (settings.AccountType == CopilotAccountTypes.Enterprise && host is null)
            {
                throw new InvalidOperationException("Settings → GitHub Copilot needs your GitHub Enterprise host.");
            }
            CopilotAccountTypes.Apply(environmentOverrides, host);
            // Copilot reads Auto's tier only when it starts, and never keeps it: a resumed session gets it again.
            var autoTier = AutoTier;
            var noSubagents = NoCopilotSubagents;
            var options = new CopilotLaunchOptions
            {
                Start = start,
                EnvironmentOverrides = environmentOverrides,
                AutoTier = autoTier,
                NoSubagents = noSubagents,
                ProtocolLogPath = _services.ProtocolLogPath(FolderName),
            };
            _closing.Token.ThrowIfCancellationRequested();
            var session = await sessions.StartAsync(options, _closing.Token);
            if (_closing.IsCancellationRequested)
            {
                await session.DisposeAsync();
                return;
            }
            session.ShowsElicitations = true;
            var copilotSessionId = session.SessionId ?? throw new InvalidDataException("GitHub Copilot's ACP response didn't include a session id.");
            _session = session;
            _launchedAutoTier = autoTier;
            _launchedOutputStyle = outputStyle;
            _launchedNoSubagents = noSubagents;
            _restartCopilot = false;
            _appliedState = SessionState.Starting;
            _sentSinceStart = false;
            if (resume is null)
            {
                State.CopilotAccountLogin = null;
                State.CopilotAccountHost = null;
                State.ConfirmedCopilotAccount = null;
            }
            State.SessionId = copilotSessionId;
            // ACP can't copy a session, so the tab carries its own on: nothing is left to fork on a later start.
            State.ForkOnNextStart = false;
            State.ResumeAt = null;
            State.ResumeDropsTurn = null;
            State.SessionStartedAt ??= _services.Time.GetUtcNow();
            _services.RememberModels(Agent, session.Initialization?.Models);
            Tasks.Clear();
            ProcessMonitor.AttachTree(session);
            PermissionMode = session.PermissionMode;
            _modelId = session.Model;
            ModelName = ModelDisplayName(_modelId ?? settings.DefaultModel) ?? CurrentModelInfo?.DisplayName;
            Effort = session.Effort;
            OnPropertyChanged(nameof(PermissionModeChoices));
            OnPropertyChanged(nameof(IsAutoModeAvailable));
            OnCopilotCatalogChanged();
            UpdateCopilotOutputStyles();
            // The levels of the models it isn't on, and Auto's tiers, are the catalog's: read once a run.
            _ = _services.LearnCopilotCatalogAsync(Folder, host);
            if (resume is not null)
            {
                var earlier = session.TakeHistory();
                if (!_restoredTranscript)
                {
                    _restoredTranscript = true;
                    using var deferred = Items.DeferNotifications();
                    ReplayTranscriptItems(earlier);
                    ChangedFiles.ChangesRead();
                    if (earlier.Count > 0)
                    {
                        _titleRequested = true;
                        _conversation.AddNote("Resumed.");
                    }
                    else
                    {
                        _conversation.AddNote("Copilot loaded this session but returned no earlier messages.", NoteKind.Warning);
                    }
                }
            }
            Status = TabStatus.Idle;
            _pump = PumpAsync(session);
            _contextRefresh = Context.RefreshUsageAsync(session);
            if (resume is null && State.UserName is not null && settings.RenameSessions)
            {
                _copilotRenameExplicitlyRequested = true;
            }
            SyncClaudeName();
            if (resume is null)
            {
                RememberCopilotAccount(copilotSessionId, host);
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Couldn't start GitHub Copilot: {ex.Message}";
            Status = TabStatus.Error;
            _conversation.AddNote($"Couldn't start GitHub Copilot: {ex.Message}", NoteKind.Error);
            NotifyProcessError($"Couldn't start GitHub Copilot: {ex.Message}");
        }
    }

    private async Task<bool> AskCopilotConfigurationAsync()
    {
        var found = await Task.Run(() => CopilotProjectConfiguration.Review(Folder), _closing.Token);
        if (found.Count == 0)
        {
            return false;
        }
        CopilotConfigurationRows = [.. found.Select(item => new TrustRow(item.Kind, item.Text, item.File))];
        Status = TabStatus.NeedsInput;
        return true;
    }

    private async Task<bool> AskCopilotAccountAsync(string sessionId, CopilotSettings settings)
    {
        if (State.CopilotAccountLogin is null && State.CopilotAccountHost is null
            || _services.CopilotAuth is not { } auth)
        {
            return false;
        }
        var expectedHost = State.CopilotAccountHost;
        var expectedLogin = State.CopilotAccountLogin;
        try
        {
            var current = await Task.Run(
                () => auth.GetAccountAsync(Folder, includeModels: false, CopilotAccountTypes.Host(settings), _closing.Token), _closing.Token);
            if (!current.SignedIn)
            {
                return false;
            }
            var currentHost = current.Host ?? CopilotAccountTypes.Host(settings);
            if (!CopilotAccountDiffers(expectedLogin, expectedHost, current.Login, currentHost))
            {
                return false;
            }
            var key = CopilotAccountKey(current.Login, currentHost);
            if (State.ConfirmedCopilotAccount == $"{sessionId}|{key}")
            {
                return false;
            }
            _copilotAccountToConfirm = key;
            CopilotAccountWarningText = $"This Copilot session started as {AccountLabel(expectedLogin, expectedHost)}. "
                + $"You're now signed in as {AccountLabel(current.Login, currentHost)}. Continuing sends the entire earlier conversation "
                + "to this account and its organization.";
            Status = TabStatus.NeedsInput;
            return true;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            _conversation.AddNote($"Couldn't verify the Copilot account before resuming: {ex.Message}", NoteKind.Error);
            return false;
        }
    }

    private static bool CopilotAccountDiffers(string? oldLogin, string? oldHost, string? newLogin, string? newHost)
    {
        var normalizedOldHost = NormalizeCopilotHost(oldHost);
        var normalizedNewHost = NormalizeCopilotHost(newHost);
        if (normalizedOldHost is not null && normalizedNewHost is not null
            && !string.Equals(normalizedOldHost, normalizedNewHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return oldLogin is { Length: > 0 } && newLogin is { Length: > 0 }
            && !string.Equals(oldLogin, newLogin, StringComparison.OrdinalIgnoreCase);
    }

    private static string CopilotAccountKey(string? login, string? host) =>
        $"{NormalizeCopilotHost(host) ?? ""}|{login?.Trim().ToLowerInvariant() ?? ""}";

    private static string? NormalizeCopilotHost(string? host) =>
        Uri.TryCreate(host, UriKind.Absolute, out var uri) ? uri.Host : host?.Trim().TrimEnd('/').ToLowerInvariant();

    private static string AccountLabel(string? login, string? host) =>
        $"{(string.IsNullOrWhiteSpace(login) ? "an unknown GitHub account" : login)}{(NormalizeCopilotHost(host) is { } domain && domain != "github.com" ? $" on {domain}" : "")}";

    private void RememberCopilotAccount(string sessionId, string? host)
    {
        if (_services.CopilotAuth is not { } auth)
        {
            return;
        }
        _ = RememberCopilotAccountAsync(auth, sessionId, host);
    }

    private async Task RememberCopilotAccountAsync(CopilotAuth auth, string sessionId, string? host)
    {
        try
        {
            var account = await Task.Run(() => auth.GetAccountAsync(Folder, includeModels: false, host, _closing.Token), _closing.Token);
            _services.UseCopilotAccount(account);
            if (!account.SignedIn || account.Login is null && account.Host is null)
            {
                return;
            }
            _services.Dispatcher.Post(() =>
            {
                if (State.SessionId != sessionId || _closing.IsCancellationRequested)
                {
                    return;
                }
                State.CopilotAccountLogin = account.Login;
                State.CopilotAccountHost = account.Host ?? host;
                _services.SaveState();
            });
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            _services.Dispatcher.Post(() =>
            {
                if (State.SessionId == sessionId && !_closing.IsCancellationRequested)
                {
                    _conversation.AddNote($"Couldn't record the signed-in Copilot account for future resume checks: {ex.Message}", NoteKind.Error);
                }
            });
        }
    }
}
