using Deventry.Core.Agents;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Settings → Agents → Google Antigravity (<c>agents.antigravity</c>; DESIGN.md §18, "Google Antigravity CLI, a fourth
/// agent"): where <c>agy</c> is, and how its new tabs start, whose mode is one of <see cref="AntigravityModes"/>.
/// </summary>
public sealed class AntigravitySettings : AgentSettings;

/// <summary>Antigravity's settings among the agents'.</summary>
public static class AntigravitySettingsExtensions
{
    /// <summary>Antigravity's own settings (<c>agents.antigravity</c>).</summary>
    public static AntigravitySettings Antigravity(this AgentsSettings settings) => settings.Get<AntigravitySettings>(AntigravityAgent.KindName);
}
