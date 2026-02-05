namespace Epoch.Core;

public sealed record ReplayResult
{
    public required string OriginalRequestId { get; init; }
    public required int OriginalStatusCode { get; init; }
    public required int ReplayStatusCode { get; init; }
    public required TimeSpan OriginalDuration { get; init; }
    public required TimeSpan ReplayDuration { get; init; }
    public required bool StatusCodeMatch { get; init; }
    public required bool ResponseMatch { get; init; }
    public required DateTime ReplayedAt { get; init; }
}

public sealed record BatchReplayResult
{
    public required int TotalRequests { get; init; }
    public required int StatusCodeMatches { get; init; }
    public required int ResponseMatches { get; init; }
    public required IReadOnlyList<ReplayResult> Results { get; init; }
}
