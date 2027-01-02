namespace Deventry.Agents.Grok;

/// <summary>
/// Grok Build's session modes, as its ACP endpoint takes them (<c>session/set_mode</c>). It doesn't list them as a session
/// starts, so <see cref="GrokSession"/> knows these two. Its other permission modes, auto and always-approve, aren't ACP
/// modes, and Deventry never turns always-approve on for anyone.
/// </summary>
public static class GrokModes
{
    /// <summary>Grok's own mode, which asks before it changes files or runs commands.</summary>
    public const string Agent = "default";

    public const string Plan = "plan";

    /// <summary>
    /// <paramref name="mode"/> as Grok takes it. Another agent's mode becomes its nearest: a plan mode is Plan, and anything
    /// else, none included, is Agent, since Grok has no mode that asks less that Deventry would set.
    /// </summary>
    public static string Normalize(string? mode) => mode switch
    {
        Plan => Plan,
        _ when mode?.EndsWith("#plan", StringComparison.Ordinal) == true => Plan,
        _ => Agent,
    };
}
