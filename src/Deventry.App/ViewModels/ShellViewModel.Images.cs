using Deventry.App.Conversation;
using Deventry.Core.Protocol;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

/// <summary>
/// The image window (DESIGN.md §18, "Images from Claude's tools", "Opening images"), for every tab and Files tab: an
/// image from a tool's result or a reply, and an image file or web image clicked, as Settings → Files and diffs → Open images in
/// says.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>Set by the view: shows an image in a window of its own, which disposes the viewer when it closes.</summary>
    public Action<ImageViewerViewModel>? ShowImageWindow { get; set; }

    /// <summary>Settings → Files and diffs → Open images in is Deventry's image viewer.</summary>
    internal bool OpensImages => _services.Settings.Editor.OpenImagesIn == OpenImagesIn.Viewer;

    /// <summary>
    /// A web link clicked in Markdown (DESIGN.md §18, "Opening images"). One whose address ends in an image's extension,
    /// while Settings → Files and diffs → Open images in is the viewer, loads as a web image in Markdown does, through
    /// Deventry's own client and remembered in <paramref name="images"/>, then shows in the image window. What isn't an
    /// image there (a page, an error, more than 20 MB), and any other link, opens in the browser, as does every link with
    /// <paramref name="inSystem"/>, a Ctrl+click (<see cref="SystemLinkClickedEventArgs"/>).
    /// </summary>
    internal async Task OpenWebLinkAsync(Uri uri, ReplyImages images, bool inSystem = false)
    {
        var url = uri.OriginalString;
        if (inSystem || !OpensImages || uri.Scheme is not ("http" or "https") || !ViewerImages.HasExtension(uri.AbsolutePath))
        {
            await _services.Platform.OpenUrlAsync(url);
            return;
        }
        MessageImage image;
        try
        {
            image = images.Loaded(url) ?? await images.LoadAsync(images.Classify(url));
        }
        catch (ReplyImageException)
        {
            await _services.Platform.OpenUrlAsync(url);
            return;
        }
        var name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        ShowImage(new ToolImage(image, uri.Host, name, ToolImages.SaveName(name, image.MediaType), null, null, uri));
    }

    /// <summary>
    /// Shows <paramref name="image"/> in a window of its own; from the Media window, with its tile,
    /// <paramref name="media"/>, which the window's <b>Clear</b> clears with <paramref name="toggleCleared"/>.
    /// </summary>
    internal void ShowImage(ToolImage image, MediaEntry? media = null, Action<MediaEntry>? toggleCleared = null)
    {
        var viewer = new ImageViewerViewModel(image, _services, media, toggleCleared);
        if (ShowImageWindow is { } show)
        {
            show(viewer);
        }
        else
        {
            viewer.Dispose();
        }
    }

    /// <summary>
    /// The image file at <paramref name="path"/>, to show in the window when <see cref="OpensImages"/>: one
    /// <see cref="ViewerImages"/> shows, named for its file, and from <paramref name="shownPath"/> (where it is, as the
    /// window's details say it). Null when it isn't one, isn't there or is too large, so it opens as any other file does.
    /// Reads the file: call it off the UI thread.
    /// </summary>
    internal ToolImage? ImageToView(string path, string shownPath) =>
        OpensImages ? ImageFile(path, shownPath) : null;

    /// <summary>The image file at <paramref name="path"/>, whatever the setting says; null when it isn't one the window shows.</summary>
    internal static ToolImage? ImageFile(string path, string shownPath)
    {
        if (ViewerImages.ReadFile(path) is not { } image)
        {
            return null;
        }
        var name = Path.GetFileName(path);
        return new ToolImage(image, shownPath, name, ToolImages.SaveName(name, image.MediaType), path, null);
    }
}
