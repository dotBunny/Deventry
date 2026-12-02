using Deventry.Core.Settings;

namespace Deventry.Core.Copilot;

/// <summary>An output style Deventry offers a Copilot tab: its name, what the menu says of it, and what Copilot is told.</summary>
public sealed record CopilotOutputStyle(string Name, string Description, string Instructions);

/// <summary>
/// Deventry's own output styles for Copilot tabs (DESIGN.md §18, "GitHub Copilot CLI, through ACP"). Copilot CLI has
/// none, so the chosen one's words go in the private instructions Deventry writes for the tab
/// (<see cref="CopilotInstructions"/>), and its folder remembers it for its next new Copilot tab, in Deventry's state
/// rather than the project.
/// </summary>
public static class CopilotOutputStyles
{
    /// <summary>Copilot's own way of replying: no style's words.</summary>
    public const string Default = "default";

    public static IReadOnlyList<CopilotOutputStyle> All { get; } =
    [
        new(Default, "Copilot's own way of replying.", ""),
        new("Concise",
            "Short replies: the answer or the change first, without preamble or recaps.",
            """
            ## Output style: Concise

            Keep replies short. Lead with the answer, or with what you changed, in a sentence or two. Leave out
            preambles, restating the request, and recaps of work the user can already see. Use a list only for several
            separate items, and show code only where the reply can't be followed without it.
            """),
        new("Explain as you go",
            "Says why as it works: the approach it chose, what the code it read does, and the trade-offs.",
            """
            ## Output style: Explain as you go

            As you work, explain your reasoning briefly beside each step: why you chose this approach over the others,
            what the code you read does and how its parts fit together, and the trade-offs a change makes. Keep each
            explanation to a few sentences, next to the work it describes, and end with a short summary of what changed
            and why.
            """),
        new("Teach me",
            "Helps you learn the codebase: the ideas behind each change, and what to try next.",
            """
            ## Output style: Teach me

            The user wants to learn while you work. Explain the ideas and patterns behind each change in plain words, and
            point out the conventions in this codebase worth knowing. Show how to find things out, such as where to look
            and what to run, rather than only giving answers. End with something they could read or try next.
            """),
    ];

    /// <summary>The style named <paramref name="name"/>; null for one Deventry doesn't have.</summary>
    public static CopilotOutputStyle? Find(string? name) =>
        name is null ? null : All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The style a new Copilot tab in <paramref name="folder"/> starts with: the one last chosen there; null for the default.</summary>
    public static string? ForFolder(AppState state, string folder) =>
        Find(state.CopilotOutputStyles.FirstOrDefault(e => FolderHistory.SamePath(e.Key, folder)).Value)?.Name is { } name
        && name != Default ? name : null;

    /// <summary>Remembers <paramref name="name"/> (null for the default) for <paramref name="folder"/>'s next new Copilot tab.</summary>
    public static void Remember(AppState state, string folder, string? name)
    {
        foreach (var path in state.CopilotOutputStyles.Keys.Where(p => FolderHistory.SamePath(p, folder)).ToList())
        {
            state.CopilotOutputStyles.Remove(path);
        }
        if (Find(name) is { Name: not Default } style)
        {
            state.CopilotOutputStyles[folder] = style.Name;
        }
    }

    /// <summary>Deventry's notes for the tab with the style's words after them.</summary>
    public static string WithStyle(string notes, string? name) =>
        Find(name)?.Instructions is { Length: > 0 } words
            ? notes.Length > 0 ? $"{notes}\n\n{words}" : words
            : notes;
}
