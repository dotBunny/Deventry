using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Auth;

public sealed class CopilotAuthTests
{
    [Fact]
    public async Task Account_quotas_keep_finite_unlimited_and_unknown_kinds_without_inventing_bad_readings()
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(0, """
                {"id":1,"result":{"quotaSnapshots":{
                "premium_interactions":{"isUnlimitedEntitlement":false,"entitlementRequests":300,"usedRequests":75,"remainingPercentage":75,"resetDate":"2026-07-01T00:00:00Z"},
                "chat":{"isUnlimitedEntitlement":true,"entitlementRequests":-1},
                "new_kind":{"remainingPercentage":20},
                "broken":{"remainingPercentage":101},
                "missing":{}}}}
                """.ReplaceLineEndings(""), ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());
        var quotas = await auth.GetQuotaAsync("project", "https://example.ghe.com", TestContext.Current.CancellationToken);

        Assert.Equal(["premium_interactions", "new_kind", "chat"], quotas.Select(q => q.Kind));
        Assert.Equal((300d, 75d, 25d), (quotas[0].Entitlement, quotas[0].Used, quotas[0].PercentUsed));
        Assert.Equal(DateTimeOffset.Parse("2026-07-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture), quotas[0].ResetsAt);
        Assert.True(quotas[2].Unlimited);
        Assert.Null(quotas[2].PercentUsed);
        Assert.Null(quotas[2].Entitlement);
        var start = Assert.Single(launcher.Started);
        Assert.Equal(["--headless", "--stdio", "--no-auto-update"], start.Arguments);
        Assert.Equal("https://example.ghe.com", start.Environment!["COPILOT_GH_HOST"]);
        Assert.Contains("account.getQuota", Assert.Single(launcher.Processes[0].Input), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"id":1,"error":{"code":-32601}}""")]
    [InlineData("""{"id":1,"result":{}}""")]
    public async Task An_unsupported_quota_request_is_not_zero_usage(string reply)
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, reply, "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());

        await Assert.ThrowsAsync<InvalidDataException>(() => auth.GetQuotaAsync("project", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_web_login_never_returns_its_authorization_URL(int exitCode, bool signedIn)
    {
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(exitCode, "Open https://example.invalid/authorize?state=private\n", ""),
        };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());

        var result = await auth.LoginAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(signedIn, result.Succeeded);
        Assert.DoesNotContain("private", result.Text, StringComparison.Ordinal);
        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow"], start.Arguments);
        Assert.Equal("false", start.Environment!["COPILOT_AUTO_UPDATE"]);
        Assert.False(start.Environment.ContainsKey("COPILOT_GH_HOST"));
    }

    [Fact]
    public async Task An_enterprise_login_names_its_host_to_copilot()
    {
        var launcher = new FakeProcessLauncher { Respond = _ => new ProcessResult(0, "", "") };
        var auth = new CopilotAuth("copilot", launcher, new FakeTimeProvider());

        await auth.LoginAsync("https://example.ghe.com", TestContext.Current.CancellationToken);

        var start = Assert.Single(launcher.Started);
        Assert.Equal(["login", "--web-flow", "--host", "https://example.ghe.com"], start.Arguments);
        Assert.Equal("https://example.ghe.com", start.Environment!["COPILOT_GH_HOST"]);
    }

    [Theory]
    [InlineData("example.ghe.com", "https://example.ghe.com")]
    [InlineData(" https://Example.ghe.com/ ", "https://example.ghe.com")]
    [InlineData("http://example.ghe.com", null)]
    [InlineData("https://example.ghe.com/org", null)]
    [InlineData("localhost", null)]
    [InlineData("", null)]
    public void An_enterprise_host_is_its_https_origin_or_nothing(string host, string? expected) =>
        Assert.Equal(expected, CopilotAccountTypes.NormalizeHost(host));
}
