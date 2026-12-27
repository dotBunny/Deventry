using Avalonia.Input;
using Avalonia.Interactivity;
using Deventry.App.Services;
using Deventry.App.ViewModels;
using LiveMarkdown.Avalonia;

namespace Deventry.App.Views;

/// <summary>
/// Ctrl+click on a link in Markdown, Cmd+click on macOS, where Ctrl+click is a right-click (DESIGN.md §18, "Files named in
/// Claude's replies"). LiveMarkdown raises a link's click while it handles the pointer's release, without the keys held,
/// so they're noted as the release comes down to its renderer, and the click goes on as a
/// <see cref="SystemLinkClickedEventArgs"/>, which the renderer's LinkCommand gets as it does any other.
/// </summary>
internal static class SystemLinkClicks
{
    /// <summary>The key is held in the release being handled now; false the rest of the time.</summary>
    private static bool _held;

    /// <summary>Tells the clicks apart in every Markdown view.</summary>
    public static void Use()
    {
        InputElement.PointerReleasedEvent.AddClassHandler<MarkdownRenderer>(
            (_, e) => _held = e.KeyModifiers.HasFlag(Shortcuts.IsMac ? KeyModifiers.Meta : KeyModifiers.Control), RoutingStrategies.Tunnel, handledEventsToo: true);
        // After the renderer's own handling, which is where the click is raised.
        InputElement.PointerReleasedEvent.AddClassHandler<MarkdownRenderer>((_, _) => _held = false, RoutingStrategies.Bubble, handledEventsToo: true);
        MarkdownTextBlock.LinkClickEvent.AddClassHandler<MarkdownTextBlock>(OnLinkClicked);
    }

    // The text block raises the click, so this runs before the click reaches its renderer, which leaves a handled one alone.
    private static void OnLinkClicked(MarkdownTextBlock block, LinkClickedEventArgs e)
    {
        if (!_held || e is SystemLinkClickedEventArgs)
        {
            return;
        }
        e.Handled = true;
        block.RaiseEvent(new SystemLinkClickedEventArgs(MarkdownTextBlock.LinkClickEvent, block, e.HRef));
    }
}
