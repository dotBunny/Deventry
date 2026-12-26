namespace Deventry.Core.Remote;

/// <summary>What became of something a client asked the desk to do: done, or why not, in words to show.</summary>
/// <param name="TabId">The tab it was done in, for a tab it opened.</param>
/// <param name="Reason">Why it wasn't done, or for one done, what was left out: a file Claude can't read.</param>
public sealed record RemoteResult(bool Done, string? Reason = null, string? TabId = null)
{
    public static RemoteResult Ok { get; } = new(true);

    public static RemoteResult No(string reason) => new(false, reason);
}

/// <summary>How much of what happened a client's messages say (Settings → Remote clients → <b>What they say</b>).</summary>
public enum RemoteDetail
{
    /// <summary>The replies, commands, paths and files, as the desk shows them.</summary>
    Everything,

    /// <summary>Only the tab's name and what happened: "Grappling hook needs you."</summary>
    JustWhatHappened,
}

/// <summary>Which tabs' messages clients send (Settings → Remote clients → <b>Notification</b>).</summary>
public enum RemoteWhichTabs
{
    /// <summary>Every tab's, as <b>When</b> says. The default.</summary>
    Every,

    /// <summary>
    /// Only the tabs the user chose to watch, from the composer's bell or <c>/watch</c>: theirs whether or not the user is
    /// away, and no other tab's.
    /// </summary>
    Chosen,
}

/// <summary>
/// What Deventry offers a remote client, and all a client can reach (DESIGN.md §18, "Remote clients"): the tabs as
/// snapshots, what can be done to them, and what happens at the desk. The App implements it over the shell's tabs; a
/// client never touches a tab, a session or Claude Code. Every method may be called from any thread, and the desk
/// checks what a client may do (<see cref="RemoteAccess"/>), so every client follows the same rule.
/// </summary>
public interface IRemoteDesk
{
    /// <summary>This machine's name, as Settings → Sessions gives it: "DESK".</summary>
    string MachineName { get; }

    /// <summary>What remote clients may do, as Settings → Remote clients says.</summary>
    RemoteAccessLevel Access { get; }

    /// <summary>Clients may open new tabs (<b>Open new tabs</b>).</summary>
    bool CanOpenTabs { get; }

    /// <summary>How much the messages say.</summary>
    RemoteDetail Detail { get; }

    /// <summary>Which tabs send messages: every tab, or only those the user watches (<see cref="RemoteTab.IsWatched"/>).</summary>
    RemoteWhichTabs WhichTabs { get; }

    /// <summary>
    /// While it's later than now, clients send no messages but answers to what the user did from them (<c>/quiet</c>,
    /// and the header's <b>Quiet for an hour</b>); null when they do. One for every client.
    /// </summary>
    DateTimeOffset? QuietUntil { get; }

    /// <summary>Holds messages until <paramref name="until"/>, or lets them go again with null.</summary>
    void SetQuiet(DateTimeOffset? until);

    /// <summary>
    /// The client of <paramref name="kind"/> sends the images, videos and sounds Claude makes as they show in a tab's Media
    /// window, as its page in Settings says (<b>Send the media Claude makes</b>, off by default); never while
    /// <see cref="Detail"/> is just what happened.
    /// </summary>
    bool SendsImages(string kind);

    /// <summary>
    /// The client of <paramref name="kind"/> sends those Claude reads too (<b>Send the media Claude reads</b>, off by
    /// default), such as an image another program wrote; never while <see cref="Detail"/> is just what happened.
    /// </summary>
    bool SendsReadImages(string kind);

    /// <summary>
    /// The client of <paramref name="kind"/> sends each block of the agent's thinking as it's done, silently, as its page
    /// in Settings says (<b>Send Claude's thinking</b>, off by default); never while <see cref="Detail"/> is just what
    /// happened.
    /// </summary>
    bool SendsThinking(string kind);

    /// <summary>
    /// The client of <paramref name="kind"/> holds an image or file sent with no words for the next message, as its page
    /// in Settings says (<b>Hold an image or file sent on its own</b>, on by default).
    /// </summary>
    bool HoldsAttachments(string kind);

    /// <summary>Something happened. Raised on the UI thread: handlers queue their work and return.</summary>
    event Action<RemoteEvent>? EventRaised;

    /// <summary>The tabs, in the sidebar's order.</summary>
    Task<IReadOnlyList<RemoteTab>> GetTabsAsync(CancellationToken cancellationToken = default);

    /// <summary>Sends <paramref name="text"/> to a tab, as typing it at the desk would, from <paramref name="client"/> ("Telegram").</summary>
    /// <param name="attachments">Images and files sent with it (DESIGN.md §18, "Attachments from a client"); none for words alone.</param>
    Task<RemoteResult> SendAsync(string tabId, string text, IReadOnlyList<RemoteAttachment> attachments, string client, CancellationToken cancellationToken = default);

    /// <summary>Stops the tab's agent, as its <b>Stop</b> does.</summary>
    Task<RemoteResult> StopAsync(string tabId, string client, CancellationToken cancellationToken = default);

    /// <summary>Answers a waiting prompt with one of its options, and the user's words when the option takes them.</summary>
    Task<RemoteResult> AnswerAsync(string tabId, string promptId, string optionId, string? text, string client, CancellationToken cancellationToken = default);

    /// <summary>Starts a tab that stopped or exited again.</summary>
    Task<RemoteResult> RestartAsync(string tabId, string client, CancellationToken cancellationToken = default);

    /// <summary>
    /// Watches a tab, so its messages come while <see cref="WhichTabs"/> is <see cref="RemoteWhichTabs.Chosen"/>, or stops
    /// watching it, as the composer's bell does. Any client may, whatever <see cref="Access"/> says: it only chooses messages.
    /// </summary>
    Task<RemoteResult> WatchAsync(string tabId, bool watch, CancellationToken cancellationToken = default);

    /// <summary>The tab's last reply, in full; null when it has none or is gone.</summary>
    Task<RemoteReply?> GetLastReplyAsync(string tabId, CancellationToken cancellationToken = default);

    /// <summary>The files the tab's session changed; null when the tab is gone.</summary>
    Task<IReadOnlyList<RemoteFileChange>?> GetChangedFilesAsync(string tabId, CancellationToken cancellationToken = default);

    /// <summary>The plan's usage and the accounts' spend today.</summary>
    Task<RemoteUsage> GetUsageAsync(CancellationToken cancellationToken = default);

    /// <summary>The favorite folders, then the recent ones, for opening a tab in.</summary>
    Task<IReadOnlyList<RemoteFolder>> GetFoldersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The agents a tab in <paramref name="folder"/> can start with, the folder's usual first: each that's ready, as the
    /// new tab picker offers them (DESIGN.md §18, "Agents side by side").
    /// </summary>
    Task<IReadOnlyList<RemoteAgent>> GetAgentsAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>Opens a tab in <paramref name="folder"/>, as the folder picker does; its id is the result's.</summary>
    /// <param name="agent">The kind of agent it starts, which becomes the folder's usual; null for the folder's usual.</param>
    Task<RemoteResult> OpenTabAsync(string folder, string client, string? agent = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels shutting the computer down or putting it to sleep once Claude is done (DESIGN.md §9, "When Claude is
    /// done"). At every level of <see cref="Access"/>: it only keeps the computer on.
    /// </summary>
    Task<RemoteResult> CancelWhenDoneAsync(string client, CancellationToken cancellationToken = default);
}
