using Deventry.App.Conversation;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary><b>Private tab</b> (DESIGN.md §4, "Private tabs"): what names the tab, or says what it's doing, doesn't while it's ticked.</summary>
public class PrivateTabTests
{
    private const string BashRequest = """
        {"type":"control_request","request_id":"p1","request":{"subtype":"can_use_tool","tool_name":"Bash","tool_use_id":"t1","input":{"command":"deploy starfall"}}}
        """;

    private static void Toggle(TabViewModel tab) => InlineDispatcher.Run(() => tab.TogglePrivateCommand.Execute(null));

    [Fact]
    public async Task A_private_tab_goes_by_another_name_until_its_shown_again()
    {
        await using var h = new TabTestHarness();
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        var group = h.Shell.Groups.Single();
        var (label, summary) = (group.ShownLabel, group.Summary);

        Toggle(tab);

        Assert.True(tab.State.IsPrivate);
        Assert.Equal(TabViewModel.PrivateName, tab.ShownName);
        Assert.Equal("Starfall netcode", tab.DisplayName);
        Assert.DoesNotContain(tab.InfoRows, r => r.Value.Contains(h.WorkFolder, StringComparison.Ordinal));
        // Its group is only it, so says nothing either.
        Assert.Equal("Private", group.ShownLabel);
        Assert.Equal("1 private tab", group.Summary);
        Assert.False(group.ShowsProjectTools);

        Toggle(tab);

        Assert.False(tab.State.IsPrivate);
        Assert.Equal("Starfall netcode", tab.ShownName);
        Assert.Contains(tab.InfoRows, r => r.Value == tab.Folder);
        Assert.Equal((label, summary), (group.ShownLabel, group.Summary));
        Assert.True(group.ShowsProjectTools);
    }

    [Fact]
    public async Task A_group_says_its_name_while_any_tab_in_it_isnt_private_and_hides_a_new_tab_with_the_rest()
    {
        await using var h = new TabTestHarness();
        var one = await ThreadScript.OpenAsync(h, "One");
        var two = await ThreadScript.OpenAsync(h, "Two");
        var group = h.Shell.Groups.Single();

        Toggle(one);
        Assert.Equal(group.Label, group.ShownLabel);
        var three = await h.OpenTabAsync();
        Assert.False(three.IsPrivate);

        Toggle(two);
        Toggle(three);
        Assert.Equal("Private", group.ShownLabel);
        var four = await h.OpenTabAsync();
        Assert.True(four.IsPrivate);
        Assert.Equal("Private", group.ShownLabel);
    }

    [Fact]
    public async Task Its_still_private_after_a_restart_and_in_a_copy_and_the_others_stay_as_they_were()
    {
        await using var h = new TabTestHarness();
        h.Services.State.Tabs =
        [
            new TabState { Folder = h.WorkFolder, IsPinned = true, UserName = "One", IsPrivate = true },
            new TabState { Folder = h.WorkFolder, IsPinned = true, UserName = "Two" },
        ];

        h.Shell.Restore(null);

        Assert.Equal([true, false], h.Shell.Groups.Single().Tabs.Select(t => t.IsPrivate));
        Assert.True(h.Shell.Groups.Single().Tabs[0].CopyState(CopyPoint.Whole).IsPrivate);
    }

    [Fact]
    public async Task A_threads_sub_threads_are_private_with_it()
    {
        await using var h = new TabTestHarness();
        var plan = await ThreadScript.OpenAsync(h, "Plan");
        var art = await ThreadScript.OpenAsync(h, "Art page");
        var level = await ThreadScript.OpenAsync(h, "Level page");
        h.Shell.MakeThreadCommand.Execute(plan);
        art.AssignToThreadCommand.Execute(plan);

        Toggle(plan);
        Assert.True(art.IsPrivate);
        Assert.False(level.IsPrivate);

        InlineDispatcher.Run(() => level.AssignToThreadCommand.Execute(plan));
        Assert.True(level.IsPrivate);

        Toggle(plan);
        Assert.False(art.IsPrivate);
        Assert.False(level.IsPrivate);
    }

