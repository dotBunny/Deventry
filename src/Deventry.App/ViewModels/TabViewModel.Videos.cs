using System.Collections.ObjectModel;
using System.Globalization;
using Deventry.Core.Composer;
using Deventry.Core.Media;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// A video dropped on the composer, its chip above the box while its frames are made and after (DESIGN.md §18, "Videos
/// as frames"): <i>clip.mp4 · making frames · 40%</i>, then <i>clip.mp4 · 0:42 · 24 frames</i>.
/// </summary>
public sealed partial class VideoAttachment : ObservableObject
{
    public VideoAttachment(string name, CancellationToken closing)
    {
        Name = name;
        Stopping = CancellationTokenSource.CreateLinkedTokenSource(closing);
    }

    /// <summary>A video whose frames were made before, put back from a draft.</summary>
    public VideoAttachment(VideoFrames frames) : this(frames.VideoName, CancellationToken.None) => Frames = frames;

    /// <summary>The video's file name, <c>clip.mp4</c>.</summary>
    public string Name { get; }

    /// <summary>Its frames, once made; null while they're being made.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMaking), nameof(Label), nameof(Tip))]
    public partial VideoFrames? Frames { get; set; }

    /// <summary>How far ffmpeg is, from 0 to 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial double Progress { get; set; }

    public bool IsMaking => Frames is null;

    public string Label => Frames is { } frames
        ? $"{Name} · {VideoTimes.Format(frames.Duration)} · {frames.CountText}"
        : Progress > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Name} · making frames · {Math.Floor(Progress * 100):0}%")
            : $"{Name} · making frames…";

    public string Tip => Frames is { } frames
        ? $"Its frames are in {frames.Folder}. The agent reads {VideoFrames.SummaryFile} first."
        : "Making frames with ffmpeg. Send waits until they're made.";

    /// <summary>Stops ffmpeg: the chip's ×, or its tab closing.</summary>
    internal CancellationTokenSource Stopping { get; }
}

/// <summary>A dropped video's frames, made before the message is sent (DESIGN.md §18, "Videos as frames").</summary>
public sealed partial class TabViewModel
{
    /// <summary>The videos with the message, made into frames or being made.</summary>
    public ObservableCollection<VideoAttachment> Videos { get; } = [];

    /// <summary>A video's frames are still being made: <b>Send</b> waits.</summary>
    public bool IsMakingFrames => Videos.Any(v => v.IsMaking);

    /// <summary>What the note under the composer offers for its problem, such as <b>Set up ffmpeg</b>; null for nothing.</summary>
    [ObservableProperty]
    public partial string? AttachmentErrorAction { get; private set; }

    /// <summary>Where in Settings <see cref="AttachmentErrorAction"/> goes: <c>Attachments#attachments.ffmpegPath</c>.</summary>
    [ObservableProperty]
    public partial string? AttachmentErrorSetting { get; private set; }

    partial void OnAttachmentErrorChanged(string? value)
    {
        // A new problem says its own way out, if it has one.
        AttachmentErrorAction = null;
        AttachmentErrorSetting = null;
    }

    /// <summary>The making of each video, for tests to wait on.</summary>
    internal List<Task> MakingFrames { get; } = [];

