namespace Deventry.App.Conversation;

/// <summary>What a mark beside the conversation's scroll bar stands for (DESIGN.md §18, "Conversation cards").</summary>
public enum LandmarkKind
{
    /// <summary>A message the user sent.</summary>
    Prompt,

    /// <summary>One of Claude's answers: a reply that a tool call didn't follow.</summary>
    Answer,

    /// <summary>A permission prompt, question, plan or MCP server's request still waiting.</summary>
    Waiting,

    /// <summary>An error: Claude Code's, or a hook that failed.</summary>
    Error,

    /// <summary>A turn that changed files.</summary>
    Files,
}

/// <summary>
/// The places in a conversation worth finding again (DESIGN.md §18, "Conversation cards"): marked beside its scroll bar,
/// and the messages F3 and F4 go between.
/// </summary>
public static class ConversationLandmarks
{
    /// <summary>
    /// The mark an item gets in the scroll bar; null for none. Your messages and Claude's answers are marked as Settings →
    /// Conversation → <b>Marks in the scroll bar</b> says.
    /// </summary>
    /// <param name="yourMessages">Mark the messages you sent.</param>
    /// <param name="answers">Mark Claude's answers: its replies that a tool call didn't follow.</param>
    public static LandmarkKind? KindOf(ConversationItem item, bool yourMessages = true, bool answers = false) => item switch
    {
        UserMessageItem => yourMessages ? LandmarkKind.Prompt : null,
        AssistantTextItem { IsIntermediate: false } reply when answers && reply.Markdown.Length > 0 => LandmarkKind.Answer,
        PromptItem { IsPending: true } or McpInputItem { IsPending: true } => LandmarkKind.Waiting,
        NoteItem { IsError: true } or HookRunItem { IsFailed: true } => LandmarkKind.Error,
        TurnSummaryItem { HasFiles: true } => LandmarkKind.Files,
        _ => null,
    };

    /// <summary>What a mark's tooltip says about its item: "Your message: fix the login bug".</summary>
    /// <param name="agent">What a reply's mark calls the tab's agent: "Claude", "Codex".</param>
    public static string Describe(ConversationItem item, string agent = "Claude") => item switch
    {
        UserMessageItem user => $"{(user.AutomaticLabel ?? "Your message")}: {OneLine(user.Text)}",
        AssistantTextItem reply => $"{agent}: {OneLine(reply.Text)}",
        PromptItem or McpInputItem => "Waiting for your answer",
        NoteItem note => $"Error: {OneLine(note.Text)}",
        HookRunItem hook => $"{hook.Title} failed",
        TurnSummaryItem turn => turn.FilesText,
        _ => "",
    };

    /// <summary>A message F3 and F4 go between: one the user sent, or a reply.</summary>
    public static bool IsMessage(ConversationItem item) => item is UserMessageItem or AssistantTextItem;

    /// <summary>
    /// The message to go to from the item at the top of the view, <paramref name="from"/>: the one before it, or the
    /// one after. -1 when there's none that way.
    /// </summary>
    public static int Step(IReadOnlyList<ConversationItem> items, int from, bool forward)
    {
        if (forward)
        {
            for (var i = Math.Max(-1, from) + 1; i < items.Count; i++)
            {
                if (IsMessage(items[i]))
                {
                    return i;
                }
            }
            return -1;
        }
        for (var i = Math.Min(items.Count, from) - 1; i >= 0; i--)
        {
            if (IsMessage(items[i]))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>The first message in the conversation; -1 for none.</summary>
    public static int First(IReadOnlyList<ConversationItem> items) => Step(items, -1, forward: true);

    private static string OneLine(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 80 ? line[..77] + "…" : line;
    }
}
