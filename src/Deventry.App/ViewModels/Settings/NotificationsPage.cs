using Deventry.Core.Settings;

namespace Deventry.App.ViewModels.Settings;

/// <summary>Settings → Notifications (DESIGN.md §10): each kind on or off, the Dock or taskbar badge and the icon.</summary>
public sealed class NotificationsPage : SettingsPage
{
    public NotificationsPage(SettingsContext context) : base(context, SettingsCategory.Notifications)
    {
        Section("notify", "Notify me when",
        [
            Setting("notifications.turnFinished", "A tab finishes its turn", s => s.Notifications.TurnFinished, (s, v) => s.Notifications.TurnFinished = v,
                keywords: ["done", "complete"]),
            Setting("notifications.needsInput", "A tab needs permission or an answer", s => s.Notifications.NeedsInput, (s, v) => s.Notifications.NeedsInput = v,
                keywords: ["prompt", "question", "waiting"]),
            Setting("notifications.processErrors", "A tab's agent stops with an error", s => s.Notifications.ProcessErrors, (s, v) => s.Notifications.ProcessErrors = v,
                keywords: ["crash"]),
            Setting("notifications.usageAlerts", "Usage crosses a warning level, is on pace to run out, or resets", s => s.Notifications.UsageAlerts, (s, v) => s.Notifications.UsageAlerts = v,
                keywords: ["usage alerts", "limit"]),
            Setting("notifications.signIn", "An agent needs me to sign in", s => s.Notifications.SignIn, (s, v) => s.Notifications.SignIn = v,
                keywords: ["login", "account"]),
            Setting("notifications.updateReady", "An agent's update is ready", s => s.Notifications.UpdateReady, (s, v) => s.Notifications.UpdateReady = v,
                keywords: ["version", "claude code update", "codex update", "copilot update", "antigravity update", "installed"]),
            Setting("notifications.projectActions", "A project action finishes", s => s.Notifications.ProjectActions, (s, v) => s.Notifications.ProjectActions = v,
                keywords: ["build", "job", "run"]),
            Setting("notifications.timedMessages", "A timed message is sent or skipped", s => s.Notifications.TimedMessages, (s, v) => s.Notifications.TimedMessages = v,
                keywords: ["schedule", "scheduled", "timer", "morning"]),
        ], description: "Only when Deventry isn't in front. Clicking one brings it to the front, on that tab. Check-ins have their own, in Tabs.");
        Section("icon", "The Dock or taskbar icon",
        [
            Setting("notifications.badge", "Show how many tabs need you", s => s.Notifications.Badge, (s, v) => s.Notifications.Badge = v,
                "A number on the icon.", keywords: ["badge", "count", "dock", "taskbar"]),
            Setting("notifications.iconStyle", "Show what tabs are doing with", s => s.Notifications.IconStyle, (s, v) => s.Notifications.IconStyle = v,
                IconStyleDescription, "With motion reduced, Deventry's show what the tabs are doing without moving.",
                ["dock", "taskbar", "animation", "animate", "progress", "bounce", "flash", "launcher", "system"]),
        ]);
    }

    /// <summary>What each choice of <b>Show what tabs are doing with</b> shows, on this system.</summary>
    private static string IconStyleDescription =>
        OperatingSystem.IsMacOS()
            ? "Deventry's: the Dock icon lights its chevrons while tabs work, shows an hourglass while one waits for a usage limit to reset, and asks while one needs you. The system's: it stays still, and bounces until you come back when a tab needs you."
        : OperatingSystem.IsLinux()
            ? "Your dock or panel shows the number, a bar filling up to a usage limit's reset, and asks for your attention when a tab needs you, if it follows the launcher API, as KDE Plasma, Ubuntu's dock and Dash to Dock do. Deventry's are the system's here."
        : "Deventry's: chevrons on the taskbar button while tabs work, and an hourglass while one waits for a usage limit to reset. The system's: the button's progress bar, green while tabs work, yellow filling up to a usage limit's reset, and red while a tab needs you, with Windows' own number when Deventry is installed.";

    public IReadOnlyList<SettingChoice<AppIconStyle>> IconStyleChoices { get; } =
    [
        new(AppIconStyle.Deventry, "Deventry's animations"),
        new(AppIconStyle.System, "The system's own"),
        new(AppIconStyle.None, "Nothing"),
    ];

    public override string IconKey => "IconSettingsNotifications";

    public override string Description => "When Deventry tells you something needs you.";

    /// <summary>False when this machine can't show OS notifications, for example a macOS build run outside its app bundle.</summary>
    public bool NotificationsAvailable => Services.Notifications.IsAvailable;

    public bool NotifyTurnFinished
    {
        get => Settings.Notifications.TurnFinished;
        set => Set(value, v => Settings.Notifications.TurnFinished = v);
    }

    public bool NotifyNeedsInput
    {
        get => Settings.Notifications.NeedsInput;
        set => Set(value, v => Settings.Notifications.NeedsInput = v);
    }

    public bool NotifyProcessErrors
    {
        get => Settings.Notifications.ProcessErrors;
        set => Set(value, v => Settings.Notifications.ProcessErrors = v);
    }

    public bool NotifyUsageAlerts
    {
        get => Settings.Notifications.UsageAlerts;
        set => Set(value, v => Settings.Notifications.UsageAlerts = v);
    }

    public bool NotifySignIn
    {
        get => Settings.Notifications.SignIn;
        set => Set(value, v => Settings.Notifications.SignIn = v);
    }

    public bool NotifyUpdateReady
    {
        get => Settings.Notifications.UpdateReady;
        set => Set(value, v => Settings.Notifications.UpdateReady = v);
    }

    /// <summary><b>A project action finishes</b> (DESIGN.md §18, "Project tools").</summary>
    public bool NotifyProjectActions
    {
        get => Settings.Notifications.ProjectActions;
        set => Set(value, v => Settings.Notifications.ProjectActions = v);
    }

    /// <summary><b>A timed message is sent or skipped</b> (DESIGN.md §18, "Timed messages").</summary>
    public bool NotifyTimedMessages
    {
        get => Settings.Notifications.TimedMessages;
        set => Set(value, v => Settings.Notifications.TimedMessages = v);
    }

    public bool ShowBadge
    {
        get => Settings.Notifications.Badge;
        set => Set(value, v => Settings.Notifications.Badge = v);
    }

    public SettingChoice<AppIconStyle> IconStyle
    {
        get => IconStyleChoices.First(c => c.Value == Settings.Notifications.IconStyle);
        set
        {
            if (value is not null)
            {
                Set(value.Value, v => Settings.Notifications.IconStyle = v);
            }
        }
    }
}
