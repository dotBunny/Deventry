using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.Agents.Codex;

/// <summary>
/// Codex in the demo (DESIGN.md §11, "Demo mode"): its own folder, as <c>CODEX_HOME</c>, with one tab's conversation in
/// tidepool, after its thread, and the model it offers.
/// </summary>
public sealed class CodexDemo : IAgentDemo
{
    public static CodexDemo Instance { get; } = new();

    private CodexDemo()
    {
    }

    public IAgentType Type => CodexAgent.Instance;

    public string? HomeVariable => "CODEX_HOME";

    public string StandInVariable => StandInCodex.Variable;

    public AgentDemoPart Write(string home, IReadOnlyList<TabState> tabs, DateTimeOffset now)
    {
        var tidepool = tabs.Single(t => t.Id == "tab-inventory").Folder;
        return new AgentDemoPart([(DemoCodex.Write(home, tidepool, now), "tab-pool")], [DemoCodex.Offered]);
    }
}
