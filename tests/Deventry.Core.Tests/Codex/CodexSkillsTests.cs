using System.Text.Json.Nodes;
using Deventry.Agents.Codex;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Codex;

public sealed class CodexSkillsTests : IDisposable
{
    private const string Plugin = "review.tools@team";
    private const string Header = "---\nname: review\ndescription: Check my work\n---\nPrivate body";
    private readonly TempFolder _files = new();
    private readonly FakeProcessLauncher _launcher = new();
    private readonly AgentContext _context;
    private readonly CodexSkills _skills;
    private readonly SkillQuery _query;
    private readonly string _home;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public CodexSkillsTests()
    {
        _context = new()
        {
            Launcher = _launcher,
            Time = new FakeTimeProvider(),
            Loggers = NullLoggerFactory.Instance,
            Paths = new AppPaths(_files.Path, _files.Path),
            Settings = () => new AgentsSettings(),
            State = () => new AgentsState(),
            SaveState = () => { },
            Post = action => action(),
        };
        _home = _files.CreateFolder("codex");
        _skills = new CodexSkills(_context, () => _home, _files.Combine("user"));
        _files.CreateFolder(Path.Combine("project", ".git"));
        _query = new("codex", _files.CreateFolder(Path.Combine("project", "src")), new(), Profile: _home);
    }

    public void Dispose() => _files.Dispose();

    [Fact]
    public async Task The_local_preview_stops_at_the_project_root_and_does_not_contact_a_marketplace()
    {
        _files.Write(Path.Combine(".agents", "skills", "outside", "SKILL.md"), Header);
        _files.Write(Path.Combine("project", ".agents", "skills", "one", "SKILL.md"), Header);
        _files.Write(Path.Combine("user", ".agents", "skills", "two", "SKILL.md"), Header);
        _files.Write(Path.Combine("attached", "three", "SKILL.md"), Header);
        _files.Write(Path.Combine("codex", "plugins", "cache", "team", "review.tools", "1", "skills", "four", "SKILL.md"), Header);
        var attached = _files.Combine("attached");
        var query = _query with { Preferences = new() { Folders = [attached, _files.Combine("missing")] } };

        Assert.Null(_skills.ValidateSource(attached, false));
        Assert.NotNull(_skills.ValidateSource(attached, true));
        Assert.NotNull(_skills.ValidateSource(_files.Combine("attached", "three"), false));
        var catalog = await _skills.ListAsync(query, Token);

        Assert.Empty(_launcher.Started);
        Assert.Equal(4, catalog.Skills.Count);
        Assert.All(catalog.Skills, row => Assert.Equal(("review", "Check my work"), (row.Name, row.Description)));
        Assert.Null(Assert.Single(catalog.Skills, row => row.Project).Actions);
        Assert.Null(Assert.Single(catalog.Skills, row => row.Plugin == Plugin).Enabled);
        var plugin = Assert.Single(catalog.Plugins!);
        Assert.Equal(Plugin, plugin.Id);
        Assert.Equal(SkillOperation.RemovePlugin, Assert.Single(plugin.Actions!).Operation);
        Assert.Contains("missing", catalog.Notice);
    }

