using System.Globalization;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Agents;
using Deventry.Core.Agents;
using Deventry.Core.Development;
using Deventry.Core.Sessions;
using Deventry.Core.Transcripts;

namespace Deventry.App.ViewModels;

/// <summary>
/// Claude Code's part of a tab's start (DESIGN.md §13, "Integration with Claude Code"), which is one for every agent
/// (<c>TabViewModel.Start.cs</c>): what it asks first, its starting mode, environment, account and options, and what it
/// does once its <c>claude</c> has started.
/// </summary>
public partial class TabViewModel
{
    /// <summary>The mode the tab or Settings chose for this start; null leaves the one Claude Code's settings start in.</summary>
    private string? _claudeChosenMode;

    /// <summary>
    /// Whether to carry a session on under another account (DESIGN.md §4, "Accounts"). False until it's answered. Trusting
    /// the folder is asked for every agent, after this (DESIGN.md §7, "Folder trust").
    /// </summary>
    internal Task<bool> PrepareClaudeCodeStartAsync(AgentStart start) =>
        Task.FromResult(!(start.Resume is not null && AskOtherAccount(State.SessionId)));

    /// <summary>
    /// The launch, with what only Claude Code reads: its starting mode from its settings files, its environment, the
    /// tab's account and local server, and its options (<see cref="ClaudeLaunchOptions"/>).
    /// </summary>
    internal async Task<AgentLaunch> ClaudeCodeLaunchAsync(AgentLaunch launch, AgentStart start)
    {
        var restoredUsage = ReadRestoredUsageAsync(start.Resume);
        var settings = _services.Settings;
        // With no mode chosen, a tab starts in auto mode as a terminal session would, where Claude Code's settings allow;
        // claude -p alone starts in Manual. A resumed session is switched once it has started instead, so it can come back
        // in plan mode (DESIGN.md §7, "Starting mode").
        var chosenMode = _claudeChosenMode = State.Overrides.PermissionMode ?? settings.Agents.ClaudeCode().NewTabs.Mode;
        var settingsFolder = State.WithoutProjectSettings ? null : Folder;
        var starting = _startingMode = await Task.Run(() => _services.ReadStartingPermissionMode(settingsFolder));
        ShowStartingMode();
        var environment = new Dictionary<string, string?>(_services.ClaudeVariables);
        if (_carryOnInterruptedTurn && start.Resume is not null)
        {
            // Only after Deventry's own restart, and only once: Claude Code re-runs the turn without the user.
            environment["CLAUDE_CODE_RESUME_INTERRUPTED_TURN"] = "1";
            environment["CLAUDE_CODE_RESUME_INTERRUPTED_TURN_MAX_AGE_MS"] = ((long)RestartSnapshot.MaxAge.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        }
        _carryOnInterruptedTurn = false;
        if (settings.Agents.ClaudeCode().KeepFileCheckpoints)
        {
            // Copies of files before Claude changes them, so a prompt's changes can be put back (DESIGN.md §5).
            environment["CLAUDE_CODE_ENABLE_SDK_FILE_CHECKPOINTING"] = "true";
        }
        if (settings.Agents.ClaudeCode().GiveClaudeTaskList)
        {
            // The task-tracking tools on every model: Claude Code gives them only older ones (DESIGN.md §5, "Tasks").
            environment["CLAUDE_CODE_ENABLE_TODO_TOOLS"] = "1";
        }
        // An account's settings choose its provider, or none, over Claude Code's own settings and the environment, and its
        // key comes from Deventry's key helper, or for some providers' keys in the environment (DESIGN.md §4, "Accounts").
        // An Ollama or llama.cpp account's server answers, started if the account says to, with its model loaded (DESIGN.md
        // §18, "Ollama and llama.cpp accounts").
        await PrepareLocalServerAsync(_closing.Token);
        var accountLaunch = await _services.Accounts.LaunchForAsync(Account);
        foreach (var (name, value) in accountLaunch?.Environment ?? new Dictionary<string, string?>())
        {
            environment[name] = value;
        }
        if (accountLaunch?.KeyVariable is { } keyVariable)
        {
            await NoteKeyTakenOverAsync(keyVariable, settingsFolder);
        }
        var chat = IsChat ? ChatToolsInUse : null;
        if (chat is not null)
        {
            foreach (var (name, value) in Core.Chats.ChatTools.Environment(chat))
            {
                environment[name] = value;
            }
        }
        var resumeAt = start.Resume is null ? null : State.ResumeAt;
        if (State.NewWorktree is not null)
        {
            await NoteWhetherWorktreeExistsAsync();
        }
        var own = new ClaudeLaunchOptions
        {
            WorkingDirectory = Folder,
            // Each prompt comes back with its id, the point to rewind or branch from; hook runs come as messages.
            ReplayUserMessages = true,
            IncludeHookEvents = true,
            // MCP servers' requests for input are cards in the conversation, including ones as the servers connect.
            ShowsElicitations = true,
            // So the first turn of a resumed or forked session counts only what it spends (DESIGN.md §6).
            RestoredUsage = await restoredUsage,
            // Chosen when asked about the folder's own configuration (DESIGN.md §7, "Folder trust").
            SettingSources = State.WithoutProjectSettings ? "user" : null,
            Settings = accountLaunch?.Settings,
            // Claude's models mean nothing to a local server: no fallback to one.
            FallbackModel = IsOnLocalModel ? null : settings.Agents.ClaudeCode().FallbackModel,
            AgentProgressSummaries = settings.Agents.ClaudeCode().SubagentProgressSummaries,
            // The next prompt Claude Code predicts, which the empty composer shows (DESIGN.md §5, "Prompt suggestions").
            PromptSuggestions = settings.Agents.ClaudeCode().PromptSuggestions,
            // A worktree tab's first start makes its worktree, or opens it again (DESIGN.md §4, "Worktree tabs").
            Worktree = State.NewWorktree,
            DisallowedTools = accountLaunch?.DisallowedTools ?? [],
            // A plain chat starts with as little as it needs (DESIGN.md §4, "Chats").
            Plain = chat is not null && chat != Core.Chats.ChatTools.Full,
            SystemPrompt = chat is null ? null : Core.Chats.ChatTools.SystemPrompt(chat),
            Tools = chat is null ? null : Core.Chats.ChatTools.BuiltIn(chat),
            AllowedTools = chat is null ? [] : Core.Chats.ChatTools.BuiltIn(chat) ?? [],
            AdditionalArguments = settings.Advanced.ExtraArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries),
        };
        return launch with
        {
            ResumeAt = resumeAt,
            ResumeDropsTurn = resumeAt is null ? null : State.ResumeDropsTurn,
            // Claude Code's new tabs take Settings' model and effort as they stand: it lists its models only once a session has started.
            Model = accountLaunch?.Model is { } localModel ? LocalModelToStart(localModel) : State.Overrides.Model ?? settings.Agents.ClaudeCode().NewTabs.Model,
            Effort = IsOnLocalModel ? null : State.Overrides.Effort ?? settings.Agents.ClaudeCode().NewTabs.Effort,
            Mode = chosenMode ?? (start.Resume is null ? starting.LaunchMode : null),
            // The presence file, among others: no pushes to the phone while Deventry is in front (DESIGN.md §10).
            Environment = environment,
            Extensions = [.. launch.Extensions, own],
        };
    }

