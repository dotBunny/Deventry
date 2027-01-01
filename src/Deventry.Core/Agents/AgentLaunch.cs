using System.Text.Json.Nodes;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Core.Agents;

/// <summary>
/// How a tab's session starts (DESIGN.md §13, "Agents as plugins"), in words every agent takes: the tab says this, and the
/// agent's <see cref="IAgentSessionFactory"/> turns it into its own command line and requests. What only one agent reads
/// rides along in <see cref="Extensions"/>.
/// </summary>
public sealed record AgentLaunch
{
    public required string WorkingDirectory { get; init; }

    /// <summary>The session to resume: its id, or for an agent that reads its transcript, the transcript's path. Null starts a new one.</summary>
    public string? Resume { get; init; }

    /// <summary>With <see cref="Resume"/>: carry it on as a copy, leaving the original as it was.</summary>
    public bool Fork { get; init; }

    /// <summary>With <see cref="Resume"/>: carry it on only through this point (a message's or turn's id), to rewind or branch.</summary>
    public string? ResumeAt { get; init; }

    /// <summary>With <see cref="ResumeAt"/>: the turn going back drops, which the agent may check against what's after the point.</summary>
    public string? ResumeDropsTurn { get; init; }

    /// <summary>The session's name, which other sessions reach it by, where the agent keeps one.</summary>
    public string? Name { get; init; }

    /// <summary>Null: the agent's own default.</summary>
    public string? Model { get; init; }

    /// <summary>Null: the model's own default.</summary>
    public string? Effort { get; init; }

    /// <summary>The mode, in the agent's own words (<see cref="IAgentType.Modes"/>); null for its own default.</summary>
    public string? Mode { get; init; }

    /// <summary>
    /// Deventry's notes for the session, added to what the agent is told: the project's, the Perforce workspace's, the
    /// subagents' (DESIGN.md §18).
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>Folders besides the working one the agent may work in (DESIGN.md §4, "Extra folders").</summary>
    public IReadOnlyList<string> ExtraFolders { get; init; } = [];

    /// <summary>Whether it may hand work to subagents; an agent that can't be refused one per call starts without them.</summary>
    public SubagentUse Subagents { get; init; }

    /// <summary>Where Deventry holds a call before it runs, for an agent that can (<see cref="IGatesToolCalls"/>).</summary>
    public IReadOnlyList<ToolGate> Gates { get; init; } = [];

    /// <summary>Tools Deventry runs for the agent, for one that takes them (<see cref="IHostsClientTools"/>).</summary>
    public IReadOnlyList<ClientTool> ClientTools { get; init; } = [];

    /// <summary>Over the clean environment its process starts in; a null value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>Writes the session's raw protocol traffic here (DESIGN.md §13, "Logging"); null: none.</summary>
    public string? ProtocolLogPath { get; init; }

    /// <summary>
    /// What the user added to the agent's command line in Settings (<see cref="AgentSettings.ExtraArguments"/>), already
    /// split: the agent adds them after its own arguments, to this tab's program alone.
    /// </summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];

    public SkillPreferences Skills { get; init; } = new();

    /// <summary>Deventry's version, for an agent that's told its client's.</summary>
    public string ClientVersion { get; init; } = "0.0.0";

    /// <summary>What only one agent reads, by its type: Claude Code's own launch options, say.</summary>
    public IReadOnlyList<object> Extensions { get; init; } = [];

    /// <summary>The extension of type <typeparamref name="T"/>, or null.</summary>
    public T? Extension<T>() where T : class => Extensions.OfType<T>().FirstOrDefault();

    /// <summary>The launch with <paramref name="note"/> after Deventry's other instructions; as it is, without one.</summary>
    public AgentLaunch WithInstructions(string? note) => note is { Length: > 0 }
        ? this with { Instructions = Instructions is { Length: > 0 } existing ? $"{existing}\n\n{note}" : note }
        : this;
}

/// <summary>Starts an agent's sessions (<see cref="IAgentRuntime.Sessions"/>), once it's found.</summary>
public interface IAgentSessionFactory
{
    /// <summary>Starts a session as <paramref name="launch"/> says, once its agent has said it's ready.</summary>
    Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default);
}

