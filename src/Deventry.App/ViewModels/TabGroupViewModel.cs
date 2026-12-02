using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Media;
using Deventry.Core;
using Deventry.Core.Accounts;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>Tabs that share a working folder, shown together like browser tab groups (DESIGN.md §4, "Grouped by folder").</summary>
public sealed partial class TabGroupViewModel : ObservableObject
{
    /// <summary>The colors a new group takes in turn, and the swatches of the color picker.</summary>
    public static readonly IReadOnlyList<NamedColor> Palette =
    [
        new("Blue", Color.Parse("#4C8DFF")), new("Green", Color.Parse("#3DBE72")), new("Orange", Color.Parse("#F29B38")),
        new("Purple", Color.Parse("#A66BFF")), new("Pink", Color.Parse("#F25CA2")), new("Teal", Color.Parse("#25B8B8")),
        new("Yellow", Color.Parse("#D9B51A")), new("Red", Color.Parse("#F2555A")),
    ];

    public TabGroupViewModel(string folder, Color color, bool isCollapsed)
    {
        Folder = folder;
        Color = color;
        IsCollapsed = isCollapsed;
        FolderLabel = FolderName;
        SidebarTabs = Tabs;
        Tabs.CollectionChanged += OnTabsChanged;
    }

    public string Folder { get; }

    public string FolderName => Formats.FolderName(Folder);

    /// <summary>A Claude Code worktree tab can be opened in this folder and agent view (DESIGN.md §4, "Worktree tabs").</summary>
    public bool CanMakeWorktrees => _filter.Includes(Core.Agents.AgentKinds.ClaudeCode, _settings) && (_canMakeWorktrees ??= Core.Git.GitInfo.TryGetBranch(Folder) is not null);

    private bool? _canMakeWorktrees;

    /// <summary>The folder name, or <c>parent/name</c> when two groups would otherwise look the same.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string FolderLabel { get; set; }

    /// <summary>A name the user gave the group, remembered for its folder; null for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(HasName))]
    public partial string? Name { get; set; }

    public bool HasName => Name is not null;

    /// <summary>The user's name for the group, else <see cref="FolderLabel"/>.</summary>
    public string Label => Name ?? FolderLabel;

    /// <summary>The account the group's new tabs use (DESIGN.md §4, "Accounts"); null for Default.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LabelAccountTag), nameof(HasLabelAccountTag))]
    public partial ClaudeAccount? Account { get; set; }

    /// <summary>The tag beside the label, for an account other than Default.</summary>
    public AccountTag? LabelAccountTag => AccountTag.For(Account, showDefault: false);

    public bool HasLabelAccountTag => _filter.Includes(Core.Agents.AgentKinds.ClaudeCode, _settings) && LabelAccountTag is not null;

    /// <summary><b>Account ▸</b> in the group's menu, which the shell keeps current; empty while there's only Default.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountMenu))]
    public partial IReadOnlyList<AccountMenuItem> AccountMenu { get; set; } = [];

    public bool HasAccountMenu => _filter.Includes(Core.Agents.AgentKinds.ClaudeCode, _settings) && AccountMenu.Count > 0;

    /// <summary>The shell's handler for <see cref="ChooseAccountCommand"/>.</summary>
    internal Action<TabGroupViewModel, string?>? AccountChosen { get; set; }

    /// <summary>An account picked in <b>Account ▸</b>: the group's new tabs use it.</summary>
    [RelayCommand]
    private void ChooseAccount(string? accountId) => AccountChosen?.Invoke(this, accountId);

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    private SessionAgentFilter _filter = SessionAgentFilter.Choices[0];
    private AppSettings? _settings;

    public IReadOnlyList<TabViewModel> SidebarTabs { get; private set; }

    public bool IsInSidebar => _filter.Agent is null || SidebarTabs.Count > 0 || HasPastSessions || HasFiles || HasTickets;

    internal void FilterTabs(SessionAgentFilter filter, AppSettings? settings = null)
    {
        _filter = filter;
        _settings = settings;
        UpdateSidebarTabs();
        OnPropertyChanged(nameof(CanMakeWorktrees));
        OnPropertyChanged(nameof(HasLabelAccountTag));
        OnPropertyChanged(nameof(HasAccountMenu));
        Tickets?.WorktreeAvailabilityChanged();
    }

