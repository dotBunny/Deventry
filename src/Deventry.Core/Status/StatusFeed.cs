using System.Net.Http.Headers;

namespace Deventry.Core.Status;

/// <summary>Why the status page couldn't be read, in words to show. The status is unknown then; it's never an error dialog.</summary>
public sealed class StatusFeedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// An agent's public status page (DESIGN.md §18, "Service status"): an Atlassian Statuspage whose v2 summary lists the
/// components, the open incidents and the scheduled maintenances. Where the summary leaves components out, as OpenAI's
/// does, the full list comes from <c>components.json</c> (<see cref="StatusPage.ComponentsUrl"/>). Unauthenticated; the
/// requests carry nothing but Deventry's User-Agent.
/// </summary>
public sealed class StatusFeed(HttpClient http, string userAgent, StatusPage page)
{
    public StatusPage Page => page;

    /// <summary>Asks for the summary. Throws <see cref="StatusFeedException"/> when it can't be had or read.</summary>
    public async Task<StatusSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var summary = await GetAsync(page.SummaryUrl, cancellationToken).ConfigureAwait(false);
        if (page.ComponentsUrl is not { } componentsUrl)
        {
            return summary;
        }
        // Without the full list, components Deventry doesn't watch would decide the level through the page's indicator:
        // a failure here is a failed check, not a guess.
        var components = await GetAsync(componentsUrl, cancellationToken).ConfigureAwait(false);
        return summary with { Components = components.Components };
    }

    private async Task<StatusSummary> GetAsync(string url, CancellationToken cancellationToken)
    {
        var host = page.Host;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new StatusFeedException($"Couldn't reach {host}: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StatusFeedException($"{host} didn't answer in time.", ex);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new StatusFeedException($"{host} answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            }
            string json;
            try
            {
                json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new StatusFeedException($"Couldn't read {host}'s answer: {ex.Message}", ex);
            }
            return StatusSummary.TryParse(json) ?? throw new StatusFeedException($"{host}'s answer couldn't be read.");
        }
    }
}
