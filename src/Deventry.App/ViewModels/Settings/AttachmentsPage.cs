using System.Globalization;
using Deventry.Core.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels.Settings;

/// <summary>A choice in one of Attachments' lists: its value, and how the list writes it.</summary>
public sealed record AttachmentChoice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// Settings → Your work → Attachments (DESIGN.md §14; §18, "Videos as frames"): making a video attached to a message into
/// frames, the ffmpeg that does it, and how long what's saved in each project's <c>.deventry/attachments</c> is kept.
/// <b>Keep attachments</b> was All clients' <b>Keep files sent to tabs</b> and keeps its key. All of it this computer's.
/// </summary>
public sealed partial class AttachmentsPage : SettingsPage, IDisposable
{
    private readonly CancellationTokenSource _closing = new();

    public AttachmentsPage(SettingsContext context) : base(context, SettingsCategory.Attachments)
    {
        Section("videos", "Videos",
        [
            Setting("attachments.videoFrames", "Make frames from videos", s => s.Attachments.VideoFrames, (s, v) => s.Attachments.VideoFrames = v,
                "A video you attach becomes frames the agent can look at, with a summary it reads first, since agents can't watch video.",
                "Deventry makes them with ffmpeg in the project's .deventry/attachments, which git ignores, and draws a contact sheet of them. The agent looks at the frames it needs, so the rest cost nothing.",
                ["video", "frames", "ffmpeg", "mp4", "mov", "screen recording", "contact sheet"]),
            Setting("attachments.ffmpegPath", "Path to FFmpeg", s => s.Attachments.FfmpegPath, (s, v) => s.Attachments.FfmpegPath = v,
                "Empty uses the first ffmpeg on your PATH, or one where WinGet, Homebrew or a package manager put it.",
                "ffprobe has to be beside it, as it is in ffmpeg's downloads. Deventry doesn't come with ffmpeg.",
                ["ffmpeg.exe", "ffprobe", "executable", "install", "winget", "homebrew", "brew", "download", "version"]),
            Setting("attachments.frameEverySeconds", "One frame every", s => s.Attachments.FrameEverySeconds, (s, v) => s.Attachments.FrameEverySeconds = v,
                "A long video's frames are spread further apart, so no more than five times At most are looked at.", keywords: ["interval", "rate"]),
            Setting("attachments.mostFrames", "At most", s => s.Attachments.MostFrames, (s, v) => s.Attachments.MostFrames = v,
                "Frames for each video. Past it, they're thinned evenly, keeping the first and the last.", keywords: ["limit", "maximum", "frames"]),
            Setting("attachments.largestSide", "Largest side", s => s.Attachments.LargestSide, (s, v) => s.Attachments.LargestSide = v,
                "Of each frame. A larger frame shows more, and costs more tokens to look at. A smaller video isn't enlarged.",
                keywords: ["size", "resolution", "width", "pixels", "tokens"]),
            Setting("attachments.skipSimilarFrames", "Skip frames that barely change", s => s.Attachments.SkipSimilarFrames, (s, v) => s.Attachments.SkipSimilarFrames = v,
                "So a screen recording, which is mostly still, comes down to the moments something happened.",
                "Each frame is compared with the last one kept, in .NET, at no cost in tokens. The summary says where each one changed.",
                ["duplicate", "similar", "screen recording", "change"]),
        ], description: "Agents can't watch video. Deventry makes a video you attach into frames for them.");
        Section("keeping", "Keeping them",
        [
            Setting("remoteClients.keepAttachments", "Keep attachments", s => s.RemoteClients.KeepAttachments, (s, v) => s.RemoteClients.KeepAttachments = v,
                "Videos' frames, and the PDFs and long logs remote clients send tabs, are saved in each project's .deventry/attachments, which git ignores. Older ones are deleted as a tab opens in the project.",
                keywords: ["attachment", "file", "pdf", "log", "retention", ".deventry", "delete", "frames", "keep files sent to tabs"]),
        ]);
    }

    public override string IconKey => "IconAttach";

    public override string Description => "Videos made into frames for the agents, and how long attachments are kept.";

    /// <summary>The window closed: a check or install still running is dropped. The window's view model is disposed more than once.</summary>
    public void Dispose()
    {
        if (!_closing.IsCancellationRequested)
        {
            _closing.Cancel();
        }
    }

    // ---- Videos -------------------------------------------------------------------------------------------------------

    public bool VideoFrames
    {
        get => Settings.Attachments.VideoFrames;
        set => Set(value, v => Settings.Attachments.VideoFrames = v);
    }

