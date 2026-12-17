using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

/// <summary>
/// Plain chats (DESIGN.md §4, "Chats"): tabs in Deventry's own empty chats folder, which are a group of their own at the
/// top of the sidebar, named Chats.
/// </summary>
public sealed partial class ShellViewModel
{
    internal bool IsChatsFolder(string folder) => FolderHistory.SamePath(folder, _services.Paths.ChatsDirectory);

    /// <summary><b>New chat</b>: a Claude Code tab without a project, which starts with as little as it needs.</summary>
    [RelayCommand]
    private Task NewChatAsync()
    {
        Directory.CreateDirectory(_services.Paths.ChatsDirectory);
        return OpenFolderAsync(_services.Paths.ChatsDirectory, agent: AgentsService.Default, remember: false);
    }
}