    private void UpdateSidebarTabs()
    {
        SidebarTabs = [.. Tabs.Where(t => _filter.Includes(t.Agent.Kind, _settings))];
        OnPropertyChanged(nameof(SidebarTabs));
        OnPropertyChanged(nameof(UrgentGlyph));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ProjectTab));
        OnPropertyChanged(nameof(ProjectTools));
        OnProjectOnlyChanged();
    }

    /// <summary>The tab of the group used last, which the shell says as tabs are selected.</summary>
    private TabViewModel? _usedTab;

    /// <summary>
    /// The tab whose project tools the project's icon on the group's row shows and runs (DESIGN.md §18, "Project tools"):
    /// the one used last, so a job's busy dot and runs are the tab's that was being worked in; else the first. Null with
    /// only the group's Project Files tab open.
    /// </summary>
    public TabViewModel? ProjectTab => _usedTab is { } used && SidebarTabs.Contains(used) ? used : SidebarTabs.FirstOrDefault();

    /// <summary>
    /// The project tools the project's icon on the group's row shows (DESIGN.md §18, "Project tools"): its
    /// <see cref="ProjectTab"/>'s, or with no session tab open, the folder's own, which the shell makes the first time
    /// they're asked for and keeps for when the group's tabs close again.
    /// </summary>
    public ProjectToolsViewModel? ProjectTools => ProjectTab?.ProjectTools ?? (FolderTools ??= MakeFolderTools?.Invoke(this));

    /// <summary>The folder's project tools while no tab is open; null until they're first asked for.</summary>
    internal ProjectToolsViewModel? FolderTools { get; private set; }

    /// <summary>The folder's own project tools, made now if they weren't: for the project's settings, with or without a tab.</summary>
    internal ProjectToolsViewModel? OwnFolderTools => FolderTools ??= MakeFolderTools?.Invoke(this);

    /// <summary>Makes <see cref="FolderTools"/>, which the shell sets as it makes the group.</summary>
    internal Func<TabGroupViewModel, ProjectToolsViewModel>? MakeFolderTools { get; set; }

    /// <summary><paramref name="tab"/>, one of the group's, was selected: its project tools are the group's from now on.</summary>
    internal void Used(TabViewModel tab)
    {
        if (ReferenceEquals(_usedTab, tab) || !Tabs.Contains(tab))
        {
            return;
        }
        _usedTab = tab;
        OnPropertyChanged(nameof(ProjectTab));
        OnPropertyChanged(nameof(ProjectTools));
    }

    /// <summary>
    /// The group's Project Files tab (DESIGN.md §18, "Project files"), its first row; null while it isn't open. It keeps
    /// the group in the sidebar with no session tab left.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles), nameof(HasNoFiles))]
    public partial ProjectFilesViewModel? Files { get; set; }

    public bool HasFiles => Files is not null;

    public bool HasNoFiles => Files is null;

    /// <summary>
    /// The group's Tickets tab (DESIGN.md §18, "Tickets"), after its Project Files tab; null while it isn't open. It
    /// keeps the group in the sidebar as the Files tab does.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTickets))]
    public partial TicketsViewModel? Tickets { get; set; }

    public bool HasTickets => Tickets is not null;

    partial void OnTicketsChanged(TicketsViewModel? value) => OnProjectOnlyChanged();

    /// <summary>The folder has a ticket source, so its row has the <b>Tickets</b> button; the shell reads it off the UI thread.</summary>
    [ObservableProperty]
    public partial bool HasTicketSources { get; set; }

    /// <summary>
    /// Neither a session tab nor its Project Files tab is open, and the group isn't one of Claude Code's projects: it
    /// leaves the sidebar.
    /// </summary>
    public bool IsEmpty => Tabs.Count == 0 && Files is null && Tickets is null && !IsClaudeProject;

    /// <summary>
    /// A folder Claude Code has sessions in, kept in the sidebar while Settings → Tabs → <b>Show Claude Code's projects
    /// in the sidebar</b> is on, tab or no tab (DESIGN.md §4, "Claude Code's projects").
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectOnly), nameof(CanClose), nameof(ShowsPastSessionsFold), nameof(ShowsPastSessionList), nameof(ShowsMorePastSessions),
        nameof(RemovePastSessionsText), nameof(RemovePastSessionsTip), nameof(HasMenuEnd))]
    public partial bool IsClaudeProject { get; set; }

    /// <summary>One of Claude Code's projects with nothing open in it: its menu has no <b>Close group</b>.</summary>
    public bool IsProjectOnly => IsClaudeProject && Tabs.Count == 0 && Files is null && Tickets is null;

    private bool OnlyPastSessionsShown => IsClaudeProject && SidebarTabs.Count == 0 && !HasFiles && !HasTickets;

    public bool CanClose => !OnlyPastSessionsShown;

    /// <summary>How many past sessions are listed at the end of the group, before <b>Show all in History…</b>.</summary>
    public const int PastSessionsShown = 5;

    /// <summary>
    /// The folder's past sessions that aren't open in a tab, newest first (DESIGN.md §4, "Claude Code's projects");
    /// empty while the setting is off.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInSidebar), nameof(HasPastSessions), nameof(PastSessionsText), nameof(ShownPastSessions), nameof(HasMorePastSessions), nameof(ShowsPastSessionsFold),
        nameof(ShowsPastSessionList), nameof(ShowsMorePastSessions), nameof(HasMenuEnd))]
    public partial IReadOnlyList<PastSessionRow> PastSessions { get; set; } = [];

    public bool HasPastSessions => PastSessions.Count > 0;

    /// <summary>The fold's row: <i>12 past sessions</i>.</summary>
    public string PastSessionsText => $"{PastSessions.Count} past session{(PastSessions.Count == 1 ? "" : "s")}";

    /// <summary>The latest few, under the fold.</summary>
    public IReadOnlyList<PastSessionRow> ShownPastSessions => PastSessions.Count <= PastSessionsShown ? PastSessions : [.. PastSessions.Take(PastSessionsShown)];

    public bool HasMorePastSessions => PastSessions.Count > PastSessionsShown;

    /// <summary>Whether the user unfolded the past sessions; remembered for the folder on this machine.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPastSessionList), nameof(ShowsMorePastSessions), nameof(PastSessionsTip))]
    public partial bool IsPastSessionsExpanded { get; set; }

    /// <summary>
    /// The fold's row, <i>12 past sessions</i>, under a group's tabs. A group with nothing open has no tabs to fold
    /// its sessions under, so lists them straight away instead.
    /// </summary>
    public bool ShowsPastSessionsFold => HasPastSessions && !OnlyPastSessionsShown;

    /// <summary>The latest sessions are listed: unfolded, or in a group with nothing open.</summary>
    public bool ShowsPastSessionList => HasPastSessions && (IsPastSessionsExpanded || OnlyPastSessionsShown);

    /// <summary><b>Show all in History…</b> shows under the listed sessions, when there are more.</summary>
    public bool ShowsMorePastSessions => ShowsPastSessionList && HasMorePastSessions;

    public string PastSessionsTip => IsPastSessionsExpanded ? "Fold the past sessions away" : "List the past sessions";

    /// <summary>
    /// The group menu's last section, in <b>Close group</b>'s place for a group showing only past sessions: <b>Remove from
    /// the sidebar</b>, as the group goes with them; <b>Remove past sessions</b> for one with tabs, which stay.
    /// </summary>
    public string RemovePastSessionsText => OnlyPastSessionsShown ? "Remove from the sidebar" : "Remove past sessions";

    /// <summary>The line before the menu's last section, which has <b>Remove past sessions</b>, <b>Close group</b>, or both.</summary>
    public bool HasMenuEnd => CanClose || HasPastSessions;

    /// <summary><see cref="RemovePastSessionsText"/>'s tip: what it does to a group with nothing open, and to one with tabs.</summary>
    public string RemovePastSessionsTip => OnlyPastSessionsShown
        ? "Takes the folder's past sessions, and with them the group, off the sidebar. History still lists them."
        : "Takes the folder's past sessions off the sidebar; its tabs stay. History still lists them.";

    /// <summary>When the folder's latest session was last used, to order Claude Code's projects by; null with none.</summary>
    public DateTimeOffset? LastSessionActivity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Brush), nameof(SoftBrush))]
    public partial Color Color { get; set; }

    public IBrush Brush => new SolidColorBrush(Color);

    public IBrush SoftBrush => new SolidColorBrush(Color, 0.18);

    partial void OnColorChanged(Color value)
    {
        foreach (var tab in Tabs)
        {
            tab.GroupColor = value;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded), nameof(CollapseMenuText))]
    public partial bool IsCollapsed { get; set; }

    public bool IsExpanded => !IsCollapsed;

    public string CollapseMenuText => IsCollapsed ? "Expand group" : "Collapse group";

    /// <summary>
    /// The group is pinned: it sits first in the sidebar, among the other pinned groups, however recently it was used
    /// (DESIGN.md §4, "Grouped by folder"). Remembered for its folder.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinMenuText))]
    public partial bool IsPinned { get; set; }

    /// <summary>The group menu's item: what a click does.</summary>
    public string PinMenuText => IsPinned ? "Unpin from the top" : "Pin to the top";

    /// <summary>
    /// The last of the pinned groups, which ends their band at the top of the sidebar (DESIGN.md §4, "Pinning a group").
    /// Set by the shell as the groups change.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLastPinned { get; set; }

    /// <summary>The first group after the pinned ones: the divider between them goes over it.</summary>
    [ObservableProperty]
    public partial bool HasDividerAbove { get; set; }

    /// <summary>The most urgent status among the group's tabs, shown when it's collapsed.</summary>
    public string UrgentGlyph => RowUrgencies.Glyph(SidebarTabs.Select(t => RowUrgencies.Of(t.Status)).DefaultIfEmpty().Max());

    public string Summary => $"{SidebarTabs.Count} tab{(SidebarTabs.Count == 1 ? "" : "s")} in {Folder}";

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var tab in e.NewItems?.OfType<TabViewModel>() ?? [])
        {
            tab.PropertyChanged += OnTabPropertyChanged;
            // Joulene on the composer's circlet gem takes the group's colour (DESIGN.md §5).
            tab.GroupColor = Color;
        }
        foreach (var tab in e.OldItems?.OfType<TabViewModel>() ?? [])
        {
            tab.PropertyChanged -= OnTabPropertyChanged;
        }
        UpdateSidebarTabs();
    }

    partial void OnFilesChanged(ProjectFilesViewModel? value) => OnProjectOnlyChanged();

    /// <summary>Something open came or went: <b>Close group</b>, and how the past sessions show, may change.</summary>
    private void OnProjectOnlyChanged()
    {
        OnPropertyChanged(nameof(IsInSidebar));
        OnPropertyChanged(nameof(IsProjectOnly));
        OnPropertyChanged(nameof(CanClose));
        OnPropertyChanged(nameof(ShowsPastSessionsFold));
        OnPropertyChanged(nameof(ShowsPastSessionList));
        OnPropertyChanged(nameof(ShowsMorePastSessions));
        OnPropertyChanged(nameof(RemovePastSessionsText));
        OnPropertyChanged(nameof(RemovePastSessionsTip));
        OnPropertyChanged(nameof(HasMenuEnd));
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabViewModel.Status))
        {
            OnPropertyChanged(nameof(UrgentGlyph));
        }
    }

    /// <summary>A color as it's saved and typed: <c>#RRGGBB</c>. Group colors are opaque.</summary>
    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// Reads a color typed or saved as <c>#RRGGBB</c> or <c>#RGB</c>, with or without the <c>#</c>. Any transparency is
    /// dropped.
    /// </summary>
    public static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        var hex = text?.Trim().TrimStart('#') ?? "";
        if (hex.Length is not (3 or 6) || !hex.All(char.IsAsciiHexDigit) || !Color.TryParse("#" + hex, out var parsed))
        {
            return false;
        }
        color = Color.FromRgb(parsed.R, parsed.G, parsed.B);
        return true;
    }
}

