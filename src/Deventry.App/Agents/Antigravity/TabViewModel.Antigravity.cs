using Deventry.Agents.Antigravity;
using Deventry.App.Agents;
using Deventry.App.Conversation;
using Deventry.Core.Accounts;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>
/// Google Antigravity's part of a tab's start (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), which is one for
/// every agent (<c>TabViewModel.Start.cs</c>).
/// </summary>
public partial class TabViewModel
{
    /// <summary>
    /// The launch, with Deventry's hook, which holds a call until the tab's gates have answered (Perforce's check-out,
    /// subagents turned off), and the point a rewind or branch goes back to.
    /// </summary>
    internal AgentLaunch AntigravityLaunch(AgentLaunch launch, AgentStart start) => launch with
    {
        ResumeAt = start.Fork ? State.ResumeAt : null,
        Extensions = _services.Accounts.HelperExecutable is { } executable && ApiKeyHelper.IsSafePath(executable)
            ? [.. launch.Extensions, new AntigravityHookCommand(executable)]
            : launch.Extensions,
    };

    /// <summary>
    /// Without the hook its edits aren't held for Perforce, nor its subagents turned off, and a thread without Deventry's
    /// tool can't hand out work: the tab says so.
    /// </summary>
    internal void AntigravityStarted(AgentLaunch launch, IAgentSession session)
    {
        if (LacksThreadTool && HasToolInUse(launch))
        {
            _conversation.AddNote((session as AntigravitySession)?.IsToolServerNameTaken == true
                ? $"This thread can't message its sub-threads: one of Antigravity's MCP servers, yours or the project's, is already called {AntigravityTools.Server}, the name of Deventry's own. Once it's renamed, make this tab a thread again."
                : "This thread can't message its sub-threads: Antigravity couldn't run Deventry's own MCP server, or isn't allowed to.", NoteKind.Warning);
        }
        if (launch.Extension<AntigravityHookCommand>() is null)
        {
            _conversation.AddNote("Deventry's own path can't go in a command, so it can't hold Antigravity's tool calls: files aren't checked out of Perforce before it edits them, and turning subagents off doesn't stop it starting one.", NoteKind.Warning);
        }
    }
}
