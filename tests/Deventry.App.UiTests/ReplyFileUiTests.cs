using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.Views;
using LiveMarkdown.Avalonia;

namespace Deventry.App.UiTests;

/// <summary>
/// Files named in a rendered reply (DESIGN.md §18, "Files named in Claude's replies"): inline code that names a file
/// becomes a link once the file is found, and a click opens it; code that isn't a file, or that's inside a link, stays code.
/// </summary>
public class ReplyFileUiTests
{
    [AvaloniaFact]
    public async Task Inline_code_that_names_a_file_becomes_a_link_that_opens_it()
    {
        // In the OS's app, as Settings → Editor can say; the editor's way is ProjectFilesUiTests'.
        await using var h = new TabTestHarness(s => s.Editor.OpenFilesIn = Core.Settings.OpenFilesIn.System, dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var spec = Path.Combine(h.WorkFolder, "docs", "specs", "weapons.md");
        Directory.CreateDirectory(Path.GetDirectoryName(spec)!);
        await File.WriteAllTextAsync(spec, "# Weapons", TestContext.Current.CancellationToken);
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        h.Transport.EmitTurn("`docs/specs/weapons.md` is written. `System.IO.Path` isn't a file, and [`weapons.md`](https://example.com/weapons) is a web page.");
        await UiText.SettleUntilAsync(window, () => Codes(window).Any(c => c.IsLink), "the file's link");

        var codes = Codes(window);
        var file = codes.Single(c => c.Code == "docs/specs/weapons.md");
        Assert.False(codes.Single(c => c.Code == "System.IO.Path").IsLink);
        // The link it's in still goes where it says.
        Assert.False(codes.Single(c => c.Code == "weapons.md").IsLink);

        // The code's own look, underlined as the link it's in is.
        var code = file.GetLogicalDescendants().OfType<CodeInline>().Single();
        Assert.Equal(TextDecorations.Underline, code.TextDecorations);
        Assert.Null(codes.Single(c => c.Code == "System.IO.Path").GetLogicalDescendants().OfType<CodeInline>().Single().TextDecorations);

        var block = file.FindLogicalAncestorOfType<MarkdownTextBlock>()!;
        var rect = block.GetCodeInlineRects(code).First();
        var at = block.TranslatePoint(rect.Center, window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);

        await UiText.SettleUntilAsync(window, () => h.Platform.OpenedFiles.Count > 0, "the file to open");
        Assert.Equal([spec], h.Platform.OpenedFiles);
        Assert.Empty(h.Platform.OpenedUrls);
    }

    /// <summary>
    /// A real click with Ctrl held, Cmd on macOS, on a Markdown link and on inline code: LiveMarkdown's click doesn't say
    /// which keys were, so <see cref="SystemLinkClicks"/> has to. The click after it, without the key, is an ordinary one.
    /// </summary>
    [AvaloniaFact]
    public async Task A_Ctrl_click_on_a_link_opens_it_with_the_OS_and_the_next_click_opens_in_Deventry()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var spec = Path.Combine(h.WorkFolder, "docs", "weapons.md");
        Directory.CreateDirectory(Path.GetDirectoryName(spec)!);
        await File.WriteAllTextAsync(spec, "# Weapons", TestContext.Current.CancellationToken);
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        h.Transport.EmitTurn("`docs/weapons.md` is written, in [the docs](docs).");
        await UiText.SettleUntilAsync(window, () => Codes(window).Any(c => c.IsLink), "the file's link");
        var file = Codes(window).Single();
        var block = file.FindLogicalAncestorOfType<MarkdownTextBlock>()!;
        var code = file.GetLogicalDescendants().OfType<CodeInline>().Single();
        var atFile = block.TranslatePoint(block.GetCodeInlineRects(code).First().Center, window)!.Value;
        // The link to the folder ends the line, just before its full stop.
        var line = block.TextLayout.TextLines[0];
        var atFolder = block.TranslatePoint(new Point(line.Start + line.Width - 20, line.Height / 2), window)!.Value;
        var primary = Shortcuts.IsMac ? RawInputModifiers.Meta : RawInputModifiers.Control;

        Click(window, atFile, primary);
        await UiText.SettleUntilAsync(window, () => h.Platform.OpenedFiles.Count > 0, "the file to open");
        Click(window, atFolder, primary);
        await UiText.SettleUntilAsync(window, () => h.Platform.RevealedFolders.Count > 0, "the folder to open");

        Assert.Equal([spec], h.Platform.OpenedFiles);
        Assert.Equal([Path.GetDirectoryName(spec)!], h.Platform.RevealedFolders);
        Assert.Null(h.Shell.Groups.Single().Files);

        Click(window, atFile);
        await UiText.SettleUntilAsync(window, () => h.Shell.Groups.Single().Files?.Showing?.Path == spec, "the file in the editor");
        Assert.Single(h.Platform.OpenedFiles);
    }

    private static void Click(Window window, Point at, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseMove(at, modifiers);
        window.MouseDown(at, MouseButton.Left, modifiers);
        window.MouseUp(at, MouseButton.Left, modifiers);
    }

    private static List<ReplyFileCode> Codes(Window window) =>
        [.. window.GetVisualDescendants().OfType<MarkdownTextBlock>().SelectMany(b => b.GetLogicalDescendants().OfType<ReplyFileCode>())];
}