    [Fact]
    public async Task A_confirmed_plugin_change_checks_the_exact_id_and_uses_only_the_default_profile_in_a_neutral_folder()
    {
        _launcher.Respond = spec => new ProcessResult(0, spec.Arguments[1] == "list"
            ? """{"installed":[{"pluginId":"review.tools@team","installed":true,"installPolicy":"AVAILABLE"}]}"""
            : """{"pluginId":"review.tools@team"}""", "");

        await _skills.ApplyAsync(_query, new(SkillOperation.InstallPlugin, Plugin), Token);
        await _skills.ApplyAsync(_query, new(SkillOperation.RemovePlugin, Plugin), Token);

        Assert.Collection(_launcher.Started,
            s => Assert.Equal(["plugin", "add", Plugin, "--json"], s.Arguments),
            s => Assert.Equal(["plugin", "list", "--json", "--marketplace", "team"], s.Arguments),
            s => Assert.Equal(["plugin", "remove", Plugin, "--json"], s.Arguments));
        Assert.All(_launcher.Started, s =>
        {
            Assert.Equal(_context.Paths.UtilityDirectory, s.WorkingDirectory);
            Assert.True(RealPath.Same(_home, s.Environment!["CODEX_HOME"]));
        });
        _launcher.Respond = _ => new ProcessResult(0, """{"installed":[{"pluginId":"review.tools@team","installed":true,"installPolicy":"INSTALLED_BY_DEFAULT"}]}""", "");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _skills.ApplyAsync(_query, new(SkillOperation.RemovePlugin, Plugin), Token));
        Assert.Single(_launcher.Started, s => s.Arguments[1] == "remove");
    }

    [Fact]
    public async Task Alternate_and_generated_homes_unsafe_targets_and_cancellation_never_start_codex()
    {
        var install = new SkillAction(SkillOperation.InstallPlugin, Plugin);
        var account = Directory.CreateDirectory(CodexHomes.HomeOf(_context.Paths, "other")).FullName;
        var generated = new CodexSkills(_context, () => account, _files.Combine("user"));
        var local = new CodexSkills(_context, () => _query.Folder, _files.Combine("user"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => generated.ApplyAsync(_query with { Profile = account }, install, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => local.ApplyAsync(_query with { Profile = _query.Folder }, install, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _skills.ApplyAsync(_query with { AlternateAccount = true }, install, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _skills.ApplyAsync(_query, new(SkillOperation.DisableSkill, _files.Combine("private")), Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => _skills.ApplyAsync(_query, new(SkillOperation.UpdatePlugin, Plugin), Token));
        foreach (var id in new[] { "unqualified", "--help@bad", "file:plugin@market", "plugin@a@b", "tool@invalid.name" })
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => _skills.ApplyAsync(_query, install with { Target = id }, Token));
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _skills.ApplyAsync(_query, install, new CancellationToken(true)));
        Assert.Empty(_launcher.Started);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_confirmed_skill_change_verifies_the_home_and_writes_by_path_without_opening_a_thread(bool matchingHome, bool linked)
    {
        // Codex names a skill reached through a link by where the link leads.
        var path = _files.Write(linked ? Path.Combine("dotfiles", "review", "SKILL.md") : Path.Combine("user", ".agents", "skills", "review", "SKILL.md"), Header);
        var listed = _files.Combine("user", ".agents", "skills", "review", "SKILL.md");
        using var link = linked ? FolderLinks.Create(Path.Combine(_files.CreateFolder(Path.Combine("user", ".agents", "skills")), "review"), _files.Combine("dotfiles", "review")) : null;
        var change = _skills.ApplyAsync(_query, new(SkillOperation.DisableSkill, listed), Token);
        await Waiting.UntilAsync(() => _launcher.Processes.Count > 0 || change.IsCompleted);
        if (change.IsCompleted)
        {
            await change;
        }
        var process = Assert.Single(_launcher.Processes);
        try
        {
            var home = matchingHome ? _home : _files.Combine("other");
            await Reply("initialize", new JsonObject { ["codexHome"] = home });
            if (matchingHome)
            {
                var skill = new JsonObject { ["name"] = "review", ["path"] = path, ["scope"] = "user", ["enabled"] = true };
                var entry = new JsonObject { ["cwd"] = _context.Paths.UtilityDirectory, ["skills"] = new JsonArray(skill) };
                await Reply("skills/list", new JsonObject { ["data"] = new JsonArray(entry) });
                var write = await Reply("skills/config/write", new JsonObject { ["effectiveEnabled"] = false });
                Assert.Equal(path, write.GetString("path"));
                Assert.False(write.GetBool("enabled"));
                Assert.Null(write["name"]);
            }
        }
        finally
        {
            process.Exit(0);
        }
        if (matchingHome)
        {
            await change;
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => change);
            Assert.DoesNotContain(process.Input, line => line.Contains("skills/config/write", StringComparison.Ordinal));
        }
        Assert.Equal(_context.Paths.UtilityDirectory, Assert.Single(_launcher.Started).WorkingDirectory);
        Assert.DoesNotContain(process.Input, line => line.Contains("thread/", StringComparison.Ordinal) || line.Contains("turn/", StringComparison.Ordinal));
        Assert.Equal(Header, File.ReadAllText(path));

        async Task<JsonObject> Reply(string method, JsonObject result)
        {
            JsonObject? request = null;
            await Waiting.UntilAsync(() =>
            {
                lock (process.Input)
                {
                    request = process.Input.Select(line => JsonNode.Parse(line)!.AsObject()).FirstOrDefault(line => line.GetString("method") == method);
                    return request is not null;
                }
            }, method);
            process.WriteOutput(new JsonObject { ["id"] = request!["id"]!.DeepClone(), ["result"] = result }.ToJsonString());
            return request.GetObject("params")!;
        }
    }
}
