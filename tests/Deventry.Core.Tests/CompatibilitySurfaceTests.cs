using System.Text.RegularExpressions;
using Deventry.Agents.ClaudeCode;

namespace Deventry.Core.Tests;

/// <summary>
/// Keeps compat/surface.yaml, the other agents' lists beside it and compat/local-servers-surface.yaml for Ollama and
/// llama.cpp honest (DESIGN.md §16, §18).
/// </summary>
public partial class CompatibilitySurfaceTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string Surface = Read("surface.yaml");

    private static string Read(string file) => File.ReadAllText(Path.Combine(RepoRoot, "compat", file));

    [Fact]
    public void Versions_match_the_code()
    {
        Assert.Equal(ClaudeLocator.MinimumVersion, Version.Parse(Field("minimum")));
        Assert.Equal(ClaudeLocator.LastTestedVersion, Version.Parse(Field("lastTested")));
    }

    [Theory]
    [InlineData("surface.yaml")]
    [InlineData("codex-surface.yaml")]
    [InlineData("copilot-surface.yaml")]
    [InlineData("antigravity-surface.yaml")]
    [InlineData("grok-surface.yaml")]
    [InlineData("local-servers-surface.yaml")]
    public void Every_used_in_file_exists(string file)
    {
        var missing = UsedInPattern().Matches(Read(file))
            .SelectMany(m => m.Groups[1].Value.Split(','))
            .Select(p => p.Trim())
            .Where(p => p.StartsWith("src/", StringComparison.Ordinal) || p.StartsWith("tests/", StringComparison.Ordinal) || p.StartsWith("tools/", StringComparison.Ordinal))
            .Where(p => !File.Exists(Path.Combine(RepoRoot, p)))
            .ToArray();

        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("surface.yaml")]
    [InlineData("codex-surface.yaml")]
    [InlineData("copilot-surface.yaml")]
    [InlineData("antigravity-surface.yaml")]
    [InlineData("grok-surface.yaml")]
    [InlineData("local-servers-surface.yaml")]
    public void Undocumented_entries_have_a_fallback(string file)
    {
        var entries = Read(file).Split("\n  - id:").Skip(1);
        var withoutFallback = entries
            .Where(e => StatusPattern().Match(e) is { Success: true } s && s.Groups[1].Value is "undocumented" or "experimental")
            .Where(e => !e.Contains("fallback:", StringComparison.Ordinal))
            .Select(e => e.Split('\n')[0].Trim())
            .ToArray();

        Assert.Empty(withoutFallback);
    }

    [Theory]
    [InlineData("surface.yaml")]
    [InlineData("codex-surface.yaml")]
    [InlineData("copilot-surface.yaml")]
    [InlineData("antigravity-surface.yaml")]
    [InlineData("grok-surface.yaml")]
    [InlineData("local-servers-surface.yaml")]
    public void Every_test_named_exists(string file)
    {
        // "test: A, B (a note)" names test classes; "none yet …" names none.
        var classes = Directory.EnumerateFiles(Path.Combine(RepoRoot, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => ClassPattern().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);
        var named = TestPattern().Matches(Read(file))
            .Select(m => m.Groups[1].Value.Trim())
            .Where(value => !value.StartsWith("none yet", StringComparison.Ordinal))
            .SelectMany(value => value.Split('(')[0].Split(','))
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct()
            .ToArray();

        Assert.NotEmpty(named);
        var missing = named.Where(name => !classes.Contains(name)).ToArray();
        Assert.Empty(missing);
    }

    private static string Field(string name) =>
        Regex.Match(Surface, $@"^\s*{name}:\s*([0-9.]+)", RegexOptions.Multiline).Groups[1].Value;

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Deventry.slnx")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("Couldn't find the repository root.");
    }

    [GeneratedRegex(@"^\s*usedIn:\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex UsedInPattern();

    [GeneratedRegex(@"^\s*status:\s*(\w+)", RegexOptions.Multiline)]
    private static partial Regex StatusPattern();

    [GeneratedRegex(@"^\s*test:\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex TestPattern();

    [GeneratedRegex(@"\bclass\s+(\w+)")]
    private static partial Regex ClassPattern();
}
