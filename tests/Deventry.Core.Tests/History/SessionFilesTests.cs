using Deventry.Core.History;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.History;

/// <summary>What deleting a past session takes from this computer (DESIGN.md §9, "Deleting a session").</summary>
public sealed class SessionFilesTests : IDisposable
{
    private const string Id = "3f2c9a1e-5b7d-4e8f-9a0b-1c2d3e4f5a6b";
    private const string Other = "8e7d6c5b-4a39-4281-9f0e-d1c2b3a49586";

    private readonly TempFolder _root = new("deventry-session-files");

    public void Dispose() => _root.Dispose();

    [Fact]
    public void ClaudesAreTheSessionsOwnFilesAndNothingSessionsShare()
    {
        string[] expected =
        [
            _root.Write($"projects/C--work-starfall/{Id}.jsonl", "{}"),
            _root.Write($"projects/C--work-starfall/{Id}.jsonl.bak", "{}"),
            _root.CreateFolder($"projects/C--work-starfall/{Id}"),
            _root.Write($"local/{Id}.jsonl", "{}"),
            _root.CreateFolder($"config/file-history/{Id}"),
            _root.CreateFolder($"config/session-env/{Id}"),
            _root.CreateFolder($"config/tasks/{Id}"),
            _root.Write($"config/debug/{Id}.txt", ""),
        ];
        _root.Write($"projects/C--work-starfall/{Other}.jsonl", "{}");
        _root.Write("projects/C--work-starfall/memory/MEMORY.md", "");
        _root.CreateFolder($"config/file-history/{Other}");
        _root.Write("config/history.jsonl", "{}");

        var found = SessionFiles.Claude(Id, _root.Combine("projects"), _root.Combine("config"), _root.Combine("local"));

        Assert.Equal(expected.Order(), found.Order());
        Assert.Empty(SessionFiles.Claude("..", _root.Combine("projects"), _root.Combine("config"), _root.Combine("local")));
    }

    [Fact]
    public void CodexsAreItsRolloutFiles()
    {
        var rollout = _root.Write($"codex/sessions/2026/11/17/rollout-2026-11-17T09-30-00-{Id}.jsonl", "{}");
        _root.Write($"codex/sessions/2026/11/17/rollout-2026-11-17T10-00-00-{Other}.jsonl", "{}");

        Assert.Equal([rollout], SessionFiles.Codex(Id, _root.Combine("codex")));
    }
}
