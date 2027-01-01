using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Media;
using Deventry.Core.ProjectTools;
using SkiaSharp;

namespace Deventry.App.Tests;

/// <summary>
/// A video dropped on the composer, made into frames before it's sent (DESIGN.md §18, "Videos as frames"), against
/// <see cref="FakeFfmpeg"/>, with the real contact sheet; and Settings → Attachments.
/// </summary>
public class VideoFramesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>An MP4 by its first bytes, which is all the composer reads of it; the fake ffmpeg does the rest.</summary>
    private static async Task<string> ClipAsync(TabTestHarness h, string name = "clip.mp4")
    {
        var path = Path.Combine(h.WorkFolder, name);
        await File.WriteAllBytesAsync(path, [0, 0, 0, 0x20, .. "ftypisom"u8, 0, 0, 2, 0, .. "isomiso2mp41"u8], Token);
        return path;
    }

    private static string FramesFolder(TabTestHarness h) => Path.Combine(h.WorkFolder, ".deventry", "attachments");

    [Fact]
    public async Task A_dropped_video_shows_a_chip_while_its_frames_are_made_then_goes_as_a_line_after_what_was_typed()
    {
        await using var h = new TabTestHarness();
        var ffmpeg = h.UseFfmpeg();
        var tab = await h.OpenTabAsync();
        tab.ComposerText = "The rope snaps here, why?";

        var mentions = await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));

        Assert.Null(mentions);
        Assert.Null(tab.AttachmentError);
        var video = Assert.Single(tab.Videos);
        await Task.WhenAll(tab.MakingFrames);
        Assert.False(tab.IsMakingFrames);
        Assert.Equal("clip.mp4 · 0:10 · 3 frames", video.Label);
        var folder = Path.Combine(FramesFolder(h), "20260928-120000-clip");
        Assert.Equal(folder, video.Frames?.Folder);
        Assert.Equal($"Its frames are in {folder}. The agent reads frames.md first.", video.Tip);

        // The contact sheet, drawn here: three frames of 640 × 360 in a row.
        using (var sheet = SKBitmap.Decode(Path.Combine(folder, "sheet.png")))
        {
            var layout = ContactSheetLayout.For(3, 640, 360);
            Assert.Equal((layout.Width, layout.Height), (sheet.Width, sheet.Height));
            // A frame's grey in its tile, white around it.
            var (x, y) = layout.TileAt(1);
            Assert.InRange(sheet.GetPixel(x + layout.TileWidth / 2, y + layout.TileHeight / 2).Red, 34, 46);
            Assert.Equal(SKColors.White, sheet.GetPixel(2, 2));
        }

        Assert.True(tab.SendCommand.CanExecute(null));
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));

        Assert.Contains("The rope snaps here, why?\n\nAttached video clip.mp4 (0:10), as 3 frames described in @.deventry/attachments/20260928-120000-clip/frames.md",
            h.Transport.SentUserTexts);
        Assert.Empty(tab.Videos);
        // The frames stay, for Claude to read.
        Assert.True(File.Exists(Path.Combine(folder, "frames.md")));
        Assert.Contains(ffmpeg.Started, s => s.FileName == FakeFfmpeg.FfprobePath);
    }

    [Fact]
    public async Task Send_waits_while_the_frames_are_made_and_the_chips_x_stops_ffmpeg_and_leaves_nothing_behind()
    {
        await using var h = new TabTestHarness();
        var ffmpeg = h.UseFfmpeg();
        ffmpeg.Hold = true;
        var tab = await h.OpenTabAsync();
        tab.ComposerText = "look";

        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));
        var video = Assert.Single(tab.Videos);
        await TabTestHarness.Eventually(() => video.Progress > 0, "ffmpeg's progress");

        Assert.True(tab.IsMakingFrames);
        // Two of the ten frames it looks at, one a second.
        Assert.Equal("clip.mp4 · making frames · 20%", video.Label);
        Assert.False(tab.SendCommand.CanExecute(null));
        Assert.Single(Directory.GetDirectories(FramesFolder(h)));

        tab.RemoveVideoCommand.Execute(video);
        await Task.WhenAll(tab.MakingFrames);

        Assert.Empty(tab.Videos);
        Assert.True(ffmpeg.Held!.Disposed);
        Assert.Empty(Directory.GetDirectories(FramesFolder(h)));
        Assert.True(tab.SendCommand.CanExecute(null));
        Assert.Null(tab.AttachmentError);
    }

    [Fact]
    public async Task Removing_a_video_whose_frames_are_made_deletes_them()
    {
        await using var h = new TabTestHarness();
        h.UseFfmpeg();
        var tab = await h.OpenTabAsync();
        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));
        await Task.WhenAll(tab.MakingFrames);
        var video = Assert.Single(tab.Videos);

        tab.RemoveVideoCommand.Execute(video);

        await TabTestHarness.Eventually(() => !Directory.Exists(video.Frames!.Folder), "the frames deleted");
        Assert.False(tab.SendCommand.CanExecute(null));
    }

    /// <summary>
    /// A frame another program has open for a moment, as a virus scanner or the search indexer has a file just written:
    /// on Windows the delete fails while it's open, and is tried again rather than leaving the frames behind. Elsewhere an
    /// open file doesn't stop it.
    /// </summary>
    [Fact]
    public async Task Removing_a_video_deletes_its_frames_even_when_one_was_open_for_a_moment()
    {
        await using var h = new TabTestHarness();
        h.UseFfmpeg();
        var tab = await h.OpenTabAsync();
        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));
        await Task.WhenAll(tab.MakingFrames);
        var video = Assert.Single(tab.Videos);
        var folder = video.Frames!.Folder;
        // The first file the folder lists, so it's tried while it's open, and the others go after it.
        var open = Path.Combine(folder, "frame-01.jpg");
        var scanner = new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.Read);

        tab.RemoveVideoCommand.Execute(video);
        await Waiting.UntilAsync(OnlyTheOpenOneLeft, "the first try at deleting them");
        await scanner.DisposeAsync();

        await TabTestHarness.Eventually(() => !Directory.Exists(folder), "the frames deleted");

        bool OnlyTheOpenOneLeft()
        {
            try
            {
                return Directory.GetFiles(folder).SequenceEqual([open]);
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
        }
    }

    [Fact]
    public async Task Without_ffmpeg_the_note_says_Claude_cant_watch_video_and_offers_to_set_it_up()
    {
        await using var h = new TabTestHarness();
        var tab = await h.OpenTabAsync();

        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));

        Assert.Empty(tab.Videos);
        Assert.Equal("Claude can't watch video, and Deventry needs ffmpeg to make frames from clip.mp4 for it.", tab.AttachmentError);
        Assert.Equal("Set up ffmpeg", tab.AttachmentErrorAction);
        Assert.Equal("Attachments#attachments.ffmpegPath", tab.AttachmentErrorSetting);
        Assert.False(Directory.Exists(Path.Combine(h.WorkFolder, ".deventry")));

        // Another problem has no way out of its own.
        await InlineDispatcher.RunAsync(() => tab.AddFilesAsync([Path.Combine(h.WorkFolder, "gone.txt")]));
        Assert.Null(tab.AttachmentErrorAction);
    }

    [Fact]
    public async Task With_Make_frames_from_videos_off_the_note_says_so_and_nothing_runs()
    {
        await using var h = new TabTestHarness(s => s.Attachments.VideoFrames = false);
        var ffmpeg = h.UseFfmpeg();
        var tab = await h.OpenTabAsync();

        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));

        Assert.Equal("Claude can't watch video. Make frames from videos is off in Settings → Attachments.", tab.AttachmentError);
        Assert.Equal(("Open Settings", "Attachments#attachments.videoFrames"), (tab.AttachmentErrorAction, tab.AttachmentErrorSetting));
        Assert.Empty(ffmpeg.Started);
    }

    [Fact]
    public async Task A_video_ffmpeg_cant_read_leaves_its_reason_under_the_composer()
    {
        await using var h = new TabTestHarness();
        var ffmpeg = h.UseFfmpeg();
        ffmpeg.Fails = "Error while decoding stream #0:0: Invalid data found when processing input";
        var tab = await h.OpenTabAsync();

        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));
        await Task.WhenAll(tab.MakingFrames);

        Assert.Empty(tab.Videos);
        Assert.Equal("Couldn't make frames from clip.mp4: ffmpeg couldn't read it: Error while decoding stream #0:0: Invalid data found when processing input.", tab.AttachmentError);
        Assert.Empty(Directory.GetDirectories(FramesFolder(h)));
    }

    [Fact]
    public async Task A_videos_frames_stay_with_the_draft_and_the_stash_while_they_are_there()
    {
        await using var h = new TabTestHarness();
        h.UseFfmpeg();
        var tab = await h.OpenTabAsync();
        await InlineDispatcher.RunAsync(async () => await tab.AddFilesAsync([await ClipAsync(h)]));
        await Task.WhenAll(tab.MakingFrames);
        var frames = Assert.Single(tab.Videos).Frames!;

        var draft = tab.Draft;
        Assert.NotNull(draft);
        Assert.Equal(frames, Assert.Single(draft.Videos!));
        Assert.False(draft.IsEmpty);

        // Into the stash and back.
        tab.StashCommand.Execute(null);
        Assert.Empty(tab.Videos);
        Assert.Equal("A video", Assert.Single(tab.StashEntries).Title);
        tab.UnstashCommand.Execute(Assert.Single(tab.StashEntries));
        Assert.Equal(frames, Assert.Single(tab.Videos).Frames);

        // A draft whose frames have gone since doesn't bring the chip back.
        var other = await h.OpenTabAsync();
        Directory.Delete(frames.Folder, recursive: true);
        other.RestoreDraft(draft);
        Assert.Empty(other.Videos);
    }

    // ---- Settings → Attachments -----------------------------------------------------------------------------------

    [Fact]
    public async Task Path_to_ffmpeg_says_which_ffmpeg_runs_and_Keep_attachments_moved_here_keeping_its_key()
    {
        await using var h = new TabTestHarness();
        h.UseFfmpeg();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Attachments;

        page.OnShown();
        await page.Checking;
        Assert.Equal(("ffmpeg 7.1-fake at ", FakeFfmpeg.FfmpegPath), (page.FfmpegFoundPrefix, page.FfmpegFoundPath));
        Assert.Null(page.FfmpegProblem);
        Assert.False(page.CanInstall);

        page.FfmpegPath = Path.Combine(h.Root, "missing", "ffmpeg");
        await page.Checking;
        Assert.Equal("There's no file at that path.", page.FfmpegProblem);
        Assert.True(page.FindSetting("attachments.ffmpegPath")!.IsChanged);
        Assert.Equal("Path to FFmpeg", page.FindSetting("attachments.ffmpegPath")!.Title);

        Assert.True(page.IsMachineOnly);
        Assert.NotNull(page.FindSetting("remoteClients.keepAttachments"));
        Assert.Null(settings.AllClients.FindSetting("remoteClients.keepAttachments"));
        Assert.Equal(["Sessions", "Files and diffs", "Attachments", "Timed messages"],
            SettingsSidebar.Groups([], [], []).Single(g => g.Heading == "Your work").Categories);
    }

    [Fact]
    public async Task The_frames_choices_are_saved_as_the_maker_takes_them()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Attachments;
        Assert.Equal(("1 second", "40 frames", "1280 pixels"), (page.FrameEvery.Text, page.MostFrames.Text, page.LargestSide.Text));
        Assert.Equal(new VideoFrameOptions(), h.Services.Settings.Attachments.ToOptions());

        page.FrameEvery = page.FrameEveryChoices.Single(c => c.Text == "0.5 seconds");
        page.MostFrames = page.MostFramesChoices.Single(c => c.Value == 100);
        page.LargestSide = page.LargestSideChoices.Single(c => c.Text == "1920 pixels");
        page.SkipSimilarFrames = false;

        Assert.Equal(new VideoFrameOptions(0.5, 100, 1920, SkipSimilar: false), h.Services.Settings.Attachments.ToOptions());
        Assert.True(page.FindSetting("attachments.mostFrames")!.IsChanged);
    }

    [Fact]
    public async Task Install_ffmpeg_runs_the_command_shown_then_looks_again()
    {
        await using var h = new TabTestHarness();
        var installed = false;
        var launcher = new FakeLauncher
        {
            OnStart = (spec, process) =>
            {
                if (spec.FileName == "/opt/homebrew/bin/brew")
                {
                    process.WriteOutput("==> Pouring ffmpeg--7.1.arm64_sequoia.bottle.tar.gz");
                    installed = true;
                }
                else
                {
                    process.WriteOutput("ffmpeg version 7.1 Copyright (c) 2000-2024 the FFmpeg developers");
                }
                process.Exit(0);
            },
        };
        var probe = new BrewProbe(() => installed);
        h.Services.Ffmpeg = new FfmpegTools(launcher, h.Time, os: ToolOS.MacOS, probe: probe);
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Attachments;
        page.OnShown();
        await page.Checking;

        Assert.True(page.CanInstall);
        Assert.Equal("Install ffmpeg runs brew install ffmpeg.", page.InstallText);

        await page.InstallFfmpegCommand.ExecuteAsync(null);
        await page.Checking;

        Assert.Equal(["install", "ffmpeg"], launcher.Started.Single(s => s.FileName == "/opt/homebrew/bin/brew").Arguments);
        Assert.Equal("ffmpeg is installed.", page.InstallOutput);
        Assert.Null(page.FfmpegProblem);
        Assert.Equal(("ffmpeg 7.1 at ", "/opt/homebrew/bin/ffmpeg"), (page.FfmpegFoundPrefix, page.FfmpegFoundPath));
        Assert.False(page.CanInstall);
    }

    /// <summary>A Mac with Homebrew, which has ffmpeg once it's installed it.</summary>
    private sealed class BrewProbe(Func<bool> installed) : Core.Diffs.IFileProbe
    {
        public bool FileExists(string path) => path == "/opt/homebrew/bin/brew" || installed() && path is "/opt/homebrew/bin/ffmpeg" or "/opt/homebrew/bin/ffprobe";

        public string? FindOnPath(string fileName) => null;

        public string ExpandEnvironmentVariables(string path) => path;
    }
}
