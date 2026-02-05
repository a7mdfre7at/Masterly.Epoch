namespace Epoch.Core;

public interface IEpochContext
{
    string? CorrelationId { get; }
    string? CausationId { get; }
    string? UserId { get; }
    string? RequestId { get; }
}
