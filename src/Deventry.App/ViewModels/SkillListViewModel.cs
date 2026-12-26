using System.ComponentModel;
using System.Text.Json;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

public sealed record SkillButton(string Label, ICommand Command);

public sealed partial class SkillRow(SkillEntry skill, string source, IReadOnlyList<SkillButton> actions, bool isExpanded = false) : ViewModelBase
{
    public string Name => skill.Name;
    public string Description => skill.Description;
    public string Source { get; } = source;
    public string? Path => skill.Path;
    public bool? Enabled => skill.Enabled;
    public IReadOnlyList<SkillButton> Actions { get; } = actions;
    public string Status => Enabled switch { true => "Enabled", false => "Disabled", null => "Not confirmed" };
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasPath => !string.IsNullOrWhiteSpace(Path);
    public bool HasDetails => HasDescription || HasPath;
    public bool HasActions => Actions.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleName))]
    public partial bool IsExpanded { get; private set; } = isExpanded;

    /// <summary>The same skill as <paramref name="other"/>, whatever is said of it now.</summary>
    public bool IsSame(SkillRow other) => Name == other.Name && Source == other.Source && Path == other.Path;

    /// <summary>Nothing about it changed, so the row on screen can stay. One with buttons can't: they belong to the read that made them.</summary>
    public bool SaysTheSame(SkillRow other) => IsSame(other) && Description == other.Description && Enabled == other.Enabled && !HasActions && !other.HasActions;

    public string ToggleName => $"{(IsExpanded ? "Collapse" : "Expand")} {Name}";

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}

/// <summary>The same rows for the inventory in Settings and the evidence a tab's session reports.</summary>
public sealed partial class SkillListViewModel : ViewModelBase
{
    private IReadOnlyList<SkillRow> _rows = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rows), nameof(EmptyText))]
    public partial string Filter { get; set; } = "";

    public IReadOnlyList<SkillRow> Rows => string.IsNullOrWhiteSpace(Filter) ? _rows
        : [.. _rows.Where(row => Matches(row.Name) || Matches(row.Description) || Matches(row.Source) || Matches(row.Path))];

    private bool Matches(string? text) => text?.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) == true;

    public string? EmptyText => Rows.Count != 0 ? null : _rows.Count == 0 ? "No skills reported." : "No matching skills.";

    /// <summary>
    /// The skills reported now. An agent can report the same ones at every turn: a row that's still true stays, unfolded if it
    /// was, and a list that's the same leaves the scrolling and the filter being typed alone.
    /// </summary>
    public void Show(SkillCatalog catalog, Func<SkillAction, SkillButton>? button = null)
    {
        var shown = _rows.ToLookup(row => row.Name, StringComparer.Ordinal);
        SkillRow[] rows = [.. catalog.Skills.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s =>
        {
            var source = Source(s);
            IReadOnlyList<SkillButton> actions = button is null || s.Project || s.Actions is null ? [] : [.. s.Actions.Select(button)];
            var row = new SkillRow(s, source, actions);
            var was = shown[s.Name].FirstOrDefault(row.IsSame);
            return was is null ? row : was.SaysTheSame(row) ? was : new SkillRow(s, source, actions, was.IsExpanded);
        })];
        if (_rows.Count > 0 && rows.SequenceEqual(_rows))
        {
            return;
        }
        _rows = rows;
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(EmptyText));
    }

    private static string Source(SkillEntry skill)
    {
        var source = skill.Plugin is null ? skill.Source : $"{skill.Source} · {skill.Plugin}";
        if (!skill.Project)
        {
            return source;
        }
        return source.StartsWith("Project", StringComparison.OrdinalIgnoreCase) ? $"{source} (read-only)" : $"Project (read-only) · {source}";
    }

    internal static bool IsReadFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or Win32Exception
        or InvalidOperationException or NotSupportedException or TimeoutException or JsonException or ArgumentException or FormatException
        or OperationCanceledException;
}
