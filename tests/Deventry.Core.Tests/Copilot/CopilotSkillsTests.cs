using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Agents.Copilot;
using Deventry.Core.Agents;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotSkillsTests : IDisposable
{
    private readonly TempFolder _files = new("copilot-skills");
    private readonly FakeProcessLauncher _launcher = new();
    private readonly FakeTimeProvider _time = new();
    private readonly IAgentSkills _provider;
    private readonly SkillQuery _query;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public CopilotSkillsTests()
    {
        var settings = new AgentsSettings();
        settings.Copilot().Host = "example.ghe.com";
        var context = new AgentContext
        {
            Launcher = _launcher,
            Time = _time,
            Loggers = NullLoggerFactory.Instance,
            Paths = new AppPaths(_files.Path, _files.Path),
            Settings = () => settings,
            State = () => new(),
            SaveState = () => { },
            Post = action => action(),
        };
        _provider = new CopilotRuntime(context) { Home = _files.CreateFolder("home") }.Skills;
        _query = new("copilot", _files.CreateFolder("project"), new(), Profile: _provider.Profile);
        _launcher.Respond = spec => new ProcessResult(0, spec.Arguments switch
        {
            ["skill", "list", "--json"] => JsonSerializer.Serialize(new object[]
            {
                new { name = "search", source = "plugin", description = "Search", enabled = true, path = _files.Combine("tools", "skills", "search", "SKILL.md") },
                new { name = "off", source = "personal", enabled = false },
                new { name = "locked", source = "managed", enabled = false },
                new { name = "duplicate", source = "personal", enabled = true },
            }),
            ["plugin", "list", "--json"] => JsonSerializer.Serialize(new object[]
            {
                new { name = "tools", marketplace = "team", version = "1.2", source = "marketplace", enabled = true, rootPath = _files.Combine("tools") },
                new { name = "pinned", marketplace = "team", source = "managed", enabled = true },
                new { name = "paused", marketplace = "team", source = "marketplace", enabled = false },
            }),
            _ => "",
        }, "");
    }

    public void Dispose() => _files.Dispose();

    [Fact]
    public async Task Profile_commands_stay_out_of_the_project_and_collisions_and_linked_project_roots_are_read_only()
    {
        _files.Write("project/.github/skills/duplicate/SKILL.md", "---\ndescription: >-\n  Check a\n  build\nother: unrelated\n---\nNot the description.");
        _files.Write("project/.agents/skills/local/SKILL.md", "");
        _files.Write("outside/skills/unrelated/SKILL.md", "");
        using var link = FolderLinks.Create(_files.Combine("project", ".claude"), _files.Combine("outside"));
        var query = _query with { Preferences = new() { Folders = [_files.Combine("gone")] } };

        var catalog = await _provider.ListAsync(query, Token);

        Assert.Equal("Check a build", Assert.Single(catalog.Skills, s => s.Project && s.Name == "duplicate").Description);
        Assert.Contains(catalog.Skills, s => s.Project && s.Name == "local" && s.Actions is null && s.Enabled is null);
        Assert.DoesNotContain(catalog.Skills, s => s.Name == "unrelated");
        Assert.All(catalog.Skills.Where(s => s.Name is "duplicate" or "locked"), s => Assert.Null(s.Actions));
        Assert.Contains("gone", catalog.Notice);
        Assert.Equal("tools@team", Assert.Single(catalog.Skills, s => s.Name == "search").Plugin);
        Assert.Null(Assert.Single(catalog.Plugins!, p => p.Id == "pinned@team").Actions);
        Assert.Equal(["skill", "plugin"], _launcher.Started.Select(spec => spec.Arguments[0]));
        Assert.All(_launcher.Started, spec =>
        {
            Assert.Equal(_files.Combine("utility"), spec.WorkingDirectory);
            Assert.Equal("false", spec.Environment!["COPILOT_AUTO_UPDATE"]);
            Assert.Equal(_files.Combine("home"), spec.Environment["COPILOT_HOME"]);
            Assert.Equal("https://example.ghe.com", spec.Environment["COPILOT_GH_HOST"]);
            Assert.DoesNotContain("--plugin-dir", spec.Arguments);
        });
    }

    [Fact]
    public async Task A_live_plugin_loads_from_its_folder_so_it_offers_no_update_and_copilot_cannot_check_others()
    {
        _launcher.Respond = spec => new ProcessResult(0, spec.Arguments is ["plugin", "list", "--json"] ? JsonSerializer.Serialize(new object[]
        {
            new { name = "studio", marketplace = "local", version = "2.0", source = "live", enabled = true },
            new { name = "tools", marketplace = "team", version = "1.2", source = "marketplace", enabled = true },
        }) : "[]", "");

        var plugins = (await _provider.ListAsync(_query, Token)).Plugins!;

        var live = Assert.Single(plugins, p => p.Id == "studio@local");
        Assert.True(live.InPlace);
        Assert.False(live.Offers(SkillOperation.UpdatePlugin));
        Assert.True(live.Offers(SkillOperation.RemovePlugin));
        var copied = Assert.Single(plugins, p => p.Id == "tools@team");
        Assert.False(copied.InPlace);
        Assert.True(copied.Offers(SkillOperation.UpdatePlugin));
        Assert.False(_provider.ChecksUpdates);
    }

    [Fact]
    public async Task A_project_local_or_changed_profile_allows_metadata_but_never_runs_the_cli()
    {
        _files.Write("project/.github/skills/build/SKILL.md", "");
        foreach (var query in new[] { _query with { Folder = _files.Path }, _query with { Profile = _files.Combine("old") } })
        {
            var preview = await _provider.ListAsync(query, Token);
            Assert.False(preview.CanInstall);
            Assert.Contains("Local preview only", preview.Notice);
            if (query.Folder == _query.Folder)
            {
                Assert.Equal("build", Assert.Single(preview.Skills).Name);
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(query, new(SkillOperation.InstallPlugin, "other@team"), Token));
        }
        Assert.Empty(_launcher.Started);
    }

    [Fact]
    public async Task Unreadable_lists_leave_only_bounded_metadata_without_actions()
    {
        _files.Write("home/skills/format/SKILL.md", "");
        _files.Write("project/.claude/skills/build/SKILL.md", "");
        _launcher.Respond = spec => spec.Arguments[0] == "skill" ? new(0, "not JSON", "") : new(1, "", "not for display");

        var catalog = await _provider.ListAsync(_query, Token);

        Assert.Contains("unavailable", catalog.Notice);
        Assert.DoesNotContain("not for display", catalog.Notice);
        Assert.Equal(["build", "format"], catalog.Skills.Select(s => s.Name).Order());
        Assert.All(catalog.Skills, s => Assert.Null(s.Actions));
    }

    [Theory]
    [InlineData(SkillOperation.InstallPlugin, "other@team", "plugin", "install", "other@team")]
    [InlineData(SkillOperation.RemovePlugin, "tools@team", "plugin", "uninstall", "tools")]
    [InlineData(SkillOperation.UpdatePlugin, "tools@team", "plugin", "update", "tools")]
    [InlineData(SkillOperation.DisablePlugin, "tools@team", "plugin", "disable", "tools")]
    [InlineData(SkillOperation.EnablePlugin, "paused@team", "plugin", "enable", "paused")]
    [InlineData(SkillOperation.EnableSkill, "off", "skill", "enable", "off")]
    [InlineData(SkillOperation.DisableSkill, "search", "skill", "disable", "search")]
    public async Task A_confirmed_change_uses_the_native_command_once(SkillOperation operation, string target, string kind, string verb, string argument)
    {
        await _provider.ApplyAsync(_query, new(operation, target), Token);

        var write = Assert.Single(_launcher.Started, spec => spec.Arguments[1] != "list");
        Assert.Equal([kind, verb, argument], write.Arguments);
        Assert.Equal(_files.Combine("utility"), write.WorkingDirectory);
    }

    /// <summary>The sentences are 1.0.129's. The version can't tell: new contents may have the old one, and a plugin may have none.</summary>
    [Theory]
    [InlineData("Plugin \"tools\" is already up to date (v1.2).", SkillOutcome.UpToDate)]
    [InlineData("Plugin \"tools\" is already up to date.", SkillOutcome.UpToDate)]
    [InlineData("Plugin \"tools\" updated successfully (v1.2 → v1.3).", SkillOutcome.Updated)]
    [InlineData("Plugin \"tools\" updated successfully (v1.2; version unchanged).", SkillOutcome.Updated)]
    [InlineData("Plugin \"tools\" updated successfully.", SkillOutcome.Updated)]
    [InlineData("All set.", SkillOutcome.Done)]
    [InlineData("", SkillOutcome.Done)]
    public async Task An_update_says_what_Copilot_did(string said, SkillOutcome expected)
    {
        var lists = _launcher.Respond!;
        _launcher.Respond = spec => spec.Arguments is ["plugin", "update", "tools"] ? new ProcessResult(0, said + "\n", "") : lists(spec);
        Assert.Equal(expected, await _provider.ApplyAsync(_query, new(SkillOperation.UpdatePlugin, "tools@team"), Token));
        Assert.Equal(SkillOutcome.Done, await _provider.ApplyAsync(_query, new(SkillOperation.DisablePlugin, "tools@team"), Token));
    }

    [Fact]
    public async Task Two_plugins_claiming_the_same_root_do_not_give_a_skill_an_arbitrary_owner_or_action()
    {
        var root = _files.Combine("shared");
        _launcher.Respond = spec => new(0, spec.Arguments[0] == "skill"
            ? JsonSerializer.Serialize(new[] { new { name = "lint", source = "plugin", enabled = true, path = Path.Combine(root, "skills", "lint", "SKILL.md") } })
            : JsonSerializer.Serialize(new[] { "first", "second" }.Select(name => new { name, marketplace = "team", enabled = true, rootPath = root })), "");

        var skill = Assert.Single((await _provider.ListAsync(_query, Token)).Skills);
        Assert.Null(skill.Plugin);
        Assert.Null(skill.Actions);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, new(SkillOperation.DisableSkill, "lint"), Token));
        Assert.All(_launcher.Started, spec => Assert.Equal("list", spec.Arguments[1]));
    }

    [Fact]
    public async Task Invalid_targets_policy_and_a_collision_since_confirmation_never_write()
    {
        var before = await _provider.ListAsync(_query, Token);
        var action = Assert.Single(Assert.Single(before.Skills, s => s.Name == "duplicate").Actions!);
        _files.Write("project/.github/skills/duplicate/SKILL.md", "");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, action, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, new(SkillOperation.DisablePlugin, "pinned@team"), Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, new(SkillOperation.InstallPlugin, "pinned@other"), Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, new(SkillOperation.RemovePlugin, "tools@wrong"), Token));
        foreach (var id in new[] { "--force@team", "tools", "https://example.org", "path/tools@team", "../tools@team" })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => _provider.ApplyAsync(_query, new(SkillOperation.InstallPlugin, id), Token));
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _provider.ApplyAsync(_query, new(SkillOperation.InstallPlugin, "other@team"), new CancellationToken(true)));
        Assert.All(_launcher.Started, spec => Assert.Equal("list", spec.Arguments[1]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("resumed")]
    public async Task Tab_roots_are_additive_for_new_and_resumed_sessions_only(string? resume)
    {
        var skills = _files.CreateFolder("extra skills");
        _files.Write("extra skills/one/SKILL.md", "");
        _files.Write("first/.plugin/plugin.json", """{"name":"first"}""");
        _files.Write("second/.github/plugin/plugin.json", """{"name":"second"}""");
        var first = _files.Combine("first");
        var second = _files.Combine("second");
        Assert.Null(_provider.ValidateSource(skills, false));
        Assert.Null(_provider.ValidateSource(second, true));
        Assert.NotNull(_provider.ValidateSource(_files.CreateFolder("bad,path"), false));
        Assert.NotNull(_provider.ValidateSource(skills, true));
        _launcher.Respond = _ => new(1, "", "No real CLI");
        var starter = new CopilotSessionStarter(new CopilotSessionFactory("copilot", _launcher, _time), () => null, _files.Path, () => null);
        var launch = new AgentLaunch
        {
            WorkingDirectory = _query.Folder!,
            Resume = resume,
            Environment = new Dictionary<string, string?> { ["COPILOT_SKILLS_DIRS"] = "one,two" },
            ExtraArguments = ["--other"],
            Skills = new() { Folders = [skills, skills], Plugins = [first, second] },
        };

        await Assert.ThrowsAnyAsync<Exception>(() => starter.StartAsync(launch, Token));

        var spec = Assert.Single(_launcher.Started);
        Assert.Equal($"one,two,{skills}", spec.Environment!["COPILOT_SKILLS_DIRS"]);
        Assert.Equal(["--acp", "--stdio", "--no-auto-update", "--plugin-dir", first, "--plugin-dir", second, "--other"], spec.Arguments);
    }

    [Fact]
    public async Task One_profile_does_not_share_a_projects_skills_between_two_sessions()
    {
        _files.Write("project/.github/skills/one/SKILL.md", "");
        _files.Write("project/.agents/skills/two/SKILL.md", "");
        _files.Write("project/.claude/skills/three/SKILL.md", "");
        await using var first = await StartAsync(_query);
        await using var second = await StartAsync(_query with { Folder = _files.CreateFolder("elsewhere") });

        Assert.Equal(["one", "search", "three", "two"], (await first.ReadSkillsAsync(Token)).Skills.Select(s => s.Name).Order());
        Assert.Equal("search", Assert.Single((await second.ReadSkillsAsync(Token)).Skills).Name);

        async Task<CopilotSession> StartAsync(SkillQuery query)
        {
            var transport = new FakeTransport();
            transport.AutoRespondRpc["initialize"] = _ => new();
            transport.AutoRespondRpc["session/new"] = _ => new()
            {
                ["sessionId"] = "open",
                ["commands"] = JsonNode.Parse("""[{"name":"one"},{"name":"two"},{"name":"three"},{"name":"search"}]"""),
            };
            var session = new CopilotSession(transport, _time);
            await session.StartAsync(new CopilotStartOptions
            {
                WorkingDirectory = query.Folder!,
                ReadSkillCatalog = token => _provider.ListAsync(query, token),
            }, Token);
            return session;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACP_snapshots_during_start_and_replay_and_afterward_are_session_specific_and_never_prompts(bool resume)
    {
        _files.Write("project/.github/skills/check/SKILL.md", "");
        _files.Write("project/.github/skills/review/SKILL.md", "");
        _files.Write("project/.agents/skills/duplicate/SKILL.md", "");
        var transport = new FakeTransport();
        transport.AutoRespondRpc["initialize"] = _ => new() { ["agentCapabilities"] = new JsonObject { ["loadSession"] = true } };
        transport.AutoRespondRpc[resume ? "session/load" : "session/new"] = _ =>
        {
            Send("here", "check", "tools/search", "rename", "review", "duplicate", "unknown", "off");
            Send("another", "other");
            return new() { ["sessionId"] = "here", ["commands"] = new JsonArray(new JsonObject { ["name"] = "older" }) };
        };
        transport.AutoRespondRpc["session/set_mode"] = _ => new();
        await using var session = new CopilotSession(transport, _time);
        await session.StartAsync(new CopilotStartOptions
        {
            WorkingDirectory = _query.Folder!,
            Mode = CopilotModes.Agent,
            Resume = resume ? "here" : null,
            ReadSkillCatalog = token => _provider.ListAsync(_query, token),
        }, Token);
        Assert.Empty(_launcher.Started);
        Assert.Contains(session.Initialization!.Commands, c => c.Name == "rename");
        Assert.Empty(await session.ReadTurnsAsync(Token));
        var catalog = await session.ReadSkillsAsync(Token);
        Assert.Contains("Partial", catalog.Notice);
        Assert.Equal(["check", "search"], catalog.Skills.Select(s => s.Name).Order());
        Assert.All(catalog.Skills, s => Assert.Null(s.Actions));
        var changes = 0;
        session.SkillsChanged += () => Interlocked.Increment(ref changes);

        Send("another", "duplicate");
        Send("here", "check");
        await session.SetPermissionModeAsync(CopilotModes.Agent, Token);
        Assert.Equal(1, changes);
        Assert.Equal("check", Assert.Single((await session.ReadSkillsAsync(Token)).Skills).Name);
        Send("here");
        await session.SetPermissionModeAsync(CopilotModes.Agent, Token);
        Assert.Empty((await session.ReadSkillsAsync(Token)).Skills);
        Assert.Empty(session.Initialization.Commands);
        Assert.DoesNotContain(transport.Sent, s => s.GetString("method") == "session/prompt");

        void Send(string id, params string[] names) => transport.EmitJson(new()
        {
            ["method"] = "session/update",
            ["params"] = new JsonObject
            {
                ["sessionId"] = id,
                ["update"] = new JsonObject
                {
                    ["sessionUpdate"] = "available_commands_update",
                    ["availableCommands"] = new JsonArray([.. names.Select(name => new JsonObject { ["name"] = name })]),
                },
            },
        });
    }
}
