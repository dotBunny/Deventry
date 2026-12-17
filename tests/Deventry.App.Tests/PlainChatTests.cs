using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary>Plain chats (DESIGN.md §4, "Chats"): tabs without a project, at the top, that start with as little as they need.</summary>
public sealed class PlainChatTests
{
    [Fact]
    public async Task A_new_chat_sits_at_the_top_and_starts_without_settings_skills_or_MCP_servers()
    {
        await using var h = new TabTestHarness();
        await h.OpenTabAsync();

        await InlineDispatcher.RunAsync(() => h.Shell.NewChatCommand.ExecuteAsync(null));
        var chat = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => h.Factory.Launches.Count == 2 && chat.Status == TabStatus.Idle && chat.IsSettled, "the chat's start");

        Assert.True(chat.IsChat);
        var group = h.Shell.Groups[0];
        Assert.True(group.IsChats);
        Assert.Equal("Chats", group.Label);
        Assert.Contains(chat, group.Tabs);
        Assert.DoesNotContain(h.Services.State.RecentFolders, r => FolderHistory.SamePath(r.Path, h.Services.Paths.ChatsDirectory));

        var project = h.Factory.Launches[0];
        Assert.False(project.Plain);
        Assert.Null(project.Tools);
        var launch = h.Factory.Launches[1];
        Assert.True(launch.Plain);
        Assert.Equal(["WebSearch", "WebFetch"], launch.Tools);
        Assert.Equal(["WebSearch", "WebFetch"], launch.AllowedTools);
        Assert.NotNull(launch.SystemPrompt);
        Assert.Equal("1", launch.EnvironmentOverrides["CLAUDE_CODE_DISABLE_CLAUDE_MDS"]);
    }

    [Fact]
    public async Task Its_menu_gives_a_chat_everything_a_tab_has_from_the_next_message()
    {
        await using var h = new TabTestHarness();
        await InlineDispatcher.RunAsync(() => h.Shell.NewChatCommand.ExecuteAsync(null));
        var chat = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => chat.Status == TabStatus.Idle && chat.IsSettled, "the chat's start");

        await InlineDispatcher.RunAsync(() => chat.ChooseChatToolsCommand.ExecuteAsync("full"));
        await TabTestHarness.Eventually(() => chat.Status == TabStatus.NotStarted, "its claude to stop");
        Assert.Equal("full", chat.State.ChatTools);
        Assert.Equal("Can use: Full Claude Code", chat.ChatToolsMenuHeader);

        h.Start(chat);
        await TabTestHarness.Eventually(() => h.Factory.Launches.Count == 2 && chat.Status == TabStatus.Idle && chat.IsSettled, "the start with everything");
        var launch = h.Factory.Launches[1];
        Assert.False(launch.Plain);
        Assert.Null(launch.Tools);
        Assert.Null(launch.SystemPrompt);
        Assert.False(launch.EnvironmentOverrides.ContainsKey("CLAUDE_CODE_DISABLE_CLAUDE_MDS"));
    }
}
