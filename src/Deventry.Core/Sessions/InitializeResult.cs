using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Deventry.Core.Claude;
using Deventry.Core.Protocol;

namespace Deventry.Core.Sessions;

/// <summary>A model Claude Code or Codex offers, with the effort levels it supports (DESIGN.md §5, "Model &amp; effort").</summary>
public sealed record ModelInfo(
    string Value,
    string? ResolvedModel,
    string DisplayName,
    string? Description,
    bool SupportsEffort,
    IReadOnlyList<string> SupportedEffortLevels)
{
    /// <summary>Auto mode works with this model (DESIGN.md §7). Claude Code leaves the field out for one that it doesn't.</summary>
    public bool SupportsAutoMode { get; init; }

    /// <summary>
    /// Codex's own default model (<c>isDefault</c>), or the model a new Copilot session starts on. Claude Code's is its
    /// <c>default</c> entry instead.
    /// </summary>
    public bool IsDefault { get; init; }

    /// <summary>
    /// The effort Codex starts this model at (<c>defaultReasoningEffort</c>), or Copilot's, from its model list or the
    /// level a new session started at; Claude Code doesn't say.
    /// </summary>
    public string? DefaultEffort { get; init; }

    /// <summary>Added by <see cref="ModelAliases.WithFamilyAliases"/>, not offered by Claude Code.</summary>
    public bool IsNewestAlias { get; init; }

    /// <summary>Usage information advertised by the agent, not an estimate of the cost of a turn.</summary>
    public string? UsageDetails { get; init; }

    [JsonIgnore]
    public string PickerTip
    {
        get
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(Description) && Description != DisplayName)
            {
                lines.Add(Description);
            }
            if (SupportedEffortLevels.Count > 0)
            {
                lines.Add($"Reasoning: {string.Join(", ", SupportedEffortLevels)}");
            }
            if (UsageDetails is not null)
            {
                lines.Add(UsageDetails);
            }
            return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : "The agent didn't report details for this model.";
        }
    }
}

/// <summary>A slash command, as <c>initialize</c> and <c>system/commands_changed</c> list them (DESIGN.md §5, "Composer").</summary>
/// <param name="Name">Without the leading slash.</param>
public sealed record SlashCommandInfo(string Name, string? Description, string? ArgumentHint)
{
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>One of Claude Code's own commands, rather than a user, project, plugin or MCP one.</summary>
    public bool IsBuiltIn { get; init; }

    /// <summary>Reads a <c>commands</c> array; entries without a name are skipped.</summary>
    public static IReadOnlyList<SlashCommandInfo> ParseList(JsonArray? commands) =>
        commands?.OfType<JsonObject>()
            .Select(c => new SlashCommandInfo(c.GetString("name") ?? "", c.GetString("description"), c.GetString("argumentHint"))
            {
                Aliases = c.GetStringList("aliases"),
                IsBuiltIn = c.GetBool("builtin") ?? false,
            })
            .Where(c => c.Name.Length > 0)
            .ToArray() ?? [];
}

public sealed record AccountInfo(string? Email, string? Organization, string? SubscriptionType, string? TokenSource, string? ApiProvider)
{
    public const string OAuthTokenVariable = "CLAUDE_CODE_OAUTH_TOKEN";

    /// <summary><c>CLAUDE_CODE_OAUTH_TOKEN</c> when Claude Code signed in with it and can't see the plan; null otherwise.</summary>
    public string? EnvironmentToken =>
        TokenSource is { } source && source.StartsWith(OAuthTokenVariable, StringComparison.Ordinal)
        && string.IsNullOrEmpty(Email) && string.IsNullOrEmpty(SubscriptionType)
            ? source
            : null;
}

/// <summary>Claude Code's reply to the <c>initialize</c> control request.</summary>
public sealed record InitializeResult(
    IReadOnlyList<ModelInfo> Models,
    IReadOnlyList<SlashCommandInfo> Commands,
    AccountInfo Account,
    string? CurrentPermissionMode,
    JsonObject Raw)
{
    /// <summary>The output style the session uses (<c>output_style</c>), such as <c>default</c> or <c>Explanatory</c>.</summary>
    public string? OutputStyle => Raw.GetString("output_style");

    /// <summary>The output styles the session can use (<c>available_output_styles</c>), built-in and the user's own.</summary>
    public IReadOnlyList<string> AvailableOutputStyles => Raw.GetStringList("available_output_styles");

    public static InitializeResult Parse(JsonObject response)
    {
        var models = response.GetArray("models")?.OfType<JsonObject>()
            .Select(m => new ModelInfo(
                m.GetString("value") ?? "",
                m.GetString("resolvedModel"),
                m.GetString("displayName") ?? m.GetString("value") ?? "",
                m.GetString("description"),
                m.GetBool("supportsEffort") ?? false,
                m.GetStringList("supportedEffortLevels"))
            {
                SupportsAutoMode = m.GetBool("supportsAutoMode") ?? false,
            })
            .Where(m => m.Value.Length > 0)
            .ToArray() ?? [];

        var commands = SlashCommandInfo.ParseList(response.GetArray("commands"));

        var account = response.GetObject("account") ?? [];
        var signedIn = new AccountInfo(
            account.GetString("email"),
            account.GetString("organization"),
            account.GetString("subscriptionType"),
            account.GetString("tokenSource"),
            account.GetString("apiProvider"));
        // Only the token's list lags for want of the plan. Anywhere else a pinned model can be on purpose: a cloud
        // provider's, a gateway's that doesn't serve the newest, or a modelPicker lineup's.
        if (signedIn.EnvironmentToken is not null && signedIn.ApiProvider is null or "firstParty")
        {
            models = [.. ModelAliases.WithFamilyAliases(models)];
        }
        return new InitializeResult(
            models,
            commands,
            signedIn,
            response.GetString("current_permission_mode"),
            response);
    }
}
