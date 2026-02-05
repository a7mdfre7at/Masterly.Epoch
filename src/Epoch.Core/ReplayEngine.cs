using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Epoch.Core;

/// <summary>
/// Replays captured HTTP requests for debugging.
/// </summary>
public sealed class ReplayEngine(
    IRequestTraceStore traceStore,
    IHttpClientFactory httpClientFactory,
    ILogger<ReplayEngine> logger)
{
    /// <summary>Replay a single captured request.</summary>
    public async Task<ReplayResult> ReplayRequestAsync(
        string requestId, string targetBaseUrl, CancellationToken ct = default)
    {
        RequestTrace trace = await traceStore.GetByRequestIdAsync(requestId, ct)
            ?? throw new InvalidOperationException($"Request trace '{requestId}' not found");

        logger.LogInformation("Replaying {Method} {Path} (original: {Status})",
            trace.HttpMethod, trace.Path, trace.StatusCode);

        HttpClient client = httpClientFactory.CreateClient("epoch-replay");
        HttpRequestMessage request = new(new HttpMethod(trace.HttpMethod), $"{targetBaseUrl}{trace.Path}");

        if (trace.RequestBody is not null)
            request.Content = new StringContent(trace.RequestBody, Encoding.UTF8, "application/json");

        Stopwatch sw = Stopwatch.StartNew();
        HttpResponseMessage response = await client.SendAsync(request, ct);
        sw.Stop();

        string responseBody = await response.Content.ReadAsStringAsync(ct);
        return new ReplayResult
        {
            OriginalRequestId = requestId,
            OriginalStatusCode = trace.StatusCode,
            ReplayStatusCode = (int)response.StatusCode,
            OriginalDuration = trace.Duration,
            ReplayDuration = sw.Elapsed,
            StatusCodeMatch = trace.StatusCode == (int)response.StatusCode,
            ResponseMatch = responseBody == (trace.ResponseBody ?? ""),
            ReplayedAt = DateTime.UtcNow
        };
    }

    /// <summary>Replay all requests in a time window at configurable speed.</summary>
    public async Task<BatchReplayResult> ReplayTimeWindowAsync(
        DateTime from, DateTime to, string targetBaseUrl,
        double speedMultiplier = 1.0, CancellationToken ct = default)
    {
        IReadOnlyList<RequestTrace> traces = await traceStore.GetByTimeRangeAsync(from, to, ct);
        List<ReplayResult> results = [];
        RequestTrace? previous = null;

        foreach (RequestTrace trace in traces.OrderBy(t => t.OccurredAt))
        {
            if (previous is not null)
            {
                TimeSpan gap = trace.OccurredAt - previous.OccurredAt;
                TimeSpan adjusted = TimeSpan.FromMilliseconds(gap.TotalMilliseconds / speedMultiplier);
                if (adjusted.TotalMilliseconds > 0)
                    await Task.Delay(adjusted, ct);
            }

            results.Add(await ReplayRequestAsync(trace.RequestId, targetBaseUrl, ct));
            previous = trace;
        }

        return new BatchReplayResult
        {
            TotalRequests = results.Count,
            StatusCodeMatches = results.Count(r => r.StatusCodeMatch),
            ResponseMatches = results.Count(r => r.ResponseMatch),
            Results = results
        };
    }
}
