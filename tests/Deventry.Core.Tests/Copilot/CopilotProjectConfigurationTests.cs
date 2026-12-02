using Deventry.Core.Copilot;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotProjectConfigurationTests
{
    [Fact]
    public void Reviews_repository_and_nested_instructions_hooks_and_mcp_without_exposing_credentials()
    {
        using var temp = new TempFolder("deventry-copilot-config");
        var repository = temp.CreateFolder("repo");
        Directory.CreateDirectory(Path.Combine(repository, ".git"));
        var project = temp.CreateFolder("repo/src/app");
        temp.Write("repo/AGENTS.md", "Repository instructions.");
        temp.Write("repo/src/app/AGENTS.md", "Nested instructions.");
        temp.Write("repo/.github/copilot-instructions.md", "Copilot instructions.");
        temp.Write("repo/.github/hooks/preToolUse.json", """{"hooks":{"PreToolUse":[{"command":"agent --token hidden-hook-token"}]}}""");
        temp.Write("repo/.mcp.json", """{"mcpServers":{"private":{"url":"https://user:password@example.invalid/mcp?access_token=hidden-url-token"}}}""");
        temp.Write("repo/.github/mcp.json", """{"another":{"command":"node","args":["server.js","--password","hidden-argument","--SENTRY_ACCESS_TOKEN=hidden-env-token","Authorization: Bearer hidden-bearer"]}}""");

        var items = CopilotProjectConfiguration.Review(project);

        Assert.Contains(items, item => item.File == Path.Combine(repository, "AGENTS.md"));
        Assert.Contains(items, item => item.File == Path.Combine(project, "AGENTS.md"));
        Assert.Contains(items, item => item.File == Path.Combine(repository, ".github", "copilot-instructions.md"));
        Assert.Contains(items, item => item.Kind == "Hook" && item.Text.Contains("[redacted]", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Kind == "MCP server" && item.Text.Contains("[redacted]", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Kind == "MCP server" && item.Text.Contains("another", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.Text.Contains("hidden-hook-token", StringComparison.Ordinal)
            || item.Text.Contains("password@", StringComparison.Ordinal)
            || item.Text.Contains("hidden-url-token", StringComparison.Ordinal)
            || item.Text.Contains("hidden-argument", StringComparison.Ordinal)
            || item.Text.Contains("hidden-env-token", StringComparison.Ordinal)
            || item.Text.Contains("hidden-bearer", StringComparison.Ordinal));
    }

    [Fact]
    public void Reports_malformed_project_configuration_instead_of_silently_ignoring_it()
    {
        using var temp = new TempFolder("deventry-copilot-config");
        var project = temp.CreateFolder("repo");
        temp.Write("repo/.github/copilot/settings.json", "{");

        var item = Assert.Single(CopilotProjectConfiguration.Review(project));

        Assert.Equal("Configuration", item.Kind);
        Assert.Contains("Couldn't read:", item.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_mcp_server_with_a_number_among_its_arguments_is_still_reviewed()
    {
        using var temp = new TempFolder("deventry-copilot-config");
        var project = temp.CreateFolder("repo");
        temp.Write("repo/.mcp.json", """{"mcpServers":{"local":{"command":"node","args":["server.js","--port",3000]}}}""");

        var item = Assert.Single(CopilotProjectConfiguration.Review(project));

        Assert.Equal(("MCP server", "local: node server.js --port 3000"), (item.Kind, item.Text));
    }

    [Fact]
    public void Names_the_users_and_the_projects_mcp_servers()
    {
        using var temp = new TempFolder("deventry-copilot-config");
        var home = temp.CreateFolder("home");
        Directory.CreateDirectory(Path.Combine(temp.CreateFolder("repo"), ".git"));
        var project = temp.CreateFolder("repo/src");
        temp.Write("home/mcp-config.json", """{"mcpServers":{"chrome-devtools":{"command":"npx"}}}""");
        temp.Write("repo/.mcp.json", """{"mcpServers":{"context7":{"url":"https://example.invalid/mcp"}}}""");
        temp.Write("repo/src/.github/mcp.json", """{"local-tools":{"command":"node"},"version":2}""");

        Assert.Equal(["chrome-devtools", "context7", "local-tools"], CopilotProjectConfiguration.McpServerNames(project, home));
    }
}
