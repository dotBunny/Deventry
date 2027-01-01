using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>
/// A video's chip above the composer, the note when there's no ffmpeg, and Settings → Attachments, rendered (DESIGN.md
/// §18, "Videos as frames").
/// </summary>
public class VideoFramesUiTests
{
    private static async Task<string> ClipAsync(TabTestHarness h)
    {
        var path = Path.Combine(h.WorkFolder, "clip.mp4");
        await File.WriteAllBytesAsync(path, [0, 0, 0, 0x20, .. "ftypisom"u8, 0, 0, 2, 0]);
        return path;
    }

    [AvaloniaFact]
    public async Task A_videos_chip_says_how_far_its_frames_are_then_how_many_and_its_x_removes_it()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var ffmpeg = h.UseFfmpeg();
        ffmpeg.Hold = true;
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        await tab.AddFilesAsync([await ClipAsync(h)]);
        await UiText.SettleUntilAsync(window, () => tab.Videos.Count == 1 && tab.Videos[0].Progress > 0, "ffmpeg's progress");

        var chips = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "VideoList");
        Assert.True(chips.IsEffectivelyVisible);
        Assert.Contains("clip.mp4 · making frames · 20%", UiText.Describe(chips), StringComparison.Ordinal);

        ffmpeg.Finish();
        await UiText.SettleUntilAsync(window, () => !tab.IsMakingFrames, "the frames made");
        UiText.Settle(window);
        Assert.Contains("clip.mp4 · 0:10 · 3 frames", UiText.Describe(chips), StringComparison.Ordinal);

        var remove = chips.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Remove clip.mp4");
        remove.Command!.Execute(remove.CommandParameter);
        UiText.Settle(window);
        Assert.False(chips.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Without_ffmpeg_the_note_under_the_composer_offers_to_set_it_up()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });

        await tab.AddFilesAsync([await ClipAsync(h)]);
        UiText.Settle(window);

        var setUp = window.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, tab.OpenSettingCommand));
        Assert.True(setUp.IsEffectivelyVisible);
        Assert.Equal("Set up ffmpeg", setUp.Content);
        Assert.Equal("Attachments#attachments.ffmpegPath", setUp.CommandParameter);
        var note = UiText.Describe(Assert.IsType<Grid>(setUp.Parent));
        Assert.Contains("Claude can't watch video, and Deventry needs ffmpeg to make frames from clip.mp4 for it.", note, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Attachments_has_the_videos_the_ffmpeg_found_and_how_long_attachments_are_kept()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.UseFfmpeg();
        await h.OpenTabAsync();
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Attachments };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 900 };
        window.Show();
        await UiText.SettleUntilAsync(window, () => settings.Attachments.FfmpegFoundPath is not null, "the ffmpeg check");

        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        await Verify(UiText.Describe(page, (h.Root, "{root}"), (FakeFfmpeg.FfmpegPath, "{ffmpeg}"), (Environment.MachineName, "{machine}")));
    }
}
