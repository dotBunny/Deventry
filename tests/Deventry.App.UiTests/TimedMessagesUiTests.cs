using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Deventry.Core.TimedMessages;

namespace Deventry.App.UiTests;

/// <summary>DESIGN.md §18, "Timed messages": the header's clock and menu, and Settings → Timed messages.</summary>
public class TimedMessagesUiTests
{
    private const string Text = "Triage the overnight issues.";

    private static TimedMessage Daily(TabTestHarness h, string name = "Morning triage") => new()
    {
        Name = name,
        Folder = h.WorkFolder,
        Text = Text,
        Schedule = new TimedSchedule { Kind = TimedScheduleKind.Days, Time = new TimeOnly(7, 0), Days = [.. TimedSchedule.EveryDay] },
    };

    [AvaloniaFact]
    public async Task The_header_has_a_clock_while_a_message_is_to_be_sent_and_its_menu_clears_one()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Shell.Restore(null);
        var main = new MainWindowViewModel(h.Services);
        main.UseShell(h.Shell);
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 800 };
        window.Show();
        UiText.Settle(window);
        var clock = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TimedMessagesButton");
        Assert.False(clock.IsEffectivelyVisible);
        Assert.Equal(["Add a timed message…", "Timed messages settings…"], Entries(window).Select(i => i.Header as string));

        h.Services.TimedMessages.Save(Daily(h));
        h.Services.TimedMessages.Save(Daily(h, "Build check"));
        UiText.Settle(window);

        Assert.True(clock.IsEffectivelyVisible);
        Assert.StartsWith("2 timed messages to send:\nMorning triage · work · ", ToolTip.GetTip(clock) as string, StringComparison.Ordinal);
        var entries = Entries(window);
        Assert.StartsWith("Morning triage · work · ", entries[0].Header as string, StringComparison.Ordinal);
        Assert.StartsWith("Build check · work · ", entries[1].Header as string, StringComparison.Ordinal);
        Assert.Equal(["Clear all…", "Add a timed message…", "Timed messages settings…"], entries[2..].Select(i => i.Header as string));
        Assert.Equal(["Edit…", "Clear…"], entries[0].Items.OfType<MenuItem>().Select(i => i.Header as string));

        var clear = entries[0].Items.OfType<MenuItem>().Last();
        clear.Command!.Execute(clear.CommandParameter);

        // It asks first.
        var confirmation = Assert.IsType<ConfirmationViewModel>(h.Shell.Confirmation);
        Assert.Equal("Clear Morning triage?", confirmation.Title);
        Assert.Equal(2, h.Services.Settings.TimedMessages.Messages.Count);
        await confirmation.ConfirmCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.Equal(["Build check"], h.Services.Settings.TimedMessages.Messages.Select(m => m.Name));
        Assert.True(clock.IsEffectivelyVisible);

        // The list is made again each time the menu opens.
        entries = Entries(window);
        Assert.StartsWith("Build check · work · ", entries[0].Header as string, StringComparison.Ordinal);
        Assert.Equal(["Add a timed message…", "Timed messages settings…"], entries[1..].Select(i => i.Header as string));

        // The clock turns it off, and keeps it.
        clock.Command!.Execute(null);
        UiText.Settle(window);
        Assert.False(clock.IsEffectivelyVisible);
        Assert.False(Assert.Single(h.Services.Settings.TimedMessages.Messages).IsOn);
        Assert.Equal("Build check · work · off", Entries(window)[0].Header);
        window.Close();
    }

    /// <summary>Opens the header's menu, reads what's under its <b>Timed messages</b>, and closes it.</summary>
    private static List<MenuItem> Entries(Window window)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MainMenu");
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        menu.ShowAt(button);
        UiText.Settle(window);
        var entries = menu.Items.OfType<MenuItem>().Single(i => i.Header as string == "Timed messages").Items.OfType<MenuItem>().ToList();
        menu.Hide();
        return entries;
    }

    [AvaloniaFact]
    public async Task A_message_is_added_in_Settings_and_deleted_there()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell) { SelectedCategory = SettingsCategory.TimedMessages };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var page = settings.TimedMessages;
        Assert.False(page.HasRows);

        page.AddCommand.Execute(null);
        UiText.Settle(window);

        var editor = Assert.IsType<Deventry.App.ViewModels.Settings.TimedMessageEditor>(page.Editor);
        Assert.True(editor.IsNew);
        Assert.Equal("Give it a name.", editor.Problem);
        Assert.True(editor.IsDays);
        editor.Name = "Morning triage";
        editor.Folder = h.WorkFolder;
        Assert.Equal("Write its message.", editor.Problem);
        editor.Text = Text;
        editor.IsCron = true;
        editor.Cron = "0 25 * * *";
        Assert.Equal("Hour 25 is past 23.", editor.Problem);
        Assert.False(editor.CanSave);
        editor.Cron = "0 7 * * MON-FRI";
        Assert.StartsWith("Next: ", editor.Preview, StringComparison.Ordinal);
        Assert.True(editor.CanSave);
        // The editor's on the page, with its fields drawn.
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), t => t.IsEffectivelyVisible && t.Text == "0 7 * * MON-FRI");

        editor.SaveCommand.Execute(null);
        UiText.Settle(window);

        Assert.Null(page.Editor);
        var row = Assert.Single(page.Rows);
        Assert.Equal("Morning triage", row.Name);
        Assert.Equal("work · 0 7 * * MON-FRI", row.Detail);
        Assert.True(row.IsOn);
        var saved = Assert.Single(h.Services.Settings.TimedMessages.Messages);
        Assert.Equal(TimedScheduleKind.Cron, saved.Schedule.Kind);

        row.Removal.AskCommand.Execute(null);
        Assert.Equal("Delete Morning triage? It won't be sent again.", row.RemoveText);
        await row.Removal.ConfirmCommand.ExecuteAsync(null);
        UiText.Settle(window);

        Assert.Empty(page.Rows);
        Assert.Empty(h.Services.Settings.TimedMessages.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_groups_Add_a_timed_message_opens_the_editor_in_its_folder()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        // What the group's menu asks for before it opens Settings.
        h.Services.TimedMessages.RequestEditor(TimedMessagesService.NewMessage(h.WorkFolder));

        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell);

        var editor = Assert.IsType<Deventry.App.ViewModels.Settings.TimedMessageEditor>(settings.TimedMessages.Editor);
        Assert.Equal(h.WorkFolder, editor.Folder);
        Assert.Null(h.Services.TimedMessages.TakeEditorRequest());
    }

    [AvaloniaFact]
    public async Task A_message_with_its_agent_shown_is_added_from_the_drawn_editor()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Services.RememberModels(Deventry.App.Services.AgentsService.Default,
            [new Deventry.Core.Sessions.ModelInfo("opus", "claude-opus-5-5", "Opus", null, true, ["low", "high"])]);
        h.Services.TimedMessages.RequestEditor(TimedMessagesService.NewMessage(h.WorkFolder));
        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell) { SelectedCategory = SettingsCategory.TimedMessages };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var editor = Assert.IsType<Deventry.App.ViewModels.Settings.TimedMessageEditor>(settings.TimedMessages.Editor);
        Assert.True(editor.ShowsAgents);
        editor.Name = "Morning triage";
        editor.Text = Text;
        UiText.Settle(window);
        Assert.Null(editor.Problem);

        // As the guide's pictures add it: Deventry's command channel clicks the control named Add.
        var commands = new Deventry.App.Services.Automation.AutomationCommands(_ => null, findByTitle: _ => window);
        var clicked = commands.Execute(new() { Verb = "click", Name = "Add" });
        Assert.True(clicked.Ok, clicked.Error);
        UiText.Settle(window);

        Assert.Null(settings.TimedMessages.Editor);
        Assert.Single(h.Services.Settings.TimedMessages.Messages);
        window.Close();
    }
}