    public IReadOnlyList<AttachmentChoice<double>> FrameEveryChoices { get; } =
        [.. new[] { 0.5, 1, 2, 5, 10 }.Select(s => new AttachmentChoice<double>(s, s == 1 ? "1 second" : string.Create(CultureInfo.InvariantCulture, $"{s:0.#} seconds")))];

    public AttachmentChoice<double> FrameEvery
    {
        get => FrameEveryChoices.FirstOrDefault(c => c.Value == Settings.Attachments.FrameEverySeconds)
            ?? new AttachmentChoice<double>(Settings.Attachments.FrameEverySeconds, string.Create(CultureInfo.InvariantCulture, $"{Settings.Attachments.FrameEverySeconds:0.##} seconds"));
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => Settings.Attachments.FrameEverySeconds = v);
            }
        }
    }

    public IReadOnlyList<AttachmentChoice<int>> MostFramesChoices { get; } =
        [.. new[] { 10, 20, 40, 60, 100 }.Select(n => new AttachmentChoice<int>(n, string.Create(CultureInfo.InvariantCulture, $"{n} frames")))];

    public AttachmentChoice<int> MostFrames
    {
        get => MostFramesChoices.FirstOrDefault(c => c.Value == Settings.Attachments.MostFrames)
            ?? new AttachmentChoice<int>(Settings.Attachments.MostFrames, string.Create(CultureInfo.InvariantCulture, $"{Settings.Attachments.MostFrames} frames"));
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => Settings.Attachments.MostFrames = v);
            }
        }
    }

    public IReadOnlyList<AttachmentChoice<int>> LargestSideChoices { get; } =
        [.. new[] { 640, 960, 1280, 1920 }.Select(n => new AttachmentChoice<int>(n, string.Create(CultureInfo.InvariantCulture, $"{n} pixels")))];

    public AttachmentChoice<int> LargestSide
    {
        get => LargestSideChoices.FirstOrDefault(c => c.Value == Settings.Attachments.LargestSide)
            ?? new AttachmentChoice<int>(Settings.Attachments.LargestSide, string.Create(CultureInfo.InvariantCulture, $"{Settings.Attachments.LargestSide} pixels"));
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => Settings.Attachments.LargestSide = v);
            }
        }
    }

    public bool SkipSimilarFrames
    {
        get => Settings.Attachments.SkipSimilarFrames;
        set => Set(value, v => Settings.Attachments.SkipSimilarFrames = v);
    }

    // ---- The ffmpeg Deventry runs -------------------------------------------------------------------------------------

    /// <summary>Empty finds one. Applies to the next video.</summary>
    public string FfmpegPath
    {
        get => Settings.Attachments.FfmpegPath ?? "";
        set
        {
            var path = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (path == Settings.Attachments.FfmpegPath)
            {
                return;
            }
            Set(path, v => Settings.Attachments.FfmpegPath = v);
            CheckFfmpeg();
        }
    }

    [RelayCommand]
    private async Task BrowseFfmpegPathAsync()
    {
        if (await Services.Platform.PickFileAsync("Choose the ffmpeg program") is { } path)
        {
            FfmpegPath = path;
            OnPropertyChanged(nameof(FfmpegPath));
        }
    }

    /// <summary>
    /// The ffmpeg found and its version, under the box, as "ffmpeg 7.1 at " and then the path, which the page hides until
    /// its <b>Show</b> is pressed (DESIGN.md §14, "Private text"). Null until it's checked, and with a problem.
    /// </summary>
    [ObservableProperty]
    public partial string? FfmpegFoundPrefix { get; private set; }

    /// <summary>Where the ffmpeg found is: <c>C:\ffmpeg\bin\ffmpeg.exe</c>. Null with <see cref="FfmpegFoundPrefix"/>.</summary>
    [ObservableProperty]
    public partial string? FfmpegFoundPath { get; private set; }

    /// <summary>Why the ffmpeg set or found can't be used. Null while it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall), nameof(CanCopyInstall))]
    public partial string? FfmpegProblem { get; private set; }

    /// <summary>The latest check, for tests to wait on.</summary>
    internal Task Checking { get; private set; } = Task.CompletedTask;

    /// <summary>Checked each time the page shows, since ffmpeg can be installed, moved or updated while Deventry runs.</summary>
    public override void OnShown() => CheckFfmpeg();

    /// <summary>Resetting the section puts the path back: the ffmpeg found then is checked.</summary>
    protected override void OnReset() => CheckFfmpeg();

    /// <summary><b>Look again</b>, after installing ffmpeg.</summary>
    [RelayCommand]
    private Task LookAgainAsync()
    {
        CheckFfmpeg();
        return Checking;
    }

    private void CheckFfmpeg() => Checking = CheckFfmpegAsync();

    /// <summary>Runs <c>ffmpeg -version</c>, which a slow disk or a program that isn't ffmpeg can hold up: not on the UI thread.</summary>
    private async Task CheckFfmpegAsync()
    {
        var path = Settings.Attachments.FfmpegPath;
        var ffmpeg = Services.Ffmpeg;
        var token = _closing.Token;
        FfmpegCheck check;
        FfmpegInstall? plan;
        try
        {
            (check, plan) = await Task.Run(async () => (await ffmpeg.CheckAsync(token), ffmpeg.InstallPlan()), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // The path changed meanwhile: its own check follows.
        if (path != Settings.Attachments.FfmpegPath)
        {
            return;
        }
        FfmpegFoundPrefix = check.Problem is null ? $"ffmpeg {check.Version} at " : null;
        FfmpegFoundPath = check.Problem is null ? check.FfmpegPath : null;
        InstallPlan = plan;
        FfmpegProblem = check.Problem;
    }

    // ---- Installing ffmpeg ------------------------------------------------------------------------------------------

    /// <summary>How <b>Install ffmpeg</b> installs it here; null where Deventry knows no way, and Get ffmpeg is the way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall), nameof(CanCopyInstall), nameof(InstallText))]
    public partial FfmpegInstall? InstallPlan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    public partial bool IsInstalling { get; private set; }

    /// <summary>The last line the installer printed, then how it went.</summary>
    [ObservableProperty]
    public partial string? InstallOutput { get; private set; }

    /// <summary>ffmpeg isn't found, and Deventry can run the installer.</summary>
    public bool CanInstall => FfmpegProblem is not null && InstallPlan?.Spec is not null && !IsInstalling;

    /// <summary>ffmpeg isn't found, and the user runs the command themselves (Linux, which needs <c>sudo</c>).</summary>
    public bool CanCopyInstall => FfmpegProblem is not null && InstallPlan is { Spec: null };

    /// <summary>What <b>Install ffmpeg</b> runs, or the command to copy, said before it's run.</summary>
    public string? InstallText => InstallPlan is not { } plan
        ? null
        : plan.Spec is null ? $"Install it with {plan.CommandText}, in a terminal, then look again." : $"Install ffmpeg runs {plan.CommandText}.";

    [RelayCommand]
    private async Task InstallFfmpegAsync()
    {
        if (InstallPlan is not { Spec: not null } plan || IsInstalling)
        {
            return;
        }
        IsInstalling = true;
        InstallOutput = null;
        try
        {
            var ffmpeg = Services.Ffmpeg;
            var dispatcher = Services.Dispatcher;
            var token = _closing.Token;
            var result = await Task.Run(() => ffmpeg.InstallAsync(plan, line => dispatcher.Post(() => InstallOutput = line), token), token);
            InstallOutput = result.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            IsInstalling = false;
        }
        CheckFfmpeg();
    }

    /// <summary><b>Copy</b>: the command to install ffmpeg, for a terminal.</summary>
    [RelayCommand]
    private Task CopyInstallCommandAsync() => InstallPlan is { } plan ? Services.Platform.SetClipboardTextAsync(plan.CommandText) : Task.CompletedTask;

    /// <summary><b>Get ffmpeg</b>: ffmpeg's download page, which lists builds for each system.</summary>
    [RelayCommand]
    private Task GetFfmpegAsync() => Services.Platform.OpenUrlAsync(FfmpegTools.DownloadPage);

    // ---- Keeping them -------------------------------------------------------------------------------------------------

    public IReadOnlyList<RetentionChoice> AttachmentRetentionChoices { get; } =
        [.. Enum.GetValues<Core.Settings.RetentionPeriod>().Select(p => new RetentionChoice(p))];

    /// <summary><b>Keep attachments</b>: a month by default.</summary>
    public RetentionChoice KeepAttachments
    {
        get => AttachmentRetentionChoices.FirstOrDefault(c => c.Period == Settings.RemoteClients.KeepAttachments) ?? AttachmentRetentionChoices[2];
        set => Set(value?.Period ?? Core.Settings.RetentionPeriod.OneMonth, v => Settings.RemoteClients.KeepAttachments = v);
    }
}
