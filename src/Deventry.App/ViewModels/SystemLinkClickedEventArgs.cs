using Avalonia.Interactivity;
using LiveMarkdown.Avalonia;

namespace Deventry.App.ViewModels;

/// <summary>
/// A link in Markdown clicked with Ctrl held, or Cmd on macOS (DESIGN.md §18, "Files named in Claude's replies"): it opens
/// with the OS, whatever Settings → Files and diffs says, rather than in Deventry. LiveMarkdown's own
/// <see cref="LinkClickedEventArgs"/> doesn't say which keys were held, so <c>Views/SystemLinkClicks</c> passes this one on
/// in its place.
/// </summary>
public sealed class SystemLinkClickedEventArgs(RoutedEvent routedEvent, object source, Uri? href) : LinkClickedEventArgs(routedEvent, source, href);
