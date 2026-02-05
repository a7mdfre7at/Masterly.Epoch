using System.Text.Json;

namespace Epoch.Core;

/// <summary>
/// Point-in-time queries, timelines, diffs, and causality graphs.
/// </summary>
public sealed class TimeTravelQueryEngine(IStateChangeStore store)
{
    /// <summary>Reconstruct entity state at a specific point in time.</summary>
    public async Task<PointInTimeSnapshot?> GetStateAtAsync(
        string entityType, string entityId, DateTime pointInTime, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);

        StateChangeEvent? lastEvent = events
            .Where(e => e.OccurredAt <= pointInTime)
            .OrderByDescending(e => e.OccurredAt)
            .FirstOrDefault();

        if (lastEvent is null || lastEvent.ChangeType == ChangeType.Deleted)
            return null;

        return new PointInTimeSnapshot(entityType, entityId, pointInTime, lastEvent.CurrentState);
    }

    /// <summary>Get complete timeline of an entity's changes.</summary>
    public async Task<IReadOnlyList<TimelineEntry>> GetTimelineAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);

        return events.OrderBy(e => e.OccurredAt).Select(e =>
        {
            List<string> changed = JsonSerializer.Deserialize<List<string>>(e.ChangedProperties) ?? [];
            string? diff = changed.Count > 0 ? $"Changed: {string.Join(", ", changed)}" : null;
            return new TimelineEntry(
                e.OccurredAt,
                e.ChangeType.ToString(),
                $"{e.EntityType} {e.EntityId} was {e.ChangeType.ToString().ToLower()}",
                diff);
        }).ToList();
    }

    /// <summary>Compare entity state between two timestamps.</summary>
    public async Task<StateDiff> DiffAsync(
        string entityType, string entityId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        PointInTimeSnapshot? fromSnap = await GetStateAtAsync(entityType, entityId, from, ct);
        PointInTimeSnapshot? toSnap = await GetStateAtAsync(entityType, entityId, to, ct);

        Dictionary<string, object?> fromDict = fromSnap is not null
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(fromSnap.State) ?? []
            : [];
        Dictionary<string, object?> toDict = toSnap is not null
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(toSnap.State) ?? []
            : [];

        HashSet<string> allKeys = [.. fromDict.Keys, .. toDict.Keys];
        List<PropertyDiff> diffs = allKeys
            .Select(key =>
            {
                string fromVal = fromDict.TryGetValue(key, out object? fv) ? fv?.ToString() ?? "null" : "(absent)";
                string toVal = toDict.TryGetValue(key, out object? tv) ? tv?.ToString() ?? "null" : "(absent)";
                return fromVal != toVal ? new PropertyDiff(key, fromVal, toVal) : null;
            })
            .Where(d => d is not null)
            .Cast<PropertyDiff>()
            .ToList();

        return new StateDiff(entityType, entityId, from, to, diffs);
    }

    /// <summary>Build causality tree showing event chain.</summary>
    public async Task<CausalityNode?> BuildCausalityGraphAsync(
        string correlationId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByCorrelationAsync(correlationId, ct);
        if (events.Count == 0) return null;

        StateChangeEvent root = events.OrderBy(e => e.OccurredAt).First();
        return BuildNode(root, events);
    }

    private static CausalityNode BuildNode(StateChangeEvent current, IReadOnlyList<StateChangeEvent> all)
    {
        List<CausalityNode> children = all
            .Where(e => e.CausationId == current.Id.ToString())
            .OrderBy(e => e.OccurredAt)
            .Select(child => BuildNode(child, all))
            .ToList();

        return new CausalityNode(current.Id, current.ChangeType.ToString(), current.OccurredAt, children);
    }
}