    /// <summary>
    /// Once its <c>claude</c> has started: the name and variables it started with, the library's check, what it reads
    /// beside the session (spinner verbs, the prompt cache's configuration, the task list), the account it says, its
    /// version, its model and effort, Ultracode and output styles, and the auto mode a resumed session goes back to.
    /// </summary>
    internal async Task ClaudeCodeStartedAsync(IAgentSession session, AgentLaunch launch, AgentStart start)
    {
        var options = ClaudeCodeSessionStarter.Options(launch);
        LibraryCheckTicker.Run(State.SyncToLibrary);
        _claudeName = options.Name;
        _claudeVariables = options.EnvironmentOverrides;
        _services.LiveSessions.Refresh();
        _ = LoadSpinnerVerbsAsync();
        _ = LoadPromptCacheConfigAsync();
        _ = LoadTaskListAsync();
        CheckAccountProvider(session.Initialization?.Account.ApiProvider);
        if (Account is null && session.Initialization?.Account is { } signedIn)
        {
            _services.UseClaudeAccount(signedIn);
        }
        // The installed version is what just started; system/init confirms it with the first turn.
        SetRunningVersion(_services.InstalledClaudeVersion);
        var settings = _services.Settings.Agents.ClaudeCode();
        Effort = IsOnLocalModel ? null : State.Overrides.Effort ?? settings.NewTabs.Effort;
        _modelId = session.Model ?? State.Overrides.Model;
        ModelName = ModelDisplayName(_modelId ?? settings.NewTabs.Model) ?? CurrentModelInfo?.DisplayName;
        if (State.Ultracode && session is IHasUltracode ultracode)
        {
            await ApplyUltracodeAsync(ultracode, on: true);
        }
        UpdateOutputStyles(session.Initialization);
        if (_claudeChosenMode is null && start.Resume is not null && _startingMode?.LaunchMode is { } launchMode
            && session.PermissionMode == PermissionModeInfo.Manual && IsAutoModeAvailable)
        {
            await SwitchModeQuietlyAsync(session, launchMode);
        }
    }

    /// <summary>A start that failed for a sign-in: the tab waits for it, and starts once signed in (DESIGN.md §11).</summary>
    internal bool ExplainClaudeCodeStartFailure(Exception exception)
    {
        if (!Core.Auth.SignInErrors.IsSignInFailure(exception))
        {
            return false;
        }
        OnStartFailedForSignIn(exception);
        return true;
    }

    /// <summary>
    /// The running totals the session's transcript saved, which Claude Code starts a resumed or forked process from
    /// (DESIGN.md §6, "Usage history"). None for a new session, or when there's no transcript here to read.
    /// </summary>
    /// <param name="resume">What the start resumes: the session's id, or its local working copy.</param>
    private async Task<IReadOnlyList<ModelUsageTotals>> ReadRestoredUsageAsync(string? resume)
    {
        if (resume is null)
        {
            return [];
        }
        var transcript = Path.IsPathRooted(resume) && File.Exists(resume) ? resume : _services.Library.FindTranscript(resume, State.TranscriptPath);
        return transcript is null ? [] : await CostState.ReadAllAsync(transcript);
    }
}