    /// <summary>
    /// A dropped, pasted or picked video: its chip while ffmpeg makes its frames, or why it can't be (ffmpeg isn't found,
    /// or Settings → Attachments has it off). Returns the reason it can't, or null.
    /// </summary>
    private async Task<(string Error, string Action, string Setting)?> AddVideoAsync(string path, string name)
    {
        var settings = _services.Settings.Attachments;
        if (!settings.VideoFrames)
        {
            return ($"{AgentShortName} can't watch video. Make frames from videos is off in Settings → Attachments.", "Open Settings",
                $"{SettingsCategory.Attachments}#attachments.videoFrames");
        }
        var ffmpeg = _services.Ffmpeg;
        var check = await Task.Run(() => ffmpeg.CheckAsync(_closing.Token));
        if (!check.IsReady)
        {
            return ($"{AgentShortName} can't watch video, and Deventry needs ffmpeg to make frames from {name} for it.", "Set up ffmpeg",
                $"{SettingsCategory.Attachments}#attachments.ffmpegPath");
        }
        var video = new VideoAttachment(name, _closing.Token);
        Videos.Add(video);
        SendCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsMakingFrames));
        MakingFrames.Add(MakeFramesAsync(video, check, path, settings.ToOptions()));
        return null;
    }

    private async Task MakeFramesAsync(VideoAttachment video, FfmpegCheck ffmpeg, string path, VideoFrameOptions options)
    {
        var folder = Folder;
        var now = _services.Time.GetLocalNow();
        var keep = _services.Settings.RemoteClients.KeepAttachments.ToTimeSpan();
        var maker = _services.VideoFrames;
        var dispatcher = _services.Dispatcher;
        var progress = new UiProgress(value => dispatcher.Post(() => video.Progress = Math.Max(video.Progress, value)));
        var token = video.Stopping.Token;
        try
        {
            var frames = await Task.Run(() => maker.MakeAsync(ffmpeg, path, folder, options, now, progress, token), token);
            if (!Videos.Contains(video))
            {
                // Removed as it finished: nothing names its frames.
                DeleteFrames(frames);
                return;
            }
            video.Frames = frames;
            // What's older than Settings keeps goes as new ones are made (DESIGN.md §18, "Videos as frames", "Keeping them").
            _ = Task.Run(() => ProjectAttachments.Prune(folder, keep, now));
            DraftChanged();
        }
        catch (OperationCanceledException)
        {
            // Its × or the tab closing: the maker deleted what it had made.
        }
        catch (Exception ex) when (ex is VideoFramesException or IOException or UnauthorizedAccessException)
        {
            Videos.Remove(video);
            AttachmentError = $"Couldn't make frames from {video.Name}: {ex.Message}";
        }
        finally
        {
            SendCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(IsMakingFrames));
        }
    }

    /// <summary>The chip's ×: stops ffmpeg, or deletes the frames made, which nothing has named yet.</summary>
    [RelayCommand]
    private void RemoveVideo(VideoAttachment? video)
    {
        if (video is null || !Videos.Remove(video))
        {
            return;
        }
        video.Stopping.Cancel();
        if (video.Frames is { } frames)
        {
            DeleteFrames(frames);
        }
        SendCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsMakingFrames));
    }

    private static void DeleteFrames(VideoFrames frames) => _ = Task.Run(() => VideoFrameMaker.Delete(frames.Folder));

    /// <summary>The lines naming each video's frames, for a message being sent, and clears them from the composer.</summary>
    private IReadOnlyList<string> TakeVideoLines()
    {
        var lines = Videos.Select(v => v.Frames?.Line).OfType<string>().ToArray();
        Videos.Clear();
        OnPropertyChanged(nameof(IsMakingFrames));
        return lines;
    }

    /// <summary>The videos made into frames, for the draft; one still being made isn't kept.</summary>
    private List<VideoFrames>? DraftVideos() => Videos.Select(v => v.Frames).OfType<VideoFrames>().ToList() is { Count: > 0 } videos ? videos : null;

    /// <summary>Puts back a draft's videos whose frames are still there.</summary>
    private void RestoreDraftVideos(IReadOnlyList<VideoFrames>? videos)
    {
        foreach (var frames in videos ?? [])
        {
            if (File.Exists(frames.SummaryPath) && !Videos.Any(v => v.Frames?.Folder == frames.Folder))
            {
                Videos.Add(new VideoAttachment(frames));
            }
        }
        SendCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reports from ffmpeg's thread, without a synchronization context to capture.</summary>
    private sealed class UiProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