    [Fact]
    public async Task Its_notifications_say_what_happened_and_not_what_its_on()
    {
        await using var h = new TabTestHarness();
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        h.Transport.EmitTurn("Fixed Starfall's login.");
        await TabTestHarness.Eventually(() => h.Notifier.Last("TurnFinished:") is not null, "the first notification");

        // The one already sent goes, as the system lists it.
        Toggle(tab);
        Assert.Contains($"TurnFinished:{tab.Id}", h.Notifier.Removed);

        h.Transport.Emit(BashRequest);
        await TabTestHarness.Eventually(() => h.Notifier.Last("NeedsInput:") is not null, "the private one");
        var notification = h.Notifier.Last("NeedsInput:")!;
        Assert.Equal((TabViewModel.PrivateName, "Waiting for you."), (notification.Title, notification.Body));
        Assert.DoesNotContain("tarfall", h.Shell.Announcement, StringComparison.Ordinal);
        Assert.Equal("Waiting for you", tab.PrivateDetail);
    }

    [Fact]
    public async Task A_private_sub_thread_waiting_cant_be_answered_unread_from_its_thread()
    {
        await using var h = new TabTestHarness();
        var plan = await ThreadScript.OpenAsync(h, "Plan");
        var art = await ThreadScript.OpenAsync(h, "Art page");
        h.Shell.MakeThreadCommand.Execute(plan);
        art.AssignToThreadCommand.Execute(plan);
        h.Transport.Emit(BashRequest);
        await TabTestHarness.Eventually(() => art.Status == TabStatus.NeedsInput && art.Items.OfType<PermissionItem>().Any(), "the prompt");
        Assert.True(Assert.Single(plan.WaitingSubThreads).CanAnswer);

        Toggle(art);

        var waiting = Assert.Single(plan.WaitingSubThreads);
        Assert.Equal((TabViewModel.PrivateName, "Waiting for you"), (waiting.Name, waiting.Text));
        Assert.False(waiting.CanAnswer);
    }

    [Fact]
    public async Task The_palette_and_Find_a_tab_list_it_without_its_name_or_folder()
    {
        await using var h = new TabTestHarness();
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        var folder = Path.GetFileName(h.WorkFolder);
        Assert.Contains(h.Shell.PaletteEntries(), e => e.Group == "Folder" && e.Label == folder);

        await InlineDispatcher.RunAsync(() => h.Shell.PaletteEntries().Single(e => e.Label == "Make this tab private").Run());

        Assert.True(tab.IsPrivate);
        var entries = h.Shell.PaletteEntries();
        Assert.Contains(entries, e => e is { Group: "Tab", Label: TabViewModel.PrivateName, Detail: null });
        Assert.DoesNotContain(entries, e => e.Label.Contains("Starfall", StringComparison.Ordinal) || e.Group == "Folder" && e.Label == folder);
        Assert.Contains(entries, e => e.Label == "Show this private tab");
        var found = Assert.Single(h.Shell.TabSearchEntries());
        Assert.Equal((TabViewModel.PrivateName, "Private", "", null), (found.Name, found.Project, found.Folder, found.Branch));
    }

    [Fact]
    public async Task Its_name_cant_be_typed_over_while_its_private()
    {
        await using var h = new TabTestHarness();
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        InlineDispatcher.Run(() => tab.StartRenameCommand.Execute(null));
        Assert.True(tab.IsRenaming);

        Toggle(tab);
        Assert.False(tab.IsRenaming);
        InlineDispatcher.Run(() => tab.StartRenameCommand.Execute(null));

        Assert.False(tab.IsRenaming);
        Assert.Equal("Starfall netcode", tab.DisplayName);
    }
}
