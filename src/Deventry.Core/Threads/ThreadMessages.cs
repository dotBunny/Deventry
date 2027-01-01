using System.Text;

namespace Deventry.Core.Threads;

/// <summary>How a sub-thread's work for its thread ended (DESIGN.md §18, "Threads").</summary>
public enum SubThreadOutcome
{
    Finished,
    Stopped,
    Failed,
    Closed,
    Detached,

    /// <summary>The user didn't let the thread's message go, after the thread had stopped waiting to hear.</summary>
    NotSent,
}

/// <summary>One sub-thread's part of the report a thread gets once its sub-threads have finished.</summary>
/// <param name="Name">The sub-thread's name, as the thread knows it.</param>
/// <param name="Reply">Its last reply, if it gave one.</param>
/// <param name="Error">Why it failed, for <see cref="SubThreadOutcome.Failed"/>.</param>
public sealed record SubThreadReport(string Name, SubThreadOutcome Outcome, string? Reply, string? Error = null);

/// <summary>
/// What Deventry tells Claude about threads (DESIGN.md §18, "Threads"): the note on a thread's next message, the
/// answers its <c>SendMessage</c> calls get, the message a sub-thread receives and the report that comes back.
/// </summary>
public static class ThreadMessages
{
    /// <summary>
    /// Deventry's own tool for a thread's messages to its sub-threads, for an agent without one of its own (Codex): given
    /// as a client tool at the session's start, which the agent keeps with the session (DESIGN.md §18, "Threads").
    /// </summary>
    public const string ToolName = "deventry_send_message";

    /// <summary>What the agent is told the tool does.</summary>
    public const string ToolDescription =
        "Hand work to one of this thread's sub-threads: another Deventry tab, each a session of its own, which Deventry names. "
        + "Deventry delivers the message as that tab's next turn, and sends you every sub-thread's result in one message once they've all finished. "
        + "Use it only when Deventry has said this tab is a thread.";

    /// <summary>The tool's parameters, as a JSON schema: <c>to</c>, the sub-thread, and <c>message</c>.</summary>
    public static System.Text.Json.Nodes.JsonObject ToolParameters() => new()
    {
        ["type"] = "object",
        ["properties"] = new System.Text.Json.Nodes.JsonObject
        {
            ["to"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "string", ["description"] = "The sub-thread's name, as Deventry gave it." },
            ["message"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "string", ["description"] = "The work to hand over, complete enough to do without asking." },
        },
        ["required"] = new System.Text.Json.Nodes.JsonArray("to", "message"),
        ["additionalProperties"] = false,
    };

    /// <summary>How long a reply in a report can be: the rest is in the sub-thread's tab.</summary>
    public const int MaxReplyLength = 20_000;

    /// <summary>How long a send waits for the user's answer when the thread asks first.</summary>
    public static readonly TimeSpan ApprovalWindow = TimeSpan.FromMinutes(10);

    /// <summary>The note on a thread's next message, after it became one or its sub-threads changed.</summary>
    /// <param name="tool">The tool that sends to a sub-thread, as the thread's agent knows it: Claude Code's SendMessage, Codex's deventry_send_message.</param>
    public static string Note(IReadOnlyList<string> subThreads, string tool = SendMessageCall.ToolName)
    {
        if (subThreads.Count == 0)
        {
            return "[Deventry] This tab is now a thread, which can hand work to sessions in other tabs: its sub-threads. "
                + "It has none yet; the user assigns them.";
        }
        var names = string.Join(", ", subThreads.Select(n => $"\"{n}\""));
        return $"[Deventry] This tab is a thread. Its sub-threads are other tabs, each a session of its own: {names}. "
            + $"To give one work, call {tool} with its name as `to`. Deventry delivers it, as that tab's next turn if it's busy. "
            + "When every sub-thread you messaged has finished, Deventry sends you their results in one message, "
            + "so don't wait, poll or ask to be told: end your turn once you've handed out the work. "
            + "The user can see and steer each sub-thread, and answers its permission prompts and questions.";
    }

    /// <summary>The note on a former thread's next message.</summary>
    public const string NoLongerAThread =
        "[Deventry] This tab is no longer a thread: it has no sub-threads, and SendMessage reaches other sessions as usual.";

    /// <summary>The note on a former thread's next message, for an agent whose only way to send is Deventry's own tool.</summary>
    public static string NoLongerAThreadFor(string tool) => tool == SendMessageCall.ToolName
        ? NoLongerAThread
        : $"[Deventry] This tab is no longer a thread: it has no sub-threads, so there's no one to send {tool} to.";

    /// <summary>Whether a note is one a thread gets as it stops being one.</summary>
    public static bool IsNoLongerAThread(string? note) =>
        note is not null && note.StartsWith("[Deventry] This tab is no longer a thread", StringComparison.Ordinal);

