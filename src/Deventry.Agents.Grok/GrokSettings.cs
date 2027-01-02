using Deventry.Core.Agents;

namespace Deventry.Agents.Grok;

/// <summary>
/// Settings → Agents → Grok Build (<c>agents.grok</c>; DESIGN.md §18, "xAI Grok Build, a fifth agent"): where <c>grok</c>
/// is, and how its new tabs start, whose mode is one of <see cref="GrokModes"/>.
/// </summary>
public sealed class GrokSettings : AgentSettings;

/// <summary>Grok Build's settings among the agents'.</summary>
public static class GrokSettingsExtensions
{
    /// <summary>Grok Build's own settings (<c>agents.grok</c>).</summary>
    public static GrokSettings Grok(this AgentsSettings settings) => settings.Get<GrokSettings>(GrokAgent.KindName);
}
