using Deventry.Core.Sessions;

namespace Deventry.Core.Copilot;

/// <summary>
/// Copilot changed the session's model or reasoning effort, or the levels its model offers, as its ACP config options
/// say: after a change Deventry asked for, or one of its own, such as the effort a model switch went back to.
/// </summary>
public sealed record CopilotConfigChanged(string? Model, string? Effort) : SessionEvent;
