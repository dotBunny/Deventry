using Deventry.Agents.ClaudeCode;
using Deventry.Core;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Claude Code → New Claude Code tabs (DESIGN.md §14): the model, effort and permission mode a new
/// Claude Code tab starts with, which its Tab settings… can change. The lists are what Claude Code offered in its last
/// <c>initialize</c> reply on this machine, with a built-in list only until a session has started.
/// </summary>
public sealed partial class ClaudeCodePage
{
    /// <summary>Used until a session has told Deventry which models the installed Claude Code offers.</summary>
    private static readonly IReadOnlyList<Choice> BuiltInModels =
        [new("opus", "Opus"), new("sonnet", "Sonnet"), new("haiku", "Haiku"), new("fable", "Fable")];

    private static readonly IReadOnlyList<string> BuiltInEffortLevels = ["low", "medium", "high", "xhigh", "max"];

    public IReadOnlyList<Choice> ModelChoices => field ??= BuildModelChoices();

    public IReadOnlyList<Choice> EffortChoices => field ??= BuildEffortChoices();

    /// <summary>
    /// "Claude Code's default" names the mode it comes to from the user's and managed settings, usually Auto (DESIGN.md
    /// §7, "Starting mode"). A project's settings can still change it for its tabs.
    /// </summary>
    public IReadOnlyList<Choice> ModeChoices => field ??=
    [
        new(null, $"Claude Code's default ({PermissionModeInfo.Label(Services.ReadStartingPermissionMode(null).Expected)})"),
        .. PermissionModeInfo.Choices.Select(m => new Choice(m.Value, m.Label)),
    ];

    public IReadOnlyList<Choice> ChatToolChoices { get; } = [.. Core.Chats.ChatTools.All.Select(t => new Choice(t, Core.Chats.ChatTools.Name(t)))];

    public Choice NewChatTools
    {
        get => ChatToolChoices.FirstOrDefault(c => c.Value == Core.Chats.ChatTools.Normalize(Settings.Agents.ClaudeCode().NewChatTools)) ?? ChatToolChoices[1];
        set => Set(value?.Value, v => Settings.Agents.ClaudeCode().NewChatTools = Core.Chats.ChatTools.Normalize(v));
    }

    public Choice DefaultModel
    {
        get => ModelChoices.FirstOrDefault(c => c.Value == Settings.Agents.ClaudeCode().NewTabs.Model) ?? ModelChoices[0];
        set => Set(value?.Value, v => Settings.Agents.ClaudeCode().NewTabs.Model = v);
    }

    public Choice DefaultEffort
    {
        get => EffortChoices.FirstOrDefault(c => c.Value == Settings.Agents.ClaudeCode().NewTabs.Effort) ?? EffortChoices[0];
        set => Set(value?.Value, v => Settings.Agents.ClaudeCode().NewTabs.Effort = v);
    }

    public Choice DefaultMode
    {
        get => ModeChoices.FirstOrDefault(c => c.Value == Settings.Agents.ClaudeCode().NewTabs.Mode) ?? ModeChoices[0];
        set => Set(value?.Value, v => Settings.Agents.ClaudeCode().NewTabs.Mode = v);
    }

    /// <summary>What Claude Code offered in its last <c>initialize</c> reply, plus the current default if it's not among them.</summary>
    private IReadOnlyList<Choice> BuildModelChoices()
    {
        var known = Services.Agents.ClaudeCode().Models.Known;
        IReadOnlyList<Choice> models = known.Count > 0 ? [.. known.Select(m => new Choice(m.Value, m.DisplayName))] : BuiltInModels;
        var choices = new List<Choice> { new(null, "Claude Code's default") };
        choices.AddRange(models);
        if (Settings.Agents.ClaudeCode().NewTabs.Model is { } current && choices.All(c => c.Value != current))
        {
            choices.Add(new Choice(current, current));
        }
        return choices;
    }

    /// <summary>Every effort level a model offers, in Claude Code's order.</summary>
    private IReadOnlyList<Choice> BuildEffortChoices()
    {
        var levels = Services.Agents.ClaudeCode().Models.Known.SelectMany(m => m.SupportedEffortLevels).Distinct(StringComparer.Ordinal).ToList();
        if (levels.Count == 0)
        {
            levels = [.. BuiltInEffortLevels];
        }
        var choices = new List<Choice> { new(null, "The model's default") };
        choices.AddRange(levels.Select(l => new Choice(l, Formats.Capitalize(l))));
        if (Settings.Agents.ClaudeCode().NewTabs.Effort is { } current && choices.All(c => c.Value != current))
        {
            choices.Add(new Choice(current, Formats.Capitalize(current)));
        }
        return choices;
    }
}