    /// <summary>What Deventry's own tool answers a tab that isn't a thread, or a name that isn't a sub-thread's.</summary>
    public static string NoSuchSubThread(string to, IReadOnlyList<string> subThreads) => subThreads.Count == 0
        ? $"Not sent: this tab isn't a thread with sub-threads, so there's no \"{to}\" to send to."
        : $"Not sent: \"{to}\" isn't one of this thread's sub-threads, which are {string.Join(", ", subThreads.Select(n => $"\"{n}\""))}.";

    /// <summary>
    /// The answer to a <c>SendMessage</c> Deventry delivered itself. Claude Code shows the hook's answer as a refusal,
    /// so it says plainly that the message went.
    /// </summary>
    /// <param name="waits">The sub-thread is busy, so the message waits for its turn to end.</param>
    /// <param name="readsAsError">The answer is a hook's refusal, which Claude Code shows as an error: it says the message went anyway.</param>
    public static string Delivered(string name, bool waits, bool readsAsError = true) =>
        (waits
            ? $"{DeliveredStart} \"{name}\". It's busy, so the message waits there and starts its next turn once the current one ends."
            : $"{DeliveredStart} \"{name}\", where it starts the next turn.")
        + (readsAsError ? " It went, although this reads as an error: don't send it again." : " Don't send it again.")
        + " When every sub-thread you've messaged has finished, "
        + "Deventry sends you their results in one message, so there's no need to wait, poll or ask to be told.";

    /// <summary>The answer to a call that only asked to be told when a sub-thread is idle.</summary>
    public static string NoSubscriptionNeeded(string name) =>
        $"Nothing was sent. \"{name}\" is one of this thread's sub-threads: Deventry sends you its result when it finishes the work you gave it, "
        + "so there's no need to ask to be told.";

    /// <summary>The answer when the user didn't let the message go.</summary>
    public static string Declined(string name) =>
        $"Not sent: the user chose not to send this message to \"{name}\". Don't send it again unless they ask you to.";

    /// <summary>The answer when the user didn't say within <see cref="ApprovalWindow"/>.</summary>
    public static string NotAnswered(string name) =>
        $"Not sent: the user didn't say whether to send this message to \"{name}\" within {ApprovalWindow.TotalMinutes:0} minutes.";

    /// <summary>
    /// The answer when the user hasn't said yet and the agent can't wait any longer, as some agents' tools have a time limit:
    /// the message still goes once they let it.
    /// </summary>
    public static string StillAsking(string name) =>
        $"{StillAskingStart} whether to send this message to \"{name}\". Deventry keeps asking them: it delivers the message if they say yes, and tells you if they say no. "
        + "Don't send it again, and don't wait or poll: carry on, or end your turn.";

    /// <summary>The answer when the sub-thread left the thread, or closed, while the user was asked.</summary>
    public static string Gone(string name) => $"Not sent: \"{name}\" is no longer one of this thread's sub-threads.";

    /// <summary>
    /// Whether a <c>SendMessage</c> result is Deventry's answer for a message that went, or that didn't need to: the
    /// thread's tool row shows it as done, not failed.
    /// </summary>
    public static bool IsDeliveryAnswer(string? text) =>
        text is not null && (text.StartsWith(DeliveredStart, StringComparison.Ordinal)
            || text.StartsWith(StillAskingStart, StringComparison.Ordinal)
            || text.StartsWith("Nothing was sent. ", StringComparison.Ordinal)
            // FromClaudette: as Claudette said it, in sessions History reopens.
            || FromClaudette.ClaudetteThreads.IsDeliveryAnswer(text));

    private const string DeliveredStart = "Deventry delivered this message to the sub-thread";

    private const string StillAskingStart = "Waiting for the user, who hasn't said yet";

    /// <summary>What a sub-thread receives: the thread's message, saying who it's from and where the answer goes.</summary>
    public static string ForSubThread(string thread, string message) =>
        $"Message from the thread \"{thread}\", the tab coordinating this work. When you finish, Deventry gives it your final reply, "
        + $"so answer here rather than messaging it.\n\n{message}";

    /// <summary>The report a thread gets once every sub-thread it messaged has finished: their outcomes and last replies.</summary>
    public static string Report(IReadOnlyList<SubThreadReport> reports)
    {
        var text = new StringBuilder(reports.All(r => r.Outcome == SubThreadOutcome.NotSent)
            ? "[Deventry] The user has said about the message that was waiting for them."
            : reports.Count == 1
            ? "[Deventry] Your sub-thread has finished the work you sent it."
            : "[Deventry] Your sub-threads have finished the work you sent them.");
        foreach (var report in reports)
        {
            text.Append("\n\n## ").Append(report.Name).Append("\n\n");
            text.Append(report.Outcome switch
            {
                SubThreadOutcome.Finished => "Finished.",
                SubThreadOutcome.Stopped => "Stopped by the user before it finished.",
                SubThreadOutcome.Failed => report.Error is { Length: > 0 } error ? $"Ended with an error: {error}" : "Ended with an error.",
                SubThreadOutcome.Closed => "Its tab was closed before it finished.",
                SubThreadOutcome.NotSent => "Not sent: the user chose not to send it your message. Don't send it again unless they ask you to.",
                _ => "It was taken off this thread before it finished.",
            });
            if (report.Reply is { Length: > 0 } reply)
            {
                text.Append(report.Outcome == SubThreadOutcome.Finished ? " Its final reply:\n\n" : " Its last reply:\n\n");
                text.Append(reply.Length > MaxReplyLength
                    ? $"{reply[..MaxReplyLength]}\n\n(Cut short here; the rest is in its tab.)"
                    : reply);
            }
            else if (report.Outcome == SubThreadOutcome.Finished)
            {
                text.Append(" It gave no reply.");
            }
        }
        return text.ToString();
    }
}
