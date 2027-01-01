using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Settings;

namespace Deventry.Agents.Codex;

/// <summary>
/// Deventry's hook helper, as a command line Codex can run (<see cref="CodexHooks.Command"/>): a Codex launch's extension
/// when its file changes have gates, which Codex can only reach through a command hook (DESIGN.md §18, "Perforce").
/// </summary>
public sealed record CodexHookCommand(string Command);

/// <summary>
/// Starts Codex's sessions from an <see cref="AgentLaunch"/> (DESIGN.md §13, "Agents as plugins"; §18, "Codex, a second
/// agent"): <c>thread/start</c> or <c>thread/resume</c> with the launch's words, Deventry's notes as its developer
/// instructions, its client tools as dynamic tools, subagents turned off in its configuration when they mayn't be used,
/// and its file changes' gates through Deventry's hook on <c>apply_patch</c>, answered over a pipe the session keeps.
/// </summary>
public sealed class CodexSessionStarter(ICodexSessionFactory factory, IReadOnlyDictionary<string, string?> variables) : IAgentSessionFactory
{
    public async Task<IAgentSession> StartAsync(AgentLaunch launch, CancellationToken cancellationToken = default)
    {
        var fileGates = launch.Gates.Where(g => g.Kind == ToolGateKind.FileChange).ToList();
        var hook = fileGates.Count > 0 ? launch.Extension<CodexHookCommand>() : null;
        var pipe = hook is null ? null : new AgentHookPipe("codex", (input, token) => AnswerHookAsync(fileGates, input, token));
        var environment = new Dictionary<string, string?>(variables);
        foreach (var (name, value) in launch.Environment)
        {
            environment[name] = value;
        }
        if (pipe is not null)
        {
            environment[CodexHooks.PipeVariable] = pipe.Name;
        }
        var options = new CodexLaunchOptions
        {
            Start = new CodexStartOptions
            {
                WorkingDirectory = launch.WorkingDirectory,
                SkillFolders = variables.ContainsKey(StandInCodex.Variable) ? [] : [.. launch.Skills.Folders],
                Resume = launch.Resume,
                Fork = launch.Fork,
                // Up to the point a rewind or branch goes back to (DESIGN.md §18, "Rewind and branch").
                ForkAfter = launch.Fork ? launch.ResumeAt : null,
                Model = launch.Model,
                Effort = launch.Effort,
                Mode = CodexModes.Normalize(launch.Mode),
                DeveloperInstructions = launch.Instructions,
                // A resumed thread keeps the tools it started with.
                DynamicTools = launch.Resume is null && launch.ClientTools.Count > 0 ? [.. launch.ClientTools.Select(Spec)] : null,
                ClientVersion = launch.ClientVersion,
            },
            ConfigOverrides =
            [
                CodexArguments.ClaudeMdFallback,
                // No hook can refuse its subagents' tools: they're taken away instead (DESIGN.md §18, "Subagents").
                .. launch.Subagents == SubagentUse.DontAllow ? [CodexArguments.NoSubagents] : Array.Empty<string>(),
                .. hook is null ? Array.Empty<string>() : [CodexHooks.Config(hook.Command)],
            ],
            EnvironmentOverrides = environment,
            ProtocolLogPath = launch.ProtocolLogPath,
            ExtraArguments = launch.ExtraArguments,
        };
        CodexSession session;
        try
        {
            session = await factory.StartAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (pipe is not null)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
        var tools = launch.ClientTools;
        if (variables.ContainsKey(StandInCodex.Variable))
        {
            session.CanReloadSkills = false;
        }
        session.ToolHandler = (call, token) => RunAsync(tools, call, token);
        if (pipe is not null)
        {
            session.Own(pipe);
        }
        return session;
    }

    /// <summary>A client tool as <c>thread/start</c>'s <c>dynamicTools</c> takes it.</summary>
    private static JsonObject Spec(ClientTool tool) => new()
    {
        ["type"] = "function",
        ["name"] = tool.Name,
        ["description"] = tool.Description,
        ["inputSchema"] = tool.Parameters.DeepClone(),
    };

    private static async Task<CodexToolAnswer> RunAsync(IReadOnlyList<ClientTool> tools, CodexToolCall call, CancellationToken cancellationToken)
    {
        if (tools.FirstOrDefault(t => t.Name == call.Tool) is not { } tool)
        {
            return new($"Deventry has no tool named {call.Tool}.", false);
        }
        var answer = await tool.Run(new ClientToolCall(call.Arguments), cancellationToken).ConfigureAwait(false);
        return new(answer.Text, answer.Success);
    }

    /// <summary>
    /// Deventry's hook on <c>apply_patch</c>: each file-change gate reads the files the patch changes, deletes or moves.
    /// Codex's hook has no way to refuse here, so the patch goes on whatever they say.
    /// </summary>
    private static async Task<JsonObject> AnswerHookAsync(IReadOnlyList<ToolGate> gates, JsonObject input, CancellationToken cancellationToken)
    {
        var files = CodexHooks.FilesOf(input)
            .Where(f => f.Change != CodexPatchChange.Add)
            .Select(f => f.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var call = new PendingToolCall(CodexHooks.PatchTool, input.GetObject("tool_input"), null, files, null,
            CodexHooks.Timeout - CodexHooks.Margin, false, input);
        foreach (var gate in gates)
        {
            await gate.Decide(call, cancellationToken).ConfigureAwait(false);
        }
        return [];
    }
}
