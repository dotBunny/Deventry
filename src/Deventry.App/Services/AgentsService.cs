using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Agents.Grok;
using Deventry.App.Agents;
using Deventry.App.Agents.Antigravity;
using Deventry.App.Agents.ClaudeCode;
using Deventry.App.Agents.Codex;
using Deventry.App.Agents.Copilot;
using Deventry.App.Agents.Grok;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.App.Services;

/// <summary>
/// The agents a tab can run (DESIGN.md §18, "Codex, a second agent"), as <c>ProjectToolsService.AllTypes</c> lists the
/// project types: Claude Code, the one Deventry is made for, then Codex, GitHub Copilot, Google Antigravity and Grok Build,
/// in the order they came. A folder remembers the agent its last new tab used. This and each agent's folder in <c>Agents/</c>
/// are the only places that name an agent (DESIGN.md §13, "Agents as plugins").
/// </summary>
public static class AgentsService
{
    public static IReadOnlyList<IAgentType> AllTypes { get; } = [ClaudeCodeAgent.Instance, CodexAgent.Instance, CopilotAgent.Instance, AntigravityAgent.Instance, GrokAgent.Instance];

    /// <summary>
    /// The agent a tab runs when it names none, as in a state saved before agents: Claude Code. What a new tab starts with
    /// in a folder that remembers none is Settings → Tabs' <b>Default agent</b> (<see cref="AppServices.NewTabAgent"/>).
    /// </summary>
    public static IAgentType Default => ClaudeCodeAgent.Instance;

    /// <summary>Each agent's half in the App, in the same order (DESIGN.md §13, "Agents as plugins").</summary>
    public static IReadOnlyList<IAgentUi> AllUis { get; } = [new ClaudeCodeUi(), new CodexUi(), new CopilotUi(), new AntigravityUi(), new GrokUi()];

    /// <summary>The App's half of <paramref name="agent"/>.</summary>
    public static IAgentUi Ui(IAgentType agent) => AllUis.FirstOrDefault(ui => ui.Type.Kind == agent.Kind) ?? AllUis[0];

    /// <summary>The agent of a kind; Claude Code for null, or a kind this Deventry doesn't know.</summary>
    public static IAgentType Find(string? kind) => AllTypes.FirstOrDefault(a => a.Kind == kind) ?? ClaudeCodeAgent.Instance;

    /// <summary>
    /// The agent of a kind the user chose (Settings → Tabs' <b>Default agent</b>); null for none chosen, or a kind this
    /// Deventry doesn't know, where <see cref="Find"/> would say Claude Code.
    /// </summary>
    public static IAgentType? Chosen(string? kind) => kind is null ? null : AllTypes.FirstOrDefault(a => a.Kind == kind);

    /// <summary>
    /// The agent a tab's work goes on in at its agent's limit: the first other one that can start, in the App's order, so
    /// Claude Code from any other; null when none can.
    /// </summary>
    public static IAgentType? OtherThan(AppServices services, IAgentType agent) => OtherThan(agent, other => CanStart(services, other));

    /// <inheritdoc cref="OtherThan(AppServices, IAgentType)"/>
    public static IAgentType? OtherThan(IAgentType agent, Func<IAgentType, bool> canStart) =>
        AllTypes.FirstOrDefault(other => other.Kind != agent.Kind && canStart(other));

    /// <summary>A tab of <paramref name="agent"/> can start: Deventry has found it.</summary>
    public static bool CanStart(AppServices services, IAgentType agent) => services.Agents.For(agent).IsReady;

    /// <summary>Looks for <paramref name="runtime"/>'s program, once the runtime has taken what it found on the UI thread.</summary>
    public static async Task LocateAsync(AppServices services, IAgentRuntime runtime)
    {
        await runtime.Installation.LocateAsync();
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        services.Dispatcher.Post(() => taken.TrySetResult());
        await taken.Task;
    }

    /// <summary>The kind a tab's state keeps: null for Claude Code, so a state saved before agents reads the same.</summary>
    public static string? StateKind(IAgentType agent) => agent.Kind == AgentKinds.ClaudeCode ? null : agent.Kind;

    /// <summary>
    /// The agent a new tab in <paramref name="folder"/> starts with: the one its last new tab used, or for a folder that
    /// remembers none, <paramref name="otherwise"/> (<see cref="AppServices.NewTabAgent"/>, Settings → Tabs'
    /// <b>Default agent</b>), Claude Code when not given.
    /// </summary>
    public static IAgentType ForFolder(AppState state, string folder, IAgentType? otherwise = null) =>
        state.FolderAgents.FirstOrDefault(e => FolderHistory.SamePath(e.Key, folder)).Value is { } kind ? Find(kind) : otherwise ?? Default;

    /// <summary>Remembers <paramref name="agent"/> for <paramref name="folder"/>'s next new tab.</summary>
    public static void Remember(AppState state, string folder, IAgentType agent)
    {
        foreach (var path in state.FolderAgents.Keys.Where(p => FolderHistory.SamePath(p, folder)).ToList())
        {
            state.FolderAgents.Remove(path);
        }
        state.FolderAgents[folder] = agent.Kind;
    }

    /// <summary>
    /// The model <paramref name="folder"/>'s new tabs of <paramref name="agent"/> start with, as the new tab picker last
    /// chose it (DESIGN.md §4, "Opening a tab"); null for the one its Settings page says.
    /// </summary>
    public static string? ModelForFolder(AppState state, string folder, IAgentType agent) =>
        state.FolderModels.FirstOrDefault(e => FolderHistory.SamePath(e.Key, folder)).Value?.GetValueOrDefault(agent.Kind);

    /// <summary>Remembers <paramref name="model"/> for <paramref name="folder"/>'s next new tabs of <paramref name="agent"/>; null forgets it.</summary>
    public static void RememberModel(AppState state, string folder, IAgentType agent, string? model)
    {
        var key = state.FolderModels.Keys.FirstOrDefault(p => FolderHistory.SamePath(p, folder)) ?? folder;
        if (!state.FolderModels.TryGetValue(key, out var models))
        {
            if (model is null)
            {
                return;
            }
            state.FolderModels[key] = models = [];
        }
        if (model is null)
        {
            models.Remove(agent.Kind);
            if (models.Count == 0)
            {
                state.FolderModels.Remove(key);
            }
        }
        else
        {
            models[agent.Kind] = model;
        }
    }
}
