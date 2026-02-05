using System.Text.Json;
using Epoch.Core;

namespace Epoch.Tests;

public class TimeTravelQueryEngineTests
{
    private readonly InMemoryStateChangeStore _store = new();
    private readonly TimeTravelQueryEngine _engine;

    public TimeTravelQueryEngineTests()
    {
        _engine = new TimeTravelQueryEngine(_store);
    }

    [Fact]
    public async Task GetStateAt_ReturnsSnapshot_WhenEventExistsBeforeTimestamp()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        string state = JsonSerializer.Serialize(new { Name = "Alice", Age = 30 });

        await _store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = state, ChangedProperties = "[]",
            OccurredAt = t1
        }]);

        PointInTimeSnapshot? result = await _engine.GetStateAtAsync(
            "User", "1", t1.AddMinutes(5));

        Assert.NotNull(result);
        Assert.Equal("User", result.EntityType);
        Assert.Equal("1", result.EntityId);
        Assert.Equal(state, result.State);
    }

    [Fact]
    public async Task GetStateAt_ReturnsNull_WhenNoEventsExist()
    {
        PointInTimeSnapshot? result = await _engine.GetStateAtAsync(
            "User", "999", DateTime.UtcNow);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetStateAt_ReturnsNull_WhenEntityWasDeleted()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddMinutes(10);

        await _store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Name":"Alice"}""", ChangedProperties = "[]",
                OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Deleted, PreviousState = """{"Name":"Alice"}""",
                CurrentState = "{}", ChangedProperties = "[]",
                OccurredAt = t2
            }
        ]);

        PointInTimeSnapshot? result = await _engine.GetStateAtAsync(
            "User", "1", t2.AddMinutes(1));

        Assert.Null(result);
    }

    [Fact]
    public async Task GetStateAt_ReturnsCorrectSnapshot_AtPointBetweenUpdates()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddMinutes(10);
        DateTime t3 = t1.AddMinutes(20);

        string stateV1 = """{"Name":"Alice","Age":30}""";
        string stateV2 = """{"Name":"Alice","Age":31}""";

        await _store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = stateV1, ChangedProperties = "[]",
                OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Updated, PreviousState = stateV1,
                CurrentState = stateV2, ChangedProperties = """["Age"]""",
                OccurredAt = t3
            }
        ]);

        // Query at t2, between the two events — should get v1
        PointInTimeSnapshot? result = await _engine.GetStateAtAsync("User", "1", t2);

        Assert.NotNull(result);
        Assert.Equal(stateV1, result.State);
    }

    [Fact]
    public async Task GetTimeline_ReturnsOrderedEntries()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddMinutes(10);

        await _store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "42",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Pending"}""", ChangedProperties = "[]",
                OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "42",
                ChangeType = ChangeType.Updated, PreviousState = """{"Status":"Pending"}""",
                CurrentState = """{"Status":"Shipped"}""",
                ChangedProperties = """["Status"]""",
                OccurredAt = t2
            }
        ]);

        IReadOnlyList<TimelineEntry> timeline = await _engine.GetTimelineAsync("Order", "42");

        Assert.Equal(2, timeline.Count);
        Assert.Equal("Created", timeline[0].ChangeType);
        Assert.Equal("Updated", timeline[1].ChangeType);
        Assert.Null(timeline[0].Diff);
        Assert.Contains("Status", timeline[1].Diff!);
        Assert.True(timeline[0].Timestamp < timeline[1].Timestamp);
    }

    [Fact]
    public async Task Diff_ReturnsPropertyChanges()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddHours(1);

        await _store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Product", EntityId = "10",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Name":"Widget","Price":9.99}""",
                ChangedProperties = "[]", OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Product", EntityId = "10",
                ChangeType = ChangeType.Updated,
                PreviousState = """{"Name":"Widget","Price":9.99}""",
                CurrentState = """{"Name":"Widget","Price":14.99}""",
                ChangedProperties = """["Price"]""", OccurredAt = t2
            }
        ]);

        StateDiff diff = await _engine.DiffAsync("Product", "10", t1, t2);

        Assert.Equal("Product", diff.EntityType);
        Assert.Equal("10", diff.EntityId);
        Assert.Single(diff.Changes);
        Assert.Equal("Price", diff.Changes[0].Property);
    }

    [Fact]
    public async Task Diff_ReturnsEmpty_WhenNoChanges()
    {
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await _store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Name":"Bob"}""", ChangedProperties = "[]",
            OccurredAt = t1
        }]);

        // Same state at both timestamps
        StateDiff diff = await _engine.DiffAsync("User", "1", t1, t1.AddMinutes(5));

        Assert.Empty(diff.Changes);
    }

    [Fact]
    public async Task BuildCausalityGraph_ReturnsTree()
    {
        string correlationId = "corr-1";
        Guid rootId = Guid.NewGuid();
        Guid childId = Guid.NewGuid();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await _store.StoreAsync([
            new StateChangeEvent
            {
                Id = rootId, EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Created"}""", ChangedProperties = "[]",
                OccurredAt = t1, CorrelationId = correlationId
            },
            new StateChangeEvent
            {
                Id = childId, EntityType = "Inventory", EntityId = "5",
                ChangeType = ChangeType.Updated,
                PreviousState = """{"Quantity":100}""",
                CurrentState = """{"Quantity":99}""",
                ChangedProperties = """["Quantity"]""",
                OccurredAt = t1.AddSeconds(1),
                CorrelationId = correlationId,
                CausationId = rootId.ToString()
            }
        ]);

        CausalityNode? graph = await _engine.BuildCausalityGraphAsync(correlationId);

        Assert.NotNull(graph);
        Assert.Equal(rootId, graph.EventId);
        Assert.Single(graph.Children);
        Assert.Equal(childId, graph.Children[0].EventId);
    }

    [Fact]
    public async Task BuildCausalityGraph_ReturnsNull_WhenNoEvents()
    {
        CausalityNode? graph = await _engine.BuildCausalityGraphAsync("nonexistent");
        Assert.Null(graph);
    }
}