/// <summary>The kinds of call Deventry may hold before it runs (<see cref="ToolGate"/>).</summary>
public enum ToolGateKind
{
    /// <summary>A change to a file: an edit, a write, a patch (Perforce's check-out, Changed files' before).</summary>
    FileChange,

    /// <summary>A shell command (Perforce's login, before a <c>p4</c> command).</summary>
    Command,

    /// <summary>Starting a subagent (DESIGN.md §5, "Subagents").</summary>
    Subagent,

    /// <summary>A thread's message to one of its sub-threads (DESIGN.md §18, "Threads").</summary>
    ThreadMessage,
}

/// <summary>A call held at a gate: the tool's name and input as the agent gave them, and what Deventry reads of them.</summary>
/// <param name="Files">For a file change, the files it changes that are there already, as the agent named them.</param>
/// <param name="Command">For a command, the command line.</param>
/// <param name="Budget">How long the agent waits for the answer: a gate that can't answer in time lets the call run.</param>
/// <param name="FromSubagent">One of the session's subagents made it, rather than the session itself.</param>
/// <param name="Raw">The agent's own description of the call, which only its own gates read.</param>
public sealed record PendingToolCall(
    string ToolName, JsonObject? Input, string? ToolUseId, IReadOnlyList<string> Files, string? Command, TimeSpan Budget, bool FromSubagent, JsonObject Raw);

/// <summary>What a gate says about a call: let it run, or refuse it with what the agent is told instead of its result.</summary>
public sealed record GateDecision(bool Allowed, string? Reason)
{
    public static GateDecision Allow { get; } = new(true, null);

    public static GateDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Where Deventry holds a kind of call before it runs (<see cref="AgentLaunch.Gates"/>). Called off the UI thread; the token
/// is cancelled when the agent withdraws the call or the session ends.
/// </summary>
/// <param name="Timeout">How long the agent waits for the answer; null for its own default.</param>
public sealed record ToolGate(ToolGateKind Kind, Func<PendingToolCall, CancellationToken, Task<GateDecision>> Decide, TimeSpan? Timeout = null);

/// <summary>A tool Deventry runs for the agent (<see cref="AgentLaunch.ClientTools"/>): its name, its parameters' schema and what it does.</summary>
/// <param name="Run">Called off the UI thread; the token is cancelled when the agent calls it off or the session ends.</param>
public sealed record ClientTool(string Name, string Description, JsonObject Parameters, Func<ClientToolCall, CancellationToken, Task<ClientToolAnswer>> Run)
{
    /// <summary>
    /// The tab has a use for it as it starts. An agent that pays for a tool nobody uses, with a process and its schema in
    /// every request, takes only these, and starts again for one the tab has a use for later.
    /// </summary>
    public bool IsInUse { get; init; } = true;
}

/// <summary>A call to a client tool.</summary>
/// <param name="Budget">How long the agent waits for the answer, which has to come within it; null for as long as it takes.</param>
public sealed record ClientToolCall(JsonObject Arguments, TimeSpan? Budget = null);

/// <summary>What a client tool answers: its text, and whether it did what was asked.</summary>
public sealed record ClientToolAnswer(string Text, bool Success);

/// <summary>A session that holds calls at the launch's gates before they run.</summary>
public interface IGatesToolCalls
{
    /// <summary>Whether it holds calls of <paramref name="kind"/>. Where it doesn't, Deventry does what it can afterwards.</summary>
    bool Gates(ToolGateKind kind);
}

/// <summary>A session that offers the agent the launch's client tools.</summary>
public interface IHostsClientTools
{
    /// <summary>The client tools the agent has, by name: a resumed session may keep the ones it started with, or have only those in use.</summary>
    IReadOnlyList<string> ClientToolNames { get; }

    /// <summary>
    /// What the agent runs to reach them, where it's a process: Deventry's own, which ends with the agent, so closing the tab
    /// doesn't count it among what the agent left running (DESIGN.md §4, "Cleanup").
    /// </summary>
    McpServerLaunch? ToolServerLaunch => null;
}
