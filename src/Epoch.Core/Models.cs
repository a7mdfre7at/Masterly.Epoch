namespace Epoch.Core;

public sealed record PointInTimeSnapshot(
    string EntityType,
    string EntityId,
    DateTime Timestamp,
    string State);

public sealed record TimelineEntry(
    DateTime Timestamp,
    string ChangeType,
    string Description,
    string? Diff);

public sealed record StateDiff(
    string EntityType,
    string EntityId,
    DateTime From,
    DateTime To,
    IReadOnlyList<PropertyDiff> Changes);

public sealed record PropertyDiff(
    string Property,
    string OldValue,
    string NewValue);

public sealed record CausalityNode(
    Guid EventId,
    string EventType,
    DateTime Timestamp,
    IReadOnlyList<CausalityNode> Children);
