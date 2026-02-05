namespace Epoch.Core;

/// <summary>
/// Reconstructs the complete state of all tracked entities at a specific point in time.
/// Think of it as a "database snapshot" without needing actual database backups.
/// </summary>
public sealed class EnvironmentSnapshotEngine(
    TimeTravelQueryEngine queryEngine)
{
    /// <summary>Reconstruct complete environment state at a point in time.</summary>
    public async Task<EnvironmentSnapshot> CaptureAtAsync(
        DateTime pointInTime,
        IReadOnlyList<EntityQuery> entities,
        CancellationToken ct = default)
    {
        List<EntitySnapshot> snapshots = [];

        foreach (EntityQuery query in entities)
        {
            foreach (string entityId in query.EntityIds)
            {
                PointInTimeSnapshot? state = await queryEngine.GetStateAtAsync(
                    query.EntityType, entityId, pointInTime, ct);

                snapshots.Add(new EntitySnapshot
                {
                    EntityType = query.EntityType,
                    EntityId = entityId,
                    State = state?.State,
                    Existed = state is not null
                });
            }
        }

        return new EnvironmentSnapshot
        {
            Timestamp = pointInTime,
            Entities = snapshots,
            TotalEntities = snapshots.Count,
            ExistingEntities = snapshots.Count(s => s.Existed),
            CapturedAt = DateTime.UtcNow
        };
    }

    /// <summary>Compare two environment snapshots to see what changed between two points in time.</summary>
    public async Task<EnvironmentDiff> DiffEnvironmentsAsync(
        DateTime from, DateTime to,
        IReadOnlyList<EntityQuery> entities,
        CancellationToken ct = default)
    {
        EnvironmentSnapshot fromSnap = await CaptureAtAsync(from, entities, ct);
        EnvironmentSnapshot toSnap = await CaptureAtAsync(to, entities, ct);

        List<EntityStateDelta> deltas = [];

        Dictionary<string, EntitySnapshot> fromMap = fromSnap.Entities
            .ToDictionary(e => $"{e.EntityType}:{e.EntityId}");
        Dictionary<string, EntitySnapshot> toMap = toSnap.Entities
            .ToDictionary(e => $"{e.EntityType}:{e.EntityId}");

        HashSet<string> allKeys = [.. fromMap.Keys, .. toMap.Keys];

        foreach (string key in allKeys)
        {
            bool inFrom = fromMap.TryGetValue(key, out EntitySnapshot? fromEntity);
            bool inTo = toMap.TryGetValue(key, out EntitySnapshot? toEntity);

            EntityDeltaType deltaType;
            if (inFrom && fromEntity!.Existed && inTo && toEntity!.Existed)
            {
                if (fromEntity.State == toEntity.State)
                    deltaType = EntityDeltaType.Unchanged;
                else
                    deltaType = EntityDeltaType.Modified;
            }
            else if ((!inFrom || !fromEntity!.Existed) && inTo && toEntity!.Existed)
                deltaType = EntityDeltaType.Created;
            else if (inFrom && fromEntity!.Existed && (!inTo || !toEntity!.Existed))
                deltaType = EntityDeltaType.Deleted;
            else
                continue;

            if (deltaType == EntityDeltaType.Unchanged) continue;

            JsonDiffResult? diff = null;
            if (deltaType == EntityDeltaType.Modified)
                diff = JsonDiffEngine.ComputeDiff(fromEntity!.State, toEntity!.State);

            string[] parts = key.Split(':');
            deltas.Add(new EntityStateDelta
            {
                EntityType = parts[0],
                EntityId = parts[1],
                DeltaType = deltaType,
                FromState = fromEntity?.State,
                ToState = toEntity?.State,
                Diff = diff
            });
        }

        return new EnvironmentDiff
        {
            From = from,
            To = to,
            Deltas = deltas,
            Created = deltas.Count(d => d.DeltaType == EntityDeltaType.Created),
            Modified = deltas.Count(d => d.DeltaType == EntityDeltaType.Modified),
            Deleted = deltas.Count(d => d.DeltaType == EntityDeltaType.Deleted)
        };
    }
}

public sealed record EntityQuery(string EntityType, IReadOnlyList<string> EntityIds);

public sealed record EnvironmentSnapshot
{
    public required DateTime Timestamp { get; init; }
    public required IReadOnlyList<EntitySnapshot> Entities { get; init; }
    public required int TotalEntities { get; init; }
    public required int ExistingEntities { get; init; }
    public required DateTime CapturedAt { get; init; }
}

public sealed record EntitySnapshot
{
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required string? State { get; init; }
    public required bool Existed { get; init; }
}

public sealed record EnvironmentDiff
{
    public required DateTime From { get; init; }
    public required DateTime To { get; init; }
    public required IReadOnlyList<EntityStateDelta> Deltas { get; init; }
    public required int Created { get; init; }
    public required int Modified { get; init; }
    public required int Deleted { get; init; }
}

public sealed record EntityStateDelta
{
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required EntityDeltaType DeltaType { get; init; }
    public string? FromState { get; init; }
    public string? ToState { get; init; }
    public JsonDiffResult? Diff { get; init; }
}

public enum EntityDeltaType
{
    Created,
    Modified,
    Deleted,
    Unchanged
}
