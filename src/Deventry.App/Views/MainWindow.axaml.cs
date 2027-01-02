using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Deventry.Platform.Shell.Windows;
using Deventry.App.Services;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private UsageWindow? _usageWindow;

    public MainWindow()
    {
        InitializeComponent();
        // Notifications are skipped for what's already in front of the user (DESIGN.md §10).
        Activated += (_, _) =>
        {
            _viewModel?.Services.Notifications.SetAppActive(true);
            // A game that runs by the clock waits while Deventry is in the back (DESIGN.md §18, "Games with Joulene").
            _viewModel?.Services.Games.SetAppActive(true);
            // Back from the OS's settings, perhaps with Reduce motion changed (DESIGN.md §3, "Accessibility").
            _ = _viewModel?.Services.ReadMotionPreferencesAsync(onlyIfStale: true);
            // Back from an editor, perhaps with deventry.json changed: the actions and links follow (DESIGN.md §18).
            if (_viewModel?.Shell?.SelectedTab is { } tab)
            {
                _ = tab.ProjectTools.RefreshFileAsync();
            }
            // Back from a terminal, perhaps, with a branch switched there: the tab rows follow (DESIGN.md §4, "Sidebar").
            foreach (var each in _viewModel?.Shell?.AllTabs ?? [])
            {
                each.RefreshBranch();
            }
            // Back from another machine, perhaps, with a scratch pad changed there (DESIGN.md §18, "Scratch pad").
            _viewModel?.Services.ScratchPads.OnAppActivated();
            // Back from another editor, perhaps, with an open file changed there (DESIGN.md §18, "Project files").
            _viewModel?.Shell?.OnAppActivated();
        };
        Deactivated += (_, _) =>
        {
            _viewModel?.Services.Notifications.SetAppActive(false);
            _viewModel?.Services.Games.SetAppActive(false);
        };
        // A narrow window leaves the busiest tabs, then the weekly chart, out of the detailed header (DESIGN.md §6).
        SizeChanged += (_, e) => _viewModel?.Usage?.SetDetailsWidth(e.NewSize.Width / _zoom);
        LayoutUpdated += (_, _) =>
        {
            FitTitleBar();
            FitHeaderEnd();
        };
        // With the header as the title bar, the logo is the window's icon to Windows: a click opens the window menu and a
        // double-click closes the window, as any window's icon does (DESIGN.md §3, "Window frame"). Avalonia 12.1's
        // hit-test values stop short of the icon's, which it passes on to Windows all the same. Elsewhere it drags.
        if (OperatingSystem.IsWindows())
        {
            Win32Properties.SetNonClientHitTestResult(HeaderIcon, (Win32Properties.Win32HitTestValue)WindowsTitleBar.WindowIcon);
        }
        else
        {
            HeaderIcon.IsHitTestVisible = false;
        }
    }

    /// <summary>The header's padding, and its gap to the window's buttons.</summary>
    private const double HeaderPadding = 10;

    /// <summary>The header's padding above and below, thin for the usage meters' two lines (MainWindow.axaml).</summary>
    private const double HeaderVerticalPadding = 3;

    /// <summary>
    /// With the header as the window's title bar (DESIGN.md §3, "Window frame"): the title bar as tall as the header's first
    /// row, which the window's buttons fill, and the header clear of them, at its right on Windows and its left on macOS.
    /// The buttons aren't zoomed with the header.
    /// </summary>
    private void FitTitleBar()
    {
        var merged = IsExtendedIntoWindowDecorations;
        var room = Controls.WindowFrame.ButtonsRoom(this, _zoom);
        var left = room.Left > 0 ? room.Left : HeaderPadding;
        var right = room.Right > 0 ? room.Right + (HeaderPadding / 2) : HeaderPadding;
        var padding = new Thickness(left, HeaderVerticalPadding, right, HeaderVerticalPadding);
        if (Header.Padding != padding)
        {
            Header.Padding = padding;
        }
        var height = (HeaderGrid.RowDefinitions[0].ActualHeight + padding.Top + padding.Bottom) * _zoom;
        if (merged && height > 0 && Math.Abs(ExtendClientAreaTitleBarHeightHint - height) > 0.5)
        {
            ExtendClientAreaTitleBarHeightHint = height;
        }
    }

    /// <summary>How wide the header's end is with the agents' lines in full and the processes' totals, when it last had them.</summary>
    private double _headerEndWidth;

    /// <summary>How wide it is with the agents' lines folded to their tighter limits, when it last had them.</summary>
    private double _headerEndNarrowWidth;

    /// <summary>
    /// A window too narrow for the session's meter and the weekly meters beside everything else in the header (DESIGN.md
    /// §6, "Header meters"), the trendline and the countdown gone already: the processes' totals make room, and the agents'
    /// lines fold to their dots, icons and tighter limits, then, narrower still, to their dots and icons (DESIGN.md §6, "The
    /// header's agents"), before the weekly meters go. Whether each fits goes by the header's end as wide as it was before
    /// it folded, so making the room doesn't bring it straight back, nor, while it's folded, the trendline or the countdown
    /// (the meters' Lean).
    /// </summary>
    private void FitHeaderEnd()
    {
        if (_viewModel is not { } main)
        {
            return;
        }
        if (!main.IsHeaderNarrow)
        {
            _headerEndWidth = HeaderEnd.DesiredSize.Width;
        }
        else if (!main.IsHeaderNarrower)
        {
            _headerEndNarrowWidth = HeaderEnd.DesiredSize.Width;
        }
        var meters = this.FindControl<Controls.UsageMetersPanel>(main.Usage?.IsCompact == true ? "CompactMeters" : "FullMeters");
        var narrow = false;
        var narrower = false;
        if (main.HasUsage && meters is not null && this.FindControl<Button>("UsageMeters") is { } button
            && this.FindControl<Button>("UsageDetailsToggle") is { } chevron)
        {
            var left = HeaderGrid.ColumnDefinitions[0].ActualWidth + meters.CoreWidth + button.Padding.Left + button.Padding.Right
                + chevron.DesiredSize.Width + 2;
            narrow = left + _headerEndWidth > HeaderGrid.Bounds.Width + 0.5;
            narrower = narrow && _headerEndNarrowWidth > 0 && left + _headerEndNarrowWidth > HeaderGrid.Bounds.Width + 0.5;
        }
        if (main.IsHeaderNarrow != narrow)
        {
            main.IsHeaderNarrow = narrow;
        }
        if (main.IsHeaderNarrower != narrower)
        {
            main.IsHeaderNarrower = narrower;
        }
    }

    private int _zoomPercent = 100;

    private double _zoom = 1;

    /// <summary>
    /// Scales the window's content (DESIGN.md §3, "Accessibility"): <paramref name="percent"/> of its size, 100 for none.
    /// Popups and menus keep their size.
    /// </summary>
    public void UseZoom(int percent)
    {
        if (percent == _zoomPercent)
        {
            return;
        }
        _zoomPercent = percent;
        _zoom = percent / 100.0;
        Zoomed.LayoutTransform = percent == 100 ? null : new ScaleTransform(_zoom, _zoom);
        if (_viewModel?.Usage is { } usage && Bounds.Width > 0)
        {
            usage.SetDetailsWidth(Bounds.Width / _zoom);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.BringToFrontRequested -= BringToFront;
            _viewModel.Services.SettingsChanged -= OnSettingsChanged;
        }
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.BringToFrontRequested += BringToFront;
            _viewModel.Services.SettingsChanged += OnSettingsChanged;
            _viewModel.Services.Notifications.SetAppActive(IsActive);
            if (_viewModel.Usage is { } usage)
            {
                UseUsage(usage);
            }
        }
        UseShellForTokens(_viewModel?.Shell);
    }

    /// <summary>Settings → Appearance → Use the system's title bar applies at once (DESIGN.md §3, "Window frame").</summary>
    private void OnSettingsChanged(object? sender, EventArgs e) => _viewModel?.TitleBarSettingChanged();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.Usage) && _viewModel?.Usage is { } usage)
        {
            UseUsage(usage);
        }
        if (e.PropertyName == nameof(MainWindowViewModel.Shell))
        {
            UseShellForTokens(_viewModel?.Shell);
        }
    }

    private void UseUsage(UsageViewModel usage)
    {
        usage.ShowUsagePanel = ShowUsagePanelAsync;
        if (Bounds.Width > 0)
        {
            usage.SetDetailsWidth(Bounds.Width / _zoom);
        }
    }

    /// <summary>
    /// For a clicked notification or another launch: restore the window if minimized and bring it to the front; not while
    /// Deventry leaves the focus alone (DESIGN.md §9, "Taking screenshots without the focus").
    /// </summary>
    private void BringToFront()
    {
        if (UnfocusedWindows.IsOn)
        {
            return;
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Show();
        // Toggling Topmost gets past Windows' foreground lock, which otherwise only flashes the taskbar button.
        Topmost = true;
        Topmost = false;
        Activate();
    }

    /// <summary>
    /// The Usage panel (DESIGN.md §6). One at a time; clicking the header again brings it forward. It opens on the agent
    /// given, or the selected tab's, and an agent's own <b>Usage window</b> shows that agent in the one that's open.
    /// </summary>
    private Task ShowUsagePanelAsync(IAgentType? agent)
    {
        if (_viewModel is not { Usage: { } header, Services.Usage: { } tracker } main)
        {
            return Task.CompletedTask;
        }
        if (_usageWindow is not null)
        {
            if (_usageWindow.DataContext is UsagePanelViewModel open)
            {
                if (agent is not null)
                {
                    open.Show(agent);
                }
                open.Refresh();
            }
            UnfocusedWindows.Activate(_usageWindow);
            return Task.CompletedTask;
        }
        var panel = new UsagePanelViewModel(main.Services, tracker, header, id => main.Shell?.AllTabs.FirstOrDefault(t => t.Id == id)?.ShownName,
            tab => main.Shell?.ShowTokenBreakdown(tab), a => main.HeaderAgents?.For(a));
        if (agent is not null)
        {
            panel.Show(agent);
        }
        void OnTurnRecorded(string tabId) => panel.Refresh();
        void OnTurnsImported(IReadOnlyCollection<string> accountNames) => panel.Refresh();
        tracker.TurnRecorded += OnTurnRecorded;
        tracker.SamplesImported += panel.Refresh;
        tracker.TurnsImported += OnTurnsImported;
        _usageWindow = new UsageWindow { DataContext = panel };
        _usageWindow.Closed += (_, _) =>
        {
            tracker.TurnRecorded -= OnTurnRecorded;
            tracker.SamplesImported -= panel.Refresh;
            tracker.TurnsImported -= OnTurnsImported;
            panel.Dispose();
            _usageWindow = null;
        };
        _usageWindow.Show(this);
        return Task.CompletedTask;
    }

    /// <summary>The remote clients' entries in the header's menu, as they were last made.</summary>
    private readonly List<MenuItem> _remoteMenuItems = [];

    /// <summary>
    /// The header's menu opens: makes its section of the remote clients that are on (DESIGN.md §18, "In the header's menu"),
    /// each with its settings and its state under them, then the quiet, before <b>Remote clients settings…</b>.
    /// </summary>
    private void OnMainMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout menu || _viewModel is not { Shell: { } shell, RemoteClients: var remote })
        {
            return;
        }
        foreach (var item in _remoteMenuItems)
        {
            menu.Items.Remove(item);
        }
        _remoteMenuItems.Clear();
        var clients = remote.Clients;
        foreach (var client in clients)
        {
            _remoteMenuItems.Add(Entry(client.SettingsText, client.IconKey, shell.OpenSettingCommand, client.SettingsTarget));
            _remoteMenuItems.Add(Note(client.StatusText, client.NeedsUser));
        }
        if (clients.Count > 0)
        {
            _remoteMenuItems.Add(remote.IsQuiet
                ? Entry("Resume messages", "IconSettingsActions", remote.ResumeCommand)
                : Entry("Quiet for an hour", "IconMarkPause", remote.QuietForAnHourCommand));
            if (remote.SharedLine is { } shared)
            {
                _remoteMenuItems.Add(Note(shared));
            }
        }
        var at = menu.Items.IndexOf(RemoteClientsEntry);
        foreach (var item in _remoteMenuItems)
        {
            menu.Items.Insert(at++, item);
        }

        MenuItem Entry(string text, string icon, System.Windows.Input.ICommand command, object? parameter = null) => new()
        {
            Header = text,
            Command = command,
            CommandParameter = parameter,
            Icon = new Avalonia.Controls.Shapes.Path { Classes = { "menuicon" }, Data = this.FindResource(icon) as Geometry },
        };

        static MenuItem Note(string text, bool warns = false)
        {
            var words = new TextBlock { Text = text };
            words.Classes.Set("warning", warns);
            var note = new MenuItem { Classes = { "menunote", "under" }, Header = words, IsEnabled = false };
            Avalonia.Automation.AutomationProperties.SetName(note, text);
            return note;
        }
    }

    /// <summary>The timed messages' section of the cup's menu, as it was last made.</summary>
    private readonly List<object> _timedMenuItems = [];

    /// <summary>The section was made for the menu open now: a right-click makes it as the menu opens.</summary>
    private bool _timedMenuMade;

    /// <summary>
    /// The menu opened without a right-click, as the command channel and tests open it, which doesn't say it's opening:
    /// its section is made now.
    /// </summary>
    private void OnKeepAwakeMenuOpened(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!_timedMenuMade)
        {
            OnKeepAwakeMenuOpening(sender, new CancelEventArgs());
        }
    }

    private void OnKeepAwakeMenuClosed(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _timedMenuMade = false;

    /// <summary>
    /// The cup's menu opens (DESIGN.md §18, "Timed messages", "The header's cup"): first the timed messages, each opening
    /// <b>Edit…</b> and <b>Clear…</b>, with a skipped one's reason under it; then <b>Clear all…</b> with more than one, and
    /// <b>Add a timed message…</b>; then keeping awake. Made again each time, from the messages as they are.
    /// </summary>
    private void OnKeepAwakeMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || _viewModel is not { Shell: { } shell } main)
        {
            return;
        }
        _timedMenuMade = true;
        foreach (var item in _timedMenuItems)
        {
            menu.Items.Remove(item);
        }
        _timedMenuItems.Clear();
        var rows = main.TimedMessages.Rows;
        _timedMenuItems.Add(new MenuItem { Classes = { "menusection" }, Header = "Timed messages", IsEnabled = false });
        foreach (var row in rows)
        {
            var entry = new MenuItem { Header = row.MenuText };
            entry.Items.Add(new MenuItem { Header = "Edit…", Command = shell.EditTimedMessageCommand, CommandParameter = row });
            entry.Items.Add(new MenuItem { Header = "Clear…", Command = shell.ClearTimedMessageCommand, CommandParameter = row });
            _timedMenuItems.Add(entry);
            if (row.Skipped is { } skipped)
            {
                _timedMenuItems.Add(new MenuItem { Header = new TextBlock { Text = skipped, Classes = { "small", "warning" } }, IsEnabled = false });
            }
        }
        if (rows.Count > 1)
        {
            _timedMenuItems.Add(new MenuItem { Header = "Clear all…", Command = shell.ClearAllTimedMessagesCommand });
        }
        _timedMenuItems.Add(new MenuItem
        {
            Header = "Add a timed message…",
            Command = shell.NewTimedMessageCommand,
            Icon = new Avalonia.Controls.Shapes.Path { Classes = { "menuicon" }, Data = this.FindResource("IconClock") as Geometry },
        });
        _timedMenuItems.Add(new Separator());
        for (var i = 0; i < _timedMenuItems.Count; i++)
        {
            menu.Items.Insert(i, _timedMenuItems[i]);
        }
    }
}
