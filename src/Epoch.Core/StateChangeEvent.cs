namespace Epoch.Core;

public sealed class StateChangeEvent
{
    public required Guid Id { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required ChangeType ChangeType { get; init; }
    public required string? PreviousState { get; init; }
    public required string CurrentState { get; init; }
    public required string ChangedProperties { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public string? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? RequestId { get; init; }
}
