using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Subagents;
using Deventry.Core.Threads;

namespace Deventry.Agents.ClaudeCode;

/// <summary>
/// Starts Claude Code's sessions from an <see cref="AgentLaunch"/> (DESIGN.md §13, "Agents as plugins"): its own options
/// from the launch's extension (<see cref="ClaudeLaunchOptions"/>, what only Claude Code reads), the launch's words over
/// them, and its gates as PreToolUse hook callbacks, which Claude Code waits on (DESIGN.md §13, "Hook callbacks").
/// </summary>
public sealed class ClaudeCodeSessionStarter(IClaudeSessionFactory factory) : IAgentSessionFactory
{
    /// <summary>Claude Code's tools that change a file.</summary>
    public const string FileTools = "Edit|Write|MultiEdit|NotebookEdit";

    /// <summary>How long Claude Code waits for a hook that doesn't say.</summary>
    public static readonly TimeSpan HookTimeout = TimeSpan.FromSeconds(60);

    public async Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default) =>
        await factory.StartAsync(Options(launch), cancellationToken).ConfigureAwait(false);

    /// <summary>The command line and requests <paramref name="launch"/> comes to.</summary>
    public static ClaudeLaunchOptions Options(AgentLaunch launch)
    {
        var own = launch.Extension<ClaudeLaunchOptions>() ?? new ClaudeLaunchOptions { WorkingDirectory = launch.WorkingDirectory };
        var environment = new Dictionary<string, string?>(own.EnvironmentOverrides);
        foreach (var (name, value) in launch.Environment)
        {
            environment[name] = value;
        }
        var options = own with
        {
            WorkingDirectory = launch.WorkingDirectory,
            Resume = launch.Resume,
            ForkSession = launch.Fork,
            ResumeSessionAt = launch.ResumeAt,
            ResumeDropsTurn = launch.ResumeDropsTurn,
            Name = launch.Name ?? own.Name,
            Model = launch.Model,
            Effort = launch.Effort,
            PermissionMode = launch.Mode,
            AppendSystemPrompt = own.AppendSystemPrompt is { Length: > 0 } existing && launch.Instructions is { Length: > 0 } notes
                ? $"{existing}\n\n{notes}"
                : launch.Instructions ?? own.AppendSystemPrompt,
            AddDirectories = [.. own.AddDirectories, .. launch.ExtraFolders],
            EnvironmentOverrides = environment,
            ProtocolLogPath = launch.ProtocolLogPath ?? own.ProtocolLogPath,
            Hooks = [.. own.Hooks, .. launch.Gates.Select(Hook)],
            // The user's own, from Settings, after everything Deventry adds (DESIGN.md §14).
            AdditionalArguments = [.. own.AdditionalArguments, .. launch.ExtraArguments],
        };
        return ClaudeSkillSources.Apply(options, launch.Skills);
    }

    /// <summary>The gate as a PreToolUse hook on the tools that make its kind of call.</summary>
    private static HookRegistration Hook(ToolGate gate) => new("PreToolUse", Matcher(gate.Kind), async (input, cancellationToken) =>
    {
        // The matcher also takes the tools whose names begin with one of its names.
        if (gate.Kind == ToolGateKind.Subagent && !SubagentMessages.StartsSubagent(input.ToolName))
        {
            return HookOutputs.Continue();
        }
        var decision = await gate.Decide(Pending(input, gate), cancellationToken).ConfigureAwait(false);
        return decision.Allowed ? HookOutputs.Continue() : HookOutputs.Deny(decision.Reason ?? "");
    }, gate.Timeout);

    private static string Matcher(ToolGateKind kind) => kind switch
    {
        ToolGateKind.FileChange => FileTools,
        ToolGateKind.Command => "Bash",
        ToolGateKind.Subagent => SubagentMessages.ToolMatcher,
        _ => SendMessageCall.ToolName,
    };

    /// <summary>A hook's call as a gate reads it.</summary>
    internal static PendingToolCall Pending(HookInput input, ToolGate gate)
    {
        var path = input.ToolInput?.GetString("file_path") ?? input.ToolInput?.GetString("notebook_path");
        return new PendingToolCall(
            input.ToolName ?? "",
            input.ToolInput,
            input.ToolUseId,
            gate.Kind == ToolGateKind.FileChange && path is { Length: > 0 } ? [path] : [],
            input.Command,
            gate.Timeout ?? HookTimeout,
            input.Raw["agent_id"] is not null,
            input.Raw);
    }
}
