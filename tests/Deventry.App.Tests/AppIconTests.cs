using Deventry.App.Conversation;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using Deventry.Platform.Notifications;

namespace Deventry.App.Tests;

/// <summary>
/// The Dock icon, taskbar button and launcher entry while tabs work, need input or wait for a usage limit to reset
/// (DESIGN.md §10): Deventry's animation or the system's bar, and the request for attention.
/// </summary>
public class AppIconTests
{
    /// <summary>A wait for a limit that began now and resets in two hours.</summary>
    private static LimitWait Wait(TabTestHarness h, TimeSpan? length = null)
    {
        var now = h.Time.GetUtcNow();
        var reset = now + (length ?? TimeSpan.FromHours(2));
        return new LimitWait(reset, "five_hour", reset + AutoContinueMonitor.Grace, LimitWaitHold.None, Since: now);
    }

    private static TabTestHarness WithStyle(AppIconStyle style, AppIconSurface surface)
    {
        var h = new TabTestHarness(settings => settings.Notifications.IconStyle = style);
        h.Notifier.Surface = surface;
        return h;
    }

    private const string BashRequest = """
        {"type":"control_request","request_id":"p1","request":{"subtype":"can_use_tool","tool_name":"Bash","tool_use_id":"t1","input":{"command":"npm test"}}}
        """;

