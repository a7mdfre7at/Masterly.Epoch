namespace Epoch.Core;

public sealed class RequestTrace
{
    public required Guid Id { get; init; }
    public required string RequestId { get; init; }
    public required string HttpMethod { get; init; }
    public required string Path { get; init; }
    public required string? RequestBody { get; init; }
    public required int StatusCode { get; init; }
    public required string? ResponseBody { get; init; }
    public required TimeSpan Duration { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? UserId { get; init; }
    public required Dictionary<string, string> Headers { get; init; }
}
