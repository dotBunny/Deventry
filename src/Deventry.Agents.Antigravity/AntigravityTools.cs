using Deventry.Core.Agents;
using Deventry.Core.Threads;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Deventry's own tools for an Antigravity tab (DESIGN.md §18, "Threads"): an MCP server <c>agy</c> runs, which is
/// Deventry's own executable passing on what it's asked to the tab, where <see cref="ClientToolServer"/> answers. Only a tab
/// that has a use for a tool gets the server, since each is a process, and its tools' schemas go in every request.
/// </summary>
public static class AntigravityTools
{
    /// <summary>The argument that starts Deventry as the server.</summary>
    public const string Option = "--antigravity-tools";

    /// <summary>The variable in an Antigravity tab's environment that names the pipe to the tab.</summary>
    public const string PipeVariable = "DEVENTRY_ANTIGRAVITY_TOOLS_PIPE";

    /// <summary>The server's name. <c>agy</c> gives one whose name is taken another, and its tools with it.</summary>
    public const string Server = "deventry";

    private const string Prefix = Server + "_";

    /// <summary>A thread's message to one of its sub-threads, as <c>agy</c> names the server's tool.</summary>
    public const string SendMessage = "mcp_" + ThreadMessages.ToolName;

    /// <summary>
    /// How long a call may take: <c>agy</c> gives one three minutes, which nothing an ACP client says changes, and the agent
    /// is told an error after that.
    /// </summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(150);

    /// <summary>How long the helper looks for its tab before it gives up.</summary>
    public static readonly TimeSpan ConnectWait = TimeSpan.FromSeconds(20);

    /// <summary>Deventry was started as the server.</summary>
    public static bool IsServerLaunch(IReadOnlyList<string> args) => args is [Option];

    /// <summary>The server for <paramref name="tools"/>, each named without the server's own name, which <c>agy</c> puts before it.</summary>
    public static ClientToolServer ServerFor(IReadOnlyList<ClientTool> tools, string version) =>
        new(Server, version, tools.ToDictionary(t => t.Name.StartsWith(Prefix, StringComparison.Ordinal) ? t.Name[Prefix.Length..] : t.Name), Budget);

    /// <summary>
    /// Whether the user or the project has an MCP server of this name, as <c>agy</c> would run it. Deventry's then has
    /// another name, and a call to this one isn't Deventry's to allow.
    /// </summary>
    /// <param name="dataFolder"><c>agy</c>'s own folder, which the user's servers are kept beside; null when unknown.</param>
    public static bool IsNameTaken(string folder, string? dataFolder) =>
        AntigravityFolderConfiguration.ServerNames(folder)
            .Concat(dataFolder is null ? [] : AntigravityFolderConfiguration.UserServerNames(dataFolder))
            .Contains(Server, StringComparer.OrdinalIgnoreCase);
}
