using System.Text.RegularExpressions;

namespace Deventry.App.Tests;

/// <summary>
/// Agents are plugins (DESIGN.md §13, "Agents as plugins"): code outside an agent's own folder in the App
/// (<c>Agents/&lt;Agent&gt;/</c>) and <c>AgentsService</c>, which lists them, asks the agent's features, its runtime's
/// optional parts and its session's interfaces, and never which agent it is. It started as a ratchet at the checks there
/// were: the allowance only goes down, to none.
/// </summary>
public partial class AgentBoundaryTests
{
    /// <summary>How many checks of an agent's kind are still allowed outside its folder. Lower it as they go; never raise it.</summary>
    // Raised once, from 28, when Claude Code moved into a project of its own and its namespace began to count: the App's
    // uses of Claude Code's own types had been there all along, in Core's namespaces.
    private const int Allowed = 18;

    [Fact]
    public void Code_outside_an_agents_folder_doesnt_ask_which_agent_it_is()
    {
        var found = Checks();

        Assert.True(found.Count <= Allowed,
            $"{found.Count} checks of an agent's kind outside its folder, where {Allowed} are allowed. Ask the agent's features, "
            + $"its runtime or its session instead (DESIGN.md §13, \"Agents as plugins\"):\n{string.Join('\n', found)}");
    }

    [Fact]
    public void The_allowance_follows_the_checks_down()
    {
        var found = Checks();

        Assert.True(found.Count >= Allowed,
            $"There are {found.Count} checks of an agent's kind now: lower {nameof(Allowed)} to {found.Count} so they can't come back.");
    }

    /// <summary>
    /// What an agent declares is what the App asks: each of <see cref="Core.Agents.AgentFeatures"/> is read outside the
    /// agents' folders, where the behavior it stands for is. A feature nothing reads lets that behavior show on every
    /// agent's tab, as the prompt cache's countdown and other sessions in <c>@</c> once did.
    /// </summary>
    [Fact]
    public void Every_agent_feature_gates_something_in_the_App()
    {
        var shared = string.Join('\n', SharedFiles().Select(f => File.ReadAllText(f.File)));

        var unread = Enum.GetNames<Core.Agents.AgentFeatures>()
            .Where(name => name != nameof(Core.Agents.AgentFeatures.None) && !shared.Contains($"AgentFeatures.{name}", StringComparison.Ordinal))
            .ToList();

        Assert.True(unread.Count == 0,
            $"Agents declare features the App never asks about, so what they stand for shows on every agent's tab: {string.Join(", ", unread)}. "
            + "Ask the tab's agent (Offers) where the behavior is, or remove the feature.");
    }

    [Theory]
    [InlineData("if (IsCodex)", true)]
    [InlineData("tab.Agent.Kind == CodexAgent.KindName", true)]
    [InlineData("_session is CodexSession codex", true)]
    [InlineData("services.Agents.Copilot() is CopilotRuntime copilot", true)]
    [InlineData("using Deventry.Agents.Codex;", true)]
    [InlineData("using Deventry.Agents.Copilot;", true)]
    [InlineData("var agent = ClaudeCodeAgent.Instance;", true)]
    [InlineData("AntigravityHooks.WaitIn(args)", true)]
    [InlineData("if (tab.Agent.Features.HasFlag(AgentFeatures.Accounts))", false)]
    [InlineData("_session is IRewindsFiles rewinder", false)]
    [InlineData("// Codex's own words", false)]
    public void A_line_asks_which_agent_it_is_when_it_names_one(string line, bool asks) =>
        Assert.Equal(asks, AgentCheck().IsMatch(line));

    /// <summary>Each check, as <c>file:line: text</c>, in the App's code outside the agents' folders and their list.</summary>
    private static List<string> Checks() =>
        [.. SharedFiles()
            .SelectMany(f => File.ReadLines(f.File)
                .Select((text, index) => (Text: text, Line: index + 1))
                .Where(l => !l.Text.TrimStart().StartsWith("//", StringComparison.Ordinal) && AgentCheck().IsMatch(l.Text))
                .Select(l => $"{f.Relative}:{l.Line}: {l.Text.Trim()}"))];

    /// <summary>The App's code outside the agents' folders and their list, each file with its path from the project.</summary>
    private static IEnumerable<(string File, string Relative)> SharedFiles()
    {
        var app = Path.Combine(RepoRoot(), "src", "Deventry.App");
        return Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: file, Relative: Path.GetRelativePath(app, file).Replace('\\', '/')))
            .Where(f => !f.Relative.Split('/').Any(part => part is "bin" or "obj")
                && !f.Relative.StartsWith("Agents/", StringComparison.Ordinal)
                && f.Relative != "Services/AgentsService.cs");
    }

    /// <summary>A line that names an agent: its kind, an <c>Is…</c> for one, its type, or a type of its own namespace.</summary>
    [GeneratedRegex(@"\bIs(Codex|Copilot|Antigravity|ClaudeCode)\b|\bAgentKinds\.|\bClaudeCodeAgent\b|\bCopilotAgent\b|\bCodex(Session|Agent|Modes|Tools|Hooks|Items|Auth|History|Locator|Installer|Install|LaunchOptions|StartOptions|Arguments)\b|\bCopilot(Session|Runtime|Modes|Auth|History|Locator|Install|Settings|Host|LaunchOptions|StartOptions|Arguments)\b|\bAntigravity(Agent|Session|Runtime|Modes|Hooks|ToolCalls|Auth|History|Locator|Install|Settings|LaunchOptions|StartOptions|Arguments)\b|\bCore\.Codex\.|using Deventry\.(Core\.Codex|Agents\.\w+);")]
    private static partial Regex AgentCheck();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Deventry.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Couldn't find the repository root.");
    }
}
