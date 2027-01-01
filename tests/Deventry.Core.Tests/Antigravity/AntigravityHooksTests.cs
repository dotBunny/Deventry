using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>Deventry's hook for an Antigravity tab's calls (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"): what it asks the tab's gates, and what it says without a tab.</summary>
public sealed class AntigravityHooksTests : IDisposable
{
    private const string Session = "5d0c1c0e-0b52-4a55-9a0b-3f1f7e0a9d11";
    private const string Subagent = "0c6b1a52-7a4e-4e0e-8d4f-111122223333";
    private readonly TempFolder _temp = new("deventry-agy-hooks");
    private readonly List<PendingToolCall> _asked = [];

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ToolGate Gate(ToolGateKind kind, GateDecision? decision = null, TimeSpan? timeout = null) => new(kind, (call, _) =>
    {
        _asked.Add(call);
        return Task.FromResult(decision ?? GateDecision.Allow);
    }, timeout);

    private JsonObject Call(string tool, JsonObject args, string conversation = Session) => new()
    {
        ["hookEventName"] = "PreToolUse",
        ["toolCall"] = new JsonObject { ["id"] = "call-6", ["name"] = tool, ["args"] = args },
        ["conversationId"] = conversation,
        ["rootConversationId"] = Session,
        ["artifactDirectoryPath"] = _temp.Combine("brain", Session),
        ["cwd"] = _temp.Combine("work"),
    };

    private Task<JsonObject> AskAsync(JsonObject input, params ToolGate[] gates) => AntigravityHooks.AnswerAsync(_temp.Combine("own"), gates, input, Token);

    [Fact]
    public void Its_command_says_how_long_it_waits_which_is_less_than_agy_does()
    {
        const string Deventry = @"C:\Program Files\Deventry\Deventry.exe";

        Assert.Equal("\"C:\\Program Files\\Deventry\\Deventry.exe\" --antigravity-hook 57", AntigravityHooks.Command(Deventry, TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.FromSeconds(57), AntigravityHooks.WaitIn(["--antigravity-hook", "57"]));
        Assert.Null(AntigravityHooks.WaitIn(["--antigravity-hook"]));
        Assert.Null(AntigravityHooks.WaitIn(["--antigravity-hook", "-5"]));
        Assert.Null(AntigravityHooks.WaitIn(["--folder", "57"]));
        Assert.Throws<ArgumentException>(() => AntigravityHooks.Command("/home/$USER/Deventry", TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void It_runs_for_edits_always_and_for_what_else_the_tab_gates()
    {
        Assert.Equal(["^(write_file|edit_file)$ 30"], Groups());
        Assert.Equal(["^(write_file|edit_file)$ 60", "^(run_command)$ 300", "^(invoke_subagent|define_subagent|swarm|run_workflow)$ 30"],
            Groups(Gate(ToolGateKind.FileChange), Gate(ToolGateKind.FileChange, timeout: TimeSpan.FromSeconds(60)), Gate(ToolGateKind.Command, timeout: TimeSpan.FromMinutes(5)), Gate(ToolGateKind.Subagent)));

        static IEnumerable<string> Groups(params ToolGate[] gates) => AntigravityHooks.Configuration("/opt/deventry/Deventry", gates)["deventry"]!["PreToolUse"]!.AsArray()
            .Select(g => $"{g!["matcher"]} {Assert.Single(g["hooks"]!.AsArray())!["timeout"]}");
    }

    [Fact]
    public async Task A_change_is_asked_about_by_its_full_path_and_as_ACP_names_the_call()
    {
        var gates = new[] { Gate(ToolGateKind.FileChange), Gate(ToolGateKind.Command) };

        Assert.Empty(await AskAsync(Call("write_file", new JsonObject { ["Path"] = "src/a.cs" }), gates));
        Assert.Empty(await AskAsync(Call("edit_file", new JsonObject { ["Path"] = _temp.Combine("work", "b.cs") }, Subagent), gates));

        Assert.Equal([_temp.Combine("work", "src", "a.cs"), _temp.Combine("work", "b.cs")], _asked.Select(c => Assert.Single(c.Files)));
        Assert.Equal([("call-6", false), ($"{Subagent}:call-6", true)], _asked.Select(c => (c.ToolUseId, c.FromSubagent)));
        Assert.All(_asked, c => Assert.Equal(AntigravityHooks.DefaultTimeout - AntigravityHooks.Margin, c.Budget));
    }

    [Fact]
    public async Task A_command_and_a_subagent_are_asked_about_and_the_first_gate_to_refuse_is_the_answer()
    {
        var answer = await AskAsync(Call("run_command", new JsonObject { ["CommandLine"] = "p4 submit" }),
            Gate(ToolGateKind.Command), Gate(ToolGateKind.Command, GateDecision.Deny("Not while it's locked.")), Gate(ToolGateKind.Command));

        Assert.Equal("""{"decision":"deny","reason":"Not while it's locked."}""".Replace("'", "\\u0027", StringComparison.Ordinal), answer.ToJsonString());
        Assert.Equal(["p4 submit", "p4 submit"], _asked.Select(c => c.Command));
        foreach (var tool in AntigravityToolCalls.SubagentTools)
        {
            Assert.Equal("deny", (await AskAsync(Call(tool, []), Gate(ToolGateKind.Subagent, GateDecision.Deny("No subagents.")))).GetString("decision"));
        }
        Assert.Empty(await AskAsync(Call("read_file", new JsonObject { ["Path"] = "a.cs" }), Gate(ToolGateKind.FileChange, GateDecision.Deny("No"))));
    }

    [Fact]
    public async Task Deventrys_own_folder_cant_be_changed_and_the_agents_own_files_are_nobodys_to_ask_about()
    {
        var gate = Gate(ToolGateKind.FileChange, GateDecision.Deny("Asked"));

        foreach (var path in new[] { _temp.Combine("own", ".agents", "hooks.json"), _temp.Combine("own"), "../own/AGENTS.md" })
        {
            Assert.Equal(AntigravityHooks.OwnFolder, (await AskAsync(Call("write_file", new JsonObject { ["Path"] = path }), gate)).GetString("reason"));
        }
        Assert.Empty(await AskAsync(Call("write_file", new JsonObject { ["Path"] = _temp.Combine("brain", Session, "plan.md") }), gate));
        Assert.Empty(_asked);
        // One beside it that only starts the same is the project's.
        Assert.Equal("Asked", (await AskAsync(Call("write_file", new JsonObject { ["Path"] = _temp.Combine("ownership.md") }), gate)).GetString("reason"));
    }

    [Fact]
    public async Task The_helper_gives_back_the_tabs_answer_and_refuses_without_one()
    {
        await using var pipe = new AgentHookPipe(AntigravityAgent.KindName, (input, _) => Task.FromResult(new JsonObject { ["seen"] = input.GetString("hookEventName") }));
        // A pipe on macOS is a socket in its TMPDIR, whose path can be 104 characters at most.
        Assert.InRange($"/var/folders/q2/p1t6rgxj5fj32g1dc7dmd49r0000gn/T/CoreFxPipe_{pipe.Name}".Length, 1, 104);

        Assert.Equal("""{"seen":"PreToolUse"}""", await AntigravityHooks.RelayAsync(Call("write_file", []).ToJsonString(), pipe.Name, TimeSpan.FromSeconds(27), TimeProvider.System, Token));

        // agy runs a call whose hook said nothing.
        var refusal = JsonNode.Parse(await AntigravityHooks.RelayAsync("{}", null, TimeSpan.FromSeconds(27), TimeProvider.System, Token))!;
        Assert.Equal(("deny", AntigravityHooks.NoAnswer), (refusal["decision"]!.GetValue<string>(), refusal["reason"]!.GetValue<string>()));
        var time = new FakeTimeProvider();
        var late = AntigravityHooks.RelayAsync("{}", $"deventry-antigravity-{Guid.NewGuid().ToString("N")[..16]}", TimeSpan.FromSeconds(27), time, Token);
        time.Advance(TimeSpan.FromSeconds(27));
        Assert.Contains("deny", await late.WaitAsync(Waiting.Timeout, TimeProvider.System, Token), StringComparison.Ordinal);
    }
}
