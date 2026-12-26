using Deventry.Core.Remote;

namespace Deventry.Core.Tests.Remote;

/// <summary>A desk with tabs the test sets, which keeps what clients ask of it and answers as the test says.</summary>
internal sealed class FakeRemoteDesk : IRemoteDesk
{
    private readonly Lock _lock = new();

    public string MachineName { get; set; } = "DESK";

    public RemoteAccessLevel Access { get; set; } = RemoteAccessLevel.Full;

    public bool CanOpenTabs { get; set; }

    public RemoteDetail Detail { get; set; } = RemoteDetail.Everything;

    public RemoteWhichTabs WhichTabs { get; set; } = RemoteWhichTabs.Every;

    public DateTimeOffset? QuietUntil { get; set; }

    public void SetQuiet(DateTimeOffset? until) => QuietUntil = until;

    /// <summary>The kinds of client that send a turn's images.</summary>
    public HashSet<string> SendImages { get; } = [];

    public bool SendsImages(string kind) => SendImages.Contains(kind) && Detail == RemoteDetail.Everything;

    public HashSet<string> SendReadImages { get; } = [];

    public bool SendsReadImages(string kind) => SendReadImages.Contains(kind) && Detail == RemoteDetail.Everything;

    /// <summary>The kinds of client that send the agent's thinking.</summary>
    public HashSet<string> SendThinking { get; } = [];

    public bool SendsThinking(string kind) => SendThinking.Contains(kind) && Detail == RemoteDetail.Everything;

    public List<RemoteTab> Tabs { get; set; } = [];

    public RemoteReply? LastReply { get; set; }

    public IReadOnlyList<RemoteFileChange> ChangedFiles { get; set; } = [];

    public RemoteUsage Usage { get; set; } = RemoteUsage.None;

    public IReadOnlyList<RemoteFolder> Folders { get; set; } = [];

    /// <summary>What an answer, a message or a stop returns; done by default.</summary>
    public RemoteResult Result { get; set; } = RemoteResult.Ok;

    public List<string> Calls { get; } = [];

    public IReadOnlyList<string> CallsCopy()
    {
        lock (_lock)
        {
            return [.. Calls];
        }
    }

    public event Action<RemoteEvent>? EventRaised;

    public void Raise(RemoteEvent raised) => EventRaised?.Invoke(raised);

    public bool HasListener => EventRaised is not null;

    private Task<RemoteResult> Record(string call)
    {
        lock (_lock)
        {
            Calls.Add(call);
        }
        return Task.FromResult(Result);
    }

    public Task<IReadOnlyList<RemoteTab>> GetTabsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<RemoteTab>>([.. Tabs]);

    public Task<RemoteResult> SendAsync(string tabId, string text, IReadOnlyList<RemoteAttachment> attachments, string client, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            Sent.Add((tabId, text, attachments));
        }
        return Record(attachments.Count == 0 ? $"send {tabId} {text} ({client})" : $"send {tabId} {text} ({client}) with {string.Join(", ", attachments.Select(a => a.Name))}");
    }

    /// <summary>What was sent to tabs, with the files that went with it.</summary>
    public List<(string TabId, string Text, IReadOnlyList<RemoteAttachment> Attachments)> Sent { get; } = [];

    /// <summary>The clients that don't hold an image or file sent on its own: none by default, as Settings has it.</summary>
    public HashSet<string> NoHold { get; } = [];

    public bool HoldsAttachments(string kind) => !NoHold.Contains(kind);

    public Task<RemoteResult> StopAsync(string tabId, string client, CancellationToken cancellationToken = default) => Record($"stop {tabId}");

    public Task<RemoteResult> AnswerAsync(string tabId, string promptId, string optionId, string? text, string client, CancellationToken cancellationToken = default) =>
        Record(text is null ? $"answer {tabId} {promptId} {optionId}" : $"answer {tabId} {promptId} {optionId}: {text}");

    public Task<RemoteResult> RestartAsync(string tabId, string client, CancellationToken cancellationToken = default) => Record($"restart {tabId}");

    /// <summary>Records the call, and watches the tab, or stops, as the desk would.</summary>
    public Task<RemoteResult> WatchAsync(string tabId, bool watch, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            Tabs = [.. Tabs.Select(t => t.Id == tabId ? t with { IsWatched = watch } : t)];
        }
        return Record(watch ? $"watch {tabId}" : $"unwatch {tabId}");
    }

    public Task<RemoteReply?> GetLastReplyAsync(string tabId, CancellationToken cancellationToken = default) => Task.FromResult(LastReply);

    public Task<IReadOnlyList<RemoteFileChange>?> GetChangedFilesAsync(string tabId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<RemoteFileChange>?>(ChangedFiles);

    public Task<RemoteUsage> GetUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult(Usage);

    public Task<IReadOnlyList<RemoteFolder>> GetFoldersAsync(CancellationToken cancellationToken = default) => Task.FromResult(Folders);

    /// <summary>The agents a tab can start with, the folder's usual first: none by default, as with one agent ready.</summary>
    public IReadOnlyList<RemoteAgent> Agents { get; set; } = [];

    public Task<IReadOnlyList<RemoteAgent>> GetAgentsAsync(string folder, CancellationToken cancellationToken = default) => Task.FromResult(Agents);

    public async Task<RemoteResult> OpenTabAsync(string folder, string client, string? agent = null, CancellationToken cancellationToken = default)
    {
        await Record(agent is null ? $"open {folder}" : $"open {folder} with {agent}");
        return Result.Done ? Result with { TabId = Tabs.FirstOrDefault()?.Id } : Result;
    }

    public Task<RemoteResult> CancelWhenDoneAsync(string client, CancellationToken cancellationToken = default) => Record($"cancel when done ({client})");

    public static RemoteTab Tab(string id, string name, RemoteTabStatus status = RemoteTabStatus.Idle, RemotePrompt? prompt = null) => new()
    {
        Id = id,
        Name = name,
        Project = "Game",
        Branch = "main",
        Status = status,
        Prompt = prompt,
    };

    public static RemotePrompt Command(string id = "p1", string command = "npm test") => new()
    {
        Id = id,
        Kind = RemotePromptKind.Command,
        Title = "Allow this command?",
        About = command,
        Options =
        [
            new RemoteOption(RemotePrompt.OptionIds.Allow, "Allow", IsDefault: true),
            new RemoteOption(RemotePrompt.OptionIds.Deny, "Deny"),
            new RemoteOption(RemotePrompt.OptionIds.DenyWithMessage, "Deny with a message…", TakesText: true),
        ],
    };
}