    private static async Task<TabViewModel> StartWorkingAsync(TabTestHarness h)
    {
        var tab = await h.OpenTabAsync();
        tab.ComposerText = "long job";
        await tab.SendCommand.ExecuteAsync(null);
        h.Transport.Emit("""{"type":"system","subtype":"init","session_id":"s1","model":"claude-opus-5-5"}""");
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Working, "working");
        return tab;
    }

    private static async Task NeedInputAsync(TabViewModel tab, TabTestHarness h)
    {
        h.Transport.Emit(BashRequest);
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.NeedsInput, "needs input");
    }

    private static async Task AnswerAsync(TabViewModel tab)
    {
        tab.Items.OfType<PermissionItem>().Single().AllowCommand.Execute(null);
        await TabTestHarness.Eventually(() => tab.Status != TabStatus.NeedsInput, "the answer");
    }

    [Fact]
    public void Every_animation_has_its_frames()
    {
        foreach (var animation in new[] { AppIconAnimations.Chevrons, AppIconAnimations.Working, AppIconAnimations.Asking, AppIconAnimations.Hourglass, AppIconAnimations.Waiting })
        {
            Assert.True(animation.Frames.Count > 1, animation.Name);
            Assert.All(animation.Frames, frame => Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], frame.Png[..4]));
        }
    }

    [Fact]
    public void The_taskbar_overlays_frames_have_a_version_for_a_dark_taskbar()
    {
        foreach (var animation in new[] { AppIconAnimations.Chevrons, AppIconAnimations.Hourglass })
        {
            Assert.All(animation.Frames, frame => Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], frame.OnDark![..4]));
        }
        // The Dock's are on their tile, the same on a light or dark Dock.
        Assert.All(new[] { AppIconAnimations.Working, AppIconAnimations.Asking, AppIconAnimations.Waiting }.SelectMany(animation => animation.Frames),
            frame => Assert.Null(frame.OnDark));
    }

    [Fact]
    public async Task While_a_tab_works_the_taskbar_overlays_chevrons_light_in_turn()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var tab = await StartWorkingAsync(h);

        var chevrons = AppIconAnimations.Chevrons.Frames;
        Assert.Same(chevrons[0].Png, h.Notifier.Frame);
        Assert.Same(chevrons[0].OnDark, h.Notifier.FrameOnDark);
        Assert.Equal("An agent is working", h.Notifier.FrameDescription);
        h.Time.Advance(chevrons[0].Duration);
        Assert.Same(chevrons[1].Png, h.Notifier.Frame);
        foreach (var frame in chevrons.Skip(1))
        {
            h.Time.Advance(frame.Duration);
        }
        Assert.Same(chevrons[0].Png, h.Notifier.Frame);

        h.Transport.EmitTurn("done");
        await TabTestHarness.Eventually(() => tab.Status != TabStatus.Working, "the turn to end");
        Assert.Null(h.Notifier.Frame);
        h.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task On_the_taskbar_the_count_of_tabs_needing_input_takes_the_chevrons_place()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var tab = await StartWorkingAsync(h);

        await NeedInputAsync(tab, h);
        Assert.Equal(1, h.Notifier.Badge);
        Assert.Null(h.Notifier.Frame);

        await AnswerAsync(tab);
        Assert.Equal(TabStatus.Working, tab.Status);
        Assert.Equal(0, h.Notifier.Badge);
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task With_the_badge_off_the_chevrons_keep_lighting_while_another_tab_needs_input()
    {
        await using var h = new TabTestHarness(settings => settings.Notifications.Badge = false);
        h.Notifier.Surface = AppIconSurface.Overlay;

        h.Services.Notifications.SetTabActivity(needingInput: 1, limitWait: null, working: 1);

        Assert.Equal(0, h.Notifier.Badge);
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task The_Dock_icon_lights_its_chevrons_while_tabs_work_and_asks_while_one_needs_input()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Icon;
        var tab = await StartWorkingAsync(h);

        var working = AppIconAnimations.Working.Frames;
        Assert.Same(working[0].Png, h.Notifier.Frame);
        h.Time.Advance(working[0].Duration);
        Assert.Same(working[1].Png, h.Notifier.Frame);

        await NeedInputAsync(tab, h);
        Assert.Same(AppIconAnimations.Asking.Frames[0].Png, h.Notifier.Frame);
        Assert.Equal("A tab needs your input", h.Notifier.FrameDescription);
        Assert.Equal(1, h.Notifier.Badge);

        await AnswerAsync(tab);
        Assert.Same(working[0].Png, h.Notifier.Frame);

        h.Transport.EmitTurn("done");
        await TabTestHarness.Eventually(() => h.Notifier.Frame is null, "Deventry's own icon");
    }

    [Fact]
    public async Task While_a_usage_limit_stops_a_task_the_taskbar_overlay_runs_the_hourglass_until_it_continues()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var tab = await h.OpenTabAsync();
        var reset = h.Time.GetUtcNow() + TimeSpan.FromHours(2);

        await AutoContinueTests.HitLimitAsync(h, tab, reset);

        var hourglass = AppIconAnimations.Hourglass.Frames;
        Assert.Same(hourglass[0].Png, h.Notifier.Frame);
        Assert.Equal("Waiting for a usage limit to reset", h.Notifier.FrameDescription);
        foreach (var frame in hourglass)
        {
            h.Time.Advance(frame.Duration);
        }
        Assert.Same(hourglass[0].Png, h.Notifier.Frame);
        Assert.False(h.Notifier.AskingForAttention);

        await AutoContinueTests.AdvanceToAsync(h, reset + AutoContinueMonitor.Grace);

        await TabTestHarness.Eventually(() => !tab.HasLimitWait && tab.Status == TabStatus.Working, "the continue");
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task On_the_taskbar_the_hourglass_comes_after_the_count_and_before_the_chevrons()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var notifications = h.Services.Notifications;

        notifications.SetTabActivity(needingInput: 0, limitWait: Wait(h), working: 1);
        Assert.Same(AppIconAnimations.Hourglass.Frames[0].Png, h.Notifier.Frame);

        notifications.SetTabActivity(needingInput: 1, limitWait: Wait(h), working: 1);
        Assert.Equal(1, h.Notifier.Badge);
        Assert.Null(h.Notifier.Frame);

        notifications.SetTabActivity(needingInput: 0, limitWait: null, working: 1);
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task The_Dock_icon_waits_by_the_hourglass_unless_a_tab_needs_input()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Icon;
        var notifications = h.Services.Notifications;

        notifications.SetTabActivity(needingInput: 0, limitWait: Wait(h), working: 1);
        Assert.Same(AppIconAnimations.Waiting.Frames[0].Png, h.Notifier.Frame);
        Assert.Equal("Waiting for a usage limit to reset", h.Notifier.FrameDescription);

        notifications.SetTabActivity(needingInput: 1, limitWait: Wait(h), working: 0);
        Assert.Same(AppIconAnimations.Asking.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task Dont_continue_takes_the_hourglass_away()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var tab = await h.OpenTabAsync();
        await AutoContinueTests.HitLimitAsync(h, tab, h.Time.GetUtcNow() + TimeSpan.FromHours(2));

        tab.DontContinueCommand.Execute(null);

        await TabTestHarness.Eventually(() => tab.CanContinueAfterLimit, "the wait to stop");
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task A_wait_that_wont_continue_by_itself_shows_the_hourglass_until_the_limit_resets()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var tab = await h.OpenTabAsync();
        tab.State.Overrides.ContinueAfterLimitReset = false;
        var reset = h.Time.GetUtcNow() + TimeSpan.FromHours(2);

        await AutoContinueTests.HitLimitAsync(h, tab, reset);
        Assert.Same(AppIconAnimations.Hourglass.Frames[0].Png, h.Notifier.Frame);

        await AutoContinueTests.AdvanceToAsync(h, reset);

        await TabTestHarness.Eventually(() => tab.LimitWait is { HasReset: true }, "the reset");
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task A_restored_tab_still_waiting_for_its_limit_shows_the_hourglass()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Overlay;
        var reset = h.Time.GetUtcNow() + TimeSpan.FromHours(1);
        h.Services.State.Tabs =
        [
            new TabState
            {
                Folder = h.WorkFolder,
                IsPinned = true,
                LimitWait = new LimitWait(reset, "five_hour", reset + AutoContinueMonitor.Grace, LimitWaitHold.None),
            },
        ];

        h.Shell.Restore(null);
        h.Start();

        Assert.Same(AppIconAnimations.Hourglass.Frames[0].Png, h.Notifier.Frame);
    }

    [Fact]
    public async Task The_animation_can_be_turned_off()
    {
        await using var h = new TabTestHarness();
        h.Notifier.Surface = AppIconSurface.Icon;
        await StartWorkingAsync(h);
        Assert.NotNull(h.Notifier.Frame);

        h.Services.Settings.Notifications.IconStyle = AppIconStyle.None;
        h.Services.SaveSettings();

        Assert.Null(h.Notifier.Frame);
        Assert.Equal(AppIconBar.None, h.Notifier.Bar.Bar);
        h.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task With_nothing_shown_the_count_and_the_flash_stay()
    {
        await using var h = WithStyle(AppIconStyle.None, AppIconSurface.Overlay);
        var tab = await StartWorkingAsync(h);

        await NeedInputAsync(tab, h);

        Assert.Equal(1, h.Notifier.Badge);
        Assert.False(h.Notifier.SystemBadge);
        Assert.Null(h.Notifier.Frame);
        Assert.Equal(AppIconBar.None, h.Notifier.Bar.Bar);
        Assert.True(h.Notifier.AskingForAttention);
    }

    [Fact]
    public async Task The_systems_bar_moves_while_a_tab_works_and_turns_red_while_one_needs_input()
    {
        await using var h = WithStyle(AppIconStyle.System, AppIconSurface.Overlay);
        var tab = await StartWorkingAsync(h);

        Assert.Equal((AppIconBar.Working, 0d), h.Notifier.Bar);
        Assert.Null(h.Notifier.Frame);
        h.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(h.Notifier.Frame);

        await NeedInputAsync(tab, h);
        Assert.Equal(AppIconBar.NeedsInput, h.Notifier.Bar.Bar);
        Assert.Equal(1, h.Notifier.Badge);
        Assert.True(h.Notifier.SystemBadge);
        Assert.True(h.Notifier.AskingForAttention);

        await AnswerAsync(tab);
        Assert.Equal(AppIconBar.Working, h.Notifier.Bar.Bar);
        Assert.Equal(0, h.Notifier.Badge);

        h.Transport.EmitTurn("done");
        await TabTestHarness.Eventually(() => h.Notifier.Bar.Bar == AppIconBar.None, "no bar");
    }

    [Fact]
    public async Task The_systems_bar_fills_up_to_a_usage_limits_reset()
    {
        await using var h = WithStyle(AppIconStyle.System, AppIconSurface.Overlay);
        var notifications = h.Services.Notifications;
        var wait = Wait(h, TimeSpan.FromHours(2));

        notifications.SetTabActivity(needingInput: 0, limitWait: wait, working: 1);
        Assert.Equal((AppIconBar.Waiting, 0d), h.Notifier.Bar);

        h.Time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal((AppIconBar.Waiting, 0.25), h.Notifier.Bar);
        h.Time.Advance(TimeSpan.FromMinutes(60));
        Assert.Equal((AppIconBar.Waiting, 0.75), h.Notifier.Bar);
        // A hundredth of a two-hour wait is more than a minute, so it's looked at every minute.
        var changes = h.Notifier.BarChanges;
        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(changes + 1, h.Notifier.BarChanges);

        h.Time.Advance(TimeSpan.FromHours(1));
        Assert.Equal((AppIconBar.Waiting, 1d), h.Notifier.Bar);

        notifications.SetTabActivity(needingInput: 0, limitWait: null, working: 1);
        Assert.Equal(AppIconBar.Working, h.Notifier.Bar.Bar);
        changes = h.Notifier.BarChanges;
        h.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(changes, h.Notifier.BarChanges);
    }

    [Fact]
    public async Task A_wait_saved_before_its_start_was_kept_fills_from_when_it_was_seen()
    {
        await using var h = WithStyle(AppIconStyle.System, AppIconSurface.Overlay);
        var wait = Wait(h, TimeSpan.FromHours(1)) with { Since = null };

        h.Services.Notifications.SetTabActivity(needingInput: 0, limitWait: wait, working: 0);
        Assert.Equal((AppIconBar.Waiting, 0d), h.Notifier.Bar);

        h.Time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal((AppIconBar.Waiting, 0.5), h.Notifier.Bar);
    }

    [Fact]
    public async Task A_tab_stopped_by_a_limit_fills_the_bar_from_when_it_stopped()
    {
        await using var h = WithStyle(AppIconStyle.System, AppIconSurface.Overlay);
        var tab = await h.OpenTabAsync();
        var reset = h.Time.GetUtcNow() + TimeSpan.FromHours(2);

        await AutoContinueTests.HitLimitAsync(h, tab, reset);

        Assert.Equal(h.Time.GetUtcNow(), tab.LimitWait!.Since);
        Assert.Equal((AppIconBar.Waiting, 0d), h.Notifier.Bar);
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task The_systems_Dock_icon_stays_still_and_bounces_while_a_tab_needs_input()
    {
        await using var h = WithStyle(AppIconStyle.System, AppIconSurface.Icon);
        var tab = await StartWorkingAsync(h);
        Assert.Null(h.Notifier.Frame);

        await NeedInputAsync(tab, h);

        Assert.Null(h.Notifier.Frame);
        Assert.Equal(1, h.Notifier.Badge);
        Assert.True(h.Notifier.AskingForAttention);

        h.Services.Notifications.SetAppActive(true);
        Assert.False(h.Notifier.AskingForAttention);
    }

    [Fact]
    public async Task Deventrys_Dock_icon_asks_by_its_own_animation_not_by_bouncing()
    {
        await using var h = WithStyle(AppIconStyle.Deventry, AppIconSurface.Icon);
        var tab = await StartWorkingAsync(h);

        await NeedInputAsync(tab, h);

        Assert.Same(AppIconAnimations.Asking.Frames[0].Png, h.Notifier.Frame);
        Assert.Equal(0, h.Notifier.AttentionRequests);
        Assert.Equal(AppIconBar.None, h.Notifier.Bar.Bar);
    }

    [Fact]
    public async Task Where_Deventrys_animation_has_nowhere_to_show_the_systems_bar_shows()
    {
        // Linux: its launcher entry has no image to change.
        await using var h = WithStyle(AppIconStyle.Deventry, AppIconSurface.None);

        h.Services.Notifications.SetTabActivity(needingInput: 1, limitWait: Wait(h), working: 1);

        Assert.Equal(AppIconBar.NeedsInput, h.Notifier.Bar.Bar);
        Assert.True(h.Notifier.SystemBadge);
        Assert.Null(h.Notifier.Frame);
    }

    [Fact]
    public async Task Changing_the_style_swaps_the_animation_for_the_bar_and_back()
    {
        await using var h = WithStyle(AppIconStyle.Deventry, AppIconSurface.Overlay);
        await StartWorkingAsync(h);
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
        Assert.Equal(AppIconBar.None, h.Notifier.Bar.Bar);

        h.Services.Settings.Notifications.IconStyle = AppIconStyle.System;
        h.Services.SaveSettings();
        Assert.Null(h.Notifier.Frame);
        Assert.Equal(AppIconBar.Working, h.Notifier.Bar.Bar);

        h.Services.Settings.Notifications.IconStyle = AppIconStyle.Deventry;
        h.Services.SaveSettings();
        Assert.Same(AppIconAnimations.Chevrons.Frames[0].Png, h.Notifier.Frame);
        Assert.Equal(AppIconBar.None, h.Notifier.Bar.Bar);
    }

    [Fact]
    public async Task The_taskbar_button_flashes_while_a_tab_needs_input_and_Deventry_is_in_the_background()
    {
        await using var h = new TabTestHarness();
        var tab = await StartWorkingAsync(h);

        await NeedInputAsync(tab, h);
        Assert.True(h.Notifier.AskingForAttention);

        await AnswerAsync(tab);
        Assert.False(h.Notifier.AskingForAttention);
    }

    [Fact]
    public async Task Coming_to_the_front_stops_the_flash()
    {
        await using var h = new TabTestHarness();
        var tab = await StartWorkingAsync(h);
        await NeedInputAsync(tab, h);

        h.Services.Notifications.SetAppActive(true);

        Assert.False(h.Notifier.AskingForAttention);
        Assert.Equal(TabStatus.NeedsInput, tab.Status);
    }

    [Fact]
    public async Task No_flash_while_Deventry_is_in_front()
    {
        await using var h = new TabTestHarness();
        var tab = await StartWorkingAsync(h);
        h.Services.Notifications.SetAppActive(true);

        await NeedInputAsync(tab, h);

        Assert.Equal(0, h.Notifier.AttentionRequests);
    }

    [Fact]
    public async Task No_flash_with_the_needs_input_notification_off()
    {
        await using var h = new TabTestHarness(settings => settings.Notifications.NeedsInput = false);
        var tab = await StartWorkingAsync(h);

        await NeedInputAsync(tab, h);

        Assert.Equal(0, h.Notifier.AttentionRequests);
    }
}
