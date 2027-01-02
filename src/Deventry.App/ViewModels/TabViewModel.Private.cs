using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// <b>Private tab</b>, in the tab's menu (DESIGN.md §4, "Private tabs"), for sharing the screen: while it's ticked, nothing
/// Deventry shows says what the tab is or what it's doing. Its row, its pane and the tool windows that follow it are covered,
/// and it goes by <see cref="PrivateName"/> everywhere else. Only what's shown changes: its session, its name and what the
/// remote clients and other machines hear of it stay as they are.
/// </summary>
public sealed partial class TabViewModel
{
    /// <summary>What a private tab is called wherever its name would be.</summary>
    public const string PrivateName = "Private tab";

    public const string PrivateMenuTip = "Hides its name, what it's doing and its conversation, for when you share your screen";

    public bool IsPrivate => State.IsPrivate;

    /// <summary>The tab itself while it's private, for what the sidebar makes only then: the row that says nothing of it.</summary>
    public TabViewModel? PrivateSelf => IsPrivate ? this : null;

    /// <summary>The tab's name as Deventry shows it: <see cref="DisplayName"/>, or <see cref="PrivateName"/> while it's private.</summary>
    public string ShownName => IsPrivate ? PrivateName : DisplayName;

    /// <summary>How a private tab stands, on its row and its cover: no more than its status icon says.</summary>
    public string PrivateDetail => Status switch
    {
        TabStatus.NotStarted => "Not started",
        TabStatus.Starting => "Starting…",
        TabStatus.Working => "Working",
        TabStatus.NeedsInput => "Waiting for you",
        TabStatus.Unread => "Finished",
        TabStatus.Error => "Stopped",
        TabStatus.Exited => "Not running",
        _ => "Idle",
    };

    [RelayCommand]
    private void TogglePrivate() => SetPrivate(!IsPrivate);

    /// <summary>Covers the tab, or shows it again, and a thread's sub-threads with it: they do its work, in its project.</summary>
    internal void SetPrivate(bool on)
    {
        foreach (var subThread in SubThreads)
        {
            subThread.SetPrivate(on);
        }
        if (IsPrivate == on)
        {
            return;
        }
        State.IsPrivate = on;
        // The name being typed shows it too.
        IsRenaming = false;
        OnPropertyChanged(nameof(IsPrivate));
        OnPropertyChanged(nameof(PrivateSelf));
        OnPropertyChanged(nameof(ShownName));
        OnPropertyChanged(nameof(InfoRows));
        RowsUnderChanged();
        if (on)
        {
            // The ones already sent say what it's doing, in the system's list of them.
            _services.Notifications.ClearTab(Id);
        }
        _shell.OnTabPrivacyChanged(this);
        _services.SaveState();
    }

    /// <summary><paramref name="text"/> about the tab, or while it's private, <paramref name="instead"/>, which says nothing of what it's on.</summary>
    private string Shown(string text, string instead) => IsPrivate ? instead : text;
}
