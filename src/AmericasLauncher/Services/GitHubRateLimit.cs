// SPDX-License-Identifier: GPL-2.0-only
using System.Net;
using System.Net.Http;
using System.Text;
using System.Xml;

namespace AmericasLauncher.Services;

public sealed class GitHubRateLimitException(string message) : HttpRequestException(message);

public sealed class GitHubRateLimitHandler : DelegatingHandler
{
    public GitHubRateLimitHandler() : base(new HttpClientHandler()) { }

    public GitHubRateLimitHandler(HttpMessageHandler inner) : base(inner) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var resp = await base.SendAsync(request, ct);
        if (!IsRateLimited(request, resp)) return resp;
        var message = $"GitHub's request limit for this network was reached{ResetNote(resp)}. Please try again later.";
        resp.Dispose();
        if (request.Method == HttpMethod.Get && GitHubReleasePages.ParseApiRequest(request.RequestUri) is { } api)
        {
            try
            {
                var (json, noRelease) = await GitHubReleasePages.ApiAnswerAsync(base.SendAsync, api, ct);
                if (noRelease) return Answer(request, HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
                if (json != null) return Answer(request, HttpStatusCode.OK, json);
            }
            catch (Exception ex) when (ex is HttpRequestException or XmlException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
            }
        }
        throw new GitHubRateLimitException(message);
    }

    private static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status, string json) =>
        new(status) { RequestMessage = request, Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static bool IsRateLimited(HttpRequestMessage request, HttpResponseMessage resp)
    {
        if (!string.Equals(request.RequestUri?.Host, "api.github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (resp.StatusCode == HttpStatusCode.TooManyRequests) return true;
        if (resp.StatusCode != HttpStatusCode.Forbidden) return false;
        return resp.Headers.RetryAfter != null
            || (resp.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.FirstOrDefault() == "0");
    }

    private static string ResetNote(HttpResponseMessage resp)
    {
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), out var unix))
            return $" (resets at {DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime():HH:mm})";
        return "";
    }
}