/// <summary>
/// A past session under its folder's group in the sidebar (DESIGN.md §4, "Claude Code's projects"): History's entry, with
/// the short line the row shows under its name, <i>2 h ago · 14 messages</i>.
/// </summary>
public sealed record PastSessionRow(HistoryEntry Entry, string Detail)
{
    public string Title => Entry.Title;

    public TabMark? Mark => Entry.Mark;

    public bool HasMark => Entry.Mark is not null;

    public string? MarkTip => Entry.MarkTip;

    /// <summary>The row's tip: the first prompt, when the name isn't it.</summary>
    public string Tip => Entry.HasFirstPrompt ? $"{Entry.Title}\n{Entry.FirstPrompt}" : Entry.Title;

    public string AccessibleName => $"{Entry.Title}, {Detail}";

    /// <summary>Its × and the menu's item: they take it off the sidebar, not out of History.</summary>
    public const string RemoveTip = "Remove from the sidebar. History still lists it, and it's back once you use it again.";

    public string RemoveName => $"Remove {Entry.Title} from the sidebar";
}

/// <summary>One of the group colors, with the name its swatch has for screen readers and in its tip.</summary>
public sealed record NamedColor(string Name, Color Color)
{
    /// <summary>Its name, as a list that picks one (Settings → Claude Code → Accounts) shows and reads it out.</summary>
    public override string ToString() => Name;
}
