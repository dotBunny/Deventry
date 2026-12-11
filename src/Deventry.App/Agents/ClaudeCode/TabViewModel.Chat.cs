using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;
using Deventry.Core.Chats;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

/// <summary>
/// A plain chat (DESIGN.md §4, "Chats"): a Claude Code tab in Deventry's empty chats folder, started with as little as
/// it needs, which its menu can give tools, skills and the rest.
/// </summary>
public sealed partial class TabViewModel
{
    public bool IsChat => FolderHistory.SamePath(Folder, _services.Paths.ChatsDirectory);

    /// <summary>What the chat uses: its own choice, else Settings' for new chats.</summary>
    internal string ChatToolsInUse => ChatTools.Normalize(State.ChatTools ?? _services.Settings.Agents.ClaudeCode().NewChatTools);

    public string ChatToolsName => ChatTools.Name(ChatToolsInUse);

    public string ChatToolsMenuHeader => $"Can use: {ChatToolsName}";

    /// <summary>
    /// The chat's menu: the next message starts its Claude Code again with these, the conversation carrying on. A turn
    /// running finishes first.
    /// </summary>
    [RelayCommand]
    private async Task ChooseChatToolsAsync(string? tools)
    {
        var chosen = ChatTools.Normalize(tools);
        if (!IsChat || chosen == ChatToolsInUse)
        {
            return;
        }
        State.ChatTools = chosen;
        _services.SaveState();
        OnPropertyChanged(nameof(ChatToolsName));
        OnPropertyChanged(nameof(ChatToolsMenuHeader));
        if (_session is not null && !IsInTurn)
        {
            await StopSessionAsync();
            if (_session is null)
            {
                Status = TabStatus.NotStarted;
            }
        }
        _conversation.AddNote($"This chat now uses {ChatTools.Name(chosen)}, from the next message.");
    }
}
