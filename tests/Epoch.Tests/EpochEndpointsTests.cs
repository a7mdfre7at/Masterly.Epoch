using System.Text.Json;
using Epoch.Core;

namespace Epoch.Tests;

public class EpochEndpointsTests
{
    [Fact]
    public async Task QueryEngine_FullWorkflow_CreateUpdateQueryDiff()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine engine = new(store);

        DateTime t1 = new(2025, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddMinutes(30);
        DateTime t3 = t1.AddHours(1);

        // Create an order
        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "ORD-100",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = JsonSerializer.Serialize(new { Status = "Pending", Total = 59.99 }),
            ChangedProperties = "[]", OccurredAt = t1,
            CorrelationId = "flow-1"
        }]);

        // Update the order
        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "ORD-100",
            ChangeType = ChangeType.Updated,
            PreviousState = JsonSerializer.Serialize(new { Status = "Pending", Total = 59.99 }),
            CurrentState = JsonSerializer.Serialize(new { Status = "Shipped", Total = 59.99 }),
            ChangedProperties = """["Status"]""", OccurredAt = t3,
            CorrelationId = "flow-1"
        }]);

        // Point-in-time at t2 (between create and update) - should see "Pending"
        PointInTimeSnapshot? atT2 = await engine.GetStateAtAsync("Order", "ORD-100", t2);
        Assert.NotNull(atT2);
        Assert.Contains("Pending", atT2.State);

        // Point-in-time at t3 - should see "Shipped"
        PointInTimeSnapshot? atT3 = await engine.GetStateAtAsync("Order", "ORD-100", t3);
        Assert.NotNull(atT3);
        Assert.Contains("Shipped", atT3.State);

        // Timeline
        IReadOnlyList<TimelineEntry> timeline = await engine.GetTimelineAsync("Order", "ORD-100");
        Assert.Equal(2, timeline.Count);

        // Diff between t1 and t3
        StateDiff diff = await engine.DiffAsync("Order", "ORD-100", t1, t3);
        Assert.Contains(diff.Changes, c => c.Property == "Status");
    }

    [Fact]
    public async Task QueryEngine_CausalityGraph_MultiLevel()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine engine = new(store);

        string corr = "corr-multi";
        Guid rootId = Guid.NewGuid();
        Guid child1Id = Guid.NewGuid();
        Guid child2Id = Guid.NewGuid();
        Guid grandchildId = Guid.NewGuid();
        DateTime t = new(2025, 5, 1, 8, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = rootId, EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = "{}", ChangedProperties = "[]",
                OccurredAt = t, CorrelationId = corr
            },
            new StateChangeEvent
            {
                Id = child1Id, EntityType = "Payment", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = "{}", ChangedProperties = "[]",
                OccurredAt = t.AddSeconds(1), CorrelationId = corr,
                CausationId = rootId.ToString()
            },
            new StateChangeEvent
            {
                Id = child2Id, EntityType = "Inventory", EntityId = "5",
                ChangeType = ChangeType.Updated, PreviousState = "{}",
                CurrentState = "{}", ChangedProperties = "[]",
                OccurredAt = t.AddSeconds(2), CorrelationId = corr,
                CausationId = rootId.ToString()
            },
            new StateChangeEvent
            {
                Id = grandchildId, EntityType = "Notification", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = "{}", ChangedProperties = "[]",
                OccurredAt = t.AddSeconds(3), CorrelationId = corr,
                CausationId = child1Id.ToString()
            }
        ]);

        CausalityNode? graph = await engine.BuildCausalityGraphAsync(corr);

        Assert.NotNull(graph);
        Assert.Equal(rootId, graph.EventId);
        Assert.Equal(2, graph.Children.Count);

        CausalityNode paymentNode = graph.Children.First(c => c.EventId == child1Id);
        Assert.Single(paymentNode.Children);
        Assert.Equal(grandchildId, paymentNode.Children[0].EventId);
    }
}
