using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Deventry.Core.Json;

namespace Deventry.Core.Agents;

/// <summary>
/// The newest version of an agent's CLI where its program doesn't say itself (DESIGN.md §12, "Detecting an update"):
/// a channel on npm, where most of them publish every release, or its maker's own list. One request per check, through Deventry's own client;
/// never in a demo, which is offline (DESIGN.md §11, "Demo mode").
/// </summary>
public sealed partial class AgentReleaseFeed(HttpClient http, string userAgent, TimeProvider time)
{
    public const string Registry = "https://registry.npmjs.org";
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The answer for <paramref name="package"/>, such as <c>{"stable":"2.1.352","latest":"2.1.356"}</c>.</summary>
    public static string DistTagsUrl(string package) => $"{Registry}/-/package/{package}/dist-tags";

    /// <summary>
    /// The version npm's <paramref name="tag"/> names for <paramref name="package"/>; null if the registry can't say.
    /// </summary>
    public async Task<Version?> NpmVersionAsync(string package, string tag, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DistTagsUrl(package));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var json = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        return json is null ? null : ParseDistTag(json, tag);
    }

    /// <summary>The version <paramref name="read"/> finds in the JSON at <paramref name="url"/>, a maker's own list of releases; null if it can't say.</summary>
    public async Task<Version?> JsonVersionAsync(string url, Func<JsonObject, string?> read, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var json = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        return json is not null && ParseObject(json) is { } releases && read(releases) is { } text ? ParseReleaseVersion(text) : null;
    }

    /// <summary>The version on the first line of the page at <paramref name="url"/>, a maker's own pointer to its newest release (<c>2.0.31</c>); null if it can't say.</summary>
    public async Task<Version?> TextVersionAsync(string url, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        var text = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        return text is null ? null : ParseReleaseVersion(text.Trim().Split('\n', 2)[0].Trim());
    }

    private async Task<string?> ReadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(RequestTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            request.Headers.UserAgent.ParseAdd(userAgent);
            using var response = await http.SendAsync(request, linked.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            return await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>The version under <paramref name="tag"/> in a <c>dist-tags</c> answer; null when it isn't there or isn't one.</summary>
    public static Version? ParseDistTag(string json, string tag) =>
        ParseObject(json)?[tag] is JsonValue value && value.TryGetValue<string>(out var text)
            ? ParseReleaseVersion(text)
            : null;

    // A feed names a release exactly. Don't extract a version from an error message or prerelease tag as for CLI output.
    private static Version? ParseReleaseVersion(ReadOnlySpan<char> number) =>
        Version.TryParse(number, out var version) && version is { Build: >= 0, Revision: -1 } && number.SequenceEqual(version.ToString()) ? version : null;

    private static JsonObject? ParseObject(string json)
    {
        try
        {
            return JsonTree.ParseObject(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The first version in <paramref name="text"/>, such as <c>0.172.0</c> in <c>codex-cli 0.172.0</c> or <c>1.0.130</c> in
    /// <c>1.0.130-4</c>: what's after it, a prerelease's number or the program's name, isn't part of it.
    /// </summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        var match = text is null ? Match.Empty : VersionPattern().Match(text);
        if (match.Success && Version.TryParse(match.Value, out var parsed))
        {
            version = parsed;
            return true;
        }
        version = new Version();
        return false;
    }

    [GeneratedRegex(@"\d+\.\d+(\.\d+){0,2}")]
    private static partial Regex VersionPattern();
}
