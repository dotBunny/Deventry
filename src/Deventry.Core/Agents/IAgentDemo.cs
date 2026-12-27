using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Core.Agents;

/// <summary>
/// What an agent adds to the demo (DESIGN.md §11, "Demo mode"; §13, "Agents as plugins"): a folder of its own in it, the
/// tabs it adds beside the demo's own, and the models it offers, so its tabs' rows name theirs before they start.
/// </summary>
public interface IAgentDemo
{
    IAgentType Type { get; }

    /// <summary>The variable its CLI reads its folder from, which the demo's Deventry is started with: <c>CODEX_HOME</c>. Null: none.</summary>
    string? HomeVariable { get; }

    /// <summary>The variable its CLI is started with in the app's demo, which has Deventry stand in for it. Only that CLI gets it.</summary>
    string StandInVariable { get; }

    /// <summary>Writes its part of the demo in its folder (<paramref name="home"/>), beside the demo's <paramref name="tabs"/>.</summary>
    AgentDemoPart Write(string home, IReadOnlyList<TabState> tabs, DateTimeOffset now);
}

/// <summary>An agent's part of the demo: its tabs, each before the demo's tab of that id (at the end for none), and its models.</summary>
public sealed record AgentDemoPart(IReadOnlyList<(TabState Tab, string? Before)> Tabs, IReadOnlyList<ModelInfo> Offered);

/// <summary>
/// An agent in a demo, and what its tabs run as it: a fake CLI for the screenshots, Deventry itself in the app's demo.
/// </summary>
public sealed record AgentDemoChoice(IAgentDemo Demo, string Path);
