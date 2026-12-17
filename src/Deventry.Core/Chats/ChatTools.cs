namespace Deventry.Core.Chats;

/// <summary>
/// What a plain chat may use (DESIGN.md §4, "Chats"). A chat is a Claude Code session in Deventry's empty chats folder,
/// started with as little as it needs, so each message costs a few hundred tokens rather than tens of thousands.
/// </summary>
public static class ChatTools
{
    /// <summary>Talking only: no tools at all.</summary>
    public const string None = "none";

    /// <summary>Searching the web and reading pages: the default.</summary>
    public const string Web = "web";

    /// <summary>Everything a tab has: tools, skills, MCP servers and the user's CLAUDE.md.</summary>
    public const string Full = "full";

    public static IReadOnlyList<string> All { get; } = [None, Web, Full];

    public static string Normalize(string? value) => value is None or Web or Full ? value : Web;

    public static string Name(string value) => Normalize(value) switch
    {
        None => "Chat only",
        Full => "Full Claude Code",
        _ => "Chat and web search",
    };

    /// <summary>The built-in tools a chat starts with; null for <see cref="Full"/>, which keeps Claude Code's own.</summary>
    public static IReadOnlyList<string>? BuiltIn(string value) => Normalize(value) switch
    {
        None => [],
        Web => ["WebSearch", "WebFetch"],
        _ => null,
    };

    /// <summary>In place of Claude Code's system prompt, which is about working on code, unless the chat has it all.</summary>
    public static string? SystemPrompt(string value) => Normalize(value) switch
    {
        Full => null,
        Web => Prompt + " Search the web only when the question needs current or outside information.",
        _ => Prompt,
    };

    private const string Prompt = "You are Claude, talking with the user in a plain chat. Answer in the user's language.";

    /// <summary>
    /// Claude Code's variables that keep the user's memory files, auto-memory, bundled skills, claude.ai's connectors and
    /// the title request out of a chat that doesn't have it all.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Environment(string value) => Normalize(value) == Full
        ? new Dictionary<string, string?>()
        : new Dictionary<string, string?>
        {
            ["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1",
            ["CLAUDE_CODE_DISABLE_AUTO_MEMORY"] = "1",
            ["CLAUDE_CODE_DISABLE_BUNDLED_SKILLS"] = "1",
            ["ENABLE_CLAUDEAI_MCP_SERVERS"] = "false",
        };
}
