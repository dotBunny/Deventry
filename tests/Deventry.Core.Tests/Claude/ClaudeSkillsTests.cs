using System.Text.Json.Nodes;
using Deventry.Agents.ClaudeCode;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Claude;

public sealed class ClaudeSkillsTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeProcessLauncher _launcher = new();
    private string Folder(string name) => RealPath.Resolve(_temp.CreateFolder(name));

    private (IAgentSkills Skills, SkillQuery Query) Profile()
    {
        var home = Folder("profile");
        var runtime = new ClaudeCodeRuntime(new AgentContext
        {
            Launcher = _launcher,
            Time = new FakeTimeProvider(),
            Loggers = NullLoggerFactory.Instance,
            Paths = AppPaths.Under(_temp.Path),
            Settings = () => new(),
            State = () => new(),
            SaveState = () => { },
            Post = action => action(),
        })
        {
            Variables = () => new Dictionary<string, string?> { ["CLAUDE_CONFIG_DIR"] = home },
        };
        runtime.UseResult(new(new ClaudeInstall("fake-claude", ClaudeLocator.MinimumVersion), null, null));
        return (runtime.Skills, new("fake-claude", Folder("project"), new(), Profile: home));
    }

    [Fact]
    public void A_resumed_fork_keeps_the_account_and_trust_scope_and_adds_only_trusted_plugins_and_restrictions()
    {
        var plugin = Folder("my plugin");
        _temp.Write(Path.Combine("my plugin", ".claude-plugin", "plugin.json"), """{"name":"pack"}""");
        _temp.Write(Path.Combine("project", "nested", ".claude-plugin", "plugin.json"), """{"name":"untrusted"}""");
        var own = new ClaudeLaunchOptions
        {
            WorkingDirectory = Folder("project"),
            SettingSources = "user",
            Settings = """{"apiKeyHelper":"existing helper","env":{"AWS_REGION":"region"},"skillOverrides":{"old":"name-only"}}""",
        };
        var launch = new AgentLaunch
        {
            WorkingDirectory = own.WorkingDirectory,
            Extensions = [own],
            Resume = "existing",
            Fork = true,
            ExtraArguments = ["--verbose"],
            Skills = new()
            {
                Plugins = [plugin, Path.Combine(plugin, "."), Path.Combine(own.WorkingDirectory, "nested"), _temp.Combine("gone")],
                Disabled = ["deploy", "pack:lint", "market@place", "untrusted:lint", "detached:lint"],
            },
        };

        var options = ClaudeCodeSessionStarter.Options(launch);
        var args = ClaudeArguments.ForStreamingSession(options);
        Assert.Equal(["--plugin-dir", plugin], args.SkipWhile(a => a != "--plugin-dir").Take(2));
        Assert.Single(args, a => a == "--plugin-dir");
        Assert.Single(args, a => a == "--settings");
        Assert.DoesNotContain("--add-dir", args);
        Assert.Contains("--fork-session", args);
        Assert.Equal("user", options.SettingSources);
        Assert.Equal("--verbose", args[^1]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {"apiKeyHelper":"existing helper","env":{"AWS_REGION":"region"},"skillOverrides":{"old":"name-only","deploy":"off"}}
            """), JsonNode.Parse(options.Settings!)));
        Assert.Equal(own.Settings, ClaudeCodeSessionStarter.Options(launch with { Skills = new() }).Settings);
    }

    [Theory]
    [InlineData("--settings=other.json")]
    [InlineData("--setting-sources")]
    public void An_extra_argument_cannot_silently_replace_skill_settings(string flag)
    {
        var launch = new AgentLaunch { WorkingDirectory = _temp.Path, ExtraArguments = [flag], Skills = new() { Plugins = ["missing"], Disabled = ["deploy"] } };
        Assert.Throws<InvalidOperationException>(() => ClaudeCodeSessionStarter.Options(launch));
        Assert.Equal([flag], ClaudeCodeSessionStarter.Options(launch with { Skills = new() }).AdditionalArguments);
    }

    [Fact]
    public void A_plugin_folder_among_the_extra_arguments_loads_beside_the_attached_ones()
    {
        var plugin = Folder("my plugin");
        _temp.Write(Path.Combine("my plugin", ".claude-plugin", "plugin.json"), """{"name":"pack"}""");
        var launch = new AgentLaunch { WorkingDirectory = _temp.Path, ExtraArguments = ["--plugin-dir", "mine"], Skills = new() { Plugins = [plugin] } };
        var args = ClaudeArguments.ForStreamingSession(ClaudeCodeSessionStarter.Options(launch));
        Assert.Equal([plugin, "mine"], args.Index().Where(a => a.Index > 0 && args[a.Index - 1] == "--plugin-dir").Select(a => a.Item));
    }

    [Fact]
    public async Task A_personal_skill_goes_by_its_folder_as_Claude_Code_names_it_and_one_reached_by_a_link_is_listed()
    {
        var (provider, query) = Profile();
        _temp.Write(Path.Combine("profile", "skills", "deploy", "SKILL.md"), "---\nname: Ship it\ndescription: Deploy\n---");
        _temp.Write(Path.Combine("dotfiles", "lint-all", "SKILL.md"), "---\nname: other\n---");
        using var link = FolderLinks.Create(_temp.Combine("profile", "skills", "lint"), Folder("dotfiles/lint-all"));
        _launcher.Respond = _ => new(0, "[]", "");

        var catalog = await provider.ListAsync(query, TestContext.Current.CancellationToken);

        Assert.Equal(["deploy", "lint"], catalog.Skills.Select(s => s.Name).Order());
        Assert.All(catalog.Skills, s => Assert.Equal(new SkillAction(SkillOperation.DisableSkill, s.Name, Local: true), Assert.Single(s.Actions!)));
    }

    [Fact]
    public async Task A_projects_linked_skills_are_skipped_and_said_to_be_but_a_link_to_the_project_isnt_one()
    {
        var (provider, query) = Profile();
        _temp.Write(Path.Combine("project", ".claude", "skills", "build", "SKILL.md"), "");
        _temp.Write(Path.Combine("elsewhere", "SKILL.md"), "");
        using var inside = FolderLinks.Create(_temp.Combine("project", ".claude", "skills", "sneaky"), Folder("elsewhere"));
        using var toProject = FolderLinks.Create(_temp.Combine("shortcut"), Folder("project"));
        _launcher.Respond = _ => new(0, "[]", "");

        var catalog = await provider.ListAsync(query with { Folder = _temp.Combine("shortcut") }, TestContext.Current.CancellationToken);

        Assert.Equal("build", Assert.Single(catalog.Skills).Name);
        Assert.Contains("Skipped linked skill folders", catalog.Notice);
    }

    [Fact]
    public async Task Claude_Codes_own_built_in_parts_arent_listed_as_plugins()
    {
        var (provider, query) = Profile();
        _launcher.Respond = _ => new(0, """
            [{"id":"cc-plugin-verbs@builtin","version":"unknown","scope":"user","enabled":true},{"id":"pack@store","scope":"user","enabled":true}]
            """, "");
        Assert.Equal("pack@store", Assert.Single((await provider.ListAsync(query, TestContext.Current.CancellationToken)).Plugins!).Id);
    }

    [Fact]
    public async Task A_refused_plugin_change_says_why()
    {
        var (provider, query) = Profile();
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, "[]", ""),
            ["plugin", "marketplace", "list", "--json"] => new(0, """[{"name":"store"}]""", ""),
            _ => new(1, """{"command":"install","outcome":"failed"}""", "\u001b[31m✘ Plugin \"pack\" not found in marketplace \"store\".\u001b[39m\n"),
        };
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.ApplyAsync(query, new(SkillOperation.InstallPlugin, "pack@store"), TestContext.Current.CancellationToken));
        Assert.Equal("fake-claude plugin install failed: Plugin \"pack\" not found in marketplace \"store\".", failure.Message);
    }

    [Fact]
    public async Task The_user_inventory_is_not_a_session_and_only_unique_personal_skills_get_local_switches()
    {
        var (provider, query) = Profile();
        var plugin = Folder("my plugin");
        var installed = Folder("installed");
        _temp.Write(Path.Combine("my plugin", ".claude-plugin", "plugin.json"), """{"name":"pack","version":"1"}""");
        _temp.Write(Path.Combine("my plugin", "skills", "check", "SKILL.md"), "---\nname: lint\n---\nnot a description");
        _temp.Write(Path.Combine("profile", "skills", "deploy", "SKILL.md"), "---\ndescription: Deploy\n---\nprivate body");
        _temp.Write(Path.Combine("profile", "skills", "shared", "SKILL.md"), "");
        _temp.Write(Path.Combine("project", ".claude", "skills", "shared", "SKILL.md"), "");
        _temp.Write(Path.Combine("installed", "skills", "report", "SKILL.md"), "");
        var plugins = new JsonArray(
            new JsonObject { ["id"] = "tools@store", ["scope"] = "user", ["enabled"] = true, ["installPath"] = installed, ["version"] = "2" },
            new JsonObject { ["id"] = "managed@store", ["scope"] = "managed", ["enabled"] = true },
            new JsonObject { ["id"] = "broken@store", ["scope"] = "user", ["enabled"] = true, ["errorDetails"] = new JsonArray(new JsonObject()) },
            new JsonObject { ["id"] = "multiple@store", ["scope"] = "user", ["enabled"] = true },
            new JsonObject { ["id"] = "multiple@store", ["scope"] = "project", ["enabled"] = true, ["projectPath"] = "elsewhere" },
            new JsonObject { ["id"] = "other@skills-dir", ["scope"] = "user", ["enabled"] = true });
        _launcher.Respond = _ => new(0, plugins.ToJsonString(), "");
        Assert.Null(provider.ValidateSource(plugin, plugin: true));
        Assert.NotNull(provider.ValidateSource(Path.Combine(plugin, "skills"), plugin: true));
        Assert.NotNull(provider.ValidateSource(plugin, plugin: false));

        var catalog = await provider.ListAsync(query with { Preferences = new() { Plugins = [plugin], Disabled = ["deploy"] } }, TestContext.Current.CancellationToken);

        var list = Assert.Single(_launcher.Started);
        Assert.Equal(["plugin", "list", "--json"], list.Arguments);
        Assert.Equal(AppPaths.Under(_temp.Path).UtilityDirectory, list.WorkingDirectory);
        Assert.Equal(Folder("profile"), list.Environment!["CLAUDE_CONFIG_DIR"]);
        var deploy = Assert.Single(catalog.Skills, s => s.Name == "deploy");
        Assert.False(deploy.Enabled);
        Assert.Equal("Deploy", deploy.Description);
        Assert.Equal(new SkillAction(SkillOperation.EnableSkill, "deploy", Local: true), Assert.Single(deploy.Actions!));
        var lint = Assert.Single(catalog.Skills, s => s.Plugin == "pack@inline");
        Assert.Equal("pack:lint", lint.Name);
        // Claude Code's skillOverrides doesn't reach a plugin's skills.
        Assert.Null(lint.Actions);
        Assert.Null(Assert.Single(catalog.Skills, s => s.Plugin == "tools@store").Actions);
        Assert.Null(Assert.Single(catalog.Skills, s => s.Project).Actions);
        Assert.All(catalog.Skills.Where(s => s.Name == "shared"), s => Assert.Null(s.Actions));
        Assert.Equal("tools@store", Assert.Single(catalog.Plugins!, p => p.Actions is not null).Id);
    }

    [Fact]
    public async Task A_failed_plugin_read_leaves_personal_metadata_and_withdraws_install()
    {
        var (provider, query) = Profile();
        _temp.Write(Path.Combine("profile", "skills", "mine", "SKILL.md"), "");
        var token = TestContext.Current.CancellationToken;
        _launcher.Respond = _ => new(0, "[]", "");
        Assert.True((await provider.ListAsync(query, token)).CanInstall);
        _launcher.Respond = _ => new(1, "", "not supported");
        var catalog = await provider.ListAsync(query, token);
        Assert.Equal("mine", Assert.Single(catalog.Skills).Name);
        Assert.Contains("unavailable", catalog.Notice);
        Assert.False(catalog.CanInstall);
    }

    [Fact]
    public async Task A_linked_project_config_is_not_followed()
    {
        var (provider, query) = Profile();
        _temp.Write(Path.Combine("profile", "skills", "mine", "SKILL.md"), "");
        var link = Path.Combine(query.Folder!, ".claude");
        using var linked = FolderLinks.Create(link, Folder("profile"));
        _launcher.Respond = _ => new(0, "[]", "");
        var catalog = await provider.ListAsync(query, TestContext.Current.CancellationToken);
        Assert.False(Assert.Single(catalog.Skills).Project);
    }

    [Fact]
    public async Task An_unconfirmed_plugin_write_is_not_retried()
    {
        var (provider, query) = Profile();
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, """[{"id":"pack@store","scope":"user","enabled":true}]""", ""),
            ["plugin", "marketplace", "update", ..] => new(0, """{"command":"marketplace-update","outcome":"ok","marketplace":"store"}""", ""),
            _ => new(0, """{"command":"update","outcome":"ok","scope":"project","pluginId":"pack@store"}""", ""),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.UpdatePlugin, "pack@store"),
            TestContext.Current.CancellationToken));
        Assert.Single(_launcher.Started, spec => spec.Arguments is ["plugin", "update", ..]);
    }

    [Theory]
    [InlineData("up_to_date", SkillOutcome.UpToDate)]
    [InlineData("updated", SkillOutcome.Updated)]
    [InlineData("something new", SkillOutcome.Done)]
    [InlineData(null, SkillOutcome.Done)]
    public async Task An_update_refreshes_its_marketplace_first_and_says_what_Claude_Code_did(string? said, SkillOutcome expected)
    {
        var (provider, query) = Profile();
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, """[{"id":"pack@store","scope":"user","enabled":true}]""", ""),
            ["plugin", "marketplace", "update", ..] => new(0, "Refreshing\n" + """{"command":"marketplace-update","outcome":"ok","marketplace":"store"}""", ""),
            _ => new(0, new JsonObject { ["command"] = "update", ["outcome"] = "ok", ["pluginId"] = "pack@store", ["updateOutcome"] = said }.ToJsonString(), ""),
        };
        Assert.Equal(expected, await provider.ApplyAsync(query, new(SkillOperation.UpdatePlugin, "pack@store"), TestContext.Current.CancellationToken));
        Assert.Equal(["plugin list --json", "plugin marketplace update store --json", "plugin update pack@store --scope user --json"],
            _launcher.Started.Select(spec => string.Join(' ', spec.Arguments)));
    }

    /// <summary>Against an old copy of the catalog, Claude Code calls a plugin current when a newer version is out.</summary>
    [Theory]
    [InlineData(1, """{"command":"marketplace-update","outcome":"failed","marketplace":"store"}""")]
    [InlineData(0, """{"command":"marketplace-update","outcome":"ok","marketplace":"other"}""")]
    public async Task An_update_stops_when_its_marketplace_cannot_be_refreshed(int exitCode, string answer)
    {
        var (provider, query) = Profile();
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, """[{"id":"pack@store","scope":"user","enabled":true}]""", ""),
            ["plugin", "marketplace", "update", ..] => new(exitCode, answer, ""),
            _ => new(0, """{"command":"update","outcome":"ok","updateOutcome":"up_to_date"}""", ""),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.UpdatePlugin, "pack@store"),
            TestContext.Current.CancellationToken));
        Assert.DoesNotContain(_launcher.Started, spec => spec.Arguments is ["plugin", "update", ..]);
    }

    [Theory]
    [InlineData(SkillOperation.InstallPlugin, "install")]
    [InlineData(SkillOperation.EnablePlugin, "enable")]
    [InlineData(SkillOperation.DisablePlugin, "disable")]
    [InlineData(SkillOperation.RemovePlugin, "uninstall")]
    [InlineData(SkillOperation.UpdatePlugin, "update")]
    public async Task Plugin_changes_use_the_configured_marketplace_user_scope_and_the_last_result_line(SkillOperation operation, string command)
    {
        var (provider, query) = Profile();
        var installed = operation switch
        {
            SkillOperation.InstallPlugin => "[]",
            SkillOperation.EnablePlugin => """[{"id":"pack@store","scope":"user","enabled":false}]""",
            _ => """[{"id":"pack@store","scope":"user","enabled":true}]""",
        };
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, installed, ""),
            ["plugin", "marketplace", "list", "--json"] => new(0, """[{"name":"store"}]""", ""),
            ["plugin", "marketplace", "update", "store", "--json"] => new(0, """{"command":"marketplace-update","outcome":"ok","marketplace":"store"}""", ""),
            _ => new(0, "progress\n" + $$"""{"command":"{{command}}","outcome":"ok","scope":"user","pluginId":"pack@store"}""", ""),
        };
        await provider.ApplyAsync(query, new(operation, "pack@store"), TestContext.Current.CancellationToken);

        var write = _launcher.Started[^1];
        Assert.Equal(["plugin", command, "pack@store", "--scope", "user", "--json"], write.Arguments.Take(6));
        Assert.Equal(operation == SkillOperation.RemovePlugin, write.Arguments.Contains("--keep-data"));
        Assert.DoesNotContain("--yes", write.Arguments);
        Assert.All(_launcher.Started, spec => Assert.Equal(AppPaths.Under(_temp.Path).UtilityDirectory, spec.WorkingDirectory));
        Assert.Equal(operation is SkillOperation.InstallPlugin or SkillOperation.UpdatePlugin ? 3 : 2, _launcher.Started.Count);
    }

    [Fact]
    public async Task A_stale_or_unqualified_target_an_alternate_profile_and_a_missing_marketplace_cannot_write()
    {
        var (provider, query) = Profile();
        var token = TestContext.Current.CancellationToken;
        _launcher.Respond = spec => spec.Arguments is ["plugin", "list", "--json"]
            ? new(0, """[{"id":"changed@store","scope":"managed","enabled":true}]""", "")
            : new(0, "[]", "");
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.RemovePlugin, "--all@store"), token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.InstallPlugin, "pack@inline"), token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query with { AlternateAccount = true }, new(SkillOperation.InstallPlugin, "pack@store"), token));
        Assert.Empty(_launcher.Started);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.RemovePlugin, "changed@store"), token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ApplyAsync(query, new(SkillOperation.InstallPlugin, "pack@unknown"), token));
        Assert.All(_launcher.Started, spec => Assert.Contains("list", spec.Arguments));
    }

    [Fact]
    public async Task Refresh_uses_only_session_evidence_and_command_changes_never_promote_a_command_to_a_skill()
    {
        var transport = new FakeTransport();
        transport.InitializeResponse["commands"] = JsonNode.Parse("""[{"name":"compact","builtin":true},{"name":"pack:lint","description":"Original"}]""");
        transport.AutoRespond["get_context_usage"] = _ => JsonNode.Parse("""
            {"skills":{"totalSkills":3,"skillFrontmatter":[{"name":"project-only","source":"projectSettings"}]}}
            """)!.AsObject();
        await using var session = new ClaudeSession(transport, new FakeTimeProvider());
        var token = TestContext.Current.CancellationToken;
        await session.InitializeAsync(token);
        IHasSkills skills = session;
        var changes = 0;
        skills.SkillsChanged += () => Interlocked.Increment(ref changes);
        Assert.Contains("Not reported yet", (await skills.ReadSkillsAsync(token)).Notice);
        Assert.False(skills.CanReloadSkills);
        transport.Emit("""
            {"type":"system","subtype":"init","session_id":"one","skills":["pack:lint","hidden",2],"plugins":[{"name":"pack","path":"local"}],"slash_commands":["compact","pack:lint"]}
            """);
        await session.ReadUntilAsync<TurnStarted>();
        var init = await skills.ReadSkillsAsync(token);
        Assert.Equal(["pack:lint", "hidden"], init.Skills.Select(s => s.Name));
        Assert.Equal("Original", init.Skills[0].Description);
        Assert.Equal("pack", init.Skills[0].Plugin);
        Assert.Single(transport.Sent);
        transport.Emit("""{"type":"system","subtype":"commands_changed","commands":[{"name":"other"},{"name":"pack:lint","description":"Changed"}]}""");
        await session.ReadUntilAsync<SystemNotice>();
        await session.GetContextUsageAsync(token);
        var updated = await skills.ReadSkillsAsync(token);
        Assert.Equal(["pack:lint", "hidden", "project-only"], updated.Skills.Select(s => s.Name));
        Assert.Equal("Changed", updated.Skills[0].Description);
        Assert.True(updated.Skills[^1].Project);
        Assert.Equal(3, changes);
        transport.Emit("""{"type":"system","subtype":"init","session_id":"one","skills":[],"plugins":[]}""");
        await session.ReadUntilAsync<TurnStarted>();
        var empty = await skills.ReadSkillsAsync(token);
        Assert.Empty(empty.Skills);
        Assert.Null(empty.Notice);
        Assert.Equal(["initialize", "get_context_usage"], transport.Sent.Select(m => m.GetObject("request")?.GetString("subtype")));
    }

    [Fact]
    public async Task An_update_check_refreshes_each_marketplace_and_reads_the_version_its_catalog_would_install()
    {
        var (provider, query) = Profile();
        var token = TestContext.Current.CancellationToken;
        var root = Folder("store-market");
        _temp.Write(Path.Combine("store-market", ".claude-plugin", "marketplace.json"), """
            {"name":"store","metadata":{"pluginRoot":"./plugins"},"plugins":[
              {"name":"pack","source":"./plugins/pack","version":"1.9"},
              {"name":"plain","source":"./plugins/plain","version":"1.1"},
              {"name":"rooted","source":"rooted"},
              {"name":"mismatch","source":"./plugins/pack","version":"9"},
              {"name":"remote","source":{"source":"github","repo":"owner/remote"},"version":"9"},
              {"name":"escape","source":"./../outside","version":"9"}
            ]}
            """);
        _temp.Write(Path.Combine("store-market", "plugins", "pack", ".claude-plugin", "plugin.json"), """{"name":"pack","version":"2.0"}""");
        _temp.Write(Path.Combine("store-market", "plugins", "rooted", ".claude-plugin", "plugin.json"), """{"name":"rooted","version":"3.0"}""");
        _temp.Write(Path.Combine("outside", ".claude-plugin", "plugin.json"), """{"name":"escape","version":"9"}""");
        var installed = new JsonArray();
        foreach (var id in new[] { "pack@store", "plain@store", "rooted@store", "mismatch@store", "remote@store", "escape@store", "old@stale" })
        {
            installed.Add(new JsonObject { ["id"] = id, ["scope"] = "user", ["enabled"] = true, ["version"] = "1.0" });
        }
        installed.Add(new JsonObject { ["id"] = "live@store", ["scope"] = "user", ["enabled"] = true, ["readFromFolder"] = Folder("live"), ["folderVersion"] = "5" });
        _launcher.Respond = spec => spec.Arguments switch
        {
            ["plugin", "list", "--json"] => new(0, installed.ToJsonString(), ""),
            ["plugin", "marketplace", "update", "store", "--json"] => new(0, "Refreshing\n" + """{"command":"marketplace-update","outcome":"ok","marketplace":"store"}""", ""),
            ["plugin", "marketplace", "update", "stale", "--json"] => new(1, """{"command":"marketplace-update","outcome":"failed"}""", ""),
            ["plugin", "marketplace", "list", "--json"] => new(0, new JsonArray(new JsonObject { ["name"] = "store", ["installLocation"] = root }).ToJsonString(), ""),
            _ => new(1, "", "unexpected"),
        };
        var plugins = (await provider.ListAsync(query, token)).Plugins!;
        var live = Assert.Single(plugins, p => p.Id == "live@store");
        Assert.True(live.InPlace);
        Assert.Equal("5", live.Version);
        Assert.False(live.Offers(SkillOperation.UpdatePlugin));
        Assert.True(live.Offers(SkillOperation.RemovePlugin));
        Assert.True(provider.ChecksUpdates);

        var listed = _launcher.Started.Count;
        var latest = await provider.LatestVersionsAsync(query, plugins, token);

        Assert.Equal(new Dictionary<string, string?>
        {
            ["escape@store"] = null,
            ["mismatch@store"] = null,
            ["old@stale"] = null,
            ["pack@store"] = "2.0",
            ["plain@store"] = "1.1",
            ["remote@store"] = null,
            ["rooted@store"] = "3.0",
        }.ToArray(), latest.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray());
        Assert.Equal(["plugin marketplace update store --json", "plugin marketplace update stale --json", "plugin marketplace list --json"],
            _launcher.Started.Skip(listed).Select(s => string.Join(' ', s.Arguments)));
        Assert.All(_launcher.Started, spec => Assert.Equal(Folder("profile"), spec.Environment!["CLAUDE_CONFIG_DIR"]));
        Assert.All(await provider.LatestVersionsAsync(query with { AlternateAccount = true }, plugins, token), pair => Assert.Null(pair.Value));
        Assert.Equal(listed + 3, _launcher.Started.Count);
    }

    public void Dispose() => _temp.Dispose();
}
