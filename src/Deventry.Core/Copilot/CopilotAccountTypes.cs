using Deventry.Core.Settings;

namespace Deventry.Core.Copilot;

/// <summary>
/// Which GitHub Copilot CLI signs in to: github.com, or a GitHub Enterprise Cloud host with data residency, such as
/// <c>https://example.ghe.com</c>. Every Copilot process gets the host as <c>COPILOT_GH_HOST</c>; one process serves one host.
/// </summary>
public static class CopilotAccountTypes
{
    public const string Enterprise = "enterprise";

    public const string HostVariable = "COPILOT_GH_HOST";

    /// <summary>The host Copilot's processes use, or null for its own default (github.com, unless the environment says otherwise).</summary>
    public static string? Host(CopilotSettings settings) =>
        settings.AccountType == Enterprise ? NormalizeHost(settings.EnterpriseHost) : null;

    /// <summary><c>example.ghe.com</c> or <c>https://example.ghe.com/</c> as <c>https://example.ghe.com</c>; null if it isn't a host.</summary>
    public static string? NormalizeHost(string? host)
    {
        host = host?.Trim();
        if (string.IsNullOrEmpty(host))
        {
            return null;
        }
        if (!host.Contains("://", StringComparison.Ordinal))
        {
            host = "https://" + host;
        }
        return Uri.TryCreate(host, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Contains('.')
            && uri.AbsolutePath == "/" && uri.Query.Length == 0
            ? $"https://{uri.Authority}"
            : null;
    }

    /// <summary>The environment a Copilot process needs for <paramref name="host"/>.</summary>
    public static void Apply(IDictionary<string, string?> overrides, string? host)
    {
        if (host is not null)
        {
            overrides[HostVariable] = host;
        }
    }
}
