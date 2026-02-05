namespace Epoch.Core;

public sealed class HttpEpochContext : IEpochContext
{
    public string? CorrelationId { get; set; }
    public string? CausationId { get; set; }
    public string? UserId { get; set; }
    public string? RequestId { get; set; }
}
