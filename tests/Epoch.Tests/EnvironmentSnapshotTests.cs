using Epoch.Core;

namespace Epoch.Tests;

public class EnvironmentSnapshotTests
{
    [Fact]
    public async Task CaptureAt_ReconstructsFullEnvironment()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine queryEngine = new(store);
        EnvironmentSnapshotEngine envEngine = new(queryEngine);
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Pending"}""",
                ChangedProperties = "[]", OccurredAt = t
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "42",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Name":"Alice"}""",
                ChangedProperties = "[]", OccurredAt = t
            }
        ]);

        List<EntityQuery> queries =
        [
            new("Order", ["1"]),
            new("User", ["42"])
        ];

        EnvironmentSnapshot snapshot = await envEngine.CaptureAtAsync(t.AddMinutes(1), queries);

        Assert.Equal(2, snapshot.TotalEntities);
        Assert.Equal(2, snapshot.ExistingEntities);
        Assert.Contains(snapshot.Entities, e => e.EntityType == "Order" && e.Existed);
        Assert.Contains(snapshot.Entities, e => e.EntityType == "User" && e.Existed);
    }

    [Fact]
    public async Task DiffEnvironments_DetectsChanges()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine queryEngine = new(store);
        EnvironmentSnapshotEngine envEngine = new(queryEngine);
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddHours(1);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Pending"}""",
                ChangedProperties = "[]", OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Updated,
                PreviousState = """{"Status":"Pending"}""",
                CurrentState = """{"Status":"Shipped"}""",
                ChangedProperties = """["Status"]""", OccurredAt = t2
            }
        ]);

        List<EntityQuery> queries = [new("Order", ["1"])];

        EnvironmentDiff diff = await envEngine.DiffEnvironmentsAsync(t1, t2, queries);

        Assert.Equal(1, diff.Modified);
        Assert.Single(diff.Deltas);
        Assert.NotNull(diff.Deltas[0].Diff);
    }
}
