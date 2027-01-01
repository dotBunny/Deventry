namespace Deventry.Agents.Antigravity;

/// <summary>Antigravity's session modes, as ACP names them, which it advertises as a session starts.</summary>
public static class AntigravityModes
{
    public const string Ask = "default";

    public const string AcceptEdits = "accept-edits";

    public const string Plan = "plan";

    /// <summary>
    /// <paramref name="mode"/> as Antigravity takes it. Another agent's mode becomes its nearest: accepting edits, and any
    /// that asks less, is Accept edits, since it has none that asks nothing; a plan mode is Plan; and anything else, none
    /// included, is Ask.
    /// </summary>
    public static string Normalize(string? mode) => mode switch
    {
        Plan => Plan,
        AcceptEdits or "acceptEdits" or "auto" or "bypassPermissions" or "full-access" => AcceptEdits,
        // ACP's own names for them, which are addresses.
        _ when mode?.EndsWith("#plan", StringComparison.Ordinal) == true => Plan,
        _ when mode?.EndsWith("#autopilot", StringComparison.Ordinal) == true => AcceptEdits,
        _ => Ask,
    };
}
